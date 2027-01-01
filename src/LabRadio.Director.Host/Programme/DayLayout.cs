// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Lays out the blocks of the day at the start of the director and at the start of each broadcast day, and reports that as the work of the
/// persona that plans the programme. The start of a broadcast day begins its count.
/// </summary>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports.</param>
/// <param name="time">The clock.</param>
internal sealed class DayLayout(Timetable timetable, ProgrammeClock clock, NewsroomStatus newsroom, TimeProvider time) : BackgroundService
{
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            DateOnly localDay = clock.LocalDay(time.GetUtcNow());
            this.LayOut(localDay);
            while (true)
            {
                TimeSpan left = clock.Day(localDay).OnAirStartAt - time.GetUtcNow();
                if (left > TimeSpan.Zero)
                {
                    await Task.Delay(left, time, stoppingToken).ConfigureAwait(false);
                    newsroom.ResetForDay();
                    this.LayOut(localDay);
                }

                localDay = localDay.AddDays(1);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    private void LayOut(DateOnly localDay)
    {
        using PersonaWork work = newsroom.NoBlock.Begin(PersonaId.Timetable);
        work.Add(timetable.BlocksOf(localDay).Count);
        work.Done();
    }
}
