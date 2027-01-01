// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Configuration;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace LabRadio.Display;

/// <summary>
/// Asks the audio output agent for the state of the room speaker again and again, and sends the touches of the button. The button follows
/// only what the agent reports: without an answer, or without the speaker, there is none.
/// </summary>
internal sealed class SpeakerClient : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_messageTime = TimeSpan.FromSeconds(5);

    /// <summary>The connections of the MCP client, which has none of its own: when they are disposed of, it holds nothing that needs an end.</summary>
    private readonly HttpClient _http;
    private readonly HttpClientTransport _transport;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Guards what shows and the touches, which the questions and the touches share, and keeps the calls of <see cref="_show"/> in order.</summary>
    private readonly Lock _lock = new();
    private Action<bool?, bool> _show = (_, _) => { };
    private (bool? Muted, bool FailedTouch) _shown;
    private bool _touching;

    /// <summary>The number of failed touches; it tells whether a message is still that of the last failure.</summary>
    private int _failedTouches;

    /// <summary>The MCP client; null until the first connection. It outlives a restart of the agent.</summary>
    private McpClient? _client;

    /// <summary>Completes when a touch has ended since the last question was sent.</summary>
    private volatile TaskCompletionSource _touched = new();

    /// <summary>Initializes a new instance of the <see cref="SpeakerClient"/> class; it sends nothing.</summary>
    /// <param name="settings">The valid settings.</param>
    /// <param name="handler">The transport, which the client disposes; in the program that of <see cref="DirectorClient.CreateHandler"/>.</param>
    /// <param name="time">The clock of the interval and the timeout.</param>
    /// <param name="logger">The log.</param>
    public SpeakerClient(DisplaySettings settings, HttpMessageHandler handler, TimeProvider time, ILogger logger)
    {
        this._http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        this._http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(ControlTokenSetting.BearerScheme, settings.AudioOutputToken);
        this._transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(settings.AudioOutputUrl, SpeakerState.Route), TransportMode = HttpTransportMode.StreamableHttp },
            this._http);
        this._timeout = settings.RequestTimeout;
        this._time = time;
        this._logger = logger;
    }

    /// <summary>Asks every 500 ms, and at once after a touch, until it is stopped.</summary>
    /// <param name="show">Takes each change, starting from no button and no message: the mute state that the button changes, or null for no
    /// button; and whether the message of a failed touch shows. It is called on any thread, one call at a time, and must not wait for a
    /// thread that may be in <see cref="TouchAsync"/>.</param>
    /// <param name="cancellationToken">The token that stops it.</param>
    /// <returns>A task that ends only by the token.</returns>
    public async Task RunAsync(Action<bool?, bool> show, CancellationToken cancellationToken)
    {
        lock (this._lock)
        {
            this._show = show;
        }

        bool lost = false;
        while (true)
        {
            long askedAt = this._time.GetTimestamp();
            TaskCompletionSource touched = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this._touched = touched;
            bool? muted = null;
            try
            {
                CallToolResult reply = await this.CallAsync(SpeakerState.StateTool, cancellationToken).ConfigureAwait(false);
                SpeakerState state = reply.StructuredContent?.Deserialize<SpeakerState>(StateJson.Options) ?? throw new JsonException("The reply has no state.");
                muted = state.Connected ? state.Muted : null;
                if (lost)
                {
                    lost = false;
                    this._logger.LogInformation("Connection to the audio output agent is back.");
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Any error: whatever the agent or the library does, it must not end the display.
                if (!lost)
                {
                    lost = true;
                    this._logger.LogWarning("Connection to the audio output agent lost ({Reason}).", DirectorClient.Reason(ex));
                }
            }

            lock (this._lock)
            {
                this.Show(this._shown with { Muted = muted });
            }

            // The interval counts from question to question. A state that was asked for before a touch ended can be older than its change.
            TimeSpan wait = s_interval - this._time.GetElapsedTime(askedAt);
            if (wait > TimeSpan.Zero)
            {
                await (await Task.WhenAny(Task.Delay(wait, this._time, cancellationToken), touched.Task).ConfigureAwait(false)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Mutes or unmutes the room speaker. Without a button on the screen, or while another touch waits for its reply, it does nothing. A
    /// touch that fails shows a message for a while.
    /// </summary>
    /// <param name="mute">True for mute, false for unmute: what the touched button said.</param>
    /// <param name="cancellationToken">The token that stops the client.</param>
    /// <returns>A task that ends when the touch has its reply or was given up, and its message, if any, has gone. It fails only by the token.</returns>
    public async Task TouchAsync(bool mute, CancellationToken cancellationToken)
    {
        DateTimeOffset touchedAt = this._time.GetUtcNow();
        lock (this._lock)
        {
            if (this._touching || this._shown.Muted is null)
            {
                return;
            }

            this._touching = true;
        }

        string tool = mute ? SpeakerState.MuteTool : SpeakerState.UnmuteTool;
        bool failed = true;
        string outcome;
        try
        {
            failed = (await this.CallAsync(tool, cancellationToken).ConfigureAwait(false)).IsError == true;
            outcome = failed ? "refused by the agent" : "done";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            outcome = DirectorClient.Reason(ex);
        }

        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Touch {Action} at {TouchedAt:O}: {Outcome}.", tool, touchedAt, outcome);
        }

        int failedTouches;
        lock (this._lock)
        {
            this._touching = false;
            failedTouches = failed ? ++this._failedTouches : this._failedTouches;
            this.Show(this._shown with { FailedTouch = failed });
        }

        this._touched.TrySetResult();
        if (!failed)
        {
            return;
        }

        await Task.Delay(s_messageTime, this._time, cancellationToken).ConfigureAwait(false);
        lock (this._lock)
        {
            if (failedTouches == this._failedTouches)
            {
                this.Show(this._shown with { FailedTouch = false });
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._http.Dispose();

    /// <summary>Shows what differs from the last call. The caller holds the lock.</summary>
    private void Show((bool? Muted, bool FailedTouch) next)
    {
        if (next != this._shown)
        {
            this._shown = next;
            this._show(next.Muted, next.FailedTouch);
        }
    }

    /// <summary>Calls a tool once, within the timeout, which holds for the first connection too. Any failure but an error of the tool is an exception.</summary>
    private async Task<CallToolResult> CallAsync(string tool, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._timeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);

        // The timeout above is the only one: the short one of the library for its first message would send a second one while the agent is slow.
        this._client ??= await McpClient.CreateAsync(
            this._transport,
            new McpClientOptions { DiscoverProbeTimeout = Timeout.InfiniteTimeSpan, TimeProvider = this._time },
            cancellationToken: bounded.Token).ConfigureAwait(false);
        return await this._client.CallToolAsync(tool, cancellationToken: bounded.Token).ConfigureAwait(false);
    }
}
