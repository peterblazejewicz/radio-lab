// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Questions;

/// <summary>
/// Sweeps the open questions at the configured interval, so that an expired one ends with its default, and ends every session when the
/// host stops.
/// </summary>
/// <param name="questions">The questions.</param>
/// <param name="settings">The question settings.</param>
/// <param name="time">The clock of the interval.</param>
/// <param name="lifetime">The host lifetime: its stopping token ends the sweeps.</param>
/// <param name="logger">The logger.</param>
internal sealed class QuestionSweeper(
    PendingQuestions questions,
    IOptions<QuestionSettings> settings,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<QuestionSweeper> logger) : BackgroundService
{
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The token of the service comes only after the web server has waited for its requests, and one of them can wait for a session.
        CancellationToken stopping = lifetime.ApplicationStopping;
        using PeriodicTimer timer = new(settings.Value.SweepInterval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
            {
                try
                {
                    await questions.SweepAsync(stopping).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stopping.IsCancellationRequested)
                {
                    // An exception that leaves this method would stop the host. The next sweep looks at each open question again.
                    logger.LogError("Sweep of the questions failed ({Failure})", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The host stops: the sessions end below.
        }

        try
        {
            await questions.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError("Stop of the questions failed ({Failure})", ex.GetType().Name);
        }
    }
}
