// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// The scheduler of the preparations: it walks the blocks of the timetable in the order of air, day after day from the day of the host
/// start. For each block it waits until the planned start minus <c>PreparationLead</c>, takes one of two places and starts the preparation
/// without waiting for its end. A third block that is due waits for a place, and one that is due in a pause of the broadcast waits for the
/// resume, at most until its end, when it gets its record without a run; the blocks after it wait with it, so the order stays. After a
/// restart the blocks of the day come in the same way: the preparation of each one tells what is left to do. A failure of one block is logged
/// and changes nothing of the others. An empty timetable schedules nothing.
/// </summary>
/// <param name="runner">The preparation runner.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">What may go on air: no preparation starts in a pause.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="entries">The timetable setting, which tells whether anything is scheduled.</param>
/// <param name="settings">The programme settings.</param>
/// <param name="time">The clock.</param>
/// <param name="lifetime">The host lifetime: its stopping token ends the scheduler as the host stop does.</param>
/// <param name="logger">The logger.</param>
internal sealed class PreparationScheduler(
    PreparationRunner runner,
    Timetable timetable,
    BroadcastControl control,
    ProgrammeClock clock,
    IOptions<TimetableSettings> entries,
    IOptions<ProgrammeSettings> settings,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<PreparationScheduler> logger) : BackgroundService
{
    /// <summary>How many preparations run at once.</summary>
    internal const int Places = 2;

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (entries.Value.Entries.Count == 0)
        {
            return;
        }

        // The host stop cancels a run through ApplicationStopping before it cancels this service: both end the scheduler.
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        using SemaphoreSlim places = new(Places, Places);
        List<Task> runs = [];
        try
        {
            await this.ScheduleAsync(places, runs, stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The end of the scheduler.
        }
        finally
        {
            await Task.WhenAll(runs).ConfigureAwait(false);
        }
    }

    /// <summary>The loop over the blocks, the only one that takes places; it ends by the cancellation.</summary>
    private async Task ScheduleAsync(SemaphoreSlim places, List<Task> runs, CancellationToken stoppingToken)
    {
        for (DateOnly day = clock.LocalDay(time.GetUtcNow()); ; day = day.AddDays(1))
        {
            foreach (Block block in timetable.BlocksOf(day))
            {
                await this.WaitUntilAsync(block.PlannedStart - settings.Value.PreparationLead, stoppingToken).ConfigureAwait(false);
                if (!places.Wait(0, stoppingToken))
                {
                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation("Two preparations run; that of {BlockId} waits until one has ended.", block.Id);
                    }

                    await places.WaitAsync(stoppingToken).ConfigureAwait(false);
                }

                bool begun = await this.TryBeginAsync(block, stoppingToken).ConfigureAwait(false);
                runs.RemoveAll(run => run.IsCompleted);
                runs.Add(this.PrepareAsync(block, begun, places, stoppingToken));
            }
        }
    }

    /// <summary>Begins the work on a block; in a pause it waits for the resume, at most until the end of the block.</summary>
    /// <returns>False when that end has come first: the work has not begun, and only the record of the block is left to write.</returns>
    private async Task<bool> TryBeginAsync(Block block, CancellationToken stoppingToken)
    {
        bool logged = false;
        while (true)
        {
            Task changed = control.Changed;
            if (control.TryBegin(BroadcastWork.Preparation))
            {
                return true;
            }

            if (time.GetUtcNow() >= block.End)
            {
                return false;
            }

            if (!logged && logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("The broadcast is paused; the preparation of {BlockId} waits for the resume.", block.Id);
            }

            logged = true;
            await control.WaitAsync(changed, block.End, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>One preparation in a place that the caller took for it; however it ends, the place is given back, and its work ends if it had begun.</summary>
    private async Task PrepareAsync(Block block, bool begun, SemaphoreSlim places, CancellationToken stoppingToken)
    {
        try
        {
            await runner.PrepareAsync(block, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stop; the next start of the host goes on.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Scheduled preparation of {BlockId} failed.", block.Id);
        }
        finally
        {
            places.Release();
            if (begun)
            {
                control.End(BroadcastWork.Preparation);
            }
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
