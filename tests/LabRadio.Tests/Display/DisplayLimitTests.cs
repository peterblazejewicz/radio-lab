// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Display;

/// <summary>
/// Tests for what the requests of the display cost the director: at most four are served at once, over the three routes together, and an
/// answered state request leaves no log line and no exported span.
/// </summary>
public sealed class DisplayLimitTests
{
    private const string StateRoute = "/control/display";
    private const string MuteRoute = "/control/display/mute";
    private const string UnmuteRoute = "/control/display/unmute";
    private const string AskRoute = "/control/ask";
    private const string EndpointCategory = "Microsoft.AspNetCore.Routing.EndpointMiddleware";
    private const int Limit = 4;
    private const int Questions = 8;
    private const string PairId = "900001";

    /// <summary>The entries of the running order.</summary>
    private const int Japanese = 1;
    private const int English = 2;

    /// <summary>The gap after the Japanese sentence; no other timer of the host has this due time.</summary>
    private static readonly TimeSpan s_pairPause = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Four state requests are held in the read of the pool: one more on any route gives 429 with no body and changes nothing, also from
    /// another machine, and one without the token gives 401. The programme goes on to its next entry meanwhile. The four get their
    /// state, and their places are free again.
    /// </summary>
    [Fact]
    public async Task Request_FourStateRequestsAreServed_Gives429AndTheProgrammeAirsOnAsync()
    {
        // Arrange
        using Run run = await Run.StartAsync();
        run.Reads.HeldId = PairId;
        Task<(HttpStatusCode Status, string Body)>[] served = [.. Enumerable.Range(0, Limit).Select(_ => run.SendAsync(HttpMethod.Get, StateRoute))];
        await Eventually.HoldsAsync(() => run.Served == Limit);

        // Act
        Task<(HttpStatusCode Status, string Body)>[] more = [run.SendAsync(HttpMethod.Post, MuteRoute), run.SendAsync(HttpMethod.Post, UnmuteRoute), run.SendAsync(HttpMethod.Get, StateRoute)];
        await Eventually.HoldsAsync(() => more.All(r => r.IsCompleted) || run.Served > Limit);
        (HttpStatusCode Status, string Body) noToken = await run.SendAsync(HttpMethod.Get, StateRoute, credential: null);
        run.Host.RemoteAddress = IPAddress.Parse("192.0.2.10");
        (HttpStatusCode Status, string Body) otherMachine = await run.SendAsync(HttpMethod.Post, MuteRoute);
        run.Host.RemoteAddress = IPAddress.Loopback;
        run.EndEntry();
        await run.Time.AdvanceTimerAsync(s_pairPause);
        await Eventually.HoldsAsync(() => run.Host.Services.GetRequiredService<PlayoutService>().Cue?.Entry.Index == English);
        bool allHeld = served.All(r => !r.IsCompleted);
        run.Reads.Release();
        (HttpStatusCode Status, string Body)[] states = await Task.WhenAll(served);
        (HttpStatusCode Status, string Body)[] refused = await Task.WhenAll(more);
        await run.EndedAsync(Limit + 5);
        (HttpStatusCode Status, string Body) next = await run.SendAsync(HttpMethod.Get, StateRoute);

        // Assert
        Assert.All(refused, r => Assert.Equal((HttpStatusCode.TooManyRequests, string.Empty), r));
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests), (noToken.Status, otherMachine.Status));
        Assert.True(allHeld);
        Assert.Equal(
            [(Japanese, AsRunEvent.Started), (Japanese, AsRunEvent.Ended), (English, AsRunEvent.Started)],
            run.Host.Services.GetRequiredService<AsRunReader>().RecordsOf(PlayoutRig.ProgrammeId).Skip(1).Select(r => (r.EntryIndex!.Value, r.Event)));
        Assert.False(run.Host.Services.GetRequiredService<MuteControl>().State.On);
        Assert.All(states, s => Assert.Equal(HttpStatusCode.OK, s.Status));
        Assert.Equal(HttpStatusCode.OK, next.Status);
    }

    /// <summary>
    /// Two state requests, a mute and an unmute are served: the three routes have no more place, and each request above the bound has a span
    /// and no log line.
    /// </summary>
    [Fact]
    public async Task Request_EachRouteIsServed_Gives429WithASpanAndNoLineAsync()
    {
        // Arrange
        using Run run = await Run.StartAsync();
        run.Reads.HeldId = PairId;
        TaskCompletionSource sink = new(TaskCreationOptions.RunContinuationsAsynchronously);
        run.Runner.Inspect(async token =>
        {
            await sink.Task.WaitAsync(token).ConfigureAwait(false);
            return (0, FakeAudioPlayer.InspectOutput(DirectorTestHost.SinkName));
        });
        int inspected = run.Runner.InspectStarts.Count;
        Task<(HttpStatusCode Status, string Body)> mute = run.SendAsync(HttpMethod.Post, MuteRoute);
        await Eventually.HoldsAsync(() => run.Runner.InspectStarts.Count > inspected);
        Task<(HttpStatusCode Status, string Body)>[] served = [mute, run.SendAsync(HttpMethod.Post, UnmuteRoute), run.SendAsync(HttpMethod.Get, StateRoute), run.SendAsync(HttpMethod.Get, StateRoute)];
        await Eventually.HoldsAsync(() => run.Served == Limit);
        int linesBefore = run.Host.Logs.Messages.Count;

        // Act
        Task<(HttpStatusCode Status, string Body)>[] more = [run.SendAsync(HttpMethod.Get, StateRoute), run.SendAsync(HttpMethod.Post, MuteRoute), run.SendAsync(HttpMethod.Post, UnmuteRoute)];
        await Eventually.HoldsAsync(() => run.Ended == more.Length || run.Served > Limit);
        string[] lines = [.. run.Host.Logs.Messages.Skip(linesBefore)];
        int spans = run.Exported;
        sink.SetResult();
        run.Reads.Release();
        (HttpStatusCode Status, string Body)[] replies = await Task.WhenAll(served);
        (HttpStatusCode Status, string Body)[] refused = await Task.WhenAll(more);

        // Assert
        Assert.All(refused, r => Assert.Equal((HttpStatusCode.TooManyRequests, string.Empty), r));
        Assert.Empty(lines);
        Assert.Equal(3, spans);
        Assert.All(replies, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        Assert.Equal("""{"outcome":"muted","muted":true}""", replies[0].Body);
        Assert.Equal("""{"outcome":"unmuted","muted":false}""", replies[1].Body);
    }

    /// <summary>
    /// The question route and the display routes have separate bounds: while four display requests are served eight questions open and the
    /// ninth gets the refusal of its own route, and with eight questions open a state request is answered.
    /// </summary>
    [Fact]
    public async Task PostAsk_FourDisplayRequestsAreServed_KeepsItsOwnBoundAsync()
    {
        // Arrange
        using Run run = await Run.StartAsync(builder => builder.Services.AddQuestionSweeper());
        run.Reads.HeldId = PairId;
        Task<(HttpStatusCode Status, string Body)>[] served = [.. Enumerable.Range(0, Limit).Select(_ => run.SendAsync(HttpMethod.Get, StateRoute))];
        await Eventually.HoldsAsync(() => run.Served == Limit);

        // Act
        List<HttpStatusCode> asked = [];
        for (int i = 0; i < Questions; i++)
        {
            asked.Add((await run.SendAsync(HttpMethod.Post, AskRoute)).Status);
        }

        (HttpStatusCode Status, string Body) oneMore = await run.SendAsync(HttpMethod.Post, AskRoute);
        run.Reads.Release();
        await Task.WhenAll(served);
        await run.EndedAsync(Limit + Questions + 1);
        (HttpStatusCode Status, string Body) state = await run.SendAsync(HttpMethod.Get, StateRoute);

        // Assert
        Assert.All(asked, status => Assert.Equal(HttpStatusCode.Accepted, status));
        Assert.Equal((HttpStatusCode.Conflict, """{"outcome":"too_many_open"}"""), oneMore);
        Assert.Equal(HttpStatusCode.OK, state.Status);
    }

    /// <summary>
    /// Six state requests that are answered write no line and export no span. One that fails, one without the token, one from another
    /// machine and a touch each export their span; the failure, the missing token and the touch keep their line.
    /// </summary>
    [Fact]
    public async Task GetDisplay_SixAnsweredRequests_LeaveNoLineAndNoSpanAsync()
    {
        // Arrange
        using Run run = await Run.StartAsync(logsEndpoints: false);

        // Act
        run.Reads.Fails = true;
        (HttpStatusCode Status, int Spans, string[] Lines) failed = await run.TraceAsync(HttpMethod.Get, StateRoute);
        run.Reads.Fails = false;
        List<(HttpStatusCode Status, int Spans, string[] Lines)> answered = [];
        for (int i = 0; i < 6; i++)
        {
            answered.Add(await run.TraceAsync(HttpMethod.Get, StateRoute));
        }

        (HttpStatusCode Status, int Spans, string[] Lines) noToken = await run.TraceAsync(HttpMethod.Get, StateRoute, credential: null);
        run.Host.RemoteAddress = IPAddress.Parse("192.0.2.10");
        (HttpStatusCode Status, int Spans, string[] Lines) otherMachine = await run.TraceAsync(HttpMethod.Get, StateRoute);
        run.Host.RemoteAddress = IPAddress.Loopback;
        (HttpStatusCode Status, int Spans, string[] Lines) touch = await run.TraceAsync(HttpMethod.Post, MuteRoute);

        // Assert
        Assert.All(answered, a =>
        {
            Assert.Equal((HttpStatusCode.OK, 0), (a.Status, a.Spans));
            Assert.Empty(a.Lines);
        });
        Assert.Equal((HttpStatusCode.InternalServerError, 1), (failed.Status, failed.Spans));
        Assert.Equal(["Display state failed (InvalidOperationException)"], failed.Lines);
        Assert.Equal((HttpStatusCode.Unauthorized, 1), (noToken.Status, noToken.Spans));
        Assert.Single(noToken.Lines, "Credential ControlToken missing; request refused.");
        Assert.Equal((HttpStatusCode.Forbidden, 1), (otherMachine.Status, otherMachine.Spans));
        Assert.Equal((HttpStatusCode.OK, 1), (touch.Status, touch.Spans));
        Assert.Equal(["Display mute ended: muted"], touch.Lines);
    }

    /// <summary>
    /// The registration of the director holds exactly three framework categories at Warning, beside those of the HTTP clients of its own
    /// telemetry export, and the test host, on which the tests of the log run, has the filter rules and the lowest level of that registration.
    /// </summary>
    [Fact]
    public async Task AddDirector_LogFilters_AreThoseOfTheTestHostAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new TrackingTimeProvider(PlayoutRig.StartAt));
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(DirectorTestHost.ValidConfig(host.StateRoot, StationRig.SpeechPlaceholder));
        builder.AddDirector();
        await using WebApplication program = builder.Build();

        // Act
        LoggerFilterOptions registered = program.Services.GetRequiredService<IOptions<LoggerFilterOptions>>().Value;
        LoggerFilterOptions tested = host.Services.GetRequiredService<IOptions<LoggerFilterOptions>>().Value;

        // Assert
        Assert.Equal(
            [
                (null, "Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning),
                (null, EndpointCategory, LogLevel.Warning),
                (null, "Microsoft.AspNetCore.Http.Result", LogLevel.Warning),
            ],
            Rules(registered).Where(r => r.Category?.StartsWith("System.Net.Http.HttpClient.Otlp", StringComparison.Ordinal) == false));
        Assert.Equal(Rules(registered), Rules(tested));
        Assert.Equal(registered.MinLevel, tested.MinLevel);
    }

    private static IEnumerable<(string? Provider, string? Category, LogLevel? Level)> Rules(LoggerFilterOptions options) =>
        options.Rules.Select(r => (r.ProviderName, r.CategoryName, r.LogLevel));

    /// <summary>
    /// A host that airs the Japanese sentence of a pair until the test ends it. Its requests carry one trace id, which tells their spans from
    /// those of the tests that run at the same time.
    /// </summary>
    private sealed class Run : IDisposable
    {
        private readonly ActivityTraceId _trace = ActivityTraceId.CreateRandom();
        private readonly TaskCompletionSource _entryEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SpanExporter _exporter = new();
        private readonly SpanRecorder _spans = new();

        public DirectorTestHost Host { get; private set; } = null!;

        public TrackingTimeProvider Time { get; } = new(PlayoutRig.StartAt);

        public FakeAudioPlayer Runner { get; } = new();

        public DisplayStateTests.PoolReads Reads { get; } = new();

        /// <summary>Gets the number of display requests that have reached their handler, from the lines that the framework writes there.</summary>
        public int Served => this.Host.Logs.Messages.Count(m => m.StartsWith("Executing endpoint", StringComparison.Ordinal) && m.Contains(StateRoute, StringComparison.Ordinal));

        /// <summary>Gets the number of requests that have ended, exported or not.</summary>
        public int Ended => this._spans.Ended.Count(s => s.TraceId == this._trace && s.Source.Name == "Microsoft.AspNetCore");

        /// <summary>Gets the number of exported spans of the requests.</summary>
        public int Exported => this._exporter.Spans.Count(s => s.TraceId == this._trace);

        /// <summary>Starts the host and waits until the sentence is on air.</summary>
        /// <param name="configure">More changes to the host builder.</param>
        /// <param name="logsEndpoints">Whether the framework writes its line for each served request, which <see cref="Served"/> counts; the program does not.</param>
        public static async Task<Run> StartAsync(Action<WebApplicationBuilder>? configure = null, bool logsEndpoints = true)
        {
            Run run = new();

            // The probe, the lead-in, the sentence; then the English one.
            run.Runner.ExitWith(0);
            run.Runner.ExitWith(0);
            run.Runner.HangUntil(run._entryEnd.Task);
            run.Runner.Hang();
            run.Host = await StationRig.StartAsync(run.Time, SeedAsync, run.Runner, configure: builder =>
            {
                run.Reads.Register(builder);

                // The recorder comes after the export, so a request that it has seen is exported already.
                builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(new SimpleActivityExportProcessor(run._exporter)).AddProcessor(run._spans));
                if (logsEndpoints)
                {
                    builder.Logging.AddFilter(EndpointCategory, LogLevel.Information);
                }

                configure?.Invoke(builder);
            }).ConfigureAwait(false);
            await run.Runner.WaitForHangAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            return run;
        }

        public void EndEntry() => this._entryEnd.SetResult();

        public Task<(HttpStatusCode Status, string Body)> SendAsync(HttpMethod method, string route, string? credential = HostTestConfig.ControlToken) =>
            DisplayLeakTests.SendAsync(this.Host, this._trace, method, route, credential);

        /// <summary>Waits until so many requests have ended; each one has given back its place then.</summary>
        public Task EndedAsync(int count) => Eventually.HoldsAsync(() => this.Ended == count);

        /// <summary>Sends one request, waits for its end and gives the exported spans and the log lines that it added.</summary>
        public async Task<(HttpStatusCode Status, int Spans, string[] Lines)> TraceAsync(HttpMethod method, string route, string? credential = HostTestConfig.ControlToken)
        {
            int ended = this.Ended;
            int exported = this.Exported;
            int lines = this.Host.Logs.Messages.Count;
            HttpStatusCode status = (await this.SendAsync(method, route, credential).ConfigureAwait(false)).Status;
            await this.EndedAsync(ended + 1).ConfigureAwait(false);
            return (status, this.Exported - exported, [.. this.Host.Logs.Messages.Skip(lines)]);
        }

        public void Dispose()
        {
            this.Reads.Release();
            this.Host.Dispose();
            this.Time.Dispose();
        }

        /// <summary>A pool with the pair, and a running order whose ident is recorded played, so that the sentence is the next entry.</summary>
        private static async Task SeedAsync(string stateRoot)
        {
            PairRecord pair = PairPoolSeed.Record(900001, 5, new string('a', 64), 2);
            await PairPoolSeed.WritePoolAsync(stateRoot, [JsonSerializer.Serialize(pair, RecordJson.Options)]).ConfigureAwait(false);
            RunningOrder order = new(
                PlayoutRig.ProgrammeId,
                PlayoutRig.StartAt,
                StationRig.HardOutAt,
                [
                    PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                    PlayoutRig.Entry(Japanese, 1, EntryKind.PairJapanese, 2, s_pairPause.TotalSeconds) with { DisplayText = pair.Ja, RefIds = [PairId] },
                    PlayoutRig.Entry(English, 1, EntryKind.PairEnglish, 2, 0.5) with { DisplayText = pair.En, RefIds = [PairId] },
                    PlayoutRig.Entry(3, 2, EntryKind.SignOff, 3, 0),
                ]);
            await StateSeed.RunningOrderAsync(stateRoot, order).ConfigureAwait(false);
            await StationRig.RecordsAsync(stateRoot, StationRig.Played(order, 0, PlayoutRig.StartAt)).ConfigureAwait(false);
        }
    }

    /// <summary>Keeps each exported span, also of the tests that run at the same time.</summary>
    private sealed class SpanExporter : BaseExporter<Activity>
    {
        public ConcurrentQueue<Activity> Spans { get; } = new();

        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (Activity span in batch)
            {
                this.Spans.Enqueue(span);
            }

            return ExportResult.Success;
        }
    }
}
