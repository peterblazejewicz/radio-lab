// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Hosting;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Startup;

/// <summary>
/// The start-up checks that read data, registered as the first hosted service so they finish before anything is
/// scheduled: the writer prompt hash, the alias table, the stop list and the wire list, then the episode meter, then the clock-sync
/// wait. A failure throws <see cref="StartupCheckException"/> (exit 78). The episode meter is only logged: the podcast is optional, so
/// a missing meter does not stop start-up.
/// </summary>
/// <param name="probe">The clock-sync probe.</param>
/// <param name="settings">The programme and clock settings.</param>
/// <param name="prompt">The frozen writer prompt.</param>
/// <param name="gateData">The stop list and the alias table.</param>
/// <param name="wireCredits">The wire list of <c>Select</c>; an empty list stops start-up.</param>
/// <param name="meter">The episode meter, whose availability is logged.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed class StartupChecks(
    ITimeSyncProbe probe,
    IOptions<ProgrammeSettings> settings,
    WriterPrompt prompt,
    GateData gateData,
    WireCredits wireCredits,
    IEpisodeMeter meter,
    TimeProvider time,
    ILogger<StartupChecks> logger) : IHostedService
{
    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        List<string> failures = [.. gateData.Failures];
        if (prompt.Failure is { } promptFailure)
        {
            failures.Insert(0, promptFailure);
        }

        if (wireCredits.Credits.Count == 0)
        {
            failures.Add("The wire list of Select is empty.");
        }

        if (failures.Count > 0)
        {
            throw new StartupCheckException(string.Join(" ", failures));
        }

        logger.LogInformation("Writer prompt hash, alias table, stop list and wire list checks passed.");
        if (!meter.IsAvailable)
        {
            logger.LogWarning(
                "Episode meter {Meter} ({Library}) not available: the podcast is omitted, {Reason}, before any request.",
                meter.GetType().Name,
                SndfileEpisodeMeter.LibraryName,
                JsonNamingPolicy.SnakeCaseLower.ConvertName(nameof(SegmentReason.EpisodeUnreadable)));
        }
        else if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Episode meter {Meter} ({Library}) available.", meter.GetType().Name, SndfileEpisodeMeter.LibraryName);
        }

        ProgrammeSettings clock = settings.Value;
        // The wait is measured on the monotonic clock: a time sync steps the wall clock, and that step must neither end nor lengthen it.
        long started = time.GetTimestamp();
        while (true)
        {
            TimeSyncStatus status = await this.ProbeUntilAsync(clock.SyncWait - time.GetElapsedTime(started), cancellationToken).ConfigureAwait(false);
            if (status == TimeSyncStatus.Synchronised)
            {
                logger.LogInformation("Clock sync check passed.");
                return;
            }

            if (status == TimeSyncStatus.NotChecked)
            {
                return;
            }

            if (time.GetElapsedTime(started) >= clock.SyncWait)
            {
                throw new StartupCheckException($"The clock is not synchronised within {ProgrammeSettings.SyncWaitKey}.");
            }

            await Task.Delay(clock.SyncPollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Probes once, cut at the time left to the sync wait; a cut probe counts as unsynchronised.</summary>
    private async Task<TimeSyncStatus> ProbeUntilAsync(TimeSpan remaining, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await probe.ProbeAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TimeSyncStatus.Unsynchronised;
        }
    }
}
