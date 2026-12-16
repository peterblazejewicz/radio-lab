// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Speech;

/// <summary>
/// The speech readiness check at the start of a preparation: a GET of the speech agent card, with the control
/// token, answered 200 is ready; any other answer, a transport failure or no answer within the download timeout is not ready.
/// </summary>
/// <param name="clients">The HTTP client factory; the download client carries the base URL and the token.</param>
/// <param name="settings">The director settings: the download timeout.</param>
/// <param name="time">The clock of the download timeout.</param>
/// <param name="logger">The logger.</param>
internal sealed class SpeechReadiness(IHttpClientFactory clients, IOptions<DirectorSettings> settings, TimeProvider time, ILogger<SpeechReadiness> logger)
{
    /// <summary>The agent card route below the agent path (A2A well-known agent card).</summary>
    public const string AgentCardRoute = "/.well-known/agent-card.json";

    private static readonly Uri s_card = new(SpeechEnvelope.AgentPath + AgentCardRoute, UriKind.Relative);

    /// <summary>Checks whether the speech host is ready.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>True when the agent card route answers 200.</returns>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(settings.Value.DownloadTimeout, time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using HttpClient http = clients.CreateClient(AudioDownloader.HttpClientName);
            using HttpResponseMessage response = await http.GetAsync(s_card, bounded.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return true;
            }

            logger.LogWarning("Speech host not ready: agent card answered {Status}.", (int)response.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Speech host not ready ({Failure}).", ex.GetType().Name);
            return false;
        }
    }
}
