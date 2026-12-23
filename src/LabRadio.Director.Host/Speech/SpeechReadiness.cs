// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Speech;

/// <summary>The health of the speech host.</summary>
internal enum SpeechHealth
{
    /// <summary>The agent card route answered 200.</summary>
    Ready,

    /// <summary>The agent card route gave another answer.</summary>
    NotReady,

    /// <summary>A transport failure or no answer within the download timeout.</summary>
    Unreachable,
}

/// <summary>
/// The speech readiness check at the start of a preparation and the speech health of the status: a GET of the speech agent card,
/// with the control token, answered 200 is ready; any other answer is not ready; a transport failure or no answer within the
/// download timeout is unreachable. Preparation counts only ready as ready.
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

    /// <summary>Checks the health of the speech host.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>Ready on 200; not ready on any other answer; unreachable on a transport failure or the download timeout.</returns>
    public async Task<SpeechHealth> CheckAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(settings.Value.DownloadTimeout, time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using HttpClient http = clients.CreateClient(AudioDownloader.HttpClientName);
            using HttpResponseMessage response = await http.GetAsync(s_card, bounded.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return SpeechHealth.Ready;
            }

            logger.LogWarning("Speech host not ready: agent card answered {Status}.", (int)response.StatusCode);
            return SpeechHealth.NotReady;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Speech host not ready ({Failure}).", ex.GetType().Name);
            return SpeechHealth.Unreachable;
        }
    }

    /// <summary>Checks whether the speech host is ready.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>True when the agent card route answers 200.</returns>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken) =>
        await this.CheckAsync(cancellationToken).ConfigureAwait(false) == SpeechHealth.Ready;
}
