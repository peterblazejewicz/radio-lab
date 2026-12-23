// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Writer;

/// <summary>
/// The model server health wait: <c>GET &lt;BaseUrl&gt;/health</c> with the bearer
/// key every <c>Writer:HealthPollInterval</c> until 200 or <c>Writer:HealthWait</c>; each poll ends at <c>Writer:CallTimeout</c>.
/// </summary>
/// <param name="http">The writer HTTP client.</param>
/// <param name="settings">The writer settings.</param>
/// <param name="time">The clock of the poll and its timeout.</param>
/// <param name="logger">The logger.</param>
internal sealed class ModelServerHealth(HttpClient http, IOptions<WriterSettings> settings, TimeProvider time, ILogger<ModelServerHealth> logger)
{
    private const string HealthPath = "health";
    private const string BearerScheme = "Bearer";

    /// <summary>Polls the health route until it answers 200 or the health wait ends.</summary>
    /// <param name="cancellationToken">The caller's token (the news budget).</param>
    /// <returns>True when the server answered 200.</returns>
    public async Task<bool> WaitHealthyAsync(CancellationToken cancellationToken)
    {
        WriterSettings writer = settings.Value;
        Uri health = new(writer.BaseUrl, HealthPath);
        // Measured on the monotonic clock, so a step of the wall clock neither ends nor lengthens the wait.
        long started = time.GetTimestamp();
        int polls = 0;
        while (true)
        {
            polls++;
            if (await this.ProbeAsync(health, writer.ApiKey, writer.CallTimeout, cancellationToken).ConfigureAwait(false))
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Model server healthy after {Polls} polls.", polls);
                }

                return true;
            }

            TimeSpan remaining = writer.HealthWait - time.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                logger.LogWarning("Model server not healthy within {Key} ({Polls} polls).", WriterSettings.HealthWaitKey, polls);
                return false;
            }

            await Task.Delay(remaining < writer.HealthPollInterval ? remaining : writer.HealthPollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Sends one health poll, which ends at <c>Writer:CallTimeout</c>.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>True when the server answered 200.</returns>
    public Task<bool> ProbeOnceAsync(CancellationToken cancellationToken)
    {
        WriterSettings writer = settings.Value;
        return this.ProbeAsync(new Uri(writer.BaseUrl, HealthPath), writer.ApiKey, writer.CallTimeout, cancellationToken);
    }

    private async Task<bool> ProbeAsync(Uri health, string apiKey, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, health);
        request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, apiKey);
        using CancellationTokenSource probeTimeout = new(timeout, time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, probeTimeout.Token);
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, bounded.Token).ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Model server health poll failed ({Failure}).", ex.GetType().Name);
            }

            return false;
        }
    }
}
