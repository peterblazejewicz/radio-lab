// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Display;

/// <summary>
/// In a run over the three routes of the display no token, no text of the entry on air and no text of an exception is in a log line, its
/// attributes or its scopes with the URL of the request, in a span, or in an argument or environment value of a started program. The
/// test first shows that the texts that it searches hold the lines, spans and programs of its calls.
/// </summary>
public sealed class DisplayLeakTests
{
    private const string RoutesCategory = "LabRadio.Director.Host.Display.DisplayRoutes";
    private const string StateRoute = "/control/display";
    private const string MuteRoute = "/control/display/mute";
    private const string UnmuteRoute = "/control/display/unmute";
    private const string PairId = "900001";
    private const string Japanese = "marked-japanese-5e17";
    private const string Reading = "marked-reading-92c4";
    private const string English = "marked-english-70ab";
    private const string Credit = "marked-credit-31d8";
    private const string OtherText = "marked-news-text-c6f0";
    private const string FailureText = "marked-failure-text-4b29";
    private const string WrongToken = "wrong-token-wrong-token-wrong-token-0";
    private const string OtherSink = "test.other-sink:0";

    /// <summary>The states, changes, failures and refusals of the three routes while an entry with readings is on air.</summary>
    [Fact]
    public async Task Search_StateTouchesFailuresAndRefusals_FindsNoLeakAsync()
    {
        // Arrange
        ActivityTraceId trace = ActivityTraceId.CreateRandom();
        List<LogRecord> logs = [];
        SpanRecorder spans = new();
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.ExitWith(0);
        runner.Hang();
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt), SeedAsync, runner, configure: builder =>
        {
            builder.Logging.AddFilter("LabRadio", LogLevel.Trace);
            builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(logs));
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans));
        });
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);

        // Act
        (HttpStatusCode Status, string Body) state = await SendAsync(host, trace, HttpMethod.Get, StateRoute);
        List<HttpStatusCode> refused = [];
        foreach ((HttpMethod method, string route) in new[] { (HttpMethod.Get, StateRoute), (HttpMethod.Post, MuteRoute), (HttpMethod.Post, UnmuteRoute) })
        {
            refused.Add((await SendAsync(host, trace, method, route, credential: null)).Status);
            refused.Add((await SendAsync(host, trace, method, route, WrongToken)).Status);
            host.RemoteAddress = IPAddress.Parse("192.0.2.10");
            refused.Add((await SendAsync(host, trace, method, route)).Status);
            host.RemoteAddress = IPAddress.Loopback;
        }

        List<HttpStatusCode> touches =
        [
            (await SendAsync(host, trace, HttpMethod.Post, MuteRoute)).Status,
            (await SendAsync(host, trace, HttpMethod.Post, MuteRoute)).Status,
            (await SendAsync(host, trace, HttpMethod.Post, UnmuteRoute)).Status,
        ];
        runner.DefaultSinkName = OtherSink;
        touches.Add((await SendAsync(host, trace, HttpMethod.Post, MuteRoute)).Status);
        runner.Inspect(_ => throw new NotSupportedException(FailureText));
        touches.Add((await SendAsync(host, trace, HttpMethod.Post, MuteRoute)).Status);

        // The span of the state request that is answered can be one more.
        await Eventually.HoldsAsync(() => RequestSpans(spans, trace).Length >= refused.Count + touches.Count);
        await host.StopAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, state.Status);
        Assert.All(new[] { Japanese, Reading, Credit }, text => Assert.Contains(text, state.Body, StringComparison.Ordinal));
        Assert.Equal([401, 401, 403, 401, 401, 403, 401, 401, 403], refused.Select(s => (int)s));
        Assert.Equal([200, 200, 200, 500, 500], touches.Select(s => (int)s));
        string[] lines = [.. host.Logs.Messages, .. logs.Select(Describe)];
        string[] traced = [.. spans.Ended.Where(s => s.TraceId == trace).Select(SpanRecorder.Describe)];
        string[] programs = [.. runner.Starts.Concat(runner.SinkStarts).Concat(runner.InspectStarts).Select(Describe)];
        Assert.Contains("Display mute ended: sink_control_failed", lines);
        Assert.Contains("Display mute failed (NotSupportedException)", lines);
        Assert.Contains(lines, line => line.Contains("RequestPath=" + UnmuteRoute, StringComparison.Ordinal));
        Assert.Contains(traced, span => span.StartsWith("Microsoft.AspNetCore.Hosting.HttpRequestIn", StringComparison.Ordinal));
        Assert.Contains(programs, program => program.StartsWith("wpctl\nset-mute\n47\n1", StringComparison.Ordinal));
        string[] marked = [HostTestConfig.ControlToken, WrongToken, DirectorTestHost.LanPageToken, HostTestConfig.OtlpHeaders, Japanese, Reading, English, Credit, OtherText, FailureText];
        Assert.DoesNotContain(lines.Concat(traced).Concat(programs), text => marked.Any(mark => text.Contains(mark, StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(lines.Concat(traced), text => text.Contains(DirectorTestHost.SinkName, StringComparison.Ordinal) || text.Contains(OtherSink, StringComparison.Ordinal));
        LogRecord[] touched = [.. logs.Where(r => r.CategoryName == RoutesCategory && r.LogLevel == LogLevel.Information)];
        Assert.Equal(4, touched.Length);
        Assert.All(touched, r => Assert.Contains(new KeyValuePair<string, object?>("programme_id", "2026-12-15"), LogScopes.AttributesOf(r)));
    }

    /// <summary>
    /// The line of an unmute after the programme let go of the gate still has the programme that was muted in its scope; the line of a
    /// touch with no programme has none.
    /// </summary>
    [Fact]
    public async Task Touch_NoProgrammeInProgress_LogsTheMutedProgrammeOnlyAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-13";
        List<LogRecord> logs = [];
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            configure: builder => builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(logs)));
        ProgrammeGate gate = host.Services.GetRequiredService<ProgrammeGate>();
        await Eventually.HoldsAsync(gate.TryTake);
        gate.Hold(ProgrammeId, ProgrammePhase.Preparing);
        await host.Services.GetRequiredService<MuteControl>().MuteAsync(TestContext.Current.CancellationToken);
        gate.Release();
        await host.Services.GetRequiredService<MuteControl>().WaitForGateWorkAsync();

        // Act
        foreach (string route in new[] { UnmuteRoute, MuteRoute })
        {
            using HttpResponseMessage response = await host.PostAsync(route, HostTestConfig.ControlToken);
        }

        await host.StopAsync();

        // Assert
        Assert.Equal(
            [("unmuted", ProgrammeId), ("nothing_to_mute", null)],
            logs.Where(r => r.CategoryName == RoutesCategory).Select(r => (
                r.Attributes!.Single(a => a.Key == "Outcome").Value as string,
                LogScopes.AttributesOf(r).SingleOrDefault(a => a.Key == "programme_id").Value as string)));
    }

    /// <summary>A pool with the marked pair, and a running order whose ident is recorded played, so that the Japanese of the pair is on air.</summary>
    private static async Task SeedAsync(string stateRoot)
    {
        PairRecord pair = PairPoolSeed.Record(900001, Japanese.Length, new string('a', 64), 2) with
        {
            Ja = Japanese,
            En = English,
            Readings = [new ReadingPart(Japanese, Reading)],
        };
        await PairPoolSeed.WritePoolAsync(stateRoot, [JsonSerializer.Serialize(pair, RecordJson.Options)]).ConfigureAwait(false);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            StationRig.HardOutAt,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.PairJapanese, 2, 3) with { DisplayText = Japanese, Credit = Credit, RefIds = [PairId] },
                PlayoutRig.Entry(2, 1, EntryKind.PairEnglish, 2, 0.5) with { DisplayText = English, Credit = Credit, RefIds = [PairId] },
                PlayoutRig.Entry(3, 2, EntryKind.NewsItem, 10, 0.5) with { DisplayText = OtherText },
                PlayoutRig.Entry(4, 3, EntryKind.SignOff, 3, 0),
            ]);
        await StateSeed.RunningOrderAsync(stateRoot, order).ConfigureAwait(false);
        await StationRig.RecordsAsync(stateRoot, StationRig.Played(order, 0, PlayoutRig.StartAt)).ConfigureAwait(false);
    }

    /// <summary>Sends one request in the trace of the run, with the control token unless another credential or none is given.</summary>
    internal static async Task<(HttpStatusCode Status, string Body)> SendAsync(DirectorTestHost host, ActivityTraceId trace, HttpMethod method, string route, string? credential = HostTestConfig.ControlToken)
    {
        using HttpRequestMessage request = new(method, route);
        request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        }

        using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    private static Activity[] RequestSpans(SpanRecorder spans, ActivityTraceId trace) =>
        [.. spans.Ended.Where(s => s.TraceId == trace && s.Source.Name == "Microsoft.AspNetCore")];

    /// <summary>The attributes, the scopes and the exception of a log line.</summary>
    internal static string Describe(LogRecord record) => string.Join(
        '\n',
        [
            .. (record.Attributes ?? []).Concat(LogScopes.AttributesOf(record)).Select(a => $"{a.Key}={a.Value}"),
            $"{record.Exception}",
        ]);

    /// <summary>The name, the arguments and the environment values of a started program, one in each line.</summary>
    private static string Describe(PlayerStart start) => string.Join('\n', [start.FileName, .. start.Arguments, .. start.Environment.Values]);
}
