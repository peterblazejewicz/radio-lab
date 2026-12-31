// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Storage;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Runs preparations through the programme workflow and maps their outcome: a written running order is left to playout, which looks for
/// it at the signal that ends each preparation; skipped, an error event or no output is recorded as one programme-level as-run record; a run
/// past its backstop is <c>preparation_timeout</c>; a run cancelled by the host stop records nothing. For a block that has no running order
/// it is the only writer of the record that says why. Runs of different programmes can overlap, each with its own workflow, checkpoints,
/// backstop and activity; a programme that is in preparation is not started again. Every run writes checkpoints, and a run of a block that
/// an earlier process began goes on from the newest one; the runner deletes them once no start can use them. It also prepares the blocks of a
/// development run, two at once, and ends each one in the broadcast control that has no running order, whose end playout reports. As a
/// hosted service its start deletes the checkpoints left over and goes on with the run of the earlier process, and its stop waits for it.
/// </summary>
internal sealed class PreparationRunner : IHostedService
{
    /// <summary>The name of the activity around one preparation run.</summary>
    public const string ActivityName = "prepare_programme";

    /// <summary>The tag and log scope key of the programme id.</summary>
    public const string ProgrammeIdKey = "programme_id";

    // Why a start does not go on with an earlier run and leaves no record of its own; the other reasons are those of the as-run log.
    private const string RunningOrderExists = "running_order_exists";
    private const string ProgrammeEnded = "programme_ended";
    private const string NoCheckpoint = "no_checkpoint";
    private const string CheckpointDamaged = "checkpoint_damaged";
    private const string OtherBuild = "other_build";
    private const string NoChoices = "no_choices";
    private const string BlockChanged = "block_changed";

    private readonly Func<bool, Microsoft.Agents.AI.Workflows.Workflow> _buildWorkflow;
    private readonly AsRunLog _asRun;
    private readonly AsRunIndex _index;
    private readonly RunningOrderStore _orders;
    private readonly PreparationCounter _counter;
    private readonly CheckpointStore _checkpoints;
    private readonly CheckpointManager _checkpointManager;
    private readonly Reservations _reservations;
    private readonly StateRootPaths _paths;
    private readonly BroadcastControl _control;
    private readonly ProgrammeClock _clock;
    private readonly Timetable _timetable;
    private readonly SpeechReadiness _readiness;
    private readonly NewsroomStatus _newsroom;
    private readonly ProgrammeSettings _settings;
    private readonly TimeProvider _time;
    private readonly CancellationToken _stopping;
    private readonly ILogger<PreparationRunner> _logger;
    private readonly Lock _lock = new();

    /// <summary>The ids of the programmes in preparation. The workflow package does not refuse a second run of a session id.</summary>
    private readonly HashSet<string> _running = [];
    private Task _development = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="PreparationRunner"/> class.</summary>
    /// <param name="buildWorkflow">Builds the programme workflow of one run; its argument says whether the run is a resumed one.</param>
    /// <param name="asRun">The as-run log service.</param>
    /// <param name="index">The index of the as-run log.</param>
    /// <param name="orders">The running-order store.</param>
    /// <param name="counter">The preparation counter.</param>
    /// <param name="checkpoints">The checkpoint store of every run.</param>
    /// <param name="reservations">What the programmes hold: a preparation claims from its start, and one that ends with nothing to air frees it.</param>
    /// <param name="paths">The state-root layout.</param>
    /// <param name="control">What may go on air: the development run, the last pause, and the signal at the end of each preparation.</param>
    /// <param name="clock">The programme clock.</param>
    /// <param name="timetable">The blocks of a day, for which a start of the host keeps the checkpoints.</param>
    /// <param name="readiness">The speech readiness check.</param>
    /// <param name="newsroom">The status of the newsroom, which a run resets when no other one is active.</param>
    /// <param name="settings">The programme settings.</param>
    /// <param name="time">The clock of the backstop.</param>
    /// <param name="lifetime">The host lifetime; its stopping token cancels every run.</param>
    /// <param name="logger">The logger.</param>
    public PreparationRunner(
        Func<bool, Microsoft.Agents.AI.Workflows.Workflow> buildWorkflow,
        AsRunLog asRun,
        AsRunIndex index,
        RunningOrderStore orders,
        PreparationCounter counter,
        CheckpointStore checkpoints,
        Reservations reservations,
        StateRootPaths paths,
        BroadcastControl control,
        ProgrammeClock clock,
        Timetable timetable,
        SpeechReadiness readiness,
        NewsroomStatus newsroom,
        IOptions<ProgrammeSettings> settings,
        TimeProvider time,
        IHostApplicationLifetime lifetime,
        ILogger<PreparationRunner> logger)
    {
        this._buildWorkflow = buildWorkflow;
        this._asRun = asRun;
        this._index = index;
        this._orders = orders;
        this._counter = counter;
        this._checkpoints = checkpoints;
        this._checkpointManager = CheckpointManager.CreateJson(checkpoints);
        this._reservations = reservations;
        this._paths = paths;
        this._control = control;
        this._clock = clock;
        this._timetable = timetable;
        this._readiness = readiness;
        this._newsroom = newsroom;
        this._settings = settings.Value;
        this._time = time;
        this._stopping = lifetime.ApplicationStopping;
        this._logger = logger;
    }

    /// <summary>
    /// Deletes the checkpoints that no start can use again, then goes on with the preparations of the development run that is on.
    /// </summary>
    /// <param name="cancellationToken">The start-up token.</param>
    /// <returns>A task that completes when the folders are deleted.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.DeleteOldCheckpointsAsync(cancellationToken).ConfigureAwait(false);
        if (this._control.DevelopmentRun is { } run)
        {
            this._development = this.PrepareRunAsync(run.FeedId);
        }
    }

    /// <summary>
    /// Deletes all checkpoints but those of the development run that is on and of the blocks of the present and of the next local day, whose
    /// first one can be prepared the day before, while the block has not passed, has no running order, no programme-level record and a start
    /// left, is the same as when its preparation began, and has a newest checkpoint of this build. What the run of a deleted folder had chosen
    /// is free, because the choices are read after this. A failure is logged; the host starts.
    /// </summary>
    private async Task DeleteOldCheckpointsAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(this._paths.Checkpoints))
        {
            return;
        }

        try
        {
            DateTimeOffset now = this._time.GetUtcNow();
            Block[] blocks = [.. this._timetable.BlocksFrom(now), .. this._control.RunBlocks.Where(b => b.End > now)];
            HashSet<string> done = [.. this._orders.ProgrammeIds(), .. this._index.TerminalProgrammes().Keys];
            foreach (string folder in Directory.GetDirectories(this._paths.Checkpoints))
            {
                string id = Path.GetFileName(folder);
                try
                {
                    if (blocks.FirstOrDefault(b => b.Id == id) is not { } block
                        || done.Contains(id)
                        || await this._counter.ReadAsync(id, cancellationToken).ConfigureAwait(false) >= PreparationCounter.MaxStarts
                        || await this.IsOutdatedAsync(block, cancellationToken).ConfigureAwait(false))
                    {
                        this.DeleteCheckpoints(id);
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    this._logger.LogWarning("Deletion of the old checkpoints failed for {ProgrammeId} ({Failure}).", id, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Deletion of the old checkpoints failed ({Failure}).", ex.GetType().Name);
        }
    }

    /// <summary>Waits for the development run, if any; the host stopping token has already cancelled it.</summary>
    /// <param name="cancellationToken">The shutdown timeout token.</param>
    /// <returns>A task that completes when the run's task has ended.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => this._development.WaitAsync(cancellationToken);

    /// <summary>
    /// Whether a preparation runs: from its first check until it has nothing left to do with the running order of its block. For a block that
    /// had its running order before, none runs.
    /// </summary>
    /// <param name="programmeId">The id of the block, or of a development run.</param>
    /// <returns>True while it runs.</returns>
    public bool IsPreparing(string programmeId)
    {
        lock (this._lock)
        {
            return this._running.Contains(programmeId);
        }
    }

    /// <summary>
    /// The preparation of a block, also while that of another block runs. The first check that applies decides: a block that is in
    /// preparation, or that has a running order or a programme-level record, starts nothing; a start too late for the minimum length, for
    /// the first one with the whole lead before it, records <c>paused</c> when the broadcast was paused at the end of the block or when its
    /// preparation was due, and <c>missed_slot</c> else; a block of a development run records <c>missed_slot</c> only when it has passed; a counter at <see cref="PreparationCounter.MaxStarts"/>
    /// records <c>preparation_failed</c>; a counted start whose newest usable checkpoint is that of a finished run records <c>workflow_failed</c>.
    /// Else the start is counted and one run starts: the first one from the beginning, each later one from the newest usable checkpoint, or
    /// from the beginning when there is none.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="cancellationToken">The scheduler's token.</param>
    /// <returns>A task that completes when the run has ended.</returns>
    public Task PrepareAsync(Block block, CancellationToken cancellationToken) => this.PrepareAsync(block, feedId: null, cancellationToken);

    /// <summary>
    /// Starts a development run of blocks of one length, the first one from the request on; each has news, sentence pairs and every lasting
    /// show. Their ids are that of the day with the next sequence numbers. The preparations go on in the background, the first two at once,
    /// each at most until the end of its block; the host stop cancels them, and the next start goes on with them.
    /// </summary>
    /// <param name="requestedAt">The time of the request, in the on-air hours; the run ends inside them.</param>
    /// <param name="blocks">How many blocks the run has.</param>
    /// <param name="length">The length of each block.</param>
    /// <param name="feedId">The feed id of the one show that the run may play; null when the turn of the shows decides.</param>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The run; null, with nothing started, while the broadcast control does not let one start.</returns>
    public async Task<DevelopmentRun?> StartDevelopmentAsync(DateTimeOffset requestedAt, int blocks, TimeSpan length, string? feedId, CancellationToken cancellationToken)
    {
        DevelopmentRun? run = await this._control.TryStartRunAsync(PlanAsync, cancellationToken).ConfigureAwait(false);
        if (run is not null)
        {
            this._development = this.PrepareRunAsync(feedId);
        }

        return run;

        async Task<DevelopmentRun> PlanAsync()
        {
            string dayId = ProgrammeIds.Day(this._clock.LocalDay(requestedAt));
            int last = this._orders.ProgrammeIds().Concat(this._index.ProgrammeIds())
                .Select(id => ProgrammeIds.SequenceOf(id, dayId) ?? 0)
                .DefaultIfEmpty(0)
                .Max();
            RunBlock[] planned =
            [
                .. Enumerable.Range(0, blocks).Select(i => new RunBlock(ProgrammeIds.Development(dayId, last + 1 + i), requestedAt + (i * length), requestedAt + ((i + 1) * length))),
            ];
            foreach (RunBlock block in planned)
            {
                // An earlier run that left neither an order nor a record of its block had the same id; its starts do not count here.
                await this._counter.WriteAsync(block.Id, 0, cancellationToken).ConfigureAwait(false);
            }

            return new DevelopmentRun(requestedAt, (int)length.TotalMinutes, feedId, planned);
        }
    }

    /// <summary>
    /// Runs the workflow for one block with the lead as its backstop: inside the run's activity and log scope and under the backstop, the
    /// speech readiness check sets <see cref="PrepareProgramme.SpeechReady"/> of the start message, then the workflow runs.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="cancellationToken">The caller's token; it and the host stopping token cancel the run without a record.</param>
    /// <returns>The outcome; a skip has been recorded through the as-run log.</returns>
    /// <exception cref="OperationCanceledException">The host stops or the caller cancelled.</exception>
    public Task<ProgrammeOutcome> RunAsync(Block block, CancellationToken cancellationToken) =>
        this.RunAsync(block, feedId: null, this._settings.PreparationLead, resumed: false, checkpoint: null, cancellationToken);

    /// <summary>The one run path; only how the run is opened depends on <paramref name="resumed"/> and <paramref name="checkpoint"/>.</summary>
    private async Task<ProgrammeOutcome> RunAsync(Block block, string? feedId, TimeSpan limit, bool resumed, StoredCheckpoint? checkpoint, CancellationToken cancellationToken)
    {
        string programmeId = block.Id;
        using Activity? activity = DirectorApp.Source.StartActivity(ActivityName);
        activity?.SetTag(ProgrammeIdKey, programmeId);
        using IDisposable? scope = this._logger.BeginScope(new Dictionary<string, object> { [ProgrammeIdKey] = programmeId });
        lock (this._lock)
        {
            // The states show the work of every active run, so a reset beside another one would wipe what that one has done.
            if (this._running.Count <= 1)
            {
                this._newsroom.Reset();
            }
        }

        // The backstop is set on every start; the stop token joins the caller's token and the host stop.
        using CancellationTokenSource backstop = new(limit, this._time);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this._stopping);
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, backstop.Token);

        ProgrammeOutcome? outcome = null;
        bool failed = false;
        try
        {
            // Opened inside the run's activity; the disposal waits for the end of the run.
            StreamingRun run = await this.OpenAsync(block, feedId, resumed, checkpoint, end.Token).ConfigureAwait(false);
            await using (run.ConfigureAwait(false))
            {
                // Executors see only the run-loop token, which CancelRunAsync cancels; it is started, not awaited.
                using CancellationTokenRegistration cancel = end.Token.Register(() => _ = Task.Run(() => this.CancelQuietlyAsync(run)));
                await foreach (WorkflowEvent evt in run.WatchStreamAsync(end.Token).ConfigureAwait(false))
                {
                    switch (evt)
                    {
                        case WorkflowOutputEvent output when output.Is(out ProgrammeOutcome? result):
                            outcome = result;
                            break;
                        case WorkflowErrorEvent or ExecutorFailedEvent:
                            failed = true;
                            this._logger.LogError("Preparation run event {Event}.", evt.GetType().Name);
                            break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (end.IsCancellationRequested)
        {
            // The backstop or the stop ended the opening or the run; the outcome is decided below.
        }

        // The host stop records nothing: the restart rule decides the next start.
        stop.Token.ThrowIfCancellationRequested();

        if (backstop.IsCancellationRequested && outcome?.Status != ProgrammeStatus.Written)
        {
            // Only one programme-level record: an executor's own skip after the cancellation is not recorded.
            outcome = ProgrammeOutcome.Skipped(programmeId, AsRunReason.PreparationTimeout);
        }
        else if (failed || outcome is null)
        {
            outcome = ProgrammeOutcome.Skipped(programmeId, AsRunReason.WorkflowFailed);
        }

        if (outcome is { Status: ProgrammeStatus.Skipped, Reason: { } reason })
        {
            await this._asRun.RecordProgrammeSkipAsync(programmeId, block.PlannedStart, reason, cancellationToken).ConfigureAwait(false);
            outcome = ProgrammeOutcome.Skipped(programmeId, reason);
        }

        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Preparation ended: {Status}, reason {Reason}.", outcome.Status, outcome.Reason);
        }

        return outcome;
    }

    /// <summary>
    /// One preparation of a programme that is not in preparation yet: an exception while the host and the caller go on ends the
    /// programme with <c>workflow_failed</c>. A programme that has its running order or its record needs no checkpoint any more; a host
    /// stop keeps them for the next start. One that ends without anything to air frees what it chose.
    /// </summary>
    /// <exception cref="Exception">The record of the failure cannot be written either.</exception>
    private async Task PrepareAsync(Block block, string? feedId, CancellationToken cancellationToken)
    {
        string programmeId = block.Id;
        try
        {
            if (!this.IsPreparing(programmeId) && this._orders.ProgrammeIds().Contains(programmeId))
            {
                // Before the block counts as in preparation: after a restart playout would take the block on air for a late one.
                this.LogNotResumed(programmeId, RunningOrderExists);
                this.DeleteCheckpoints(programmeId);
                return;
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && !this._stopping.IsCancellationRequested)
        {
            try
            {
                await this.RecordFailureAsync(block, ex, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                this._control.Signal();
            }

            return;
        }

        lock (this._lock)
        {
            if (!this._running.Add(programmeId))
            {
                this._logger.LogWarning("Preparation of {ProgrammeId} not started: it runs already.", programmeId);
                return;
            }
        }

        try
        {
            ProgrammeOutcome? outcome = await this.PrepareBlockAsync(block, feedId, cancellationToken).ConfigureAwait(false);
            this.DeleteCheckpoints(programmeId);
            if (outcome?.Status == ProgrammeStatus.Skipped)
            {
                await this._reservations.ReleaseAsync(programmeId).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && !this._stopping.IsCancellationRequested)
        {
            await this.RecordFailureAsync(block, ex, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (this._lock)
            {
                this._running.Remove(programmeId);
            }

            // Only now: playout leaves a block alone while its preparation runs.
            this._control.Signal();
        }
    }

    /// <summary>Ends a programme whose preparation threw with <c>workflow_failed</c>.</summary>
    /// <exception cref="Exception">The record cannot be written.</exception>
    private async Task RecordFailureAsync(Block block, Exception failure, CancellationToken cancellationToken)
    {
        this._logger.LogError(failure, "Preparation of {ProgrammeId} failed.", block.Id);
        try
        {
            await this._asRun.RecordProgrammeSkipAsync(block.Id, block.PlannedStart, AsRunReason.WorkflowFailed, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Also without the record: else what the block chose stays held until the next start of the host.
            this.DeleteCheckpoints(block.Id);
            await this._reservations.ReleaseAsync(block.Id).ConfigureAwait(false);
        }
    }

    /// <summary>The checks of a block without a running order, in the order in which they decide, and its run.</summary>
    /// <returns>The outcome; null when the programme had ended before.</returns>
    private async Task<ProgrammeOutcome?> PrepareBlockAsync(Block block, string? feedId, CancellationToken cancellationToken)
    {
        if (this._index.TerminalProgrammes().ContainsKey(block.Id))
        {
            this.LogNotResumed(block.Id, ProgrammeEnded);
            return null;
        }

        int starts = await this._counter.ReadAsync(block.Id, cancellationToken).ConfigureAwait(false);
        bool isRun = ProgrammeIds.IsDevelopment(block.Id);

        // The first start of a block of the timetable needs the whole lead before the latest moment at which its running order is of use. A
        // later one has work behind it, and a development run is short, so those get the time that is left.
        DateTimeOffset latest = isRun ? block.End : block.End - this._settings.MinimumLength;
        TimeSpan left = latest - this._time.GetUtcNow();
        if (isRun || starts > 0 ? left <= TimeSpan.Zero : left < this._settings.PreparationLead)
        {
            // The pause kept the block off the air when it held it at its end, or held back its preparation.
            bool paused = !isRun && (this._control.WasPausedAt(block.End) || this._control.WasPausedAt(block.PlannedStart - this._settings.PreparationLead));
            AsRunReason reason = paused ? AsRunReason.Paused : AsRunReason.MissedSlot;
            return await this.RefuseAsync(block, reason, cancellationToken).ConfigureAwait(false);
        }

        if (starts >= PreparationCounter.MaxStarts)
        {
            return await this.RefuseAsync(block, AsRunReason.PreparationFailed, cancellationToken).ConfigureAwait(false);
        }

        bool resumed = starts > 0;
        StoredCheckpoint? checkpoint = resumed ? await this.ReadUsableCheckpointAsync(block, cancellationToken).ConfigureAwait(false) : null;
        if (checkpoint is { Finished: true })
        {
            // The run ended without a running order or a record. A resume of it would wait for a message that never comes.
            return await this.RefuseAsync(block, AsRunReason.WorkflowFailed, cancellationToken).ConfigureAwait(false);
        }

        // Counted before the run opens, so that a kill at any later moment has used this start.
        await this._counter.WriteAsync(block.Id, starts + 1, cancellationToken).ConfigureAwait(false);
        TimeSpan limit = isRun || left < this._settings.PreparationLead ? left : this._settings.PreparationLead;
        return await this.RunAsync(block, feedId, limit, resumed, checkpoint, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends a block without a run: records the skip with its reason.</summary>
    private async Task<ProgrammeOutcome> RefuseAsync(Block block, AsRunReason reason, CancellationToken cancellationToken)
    {
        this.LogNotResumed(block.Id, RecordJson.NameOf(reason));
        await this._asRun.RecordProgrammeSkipAsync(block.Id, block.PlannedStart, reason, cancellationToken).ConfigureAwait(false);
        return ProgrammeOutcome.Skipped(block.Id, reason);
    }

    /// <summary>
    /// Reads the newest checkpoint; null when there is none, when it cannot be read, when another build wrote it, when the choices of its
    /// run are lost, because that run would air content that nothing keeps from the other programmes, or when the block has changed since.
    /// </summary>
    private async Task<StoredCheckpoint?> ReadUsableCheckpointAsync(Block block, CancellationToken cancellationToken)
    {
        string programmeId = block.Id;
        try
        {
            StoredCheckpoint? newest = await this._checkpoints.ReadNewestAsync(programmeId, cancellationToken).ConfigureAwait(false);
            string? reason = newest is null ? NoCheckpoint
                : newest.Build != BuildStamp.Current ? OtherBuild
                : !await this._reservations.HasChoicesAsync(programmeId, cancellationToken).ConfigureAwait(false) ? NoChoices
                : await this.HasChangedAsync(block, cancellationToken).ConfigureAwait(false) ? BlockChanged
                : null;
            if (reason is null)
            {
                return newest;
            }

            this.LogNotResumed(programmeId, reason);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this.LogNotResumed(programmeId, CheckpointDamaged, ex);
            return null;
        }
    }

    /// <summary>
    /// Tells whether what an earlier process left of a block is of no use: the block has changed since, or another build wrote the newest
    /// checkpoint. A damaged file tells neither: it stays for the preparation, which counts the downloads of the earlier run.
    /// </summary>
    private async Task<bool> IsOutdatedAsync(Block block, CancellationToken cancellationToken)
    {
        try
        {
            return await this.HasChangedAsync(block, cancellationToken).ConfigureAwait(false)
                || await this._checkpoints.ReadNewestAsync(block.Id, cancellationToken).ConfigureAwait(false) is { } newest && newest.Build != BuildStamp.Current;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Tells whether the timetable gives a block another end, other parts, other shows or another repeat than when its preparation began.</summary>
    private async Task<bool> HasChangedAsync(Block block, CancellationToken cancellationToken) =>
        await AtomicFile.ReadJsonAsync<ChoiceFile>(this._paths.Choices(block.Id), cancellationToken).ConfigureAwait(false) is { Block: { } prepared }
        && !(prepared.EndAt == block.End
            && prepared.News == block.News
            && prepared.Pairs == block.Pairs
            && prepared.Shows.SequenceEqual(block.Shows)
            && prepared.Repeats == block.Repeats);

    /// <summary>
    /// Opens the run: from the checkpoint when there is one, with the start message that the checkpoint holds; else, and when the
    /// workflow package refuses the checkpoint, from the beginning with a new readiness check of the speech host.
    /// </summary>
    private async Task<StreamingRun> OpenAsync(Block block, string? feedId, bool resumed, StoredCheckpoint? checkpoint, CancellationToken cancellationToken)
    {
        string programmeId = block.Id;
        if (checkpoint is not null)
        {
            try
            {
                StreamingRun run = await InProcessExecution.ResumeStreamingAsync(this._buildWorkflow(resumed), checkpoint.Info, this._checkpointManager, cancellationToken).ConfigureAwait(false);
                if (this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation("Preparation of {ProgrammeId} resumed after step {Step}.", programmeId, checkpoint.Step);
                }

                return run;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // The failed resume keeps its workflow object, so the start below builds another one.
                this.LogNotResumed(programmeId, CheckpointDamaged, ex);
            }
        }

        // The checkpoints of an earlier run are of no use to this one; what that run chose and requested counts on.
        this.DeleteCheckpoints(programmeId, keepChoices: true);
        await this._reservations.StartAsync(block, cancellationToken).ConfigureAwait(false);
        bool ready = await this._readiness.IsReadyAsync(cancellationToken).ConfigureAwait(false);
        if (!ready)
        {
            // The whole run makes no call then, so no call reports the failure.
            this._newsroom.Fail(PersonaId.Voice);
        }

        PrepareProgramme start = new(block, ready, feedId);
        return await InProcessExecution.RunStreamingAsync(this._buildWorkflow(resumed), start, this._checkpointManager, programmeId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs why a start does not go on with the run of an earlier one. A failure is logged by its type only: its message can hold content
    /// of the checkpoint.
    /// </summary>
    private void LogNotResumed(string programmeId, string reason, Exception? failure = null)
    {
        if (failure is not null)
        {
            this._logger.LogWarning("Preparation of {ProgrammeId} not resumed: {Reason} ({Failure}).", programmeId, reason, failure.GetType().Name);
        }
        else if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Preparation of {ProgrammeId} not resumed: {Reason}.", programmeId, reason);
        }
    }

    /// <summary>
    /// Deletes the checkpoints of a programme: its folder, or all of it but the choice file. A failure is logged and does not end the
    /// preparation: the next start of the host tries again, and a run numbers its own checkpoints after those that stay.
    /// </summary>
    private void DeleteCheckpoints(string programmeId, bool keepChoices = false)
    {
        string folder = this._paths.ProgrammeCheckpoints(programmeId);
        try
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            if (!keepChoices)
            {
                Directory.Delete(folder, recursive: true);
                return;
            }

            foreach (string file in Directory.GetFiles(folder).Where(file => file != this._paths.Choices(programmeId)))
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning("Checkpoints of {ProgrammeId} not deleted ({Failure}).", programmeId, ex.GetType().Name);
        }
    }

    /// <summary>
    /// The preparations of the development run that is on, in the order of its blocks; every failure is contained and logged. A block with a
    /// running order stays on until playout ends it; any other one ends here. A block that the host stop cuts stays on for the next start. The
    /// blocks are read before this returns, and the work is on the thread pool.
    /// </summary>
    private Task PrepareRunAsync(string? feedId) =>
        Parallel.ForEachAsync(this._control.RunBlocks, new ParallelOptions { MaxDegreeOfParallelism = PreparationScheduler.Places }, async (block, _) =>
        {
            try
            {
                await this.PrepareAsync(block, feedId, this._stopping).ConfigureAwait(false);
                if (this._orders.ProgrammeIds().Contains(block.Id) && !this._index.TerminalProgrammes().ContainsKey(block.Id))
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (this._stopping.IsCancellationRequested)
            {
                if (this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation("Development run {ProgrammeId} cancelled by the host stop.", block.Id);
                }

                return;
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Development run {ProgrammeId} failed.", block.Id);
            }

            this._control.EndRunBlock(block.Id);
        });

    private async Task CancelQuietlyAsync(StreamingRun run)
    {
        try
        {
            await run.CancelRunAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogWarning("Cancel of the preparation run failed ({Failure}).", ex.GetType().Name);
        }
    }
}
