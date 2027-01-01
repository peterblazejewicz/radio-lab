// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>A kind of work of the broadcast, in the order in which a pause names what still runs.</summary>
internal enum BroadcastWork
{
    /// <summary>An entry on air, or the probe of the sink before one.</summary>
    Entry,

    /// <summary>The preparation of a block, its downloads included.</summary>
    Preparation,

    /// <summary>A turn of the stock of episodes: its trim and its download.</summary>
    Download,
}

/// <summary>What the broadcast does.</summary>
internal enum BroadcastState
{
    /// <summary>A timetable is set, and nothing holds it.</summary>
    OnAir,

    /// <summary>The pause is set, and work that began before it still runs.</summary>
    Pausing,

    /// <summary>The pause is set, and nothing of the broadcast runs.</summary>
    Paused,

    /// <summary>The timetable is empty, and there is no pause.</summary>
    None,
}

/// <summary>The broadcast in a pause; also the reply of the route that pauses it.</summary>
/// <param name="Broadcast">Pausing or paused.</param>
/// <param name="Since">The start of the pause.</param>
/// <param name="Running">The kinds of work that still run, each once.</param>
internal sealed record PausedBroadcast(BroadcastState Broadcast, DateTimeOffset Since, IReadOnlyList<BroadcastWork> Running);

/// <summary>The pause file, which exists only while the broadcast is paused.</summary>
/// <param name="Since">The start of the pause.</param>
internal sealed record PauseFile(DateTimeOffset Since);

/// <summary>One block of a development run.</summary>
/// <param name="Id">The id of the block.</param>
/// <param name="StartAt">Its start, fixed at the request.</param>
/// <param name="EndAt">Its end.</param>
internal sealed record RunBlock(string Id, DateTimeOffset StartAt, DateTimeOffset EndAt);

/// <summary>A development run, and its file, which exists only while the run is on.</summary>
/// <param name="RequestedAt">The time of the request.</param>
/// <param name="Minutes">The whole minutes of each block.</param>
/// <param name="FeedId">The feed id of the one show that the run may play; null when the turn of the shows decides.</param>
/// <param name="Blocks">The blocks in the order of air, at least one.</param>
internal sealed record DevelopmentRun(DateTimeOffset RequestedAt, int Minutes, string? FeedId, IReadOnlyList<RunBlock> Blocks);

/// <summary>
/// What may go on air: the blocks of the timetable, nothing in a pause, or a development run alone while one is on. Each piece of work of the
/// broadcast (an entry, a preparation, a turn of the stock) asks here before it begins and is counted in the same step, so a pause either
/// names it or keeps it from starting. A pause ends no work. With a timetable a run starts only in a pause that has nothing left to wait
/// for; the resume waits for the end of the run. The pause and the run are in files, which are written before the state changes and read at
/// the start of the host, so both hold over a restart.
/// </summary>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="feeds">The feed list: a block of a development run has every lasting show.</param>
/// <param name="paths">The state-root layout.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed class BroadcastControl(
    Timetable timetable,
    IOptions<FeedListSettings> feeds,
    StateRootPaths paths,
    TimeProvider time,
    ILogger<BroadcastControl> logger) : IDisposable
{
    /// <summary>Held over a write of the pause or the run file and the change of state after it; the state itself is under the other lock.</summary>
    private readonly SemaphoreSlim _files = new(1, 1);
    private readonly Lock _lock = new();
    private readonly List<BroadcastWork> _work = [];
    private readonly HashSet<string> _endedRunBlocks = new(StringComparer.Ordinal);
    private TaskCompletionSource _changed = NewChange();
    private DateTimeOffset? _since;
    private (DateTimeOffset Since, DateTimeOffset Until)? _lastPause;
    private DevelopmentRun? _run;
    private Block[] _runBlocks = [];

    /// <summary>
    /// Gets a task that completes at the next change: a preparation or a block of a development run has ended, or the broadcast was
    /// paused or resumed. A caller takes it before it looks at the state, so that a change during the look ends its wait.
    /// </summary>
    public Task Changed
    {
        get
        {
            lock (this._lock)
            {
                return this._changed.Task;
            }
        }
    }

    /// <summary>Gets the development run that is on, from its start until each of its blocks has ended; null when none is.</summary>
    public DevelopmentRun? DevelopmentRun
    {
        get
        {
            lock (this._lock)
            {
                return this._run;
            }
        }
    }

    /// <summary>Gets every block of the development run that is on, those that have ended included; empty when none is.</summary>
    public IReadOnlyList<Block> RunBlocks
    {
        get
        {
            lock (this._lock)
            {
                return this._runBlocks;
            }
        }
    }

    /// <summary>Gets a value indicating whether the broadcast is paused, also while a development run is on.</summary>
    public bool IsPaused
    {
        get
        {
            lock (this._lock)
            {
                return this._since is not null;
            }
        }
    }

    /// <summary>Gets a value indicating whether no work of the broadcast may begin: it is paused, or a development run is on.</summary>
    public bool IsHeld
    {
        get
        {
            lock (this._lock)
            {
                return this._since is not null || this._run is not null;
            }
        }
    }

    /// <summary>
    /// Reads the pause and the development run of the earlier process, before anything of the broadcast begins. A pause file that cannot be
    /// read pauses the broadcast from now on; the file of a run that cannot be read counts as none.
    /// </summary>
    /// <param name="cancellationToken">The start-up token.</param>
    /// <returns>A task that completes when both are known.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            this._since = (await AtomicFile.ReadJsonAsync<PauseFile>(paths.Pause, cancellationToken).ConfigureAwait(false))?.Since;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError("The pause file is not readable ({Failure}); the broadcast is paused until a resume.", ex.GetType().Name);
            this._since = time.GetUtcNow();
        }

        try
        {
            if (await AtomicFile.ReadJsonAsync<DevelopmentRun>(paths.DevelopmentRun, cancellationToken).ConfigureAwait(false) is { } run)
            {
                if (run.Blocks.Count == 0 || !run.Blocks.All(b => ProgrammeIds.IsProgrammeId(b.Id) && ProgrammeIds.IsDevelopment(b.Id)))
                {
                    throw new JsonException("The file of the development run has no block, or a block with another id.");
                }

                this.SetRun(run);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError("The file of the development run is not readable ({Failure}); no run goes on.", ex.GetType().Name);
        }
    }

    /// <summary>
    /// What may go on air from a moment on: the blocks of the development run that is on which have not ended, also those that have passed;
    /// nothing in a pause; else the blocks of the timetable that have not passed.
    /// </summary>
    /// <param name="now">The moment.</param>
    /// <returns>The blocks in the order of air; empty when nothing may air.</returns>
    public IReadOnlyList<Block> MayAir(DateTimeOffset now)
    {
        lock (this._lock)
        {
            return this._run is not null ? [.. this._runBlocks.Where(b => !this._endedRunBlocks.Contains(b.Id))]
                : this._since is not null ? []
                : timetable.BlocksFrom(now);
        }
    }

    /// <summary>Begins a piece of work of the broadcast; the caller ends it with <see cref="End"/>.</summary>
    /// <param name="kind">The kind of the work.</param>
    /// <returns>
    /// False in a pause and while a development run is on, and for a turn of the stock also while a preparation runs: the work has not begun.
    /// </returns>
    public bool TryBegin(BroadcastWork kind)
    {
        lock (this._lock)
        {
            if (this.IsHeld || (kind == BroadcastWork.Download && this._work.Contains(BroadcastWork.Preparation)))
            {
                return false;
            }

            this._work.Add(kind);
            return true;
        }
    }

    /// <summary>Ends a piece of work of the broadcast.</summary>
    /// <param name="kind">The kind of the work.</param>
    public void End(BroadcastWork kind)
    {
        lock (this._lock)
        {
            this._work.Remove(kind);
        }
    }

    /// <summary>Reads what the broadcast does: its state, and in a pause the start of it with each kind of work that still runs, once.</summary>
    /// <returns>The state; without a pause no start and no work.</returns>
    public (BroadcastState State, DateTimeOffset? Since, IReadOnlyList<BroadcastWork> Running) Read()
    {
        lock (this._lock)
        {
            return this._since is null
                ? (timetable.IsEmpty ? BroadcastState.None : BroadcastState.OnAir, null, [])
                : (this._work.Count == 0 ? BroadcastState.Paused : BroadcastState.Pausing, this._since, [.. this._work.Distinct().Order()]);
        }
    }

    /// <summary>Pauses the broadcast; one that is paused already stays so from the same time on. No work that has begun is ended.</summary>
    /// <param name="cancellationToken">The request token; it ends only the wait before the write.</param>
    /// <returns>The state, with what still runs.</returns>
    /// <exception cref="IOException">The file cannot be written; the broadcast is not paused.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public async Task<PausedBroadcast> PauseAsync(CancellationToken cancellationToken)
    {
        await this._files.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._since is null)
            {
                DateTimeOffset now = time.GetUtcNow();
                await AtomicFile.WriteJsonAsync(paths.Pause, new PauseFile(now), CancellationToken.None).ConfigureAwait(false);
                lock (this._lock)
                {
                    this._since = now;
                }

                this.Signal();
            }

            (BroadcastState state, _, IReadOnlyList<BroadcastWork> running) = this.Read();
            return new PausedBroadcast(state, this._since.Value, running);
        }
        finally
        {
            this._files.Release();
        }
    }

    /// <summary>Ends the pause; without one nothing changes.</summary>
    /// <param name="cancellationToken">The request token; it ends only the wait before the removal of the file.</param>
    /// <returns>The state after it; null, with nothing changed, while a development run is on.</returns>
    /// <exception cref="IOException">The file cannot be removed; the broadcast stays paused.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public async Task<BroadcastState?> ResumeAsync(CancellationToken cancellationToken)
    {
        await this._files.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.DevelopmentRun is not null)
            {
                return null;
            }

            if (this._since is { } since)
            {
                File.Delete(paths.Pause);
                lock (this._lock)
                {
                    this._lastPause = (since, time.GetUtcNow());
                    this._since = null;
                }

                this.Signal();
            }

            return this.Read().State;
        }
        finally
        {
            this._files.Release();
        }
    }

    /// <summary>
    /// Tells whether the broadcast was paused at a moment that has passed, by the present pause or the last one of this process: a block that
    /// ended in a pause can get its record just after it. A moment still to come is in no pause.
    /// </summary>
    /// <param name="instant">The moment, such as the end of a block.</param>
    /// <returns>True when the pause had begun before it and had not ended.</returns>
    public bool WasPausedAt(DateTimeOffset instant)
    {
        lock (this._lock)
        {
            return (this._since is { } since ? (since, time.GetUtcNow()) : this._lastPause) is (var from, var until) && from < instant && instant <= until;
        }
    }

    /// <summary>
    /// Starts a development run: with a timetable only in a pause without work that still runs, and never beside another run. The plan is
    /// made only when the run can start, and the run is on disk before it is on.
    /// </summary>
    /// <param name="plan">Makes the run; no other run starts meanwhile, so the ids that it gives are free.</param>
    /// <param name="cancellationToken">The request token; it ends only the wait before the plan.</param>
    /// <returns>The run; null, with nothing changed, when it cannot start.</returns>
    /// <exception cref="IOException">The file cannot be written; no run is on.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public async Task<DevelopmentRun?> TryStartRunAsync(Func<Task<DevelopmentRun>> plan, CancellationToken cancellationToken)
    {
        await this._files.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Nothing can begin after this look: a resume waits for this call, and an empty timetable has no work of the broadcast.
            lock (this._lock)
            {
                if (this._run is not null || this._work.Count > 0 || (this._since is null && !timetable.IsEmpty))
                {
                    return null;
                }
            }

            DevelopmentRun run = await plan().ConfigureAwait(false);
            await AtomicFile.WriteJsonAsync(paths.DevelopmentRun, run, CancellationToken.None).ConfigureAwait(false);
            this.SetRun(run);
            return run;
        }
        finally
        {
            this._files.Release();
        }
    }

    /// <summary>
    /// Ends a block of the development run that is on; the last one ends the run and removes its file. The id of another block, or of one that
    /// has ended, changes nothing.
    /// </summary>
    /// <param name="id">The id of the block.</param>
    public void EndRunBlock(string id)
    {
        bool isLast;
        lock (this._lock)
        {
            if (!this._runBlocks.Any(b => b.Id == id) || !this._endedRunBlocks.Add(id))
            {
                return;
            }

            isLast = this._endedRunBlocks.Count == this._runBlocks.Length;
        }

        if (isLast)
        {
            try
            {
                File.Delete(paths.DevelopmentRun);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The next start of the host finds each of its blocks ended and tries again.
                logger.LogWarning("The file of the development run was not removed ({Failure}).", ex.GetType().Name);
            }

            lock (this._lock)
            {
                this._run = null;
                this._runBlocks = [];
                this._endedRunBlocks.Clear();
            }
        }

        this.Signal();
    }

    /// <summary>Tells everyone who waits for <see cref="Changed"/> to look again.</summary>
    public void Signal()
    {
        TaskCompletionSource changed;
        lock (this._lock)
        {
            changed = this._changed;
            this._changed = NewChange();
        }

        changed.SetResult();
    }

    /// <summary>Waits for a change, at most until an instant; one in the past returns at once.</summary>
    /// <param name="changed">The task of <see cref="Changed"/>, taken before the look at the state.</param>
    /// <param name="until">The instant.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes at the change or at the instant.</returns>
    public async Task WaitAsync(Task changed, DateTimeOffset until, CancellationToken cancellationToken)
    {
        TimeSpan left = until - time.GetUtcNow();
        if (left > TimeSpan.Zero)
        {
            // A timer counts whole milliseconds and drops the rest, so without the rounding this wait would end before the instant.
            TimeSpan whole = TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds));
            await changed.WaitAsync(whole, time, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._files.Dispose();

    private static TaskCompletionSource NewChange() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Puts a run on. Only its last block is the last one of its day, so the run has one sign-off.</summary>
    private void SetRun(DevelopmentRun run)
    {
        string[] shows = [.. feeds.Value.Feeds.Where(f => f.Kind == ShowKind.Lasting).Select(f => f.Id)];
        Block[] blocks =
        [
            .. run.Blocks.Select(b => new Block(
                b.Id,
                ProgrammeIds.DateOf(b.Id)!.Value,
                b.StartAt,
                b.EndAt,
                News: true,
                Pairs: true,
                shows,
                Repeats: null,
                Last: b == run.Blocks[^1])),
        ];
        lock (this._lock)
        {
            this._run = run;
            this._runBlocks = blocks;
        }
    }
}
