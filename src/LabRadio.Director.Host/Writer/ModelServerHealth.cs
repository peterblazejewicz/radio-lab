// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Writer;

/// <summary>
/// The model server health wait (FR-012, contracts/writer-request.md "Health"): <c>GET &lt;BaseUrl&gt;/health</c> with the bearer
/// key every <c>Writer:HealthPollInterval</c> until 200 or <c>Writer:HealthWait</c>.
/// </summary>
/// <param name="http">The writer HTTP client; its timeout is <c>Writer:CallTimeout</c>.</param>
/// <param name="settings">The writer settings.</param>
/// <param name="time">The clock of the poll.</param>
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
        DateTimeOffset deadline = time.GetUtcNow() + writer.HealthWait;
        int polls = 0;
        while (true)
        {
            polls++;
            if (await this.ProbeAsync(health, writer.ApiKey, cancellationToken).ConfigureAwait(false))
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Model server healthy after {Polls} polls.", polls);
                }

                return true;
            }

            TimeSpan remaining = deadline - time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                logger.LogWarning("Model server not healthy within {Key} ({Polls} polls).", WriterSettings.HealthWaitKey, polls);
                return false;
            }

            await Task.Delay(remaining < writer.HealthPollInterval ? remaining : writer.HealthPollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> ProbeAsync(Uri health, string apiKey, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, health);
        request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, apiKey);
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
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
