// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using LabRadio.Display;
using LabRadio.Tests.Display;

namespace LabRadio.Tests.Support;

/// <summary>
/// The director client of the display program against a scripted director on a fake clock. Between two steps the client waits for its next
/// request, so everything that the last reply caused has happened. The timer of a message has the length of the wait while the connection is
/// lost: take it with <see cref="TouchFailedAsync"/> before the next step.
/// </summary>
internal sealed class DirectorClientRig : IDisposable
{
    private static readonly TimeSpan s_messageTime = TimeSpan.FromSeconds(5);

    private readonly DateTimeOffset _start = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private readonly DisplaySettings _settings = new();
    private readonly ListLoggerProvider _log = new();
    private readonly ListLoggerProvider _warnings = new(LogLevel.Warning);
    private readonly ILoggerFactory _loggers;
    private readonly ScriptedDirector _director;
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

    public DirectorClientRig()
    {
        Assert.Empty(this._settings.Populate(DisplaySettingsTests.Configuration(DisplaySettingsTests.ValidValues())));
        this.Time = new TrackingTimeProvider(this._start);
        this._loggers = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(this._log).AddProvider(this._warnings));
        this._director = new ScriptedDirector(this);
        this.Client = new DirectorClient(this._settings, this._director, this.Time, this._loggers.CreateLogger("display"));
    }

    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the client, for a test that runs it itself.</summary>
    public DirectorClient Client { get; }

    /// <summary>Gets or sets what the director does with a request for the state.</summary>
    public Func<CancellationToken, Task<HttpResponseMessage>> Answer { get; set; } = RefuseAsync;

    /// <summary>Gets or sets what the director does with a touch.</summary>
    public Func<CancellationToken, Task<HttpResponseMessage>> TouchAnswer { get; set; } = RefuseAsync;

    /// <summary>Gets the requests in order.</summary>
    public ConcurrentQueue<DirectorRequest> Requests { get; } = new();

    /// <summary>Gets the paths of the touches that reached the director, in order.</summary>
    public IEnumerable<string> Touches => this.Requests.Where(r => r.Method == HttpMethod.Post).Select(r => r.Url.AbsolutePath);

    /// <summary>Gets the highest number of requests that were open at the same time.</summary>
    public int MostOpen { get; private set; }

    /// <summary>Gets the screens that the client showed, in order.</summary>
    public ConcurrentQueue<Screen> Screens { get; } = new();

    /// <summary>Gets every log line.</summary>
    public IReadOnlyCollection<string> Log => this._log.Messages;

    /// <summary>Gets the log lines of level warning or higher.</summary>
    public IReadOnlyCollection<string> Warnings => this._warnings.Messages;

    /// <summary>Gets the time since the start.</summary>
    public TimeSpan Elapsed => this.Time.GetUtcNow() - this._start;

    /// <summary>Gets the wait of the client before its next request, as of the last step.</summary>
    public TimeSpan Wait { get; private set; }

    /// <summary>Gets the running client.</summary>
    public Task Run { get; private set; } = Task.CompletedTask;

    /// <summary>A director that refuses the connection.</summary>
    /// <param name="cancellationToken">The token of the request.</param>
    /// <returns>The failed reply.</returns>
    public static Task<HttpResponseMessage> RefuseAsync(CancellationToken cancellationToken) =>
        Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError, "Refused."));

    /// <summary>A director that keeps a request open until its caller gives it up.</summary>
    /// <param name="cancellationToken">The token of the request.</param>
    /// <returns>A reply that never comes.</returns>
    public static async Task<HttpResponseMessage> HangAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        throw new InvalidOperationException("The wait has no end of its own.");
    }

    /// <summary>A director that answers every request in the same way.</summary>
    /// <param name="body">The body.</param>
    /// <param name="status">The status.</param>
    /// <returns>The answer.</returns>
    public static Func<CancellationToken, Task<HttpResponseMessage>> Reply(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        _ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    /// <summary>Starts the client; its first request is sent at once.</summary>
    public void Start() => this.Run = this.Client.RunAsync(this.Screens.Enqueue, this._stop.Token);

    /// <summary>Starts the client and waits until it waits for its second request.</summary>
    /// <returns>A task that completes at that wait.</returns>
    public Task StartAndSettleAsync()
    {
        this.Start();
        return this.SettleAsync();
    }

    /// <summary>Waits until the client waits for its next request.</summary>
    /// <returns>A task that completes at that wait.</returns>
    public async Task SettleAsync() =>
        this.Wait = await this.Time.NextTimerAsync(this._settings.RequestTimeout, this.Run).ConfigureAwait(false);

    /// <summary>Lets the wait pass, and with it the next request and its reply.</summary>
    /// <returns>A task that completes when the client waits again.</returns>
    public Task StepAsync()
    {
        this.Time.Advance(this.Wait);
        return this.SettleAsync();
    }

    /// <summary>Steps through every request that is due up to a time since the start.</summary>
    /// <param name="end">The time since the start.</param>
    /// <returns>A task that completes when the next request is due later.</returns>
    public async Task StepUntilAsync(TimeSpan end)
    {
        while (this.Elapsed + this.Wait <= end)
        {
            await this.StepAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Touches the button.</summary>
    /// <param name="mute">Whether the button said mute.</param>
    /// <returns>The touch, which ends after its message.</returns>
    public Task TouchAsync(bool mute) => this.Client.TouchAsync(mute, this._stop.Token);

    /// <summary>Waits until a touch, whose answer is there or on its way, has ended or has started the timer of its message. The client must be between two requests or in one.</summary>
    /// <param name="touch">The touch.</param>
    /// <returns>True when the message shows.</returns>
    public async Task<bool> TouchFailedAsync(Task touch)
    {
        TaskCompletionSource noMessage = new();
        Task<TimeSpan> message = this.Time.NextTimerAsync(this._settings.RequestTimeout, noMessage.Task);
        if (await Task.WhenAny(message, touch).ConfigureAwait(false) == message)
        {
            Assert.Equal(s_messageTime, await message.ConfigureAwait(false));
            return true;
        }

        // The touch ended first. This ends the wait too, so it takes no timer of a later step.
        noMessage.SetResult();
        await ((Task)message).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await touch.ConfigureAwait(false);
        return false;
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
        this._director.Dispose();
        this._loggers.Dispose();
        this._stop.Dispose();
        this.Time.Dispose();
    }

    /// <summary>Notes each request and gives it to <see cref="Answer"/> or <see cref="TouchAnswer"/>.</summary>
    private sealed class ScriptedDirector(DirectorClientRig rig) : HttpMessageHandler
    {
        private int _open;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            rig.MostOpen = Math.Max(rig.MostOpen, Interlocked.Increment(ref this._open));
            rig.Requests.Enqueue(new DirectorRequest(rig.Elapsed, request.Method, request.RequestUri!, request.Headers.ToString(), request.Content is not null));
            try
            {
                return await (request.Method == HttpMethod.Post ? rig.TouchAnswer : rig.Answer)(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref this._open);
            }
        }
    }
}

/// <summary>One request to the scripted director.</summary>
/// <param name="At">The time since the start.</param>
/// <param name="Method">The method.</param>
/// <param name="Url">The URL.</param>
/// <param name="Headers">Every header line.</param>
/// <param name="HasBody">Whether the request has a body.</param>
internal sealed record DirectorRequest(TimeSpan At, HttpMethod Method, Uri Url, string Headers, bool HasBody);
