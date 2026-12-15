// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// The daily scheduler (FR-033, FR-037; research.md R23): for each local on-air day, from the day of the host start, it waits until the
/// slot minus <c>PreparationLead</c>, takes the programme gate (waiting while a development programme holds it) and starts the day's
/// scheduled preparation. A failure of one day is logged and the next day goes on.
/// </summary>
/// <param name="runner">The preparation runner.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="gate">The programme gate.</param>
/// <param name="settings">The programme settings.</param>
/// <param name="time">The clock.</param>
/// <param name="lifetime">The host lifetime: its stopping token ends the scheduler as the host stop does.</param>
/// <param name="logger">The logger.</param>
internal sealed class PreparationScheduler(
    PreparationRunner runner,
    ProgrammeClock clock,
    ProgrammeGate gate,
    IOptions<ProgrammeSettings> settings,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<PreparationScheduler> logger) : BackgroundService
{
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The host stop cancels a run through ApplicationStopping before it cancels this service: both end the scheduler.
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        await this.ScheduleAsync(stop.Token).ConfigureAwait(false);
    }

    /// <summary>The day loop: wait for each day's slot minus the lead, take the gate, prepare; a cancelled token ends it.</summary>
    private async Task ScheduleAsync(CancellationToken stoppingToken)
    {
        TimeSpan lead = settings.Value.PreparationLead;
        DateOnly localDay = clock.LocalDay(time.GetUtcNow());
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await this.WaitUntilAsync(clock.Day(localDay).StartAt - lead, stoppingToken).ConfigureAwait(false);
                if (!gate.TryTake())
                {
                    logger.LogInformation("The programme gate is held; the scheduled preparation waits.");
                    await gate.TakeAsync(stoppingToken).ConfigureAwait(false);
                }

                await runner.PrepareScheduledAsync(localDay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (logger.IsEnabled(LogLevel.Error))
                {
                    logger.LogError(ex, "Scheduled preparation of {LocalDay} failed.", localDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }
            }

            localDay = localDay.AddDays(1);
        }
    }

    /// <summary>Waits until an instant; one in the past returns at once. The wait is at most about one day, far below the timer limit.</summary>
    private async Task WaitUntilAsync(DateTimeOffset due, CancellationToken stoppingToken)
    {
        TimeSpan left = due - time.GetUtcNow();
        if (left > TimeSpan.Zero)
        {
            await Task.Delay(left, time, stoppingToken).ConfigureAwait(false);
        }
    }
}
