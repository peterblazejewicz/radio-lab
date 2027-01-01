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

/// <summary>Asks the director for the state again and again, one request at a time, and turns each change into a screen.</summary>
internal sealed class DirectorClient : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan s_intervalWhileLost = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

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

    /// <summary>Names an error for the log, by its status or its type only: the message of an exception can hold the address or a part of the reply.</summary>
    /// <param name="ex">The error.</param>
    /// <returns>The reason.</returns>
    public static string Reason(Exception ex) => ex is HttpRequestException { StatusCode: { } status } ? $"status {(int)status}" : ex.GetType().Name;

    /// <summary>
    /// Asks until it is stopped. The connection is lost when a request had no answer and the last answer, or the start, is at least the
    /// timeout ago; the next answer ends the loss.
    /// </summary>
    /// <param name="show">Takes each screen that differs from the one before, starting from <see cref="Screen.Empty"/>. It is called on any thread.</param>
    /// <param name="cancellationToken">The token that stops it.</param>
    /// <returns>A task that ends only by the token.</returns>
    public async Task RunAsync(Action<Screen> show, CancellationToken cancellationToken)
    {
        DisplayState? state = null;
        Screen shown = Screen.Empty;
        bool lost = false;
        long answeredAt = this._time.GetTimestamp();
        while (true)
        {
            long askedAt = this._time.GetTimestamp();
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
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException)
            {
                if (!lost && this._time.GetElapsedTime(answeredAt) >= this._timeout)
                {
                    lost = true;
                    this._logger.LogWarning("Connection to the director lost ({Reason}).", Reason(ex));
                }
            }

            Screen screen = Screen.Of(state, lost);
            if (screen != shown)
            {
                shown = screen;
                show(screen);
            }

            // The interval counts from request to request; after a slower reply the next request leaves at once.
            TimeSpan wait = (lost ? s_intervalWhileLost : s_interval) - this._time.GetElapsedTime(askedAt);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, this._time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._http.Dispose();

    /// <summary>Asks once, within the timeout. Any status other than 200 is an <see cref="HttpRequestException"/>, a body that is not a full state a <see cref="JsonException"/>.</summary>
    private async Task<DisplayState> AskAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._timeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        using HttpResponseMessage response = await this._http.GetAsync(new Uri(DisplayState.Route, UriKind.Relative), bounded.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new HttpRequestException("The director gave no state.", null, response.StatusCode);
        }

        byte[] body = await response.Content.ReadAsByteArrayAsync(bounded.Token).ConfigureAwait(false);
        DisplayState state = JsonSerializer.Deserialize<DisplayState>(body, StateJson.Options) ?? throw new JsonException("The reply is null.");
        StateJson.EnsureComplete(state);
        return state is { Phase: DisplayPhase.OnAir, Cue: not null, Entry: not null } or { Phase: DisplayPhase.Idle }
            ? state
            : throw new JsonException("The reply lacks what its phase needs.");
    }
}
