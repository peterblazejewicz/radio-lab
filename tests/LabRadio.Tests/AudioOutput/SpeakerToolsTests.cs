// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.AudioOutput;

/// <summary>Tests for the tools of the audio output agent over MCP, with a scripted sink: the list, the replies, the errors, two calls at once and the log.</summary>
public sealed class SpeakerToolsTests : IDisposable
{
    private const string OtherSink = "test.other-sink:0";
    private const string InvalidLevel = """{"error":"invalid_level"}""";
    private const string NotConnected = """{"error":"device_not_connected"}""";
    private const string CommandFailed = """{"error":"command_failed"}""";
    private const string AtForty = """{"level":40,"muted":false,"connected":true}""";
    private const string Muted = """{"level":40,"muted":true,"connected":true}""";
    private static readonly DateTimeOffset s_noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_lookInterval = TimeSpan.FromSeconds(2);

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-speaker-tools-").FullName;
    private readonly ScriptedSink _sink = new();

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>The agent offers exactly four tools. Only the state is read-only, and only the level has an argument, with no type that would turn a text into a number.</summary>
    [Fact]
    public async Task ListTools_Agent_GivesExactlyFourAsync()
    {
        // Arrange
        using AudioOutputTestHost host = await this.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        IReadOnlyList<Tool> tools = await client.ListToolsAsync();

        // Assert
        Assert.Equal(
            [("mute", false, ""), ("set_level", false, "level"), ("state", true, ""), ("unmute", false, "")],
            tools.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => (t.Name, t.Annotations?.ReadOnlyHint == true, Arguments(t))));
        Assert.All(tools, t => Assert.Equal((false, true, false), (t.Annotations?.DestructiveHint, t.Annotations?.IdempotentHint, t.Annotations?.OpenWorldHint)));
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));
        Assert.All(tools, t => Assert.Equal(["connected", "level", "muted"], t.OutputSchema!.Value.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
    }

    /// <summary>Each tool replies with the state after the call, as structured content and as the same JSON text.</summary>
    [Fact]
    public async Task Call_EachTool_RepliesWithTheStateAsync()
    {
        // Arrange
        using AudioOutputTestHost host = await this.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply[] replies =
        [
            await client.CallAsync("state"),
            await client.CallAsync("mute"),
            await client.CallAsync("set_level", Level(65)),
            await client.CallAsync("state"),
            await client.CallAsync("unmute"),
        ];

        // Assert
        Assert.Equal(
            [
                AtForty,
                Muted,
                """{"level":65,"muted":true,"connected":true}""",
                """{"level":65,"muted":true,"connected":true}""",
                """{"level":65,"muted":false,"connected":true}""",
            ],
            replies.Select(r => r.Text));
        Assert.All(replies, r => Assert.Equal((false, r.Text), (r.IsError, r.Structured?.GetRawText())));
        Assert.Equal(["set-mute 47 1", "set-volume 47 65%", "set-mute 47 0"], this._sink.Changes);
    }

    /// <summary>A level that is not a JSON whole number from 0 to 100, or that is missing, gives <c>invalid_level</c> and changes nothing.</summary>
    /// <param name="level">The JSON of the argument; null for no argument.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("50.5")]
    [InlineData("\"50\"")]
    [InlineData("true")]
    [InlineData("[50]")]
    [InlineData("99999999999")]
    public async Task SetLevel_InvalidLevel_ChangesNothingAsync(string? level)
    {
        // Arrange
        using AudioOutputTestHost host = await this.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("set_level", level is null ? null : Level(JsonElement.Parse(level)));

        // Assert
        Assert.Equal((true, InvalidLevel, InvalidLevel), (reply.IsError, reply.Text, reply.Structured?.GetRawText()));
        Assert.Empty(this._sink.Changes);
    }

    /// <summary>The lowest and the highest level are set.</summary>
    /// <param name="level">The level.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task SetLevel_LowestAndHighest_AreSetAsync(int level)
    {
        // Arrange
        using AudioOutputTestHost host = await this.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("set_level", Level(level));

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal(level, reply.Structured!.Value.GetProperty("level").GetInt32());
        Assert.Equal(level, this._sink.Level);
    }

    /// <summary>With another default sink each change gives <c>device_not_connected</c> and changes nothing; the state says so without an error and keeps the last known values.</summary>
    [Fact]
    public async Task Call_OtherDefaultSink_SaysThatTheDeviceIsNotConnectedAsync()
    {
        // Arrange
        using AudioOutputTestHost host = await this.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        this._sink.DefaultName = OtherSink;

        // Act
        McpReply[] changes = [await client.CallAsync("mute"), await client.CallAsync("unmute"), await client.CallAsync("set_level", Level(65))];
        McpReply state = await client.CallAsync("state");

        // Assert
        Assert.All(changes, r => Assert.Equal((true, NotConnected, NotConnected), (r.IsError, r.Text, r.Structured?.GetRawText())));
        Assert.Equal((false, """{"level":40,"muted":false,"connected":false}"""), (state.IsError, state.Text));
        Assert.Empty(this._sink.Changes);
    }

    /// <summary>An agent that has never found its device has no level.</summary>
    [Fact]
    public async Task State_DeviceNeverThere_HasNoLevelAsync()
    {
        // Arrange
        this._sink.DefaultName = null;
        using AudioOutputTestHost host = await this.StartAsync(connected: false);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply state = await client.CallAsync("state");

        // Assert
        Assert.Equal((false, """{"level":null,"muted":false,"connected":false}"""), (state.IsError, state.Text));
    }

    /// <summary>A command that the sound system refuses gives <c>command_failed</c>.</summary>
    [Fact]
    public async Task Mute_CommandRefused_GivesCommandFailedAsync()
    {
        // Arrange
        using AudioOutputTestHost host = await this.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        this._sink.ChangeExitCode = 3;

        // Act
        McpReply reply = await client.CallAsync("mute");

        // Assert
        Assert.Equal((true, CommandFailed, CommandFailed), (reply.IsError, reply.Text, reply.Structured?.GetRawText()));
    }

    /// <summary>
    /// While a command hangs the state still answers at once. The call ends at its time limit with <c>command_failed</c>; so does a second one
    /// that came later in the same time and waited for it: its limit counts from its own start, and the next one works again.
    /// </summary>
    [Fact]
    public async Task Mute_CommandHangs_FailsAtTheLimitAndHoldsNoStateAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_noon);
        using AudioOutputTestHost host = await this.StartAsync(time);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        TaskCompletionSource never = new();
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, TestContext.Current.CancellationToken);
        this._sink.Before = command => command.StartsWith("set-mute", StringComparison.Ordinal) ? never.Task : Task.CompletedTask;
        Task<McpReply> first = client.CallAsync("mute");
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => this._sink.Changes.Count == 1);
        time.Advance(TimeSpan.FromSeconds(1));
        Task<McpReply> second = client.CallAsync("set_level", Level(65));
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, TestContext.Current.CancellationToken);

        // Act
        McpReply state = await client.CallAsync("state");
        bool isWaiting = !first.IsCompleted && !second.IsCompleted;
        time.Advance(TimeSpan.FromSeconds(4));
        McpReply hung = await first.ConfigureAwait(true);
        this._sink.Before = _ => Task.CompletedTask;
        McpReply later = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal((AtForty, true), (state.Text, isWaiting));
        Assert.Equal((true, CommandFailed), (hung.IsError, hung.Text));
        Assert.Equal((false, """{"level":65,"muted":false,"connected":true}"""), (later.IsError, later.Text));
    }

    /// <summary>A call whose time limit passes while it waits for an earlier one, whose killed command does not end, fails and runs no command.</summary>
    [Fact]
    public async Task SetLevel_LimitPassesWhileItWaits_RunsNoCommandAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_noon);
        using AudioOutputTestHost host = await this.StartAsync(time);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, TestContext.Current.CancellationToken);
        TaskCompletionSource never = new();
        TaskCompletionSource killEnds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._sink.Before = command => command == "set-mute 47 1" ? never.Task : Task.CompletedTask;
        this._sink.KillEnds = killEnds.Task;
        Task<McpReply> first = client.CallAsync("mute");
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => this._sink.Changes.Count == 1);
        Task<McpReply> second = client.CallAsync("set_level", Level(65));
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, TestContext.Current.CancellationToken);

        // Act
        time.Advance(AudioOutputTestHost.CallTimeout);
        McpReply waited = await second.ConfigureAwait(true);
        bool isFirstRunning = !first.IsCompleted;
        killEnds.SetResult();
        McpReply hung = await first.ConfigureAwait(true);

        // Assert
        Assert.True(isFirstRunning);
        Assert.Equal((true, CommandFailed), (waited.IsError, waited.Text));
        Assert.Equal((true, CommandFailed), (hung.IsError, hung.Text));
        Assert.Equal(["set-mute 47 1"], this._sink.Changes);
    }

    /// <summary>Two calls at once are served one after the other: at most one command runs, and both changes are made.</summary>
    [Fact]
    public async Task Call_TwoAtOnce_AreServedInTurnAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_noon);
        using AudioOutputTestHost host = await this.StartAsync(time);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._sink.Before = command => command == "set-mute 47 1" ? release.Task : Task.CompletedTask;
        Task<McpReply> first = client.CallAsync("mute");
        await Eventually.HoldsAsync(() => this._sink.Changes.Count == 1);
        int commands = this._sink.Commands.Count;

        // Act
        Task<McpReply> second = client.CallAsync("set_level", Level(65));
        McpReply between = await client.CallAsync("state");
        int commandsWhileWaiting = this._sink.Commands.Count;
        release.SetResult();
        McpReply[] replies = await Task.WhenAll(first, second).ConfigureAwait(true);

        // Assert
        Assert.Equal(AtForty, between.Text);
        Assert.Equal(commands, commandsWhileWaiting);
        Assert.Equal([Muted, """{"level":65,"muted":true,"connected":true}"""], replies.Select(r => r.Text));
        Assert.Equal(1, this._sink.MostAtOnce);
    }

    /// <summary>The agent looks at the sink every 2 s, so a device that comes back is found within that time; a call of the state runs no command.</summary>
    [Fact]
    public async Task State_DeviceComesBack_IsConnectedAfterTheNextLookAsync()
    {
        // Arrange
        this._sink.DefaultName = null;
        using TrackingTimeProvider time = new(s_noon);
        using AudioOutputTestHost host = await this.StartAsync(time, connected: false);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Assert.True(time.HasTimer(s_lookInterval));
        this._sink.DefaultName = AudioOutputTestHost.SinkName;
        McpReply before = await client.CallAsync("state");
        int looks = this._sink.Looks;

        // Act
        time.Advance(s_lookInterval);
        await Eventually.HoldsAsync(() => this._sink.Commands.Contains("get-volume 47"));
        await Eventually.HoldsAsync(async () => (await client.CallAsync("state").ConfigureAwait(false)).Text == AtForty);

        // Assert
        Assert.Equal(("""{"level":null,"muted":false,"connected":false}""", 1), (before.Text, looks));
        Assert.Equal(2, this._sink.Looks);
    }

    /// <summary>
    /// The log has one line for each change with its outcome, also for that of the set time, and one for a device that goes or comes. A
    /// reading, a repeated call and an invalid level write none. No line names a sink or holds the token.
    /// </summary>
    [Fact]
    public async Task Log_ChangesAndDevice_GiveOneLineEachAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_noon);
        using AudioOutputTestHost host = await this.StartAsync(time);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await client.CallAsync("state");
        await client.CallAsync("set_level", Level(101));

        // Act
        await client.CallAsync("mute");
        await client.CallAsync("mute");
        time.SetUtcNow(new DateTimeOffset(2026, 12, 31, 7, 0, 0, TimeSpan.Zero));
        await Eventually.HoldsAsync(() => !this._sink.Muted);
        await client.CallAsync("set_level", Level(65));
        this._sink.ChangeExitCode = 3;
        await client.CallAsync("mute");
        this._sink.DefaultName = OtherSink;
        await client.CallAsync("unmute");

        // Assert
        Assert.Equal(
            [
                "The speaker is connected.",
                "Speaker change mute: done.",
                "Speaker change unmute_time: done.",
                "Speaker change set_level: done.",
                "Speaker change mute: command_failed.",
                "The speaker is not connected.",
                "Speaker change unmute: device_not_connected.",
            ],
            host.Logs.Messages.Where(m => m.Contains("peaker", StringComparison.Ordinal)));
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains("sink:", StringComparison.Ordinal) || m.Contains(AudioOutputTestHost.AgentToken, StringComparison.Ordinal));
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains("tools/call", StringComparison.Ordinal) || m.Contains("/mcp", StringComparison.Ordinal));
    }

    /// <summary>The display asks for the state twice a second: the span of an answered question is not exported; that of a change and of a refused question is.</summary>
    [Fact]
    public async Task Call_AnsweredState_ExportsNoSpanAsync()
    {
        // Arrange
        SpanRecorder spans = new();
        using AudioOutputTestHost host = await this.StartAsync(configure: builder => builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans)));
        using TracedRequests requests = new(host.CreateHandler());
        using HttpClient http = new(requests, disposeHandler: false) { BaseAddress = new Uri("http://localhost") };
        using McpTestClient client = await McpTestClient.ConnectAsync(host, http);
        using HttpClient stranger = new(requests, disposeHandler: false) { BaseAddress = http.BaseAddress };

        // Whether the exporter takes the span of the last request.
        async Task<bool> IsExportedAsync()
        {
            ActivityTraceId trace = requests.Last;
            Activity? Span() => spans.Ended.FirstOrDefault(s => s.TraceId == trace && s.Source.Name == "Microsoft.AspNetCore");
            await Eventually.HoldsAsync(() => Span() is not null).ConfigureAwait(false);
            return Span()!.Recorded;
        }

        // Act
        List<(string Request, bool IsExported)> exported = [];
        foreach ((string tool, Dictionary<string, object?>? arguments) in new (string, Dictionary<string, object?>?)[] { ("state", null), ("mute", null), ("unmute", null), ("set_level", Level(65)) })
        {
            Assert.False((await client.CallAsync(tool, arguments)).IsError);
            exported.Add((tool, await IsExportedAsync()));
        }

        using HttpResponseMessage reply = await stranger.PostAsync(new Uri("/mcp", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
        exported.Add(("refused", await IsExportedAsync()));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, reply.StatusCode);
        Assert.Equal([("state", false), ("mute", true), ("unmute", true), ("set_level", true), ("refused", true)], exported);
    }

    private static Dictionary<string, object?> Level(object value) => new() { ["level"] = value };

    private static string Arguments(Tool tool) =>
        tool.InputSchema.TryGetProperty("properties", out JsonElement properties) ? string.Join(',', properties.EnumerateObject().Select(p => p.Name)) : string.Empty;

    /// <summary>Starts the agent and waits for its first look at the sink.</summary>
    private async Task<AudioOutputTestHost> StartAsync(TimeProvider? time = null, bool connected = true, Action<WebApplicationBuilder>? configure = null)
    {
        AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._folder, this._sink, time ?? new FakeTimeProvider(s_noon), configure).ConfigureAwait(false);
        await Eventually.HoldsAsync(() => connected ? host.Services.GetRequiredService<LabRadio.AudioOutput.Host.Speaker>().State.Connected : this._sink.Looks == 1).ConfigureAwait(false);
        return host;
    }

    /// <summary>Starts a new trace with each request, so the span of one request is told from all others.</summary>
    private sealed class TracedRequests(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        /// <summary>Gets the trace of the last request.</summary>
        public ActivityTraceId Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Last = ActivityTraceId.CreateRandom();
            request.Headers.Add("traceparent", $"00-{this.Last}-{ActivitySpanId.CreateRandom()}-01");
            return base.SendAsync(request, cancellationToken);
        }
    }
}
