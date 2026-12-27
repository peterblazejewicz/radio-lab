// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Configuration;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging;

namespace LabRadio.Display;

/// <summary>Asks the director for the state again and again, one request at a time, sends the touches, and turns each change into a screen.</summary>
internal sealed class DirectorClient : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan s_intervalWhileLost = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_messageTime = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Guards every field below, which the requests for the state and the touches share, and keeps the screens in order.</summary>
    private readonly Lock _lock = new();
    private Action<Screen> _show = _ => { };
    private Screen _shown = Screen.Empty;
    private DisplayState? _state;
    private bool _lost;
    private bool _touching;

    /// <summary>The number of touches with a reply; it tells whether a state was asked for before the last of these replies.</summary>
    private int _touchReplies;

    /// <summary>The number of failed touches; it tells whether a message is still that of the last failure.</summary>
    private int _failedTouches;
    private bool _messageShows;

    /// <summary>Initializes a new instance of the <see cref="DirectorClient"/> class; it sends nothing.</summary>
    /// <param name="settings">The valid settings.</param>
    /// <param name="handler">The transport, which the client disposes; in the program that of <see cref="CreateHandler"/>.</param>
    /// <param name="time">The clock of the intervals and the timeout.</param>
    /// <param name="logger">The log.</param>
    public DirectorClient(DisplaySettings settings, HttpMessageHandler handler, TimeProvider time, ILogger logger)
    {
        this._http = new HttpClient(handler) { BaseAddress = settings.DirectorBaseUrl, Timeout = Timeout.InfiniteTimeSpan };
        this._http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(ControlTokenSetting.BearerScheme, settings.ControlToken);
        this._timeout = settings.RequestTimeout;
        this._time = time;
        this._logger = logger;
    }

    /// <summary>Creates the transport of the program. Neither a redirect nor a proxy of the environment may carry the token to another address.</summary>
    /// <returns>The transport.</returns>
    public static SocketsHttpHandler CreateHandler() => new() { AllowAutoRedirect = false, UseProxy = false };

    /// <summary>
    /// Asks until it is stopped. The connection is lost when a request had no answer and the last answer, or the start, is at least the
    /// timeout ago; the next answer ends the loss.
    /// </summary>
    /// <param name="show">Takes each screen that differs from the one before, starting from <see cref="Screen.Empty"/>. It is called on any thread, one
    /// call at a time, and must not wait for a thread that may be in <see cref="TouchAsync"/>.</param>
    /// <param name="cancellationToken">The token that stops it.</param>
    /// <returns>A task that ends only by the token.</returns>
    public async Task RunAsync(Action<Screen> show, CancellationToken cancellationToken)
    {
        lock (this._lock)
        {
            this._show = show;
        }

        bool lost = false;
        long answeredAt = this._time.GetTimestamp();
        while (true)
        {
            long askedAt = this._time.GetTimestamp();
            DisplayState? state = null;
            int touchReplies;
            lock (this._lock)
            {
                touchReplies = this._touchReplies;
            }

            try
            {
                state = await this.AskAsync(cancellationToken).ConfigureAwait(false);
                answeredAt = this._time.GetTimestamp();
                if (lost)
                {
                    lost = false;
                    this._logger.LogInformation("Connection to the director is back.");
                }
            }
            catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
            {
                if (!lost && this._time.GetElapsedTime(answeredAt) >= this._timeout)
                {
                    lost = true;
                    this._logger.LogWarning("Connection to the director lost ({Reason}).", Reason(ex));
                }
            }

            lock (this._lock)
            {
                if (state is not null)
                {
                    // A state from before the reply of a touch can still hold the mute state from before that touch.
                    this._state = touchReplies == this._touchReplies ? state : state with { Muted = this._state!.Muted };
                }

                this._lost = lost;
                this.ShowChange();
            }

            // The interval counts from request to request; after a slower reply the next request leaves at once.
            TimeSpan wait = (lost ? s_intervalWhileLost : s_interval) - this._time.GetElapsedTime(askedAt);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, this._time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Mutes or unmutes the room speaker. Without a button on the screen, or while another touch waits for its reply, it does nothing. The
    /// mute state on the screen changes only by what the director reports; a touch that fails shows a message for a while.
    /// </summary>
    /// <param name="mute">True for mute, false for unmute: what the touched button said.</param>
    /// <param name="cancellationToken">The token that stops the client.</param>
    /// <returns>A task that ends when the touch has its reply or was given up, and its message, if any, has gone. It fails only by the token.</returns>
    public async Task TouchAsync(bool mute, CancellationToken cancellationToken)
    {
        DateTimeOffset touchedAt = this._time.GetUtcNow();
        lock (this._lock)
        {
            if (this._touching || this._shown.Button is null)
            {
                return;
            }

            this._touching = true;
        }

        bool failed = true;
        DisplayMuteReply? reply = null;
        string outcome;
        try
        {
            (failed, reply) = await this.SendTouchAsync(mute, cancellationToken).ConfigureAwait(false);
            outcome = reply.Outcome;
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
        {
            outcome = Reason(ex);
        }

        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Touch {Action} at {TouchedAt:O}: {Outcome}.", mute ? "mute" : "unmute", touchedAt, outcome);
        }

        int failedTouches;
        lock (this._lock)
        {
            this._touching = false;
            if (reply is not null)
            {
                this._touchReplies++;
                this._state = this._state! with { Muted = reply.Muted };
            }

            this._messageShows = failed;
            failedTouches = failed ? ++this._failedTouches : this._failedTouches;
            this.ShowChange();
        }

        if (!failed)
        {
            return;
        }

        await Task.Delay(s_messageTime, this._time, cancellationToken).ConfigureAwait(false);
        lock (this._lock)
        {
            if (failedTouches == this._failedTouches)
            {
                this._messageShows = false;
                this.ShowChange();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._http.Dispose();

    /// <summary>Whether a request ended without a usable answer, and not because the client stops.</summary>
    private static bool IsNoAnswer(Exception ex, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException;

    /// <summary>The status or the type only: the message of an exception can hold the address or a part of the reply.</summary>
    private static string Reason(Exception ex) => ex is HttpRequestException { StatusCode: { } status } ? $"status {(int)status}" : ex.GetType().Name;

    /// <summary>Reads a whole reply; anything else is a <see cref="JsonException"/>.</summary>
    private static T Read<T>(byte[] body)
        where T : class
    {
        T reply = JsonSerializer.Deserialize<T>(body, StateJson.Options) ?? throw new JsonException("The reply is null.");
        StateJson.EnsureComplete(reply);
        return reply;
    }

    /// <summary>Shows the present screen when it differs from the last one. The caller holds the lock.</summary>
    private void ShowChange()
    {
        Screen screen = Screen.Of(this._state, this._lost, this._messageShows);
        if (screen != this._shown)
        {
            this._shown = screen;
            this._show(screen);
        }
    }

    /// <summary>Asks once, within the timeout. Any status other than 200 is an <see cref="HttpRequestException"/>, a body that is not a full state a <see cref="JsonException"/>.</summary>
    private async Task<DisplayState> AskAsync(CancellationToken cancellationToken)
    {
        (HttpStatusCode status, byte[] body) = await this.SendAsync(HttpMethod.Get, DisplayState.Route, cancellationToken).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
        {
            throw new HttpRequestException("The director gave no state.", null, status);
        }

        DisplayState state = Read<DisplayState>(body);
        return state is { Phase: DisplayPhase.OnAir, Cue: not null, Entry: not null } or { Phase: DisplayPhase.Idle, NextStartLocal: not null }
            ? state
            : throw new JsonException("The reply lacks what its phase needs.");
    }

    /// <summary>Sends a touch once, within the timeout. A 500 with a full reply is the failed sink command; what is no reply throws as for <see cref="AskAsync"/>.</summary>
    private async Task<(bool Failed, DisplayMuteReply Reply)> SendTouchAsync(bool mute, CancellationToken cancellationToken)
    {
        (HttpStatusCode status, byte[] body) = await this.SendAsync(HttpMethod.Post, mute ? DisplayState.MuteRoute : DisplayState.UnmuteRoute, cancellationToken).ConfigureAwait(false);
        bool failed = status == HttpStatusCode.InternalServerError;
        if (!failed && status != HttpStatusCode.OK)
        {
            throw new HttpRequestException("The director refused the touch.", null, status);
        }

        try
        {
            return (failed, Read<DisplayMuteReply>(body));
        }
        catch (JsonException ex) when (failed)
        {
            throw new HttpRequestException("The director failed.", ex, status);
        }
    }

    private async Task<(HttpStatusCode Status, byte[] Body)> SendAsync(HttpMethod method, string route, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._timeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        using HttpRequestMessage request = new(method, new Uri(route, UriKind.Relative));
        using HttpResponseMessage response = await this._http.SendAsync(request, bounded.Token).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsByteArrayAsync(bounded.Token).ConfigureAwait(false));
    }
}
