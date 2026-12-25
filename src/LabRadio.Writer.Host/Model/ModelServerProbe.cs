// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Writer.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Writer.Host.Model;

/// <summary>
/// Asks the model server for its health, once per check and with a limit of its own. It does not take the turn of the
/// <c>write</c> calls, so an open call does not delay it.
/// </summary>
/// <param name="http">The HTTP client of the model server; it has no timeout of its own and follows no redirect.</param>
/// <param name="settings">The model settings.</param>
/// <param name="time">The clock of the limit.</param>
/// <param name="logger">The logger.</param>
internal sealed class ModelServerProbe(HttpClient http, IOptions<ModelSettings> settings, TimeProvider time, ILogger<ModelServerProbe> logger)
{
    private const string HealthPath = "health";
    private const string BearerScheme = "Bearer";

    /// <summary>Checks the state of the model server.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>Ready on status 200; unreachable on any other answer, a transport failure or the limit; not used in <c>replay</c> mode, where nothing is asked.</returns>
    public async Task<WriterModelState> CheckAsync(CancellationToken cancellationToken)
    {
        ModelSettings model = settings.Value;
        if (model.Mode == ModelSettings.ReplayMode)
        {
            return WriterModelState.NotUsed;
        }

        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(model.BaseUrl, HealthPath));
        request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, model.ApiKey);
        using CancellationTokenSource limit = new(model.ProbeTimeout, time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, bounded.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return WriterModelState.Ready;
            }

            logger.LogWarning("Model server not ready: its health route answered {Status}.", (int)response.StatusCode);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            // The type only: the message holds the address.
            logger.LogWarning("Model server not ready ({Failure}).", ex.GetType().Name);
        }

        return WriterModelState.Unreachable;
    }
}
