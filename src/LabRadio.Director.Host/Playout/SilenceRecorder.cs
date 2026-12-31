// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// Finds the silences and gives each one its record: more than ten seconds with nothing on air in the time of the broadcast, which is from
/// the first planned start of a day to the end of its last block, or from the first entry of a development run to its end. A silence starts
/// at the end of the last sound, also when that was before a start of the director, and ends at the next sound or with the time of the
/// broadcast. Its record belongs to the block in whose time it starts. A silence ends and starts nothing, and no failure here reaches
/// playout, which is the one caller of everything but <see cref="UnrecordedOf"/>.
/// </summary>
/// <param name="index">The index of the as-run log.</param>
/// <param name="asRun">The as-run log, which takes the records.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="control">The pause and the development run.</param>
/// <param name="paths">The state-root paths.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed class SilenceRecorder(
    AsRunIndex index,
    AsRunLog asRun,
    Timetable timetable,
    ProgrammeClock clock,
    BroadcastControl control,
    StateRootPaths paths,
    TimeProvider time,
    ILogger<SilenceRecorder> logger)
{
    /// <summary>The longest time without a sound that is no silence.</summary>
    private static readonly TimeSpan s_longestGap = TimeSpan.FromSeconds(10);

    /// <summary>The time between two touches of the file of the entry on air: after a crash the end of its sound is known this exactly.</summary>
    private static readonly TimeSpan s_touchInterval = TimeSpan.FromSeconds(10);

    /// <summary>Held over a change of what <see cref="UnrecordedOf"/> reads: the end of the last sound, the moment of the two clocks and the start of the entry on air.</summary>
    private readonly Lock _lock = new();

    /// <summary>The start of the entry on air, on the monotonic clock; null when there is none.</summary>
    private long? _airingSince;

    /// <summary>Whether the end of the last sound is known; false until the log was read.</summary>
    private bool _isKnown;

    /// <summary>The end of the last sound, or that of the last time of the broadcast that has passed since then.</summary>
    private DateTimeOffset _silentFrom;

    /// <summary>One moment on the wall clock and on the monotonic one: what follows it is measured on the second, so a step of the first changes no length.</summary>
    private DateTimeOffset _seenAt;
    private long _seen;

    /// <summary>When this process read the log; a silence that starts earlier is one of a director that did not run.</summary>
    private DateTimeOffset _runningSince;
    private AsRunReason? _reason;

    /// <summary>The blocks of the development run that was on at the last look; empty when there was none.</summary>
    private IReadOnlyList<Block> _run = [];

    /// <summary>
    /// Plays one entry. While it is on air its file is touched, and the silence before it is recorded as soon as it is known to sound: when
    /// it has played, or when it is still on air after the first interval. An entry that fails before that makes no sound.
    /// </summary>
    /// <param name="play">Starts the player; its result is true when the entry played.</param>
    /// <returns>The result of the player.</returns>
    public async Task<bool> AirAsync(Func<Task<bool>> play)
    {
        long start = time.GetTimestamp();
        this.SetAiring(start);
        try
        {
            Task<bool> playing = play();
            bool hasSounded = false;
            while (true)
            {
                await ((Task)playing).WaitAsync(s_touchInterval, time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (playing.IsCompleted)
                {
                    break;
                }

                await this.EndSilenceAsync(start).ConfigureAwait(false);
                this.Touch();
                hasSounded = true;
            }

            bool played = await playing.ConfigureAwait(false);
            if (played || hasSounded)
            {
                await this.EndSilenceAsync(start).ConfigureAwait(false);
            }

            return played;
        }
        finally
        {
            this.SetAiring(null);
        }
    }

    /// <summary>
    /// How long the silence of now has lasted in the time of a day, which has no record while it can still end: from the end of the last sound,
    /// or the first planned start when that is later, to the start of the entry on air, to now without one, at most to the end of the last block.
    /// None while the end of the last sound is not known, and none of the day when it is a silence of a development run. Any caller may ask.
    /// </summary>
    /// <param name="day">The blocks of the day, at least one.</param>
    /// <returns>The time; zero without a silence.</returns>
    public TimeSpan UnrecordedOf(IReadOnlyList<Block> day)
    {
        lock (this._lock)
        {
            if (!this._isKnown || this.RunOpens(control.RunBlocks, this._silentFrom) is not null)
            {
                return TimeSpan.Zero;
            }

            DateTimeOffset until = this.At(this._airingSince ?? time.GetTimestamp());
            DateTimeOffset closes = day[^1].End;
            DateTimeOffset opens = day[0].PlannedStart;
            TimeSpan length = (until < closes ? until : closes) - (this._silentFrom > opens ? this._silentFrom : opens);
            return length > s_longestGap ? length : TimeSpan.Zero;
        }
    }

    private void SetAiring(long? since)
    {
        lock (this._lock)
        {
            this._airingSince = since;
        }
    }

    /// <summary>A moment of the monotonic clock on the wall clock.</summary>
    private DateTimeOffset At(long moment) => this._seenAt + time.GetElapsedTime(this._seen, moment);

    /// <summary>Says why nothing plays. The first reason after the last sound is that of the silence, whatever comes later.</summary>
    /// <param name="reason">The reason.</param>
    public void NothingPlays(AsRunReason reason) => this._reason ??= reason;

    /// <summary>
    /// Records the silences of each time of the broadcast that has passed; one that can still end has no record yet. A development run that is
    /// over since the last call has passed at this one. A call with nothing new changes nothing, and what could not be recorded is tried
    /// again, but not a silence that a sound has ended: that record is lost. Playout calls it first in each look, because the first call reads
    /// what the log says of the time before this process.
    /// </summary>
    /// <returns>A task that completes when the records are written.</returns>
    public Task RecordPassedAsync() => this.RecordAsync(time.GetTimestamp(), canStillEnd: true);

    /// <summary>Records the silence before the entry on air, whose sound goes on until now.</summary>
    /// <param name="start">The start of the entry.</param>
    private async Task EndSilenceAsync(long start)
    {
        await this.RecordAsync(start, canStillEnd: false).ConfigureAwait(false);
        lock (this._lock)
        {
            this._seenAt = time.GetUtcNow();
            this._seen = time.GetTimestamp();
            this._silentFrom = this._seenAt;
            this._isKnown = true;
        }

        this._reason = null;
    }

    /// <summary>Records what is silent from the last sound to a moment, one record for each time of the broadcast.</summary>
    /// <param name="moment">The moment.</param>
    /// <param name="canStillEnd">Whether the silence goes on after it, so that only what has passed is recorded; else a sound ends it there.</param>
    private async Task RecordAsync(long moment, bool canStillEnd)
    {
        try
        {
            if (!this._isKnown)
            {
                this.ReadLastSound();
            }

            DateTimeOffset until = this.At(moment);
            IReadOnlyList<Block> run = control.RunBlocks;
            if (!ReferenceEquals(run, this._run) && this.RunOpens(this._run, this._silentFrom) is { } runOpened)
            {
                // The run can end before its last block does.
                DateTimeOffset runEnd = this._run[^1].End;
                await this.RecordTimeAsync(runOpened, runEnd < until ? runEnd : until, this._run, until, canStillEnd).ConfigureAwait(false);
            }

            this._run = run;
            foreach ((DateTimeOffset opens, IReadOnlyList<Block> blocks) in this.BroadcastTimes(this._silentFrom, until))
            {
                await this.RecordTimeAsync(opens, blocks[^1].End, blocks, until, canStillEnd).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError("Silence not recorded ({Failure}).", ex.GetType().Name);
        }
    }

    /// <summary>Records the part of the silence that lies in one time of the broadcast; nothing while that time and the silence can go on.</summary>
    private async Task RecordTimeAsync(DateTimeOffset opens, DateTimeOffset closes, IReadOnlyList<Block> blocks, DateTimeOffset until, bool canStillEnd)
    {
        bool hasPassed = closes <= until;
        if (closes <= this._silentFrom || (canStillEnd && !hasPassed))
        {
            return;
        }

        DateTimeOffset start = this._silentFrom > opens ? this._silentFrom : opens;
        TimeSpan length = (hasPassed ? closes : until) - start;
        if (length > s_longestGap)
        {
            Block block = blocks.First(b => b.End > start);
            await asRun.RecordSilenceAsync(block, start, length, this.ReasonOf(block, start), CancellationToken.None).ConfigureAwait(false);
        }

        if (hasPassed)
        {
            lock (this._lock)
            {
                this._silentFrom = closes;
            }

            this._reason = null;
        }
    }

    /// <summary>
    /// When the time of a development run opened: at its first entry. Null without one, and with a timetable also while its first sound has not
    /// come, because the silence before that belongs to the day around it.
    /// </summary>
    private DateTimeOffset? RunOpens(IReadOnlyList<Block> run, DateTimeOffset from) =>
        run.SelectMany(b => index.RecordsOf(b.Id)).FirstOrDefault(r => r.Event == AsRunEvent.Started) is { } first && (timetable.IsEmpty || first.At < from) ? first.At : null;

    /// <summary>The times of the broadcast between two moments: that of the development run that is on, else the days. An empty timetable has none.</summary>
    private List<(DateTimeOffset Opens, IReadOnlyList<Block> Blocks)> BroadcastTimes(DateTimeOffset from, DateTimeOffset until)
    {
        if (this.RunOpens(this._run, from) is { } runOpened)
        {
            return [(runOpened, this._run)];
        }

        List<(DateTimeOffset Opens, IReadOnlyList<Block> Blocks)> days = [];
        for (DateOnly day = clock.LocalDay(from); day <= clock.LocalDay(until); day = day.AddDays(1))
        {
            if (timetable.BlocksOf(day) is [Block opening, ..] blocks)
            {
                days.Add((opening.PlannedStart, blocks));
            }
        }

        return days;
    }

    /// <summary>
    /// The reason of a silence. A pause that begins in its first seconds is the reason, because the entry on air ends before it; a
    /// development run airs in a pause, so its silences have another one.
    /// </summary>
    private AsRunReason ReasonOf(Block block, DateTimeOffset start)
    {
        if (!ProgrammeIds.IsDevelopment(block.Id) && control.WasPausedAt(start + s_longestGap))
        {
            return AsRunReason.Paused;
        }

        return start < this._runningSince ? AsRunReason.NotRunning : this._reason ?? AsRunReason.NothingFits;
    }

    /// <summary>
    /// Finds the end of the last sound: that of the last entry that played, the last touch of the file of an entry that a crash cut, or the
    /// end of the last recorded silence, whichever is the latest. Without one nothing has sounded since the first record. When the whole
    /// records of every programme are too old to be kept, the silence counts from the day after the last one, because the rest of its own day
    /// is not known. An empty log is that of a first start.
    /// </summary>
    private void ReadLastSound()
    {
        this._seenAt = time.GetUtcNow();
        this._seen = time.GetTimestamp();
        this._runningSince = this._seenAt;

        // The ids are in the order of their days, so all programmes before the first one without whole records are too old as well.
        string[] ids = [.. index.ProgrammeIds().OrderDescending(StringComparer.Ordinal)];
        AsRunEntry[] records = [.. ids.Select(index.RecordsOf).TakeWhile(r => r.Count > 0).SelectMany(r => r)];
        DateTimeOffset earliest = this._seenAt;
        if (records.Length > 0)
        {
            earliest = records.Min(r => r.At);
        }
        else if (ids is [string last, ..] && ProgrammeIds.DateOf(last) is { } day)
        {
            earliest = clock.ToUtc(day.AddDays(1), TimeOnly.MinValue);
        }

        DateTimeOffset silentFrom = records
            .Where(r => r.Outcome == AsRunOutcome.Played || r.Event == AsRunEvent.Silence)
            .Select(r => r.At.AddSeconds(r.Seconds ?? 0))
            .Append(File.GetLastWriteTimeUtc(paths.OnAir))
            .Append(earliest)
            .Max();
        lock (this._lock)
        {
            this._silentFrom = silentFrom;
            this._isKnown = true;
        }
    }

    /// <summary>Sets the write time of the file of the entry on air to now.</summary>
    private void Touch()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(paths.OnAir)!);
            File.WriteAllBytes(paths.OnAir, []);
            File.SetLastWriteTimeUtc(paths.OnAir, time.GetUtcNow().UtcDateTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Write time of the file on-air not set ({Failure}).", ex.GetType().Name);
        }
    }
}
