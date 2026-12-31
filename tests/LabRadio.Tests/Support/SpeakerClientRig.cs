// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Text.Json;
using LabRadio.AudioOutput.Host;
using LabRadio.Contracts;
using LabRadio.Display;
using LabRadio.Tests.Display;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>
/// The speaker client of the display program on a fake clock, against the real audio output agent over a scripted sink. A script can answer
/// a call in the place of the agent; before the agent starts, and after it stops, the connection is refused. Between two steps the client
/// waits for its next question, so everything that the last reply caused has happened.
/// </summary>
internal sealed class SpeakerClientRig : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_messageTime = TimeSpan.FromSeconds(5);

    private readonly DateTimeOffset _start = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-speaker-client-").FullName;
    private readonly ListLoggerProvider _log = new();
    private readonly ListLoggerProvider _warnings = new(LogLevel.Warning);
    private readonly ILoggerFactory _loggers;
    private readonly ScriptedServer _server;
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private HttpMessageInvoker? _connection;

    public SpeakerClientRig()
    {
        DisplaySettings settings = new();
        Dictionary<string, string?> values = DisplaySettingsTests.ValidValues();
        values[DisplaySettings.AudioOutputTokenKey] = AudioOutputTestHost.AgentToken;
        Assert.Empty(settings.Populate(DisplaySettingsTests.Configuration(values)));
        this.Time = new TrackingTimeProvider(this._start);
        this._loggers = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(this._log).AddProvider(this._warnings));
        this._server = new ScriptedServer(this);
        this.Client = new SpeakerClient(settings, this._server, this.Time, this._loggers.CreateLogger("display"));
    }

    /// <summary>Gets the clock of the client.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the client, for a test that runs it itself.</summary>
    public SpeakerClient Client { get; }

    /// <summary>Gets the sound system of the agent.</summary>
    public ScriptedSink Sink { get; } = new();

    /// <summary>Gets the running agent; null before its start and after its stop.</summary>
    public AudioOutputTestHost? Agent { get; private set; }

    /// <summary>Gets the state that the agent holds.</summary>
    public SpeakerState AgentState => this.Agent!.Services.GetRequiredService<Speaker>().State;

    /// <summary>Gets or sets what each call waits for before it reaches the agent.</summary>
    public Task BeforeAgent { get; set; } = Task.CompletedTask;

    /// <summary>Gets or sets the script: what it gives for a call answers that call in the place of the agent; null leaves the call to the agent.</summary>
    public Func<SpeakerCall, Func<CancellationToken, Task<HttpResponseMessage>>?> Script { get; set; } = _ => null;

    /// <summary>Gets the calls in order.</summary>
    public ConcurrentQueue<SpeakerCall> Calls { get; } = new();

    /// <summary>Gets what the client showed, in order: the mute state for the button, null for none, and whether the message of a failed touch shows.</summary>
    public ConcurrentQueue<(bool? Muted, bool FailedTouch)> Shown { get; } = new();

    /// <summary>Gets every log line of the client.</summary>
    public IReadOnlyCollection<string> Log => this._log.Messages;

    /// <summary>Gets the log lines of level warning or higher.</summary>
    public IReadOnlyCollection<string> Warnings => this._warnings.Messages;

    /// <summary>Gets the time since the start.</summary>
    public TimeSpan Elapsed => this.Time.GetUtcNow() - this._start;

    /// <summary>Gets the running client.</summary>
    public Task Run { get; private set; } = Task.CompletedTask;

    /// <summary>Starts the agent, with the state file of the one before, and waits for its first look at the sink.</summary>
    /// <param name="time">The clock of the agent; null for one that stands still.</param>
    /// <returns>A task that completes after that look.</returns>
    public async Task StartAgentAsync(TimeProvider? time = null)
    {
        int looks = this.Sink.Looks;
        AudioOutputTestHost agent = await AudioOutputTestHost.StartAsync(this._folder, this.Sink, time ?? new TrackingTimeProvider(this._start)).ConfigureAwait(false);
        this.Agent = agent;
        await Eventually.HoldsAsync(() => this.Sink.DefaultName is null ? this.Sink.Looks > looks : this.AgentState.Connected).ConfigureAwait(false);
        this._connection = new HttpMessageInvoker(agent.CreateHandler());
    }

    /// <summary>Stops the agent.</summary>
    public void StopAgent()
    {
        this._connection?.Dispose();
        this._connection = null;
        this.Agent?.Dispose();
        this.Agent = null;
    }

    /// <summary>Starts the client; its first call is sent at once.</summary>
    public void Start() => this.Run = this.Client.RunAsync((muted, failedTouch) => this.Shown.Enqueue((muted, failedTouch)), this._stop.Token);

    /// <summary>Starts the agent and the client, and waits until the client waits for its second question.</summary>
    /// <returns>A task that completes at that wait.</returns>
    public async Task StartBothAsync()
    {
        await this.StartAgentAsync().ConfigureAwait(false);
        this.Start();
        await this.SettleAsync().ConfigureAwait(false);
    }

    /// <summary>Waits until the client waits for its next question.</summary>
    /// <param name="wait">The wait; null for the whole interval, as after a reply that took no time.</param>
    /// <returns>A task that completes at that wait.</returns>
    public async Task SettleAsync(TimeSpan? wait = null)
    {
        Task waiting = this.Time.WaitForTimerAsync(wait ?? s_interval, this._stop.Token);
        Assert.Same(waiting, await Task.WhenAny(waiting, this.Run).ConfigureAwait(false));
    }

    /// <summary>Lets the whole interval pass, and with it the next question and its reply.</summary>
    /// <returns>A task that completes when the client waits again.</returns>
    public Task StepAsync()
    {
        this.Time.Advance(s_interval);
        return this.SettleAsync();
    }

    /// <summary>Touches the button.</summary>
    /// <param name="mute">Whether the button said mute.</param>
    /// <returns>The touch, which ends after its message.</returns>
    public Task TouchAsync(bool mute) => this.Client.TouchAsync(mute, this._stop.Token);

    /// <summary>Waits until the message of a failed touch has its timer.</summary>
    /// <param name="touch">The touch.</param>
    /// <returns>A task that completes when the message shows.</returns>
    public async Task WaitForMessageAsync(Task touch)
    {
        Task message = this.Time.WaitForTimerAsync(s_messageTime, this._stop.Token);
        Assert.Same(message, await Task.WhenAny(message, touch).ConfigureAwait(false));
    }

    /// <summary>Stops the client.</summary>
    /// <returns>A task that completes when the client has ended.</returns>
    public async Task StopAsync()
    {
        await this._stop.CancelAsync().ConfigureAwait(false);
        await this.Run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._stop.Cancel();
        this.Client.Dispose();
        this._server.Dispose();
        this.StopAgent();
        this._loggers.Dispose();
        this._stop.Dispose();
        this.Time.Dispose();
        Directory.Delete(this._folder, recursive: true);
    }

    /// <summary>Notes each call and gives it to the script or the agent.</summary>
    private sealed class ScriptedServer(SpeakerClientRig rig) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            JsonElement message = request.Content is null ? default : JsonElement.Parse(await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            string method = message.ValueKind == JsonValueKind.Object ? message.GetProperty("method").GetString()! : string.Empty;
            SpeakerCall call = new(
                rig.Elapsed,
                request.Method,
                request.RequestUri!,
                request.Headers.Authorization?.ToString(),
                method == "tools/call" ? message.GetProperty("params").GetProperty("name").GetString()! : method,
                message.ValueKind == JsonValueKind.Object && message.TryGetProperty("id", out JsonElement id) ? id.GetRawText() : null);
            rig.Calls.Enqueue(call);
            if (rig.Script(call) is { } answer)
            {
                return await answer(cancellationToken).ConfigureAwait(false);
            }

            await rig.BeforeAgent.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await (rig._connection?.SendAsync(request, cancellationToken) ?? DirectorClientRig.RefuseAsync(cancellationToken)).ConfigureAwait(false);
        }
    }
}

/// <summary>One call to the audio output agent.</summary>
/// <param name="At">The time since the start.</param>
/// <param name="Method">The HTTP method.</param>
/// <param name="Url">The URL.</param>
/// <param name="Authorization">The authorization header.</param>
/// <param name="Name">The name of the tool, or the method of the protocol when it calls none.</param>
/// <param name="Id">The JSON of the message id; null without one.</param>
internal sealed record SpeakerCall(TimeSpan At, HttpMethod Method, Uri Url, string? Authorization, string Name, string? Id)
{
    /// <summary>A reply of a tool to this call.</summary>
    /// <param name="content">The JSON of the structured content.</param>
    /// <returns>The answer.</returns>
    public Func<CancellationToken, Task<HttpResponseMessage>> ToolReply(string content) =>
        DirectorClientRig.Reply($$"""{"jsonrpc":"2.0","id":{{this.Id}},"result":{"content":[],"structuredContent":{{content}} } }""");
}
