// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Writer;

/// <summary>The health of the writer host. On the wire each is its snake_case name.</summary>
internal enum WriterHealth
{
    /// <summary>The health route answered 200 with a readable body.</summary>
    Ready,

    /// <summary>The health route gave any other answer, a refused token included.</summary>
    NotReady,

    /// <summary>A transport failure or no answer within the call timeout.</summary>
    Unreachable,
}

/// <summary>The health of the writer's model server, as the writer host reports it. On the wire each is its snake_case name.</summary>
internal enum ModelServerState
{
    /// <summary>The model server is ready.</summary>
    Ready,

    /// <summary>The model server gave the writer host no answer, or one that is not ready.</summary>
    Unreachable,

    /// <summary>The writer host answers from its corpus only and asks no model server.</summary>
    NotUsed,

    /// <summary>The writer host is not ready, so it did not say.</summary>
    Unknown,
}

/// <summary>
/// The readiness check of the writer: one GET of the writer host's health route, with the control token, gives the state of the writer
/// host and that of its model server; the translator has a check of its own. Each check ends at <c>Writer:CallTimeout</c>.
/// </summary>
/// <param name="http">The HTTP client; it sends the control token and follows no redirect.</param>
/// <param name="settings">The settings of the calls to the writer host.</param>
/// <param name="time">The clock of the wait, its polls and their timeout.</param>
/// <param name="logger">The logger.</param>
internal sealed class WriterReadiness(HttpClient http, IOptions<WriterClientSettings> settings, TimeProvider time, ILogger<WriterReadiness> logger)
{
    private readonly WriterClientSettings _settings = settings.Value;

    /// <summary>Checks the writer host and its model server once.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The state of the writer host, and that of the model server: unknown when the writer host is not ready.</returns>
    public Task<(WriterHealth Writer, ModelServerState ModelServer)> CheckAsync(CancellationToken cancellationToken) =>
        this.CheckAsync(this._settings.BaseUrl, "Writer host", cancellationToken);

    /// <summary>Checks the translator and its model server once.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The states as of the writer host; both null when no translator is configured.</returns>
    public async Task<(WriterHealth? Writer, ModelServerState? ModelServer)> CheckTranslatorAsync(CancellationToken cancellationToken) =>
        this._settings.TranslatorBaseUrl is { } baseUrl ? await this.CheckAsync(baseUrl, "Translator", cancellationToken).ConfigureAwait(false) : (null, null);

    private async Task<(WriterHealth Writer, ModelServerState ModelServer)> CheckAsync(Uri baseUrl, string host, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(this._settings.CallTimeout, time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using HttpResponseMessage response = await http.GetAsync(new Uri(baseUrl, WriterHealthReply.Route), bounded.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK
                && Parse(await response.Content.ReadAsByteArrayAsync(bounded.Token).ConfigureAwait(false)) is { } modelServer)
            {
                return (WriterHealth.Ready, modelServer);
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("{Host} not ready: health route answered {Status}.", host, (int)response.StatusCode);
            }

            return (WriterHealth.NotReady, ModelServerState.Unknown);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("{Host} not ready ({Failure}).", host, ex.GetType().Name);
            }

            return (WriterHealth.Unreachable, ModelServerState.Unknown);
        }
    }

    /// <summary>
    /// Checks every <c>Writer:HealthPollInterval</c> until the writer host is ready and its model server is ready or not used, or until
    /// <c>Writer:HealthWait</c> ends; no other answer ends the wait early.
    /// </summary>
    /// <param name="cancellationToken">The caller's token (the news budget).</param>
    /// <returns>True when the writer can take calls.</returns>
    public async Task<bool> WaitReadyAsync(CancellationToken cancellationToken)
    {
        // Measured on the monotonic clock, so a step of the wall clock neither ends nor lengthens the wait.
        long started = time.GetTimestamp();
        for (int polls = 1; ; polls++)
        {
            (WriterHealth writer, ModelServerState modelServer) = await this.CheckAsync(cancellationToken).ConfigureAwait(false);

            // The state of the model server is unknown unless the writer host is ready.
            if (modelServer is ModelServerState.Ready or ModelServerState.NotUsed)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Writer ready after {Polls} polls.", polls);
                }

                return true;
            }

            TimeSpan remaining = this._settings.HealthWait - time.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning(
                        "Writer not ready within {Key} ({Polls} polls): writer host {Writer}, model server {ModelServer}.",
                        WriterClientSettings.HealthWaitKey,
                        polls,
                        RecordJson.NameOf(writer),
                        RecordJson.NameOf(modelServer));
                }

                return false;
            }

            await Task.Delay(remaining < this._settings.HealthPollInterval ? remaining : this._settings.HealthPollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the state of the model server from the body of the health route.</summary>
    /// <returns>The state; null when the body is not readable.</returns>
    private static ModelServerState? Parse(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<WriterHealthReply>(body, RecordJson.Options)?.ModelServer switch
            {
                WriterModelState.Ready => ModelServerState.Ready,
                WriterModelState.Unreachable => ModelServerState.Unreachable,
                WriterModelState.NotUsed => ModelServerState.NotUsed,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
