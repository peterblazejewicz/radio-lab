// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// A director host over a hand-written state root for the <c>status</c> and <c>history</c> tests: the state root is seeded before the
/// host starts, so playout adopts a seeded running order at start-up. The programme of the phases is the standard running order of
/// <see cref="PlayoutRig"/> (start 07:00 UTC, hard out one hour later); the timetable has one block for each day, from 07:00 to 22:00 UTC.
/// </summary>
internal static class StationRig
{
    /// <summary>The speech base URL of a host whose test does not use the speech host: a closed loopback port.</summary>
    public static readonly Uri SpeechPlaceholder = new("http://127.0.0.1:18081/");

    /// <summary>The hard out of the standard running order.</summary>
    public static readonly DateTimeOffset HardOutAt = PlayoutRig.StartAt + TimeSpan.FromHours(1);

    /// <summary>The standard running order of the phase set-ups.</summary>
    public static RunningOrder Order { get; } = PlayoutRig.Order(HardOutAt);

    /// <summary>Seeds a fresh state root and starts a director host on it.</summary>
    /// <param name="time">The clock of the host.</param>
    /// <param name="seed">Writes the state root before the host starts; null for an empty state root.</param>
    /// <param name="runner">The fake process runner; null for one with no script.</param>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <param name="configure">More changes to the builder.</param>
    /// <returns>The running host.</returns>
    public static async Task<DirectorTestHost> StartAsync(
        TimeProvider time,
        Func<string, Task>? seed = null,
        FakeAudioPlayer? runner = null,
        Action<IDictionary<string, string?>>? adjust = null,
        Action<WebApplicationBuilder>? configure = null)
    {
        string stateRoot = Directory.CreateTempSubdirectory("labradio-station-").FullName;
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, SpeechPlaceholder);
        DirectorTestHost.AddDayBlock(values);
        adjust?.Invoke(values);
        if (seed is not null)
        {
            await seed(stateRoot).ConfigureAwait(false);
        }

        return await DirectorTestHost.StartAsync(values, runner ?? new FakeAudioPlayer(), time, configure).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a host whose status shows the standard programme in one phase: <c>not_prepared</c> (06:00, an earlier day's record only),
    /// <c>preparing</c> (the same, with the preparation of the block reported as running), <c>waiting_to_air</c> (06:30, the running order
    /// taken by playout, which waits for its start), <c>airing</c> (07:00, the ident on air), <c>ended</c> (07:30, every entry recorded) or
    /// <c>skipped</c> (08:30, a programme-level <c>hard_out</c> record).
    /// </summary>
    /// <param name="phase">The phase name.</param>
    /// <returns>The running host, in that phase.</returns>
    public static async Task<DirectorTestHost> StartInPhaseAsync(string phase)
    {
        DateTimeOffset start = PlayoutRig.StartAt;
        DirectorTestHost host;
        StatusPhase? wanted = Enum.GetValues<StatusPhase>().Cast<StatusPhase?>().FirstOrDefault(p => RecordJson.NameOf(p!.Value) == phase);
        switch (wanted)
        {
            case StatusPhase.NotPrepared:
            case StatusPhase.Preparing:
                return await StartAsync(
                    new FakeTimeProvider(start - TimeSpan.FromHours(1)),
                    root => RecordsAsync(root, EarlierDay()),
                    configure: b => b.Services.AddSingleton<Func<string, bool>>(id => wanted == StatusPhase.Preparing && id == PlayoutRig.ProgrammeId)).ConfigureAwait(false);
            case StatusPhase.WaitingToAir:
                host = await StartAsync(new FakeTimeProvider(start - TimeSpan.FromMinutes(30)), root => StateSeed.RunningOrderAsync(root, Order)).ConfigureAwait(false);
                await Eventually.HoldsAsync(() => host.Services.GetRequiredService<BlockPlayer>().Current is { HasStarted: false }).ConfigureAwait(false);
                return host;
            case StatusPhase.Airing:
                return await StartAiringAsync(new FakeAudioPlayer(), new FakeTimeProvider(start), entriesPlayed: 0).ConfigureAwait(false);
            case StatusPhase.Ended:
                TrackingTimeProvider time = new(start + TimeSpan.FromMinutes(30));
                host = await StartAsync(time, async root =>
                {
                    await StateSeed.RunningOrderAsync(root, Order).ConfigureAwait(false);
                    await RecordsAsync(root, [.. Order.Entries.Select(e => Played(Order, e.Index, start + TimeSpan.FromSeconds(e.Index)))]).ConfigureAwait(false);
                }).ConfigureAwait(false);

                // Playout finds every entry recorded, then waits for the end of the block at 22:00.
                await time.WaitForTimerAsync(TimeSpan.FromHours(14.5)).ConfigureAwait(false);
                return host;
            case StatusPhase.Skipped:
                return await StartAsync(
                    new FakeTimeProvider(HardOutAt + TimeSpan.FromMinutes(30)),
                    root => RecordsAsync(root, ProgrammeSkip(PlayoutRig.ProgrammeId, start, AsRunReason.HardOut, HardOutAt))).ConfigureAwait(false);
            default:
                throw new ArgumentOutOfRangeException(nameof(phase), phase, "Not a phase of the station status.");
        }
    }

    /// <summary>
    /// Starts a host that airs the standard running order: the first <paramref name="entriesPlayed"/> entries are recorded played,
    /// the probe and the lead-in exit 0 and the next entry's start hangs. Returns when that start has begun.
    /// </summary>
    /// <param name="runner">The fake process runner.</param>
    /// <param name="time">The clock, at or after the programme's start.</param>
    /// <param name="entriesPlayed">The entries recorded played before the host starts; they end on a unit boundary.</param>
    /// <param name="seed">More state-root writes; null for none.</param>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <returns>The running host.</returns>
    public static async Task<DirectorTestHost> StartAiringAsync(FakeAudioPlayer runner, TimeProvider time, int entriesPlayed, Func<string, Task>? seed = null, Action<IDictionary<string, string?>>? adjust = null)
    {
        runner.ExitWith(0);
        runner.ExitWith(0);
        runner.Hang();
        DirectorTestHost host = await StartAsync(
            time,
            async root =>
            {
                await StateSeed.RunningOrderAsync(root, Order).ConfigureAwait(false);
                await RecordsAsync(root, [.. Order.Entries.Take(entriesPlayed).Select(e => Played(Order, e.Index, PlayoutRig.StartAt))]).ConfigureAwait(false);
                if (seed is not null)
                {
                    await seed(root).ConfigureAwait(false);
                }
            },
            runner,
            adjust).ConfigureAwait(false);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return host;
    }

    /// <summary>
    /// Starts a host at 09:00, past the hard out of the standard running order, with an earlier day's record only, so playout finds
    /// nothing; then writes the standard running order with its first entry recorded played. No one holds that running order.
    /// </summary>
    /// <param name="runner">The fake process runner; null for one with no script.</param>
    /// <returns>The running host.</returns>
    public static async Task<DirectorTestHost> StartUnheldPastHardOutAsync(FakeAudioPlayer? runner = null)
    {
        DirectorTestHost host = await StartAsync(new TrackingTimeProvider(HardOutAt + TimeSpan.FromHours(1)), root => RecordsAsync(root, EarlierDay()), runner).ConfigureAwait(false);
        await PlayoutIdleAsync(host).ConfigureAwait(false);
        await StateSeed.RunningOrderAsync(host.StateRoot, Order).ConfigureAwait(false);
        await RecordsAsync(host.StateRoot, Played(Order, 0, PlayoutRig.StartAt)).ConfigureAwait(false);
        return host;
    }

    /// <summary>
    /// Waits until playout has looked, found nothing to do and waits: for the planned start of the block of now, for the last minute of a block
    /// on air, or, when that block is over, for its end. The host starts playout on a thread of its own, so only after this playout leaves
    /// alone what a test writes to the state root.
    /// </summary>
    /// <param name="host">A running host with a <see cref="TrackingTimeProvider"/>.</param>
    /// <returns>A task that completes when playout waits.</returns>
    public static Task PlayoutIdleAsync(DirectorTestHost host)
    {
        TrackingTimeProvider time = (TrackingTimeProvider)host.Services.GetRequiredService<TimeProvider>();
        DateTimeOffset now = time.GetUtcNow();
        Block ofNow = host.Services.GetRequiredService<Timetable>().BlocksFrom(now)[0];
        TimeSpan left = (now < ofNow.PlannedStart ? ofNow.PlannedStart : ofNow.End.AddSeconds(-60)) - now;
        return Eventually.HoldsAsync(() => time.HasTimer(left) || time.HasTimer(ofNow.End - now));
    }

    /// <summary>Appends as-run records to the state root's log, as playout would have written them.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="records">The records, in log order.</param>
    /// <returns>A task that completes when the lines are written.</returns>
    public static async Task RecordsAsync(string stateRoot, params AsRunEntry[] records)
    {
        string path = new StateRootPaths(stateRoot).AsRun;
        foreach (AsRunEntry record in records)
        {
            await JsonLines.AppendAsync(path, record, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The <c>played</c> record of one entry of a running order.</summary>
    /// <param name="order">The running order.</param>
    /// <param name="index">The entry index.</param>
    /// <param name="at">The record time.</param>
    /// <returns>The record.</returns>
    public static AsRunEntry Played(RunningOrder order, int index, DateTimeOffset at)
    {
        RunningOrderEntry entry = order.Entries[index];
        return new AsRunEntry(order.ProgrammeId, entry.Index, AsRunEvent.Ended, entry.Kind, entry.RefIds, order.StartAt, at, AsRunOutcome.Played, null);
    }

    /// <summary>A programme-level <c>skipped</c> record.</summary>
    /// <param name="programmeId">The programme.</param>
    /// <param name="scheduledAt">Its start.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="at">The record time.</param>
    /// <returns>The record.</returns>
    public static AsRunEntry ProgrammeSkip(string programmeId, DateTimeOffset scheduledAt, AsRunReason reason, DateTimeOffset at) =>
        new(programmeId, null, AsRunEvent.Ended, EntryKind.Programme, [], scheduledAt, at, AsRunOutcome.Skipped, reason);

    /// <summary>The record of a silence of twenty minutes.</summary>
    /// <param name="programmeId">The programme in whose time it starts.</param>
    /// <param name="at">Its start.</param>
    /// <returns>The record.</returns>
    public static AsRunEntry Silence(string programmeId, DateTimeOffset at) =>
        new(programmeId, null, AsRunEvent.Silence, EntryKind.Programme, [], at, at, null, AsRunReason.Paused, Seconds: 1200);

    /// <summary>The record of the day before the standard programme: a programme-level <c>missed_slot</c>, written at the end of its on-air hours, so that no silence of it is left to record.</summary>
    /// <returns>The record.</returns>
    public static AsRunEntry EarlierDay() =>
        ProgrammeSkip("2026-12-14", PlayoutRig.StartAt - TimeSpan.FromDays(1), AsRunReason.MissedSlot, PlayoutRig.StartAt - TimeSpan.FromHours(9));
}
