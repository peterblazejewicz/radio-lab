// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Runs preparations through the programme workflow and maps their outcome: written puts the
/// programme id on the playout channel; skipped, an error event or no output is recorded as
/// one programme-level as-run record; a run past its backstop is <c>preparation_timeout</c>; a run cancelled by the host stop records
/// nothing. Every run writes checkpoints, and a scheduled run that an earlier process began goes on from the newest one; the runner
/// deletes them once no start can use them. A caller holds the programme gate for each scheduled or development run; the runner releases
/// it unless the run wrote a running order, which playout then releases when it ends the programme. As a hosted service its start deletes
/// the checkpoints left over and its stop waits for a development run.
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

    private readonly Func<bool, Microsoft.Agents.AI.Workflows.Workflow> _buildWorkflow;
    private readonly AsRunLog _asRun;
    private readonly AsRunIndex _index;
    private readonly RunningOrderStore _orders;
    private readonly PreparationCounter _counter;
    private readonly CheckpointStore _checkpoints;
    private readonly CheckpointManager _checkpointManager;
    private readonly StateRootPaths _paths;
    private readonly ProgrammeGate _gate;
    private readonly ProgrammeClock _clock;
    private readonly SpeechReadiness _readiness;
    private readonly NewsroomStatus _newsroom;
    private readonly PlayoutService _playout;
    private readonly ProgrammeSettings _settings;
    private readonly TimeProvider _time;
    private readonly CancellationToken _stopping;
    private readonly ILogger<PreparationRunner> _logger;
    private Task _development = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="PreparationRunner"/> class.</summary>
    /// <param name="buildWorkflow">Builds the programme workflow of one run; its argument says whether the run is a resumed one.</param>
    /// <param name="asRun">The as-run log service.</param>
    /// <param name="index">The index of the as-run log.</param>
    /// <param name="orders">The running-order store.</param>
    /// <param name="counter">The preparation counter.</param>
    /// <param name="checkpoints">The checkpoint store of every run.</param>
    /// <param name="paths">The state-root layout.</param>
    /// <param name="gate">The programme gate.</param>
    /// <param name="clock">The programme clock.</param>
    /// <param name="readiness">The speech readiness check.</param>
    /// <param name="newsroom">The status of the newsroom, which every run resets.</param>
    /// <param name="playout">The playout service; this runner is the only producer of its channel.</param>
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
        StateRootPaths paths,
        ProgrammeGate gate,
        ProgrammeClock clock,
        SpeechReadiness readiness,
        NewsroomStatus newsroom,
        PlayoutService playout,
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
        this._paths = paths;
        this._gate = gate;
        this._clock = clock;
        this._readiness = readiness;
        this._newsroom = newsroom;
        this._playout = playout;
        this._settings = settings.Value;
        this._time = time;
        this._stopping = lifetime.ApplicationStopping;
        this._logger = logger;
    }

    /// <summary>
    /// Deletes the checkpoints that no start can use again: all but those of the scheduled programme of the present and of the next local
    /// day, for which a slot shortly after midnight is prepared the day before, while that programme has no running order, no
    /// programme-level record and a start left. A failure is logged; the host starts.
    /// </summary>
    /// <param name="cancellationToken">The start-up token.</param>
    /// <returns>A task that completes when the folders are deleted.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(this._paths.Checkpoints))
        {
            return;
        }

        try
        {
            DateOnly today = this._clock.LocalDay(this._time.GetUtcNow());
            string[] scheduled = [this._clock.Day(today).ProgrammeId, this._clock.Day(today.AddDays(1)).ProgrammeId];
            HashSet<string> done = [.. this._orders.ProgrammeIds(), .. this._index.TerminalProgrammes().Keys];
            foreach (string folder in Directory.GetDirectories(this._paths.Checkpoints))
            {
                string id = Path.GetFileName(folder);
                if (!scheduled.Contains(id)
                    || done.Contains(id)
                    || await this._counter.ReadAsync(id, cancellationToken).ConfigureAwait(false) >= PreparationCounter.MaxStarts)
                {
                    this.DeleteCheckpoints(id);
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
    /// The scheduled preparation of a local day; the caller holds the programme gate. The first check that applies decides: a day with a
    /// running order or a programme-level record starts nothing; a slot too late for the minimum length records <c>missed_slot</c>; a
    /// counter at <see cref="PreparationCounter.MaxStarts"/> records <c>preparation_failed</c>; a counted start whose newest usable
    /// checkpoint is that of a finished run records <c>workflow_failed</c>. Else the start is counted and one run starts: the first one
    /// from the beginning, each later one from the newest usable checkpoint, or from the beginning when there is none.
    /// </summary>
    /// <param name="localDay">The local on-air day.</param>
    /// <param name="cancellationToken">The scheduler's token.</param>
    /// <returns>A task that completes when the run has ended.</returns>
    public Task PrepareScheduledAsync(DateOnly localDay, CancellationToken cancellationToken)
    {
        ProgrammeDay day = this._clock.Day(localDay);
        return this.PrepareAsync(day.ProgrammeId, day.StartAt, () => this.PrepareDayAsync(day, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Starts a development run of the on-air day; the caller holds the programme gate and hands it
    /// to this call. The id is the day's id with the next
    /// sequence number; <c>start_at</c> is now and <c>hard_out_at</c> the day's. A slot too late for the minimum length records
    /// <c>missed_slot</c> under the development id; else the run goes on in the background, cancelled by the host stop.
    /// </summary>
    /// <param name="day">The current on-air day.</param>
    /// <param name="feedId">The feed id of the one show that the run may play; null when the turn of the shows decides.</param>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The development id.</returns>
    public async Task<string> StartDevelopmentAsync(ProgrammeDay day, string? feedId, CancellationToken cancellationToken)
    {
        bool handedOver = false;
        try
        {
            int sequence = 1 + this._orders.ProgrammeIds().Concat(this._index.ProgrammeIds())
                .Select(id => ProgrammeIds.SequenceOf(id, day.ProgrammeId) ?? 0)
                .DefaultIfEmpty(0)
                .Max();
            string id = ProgrammeIds.Development(day.ProgrammeId, sequence);
            DateTimeOffset now = this._time.GetUtcNow();
            if (this.MissesSlot(day))
            {
                await this._asRun.RecordProgrammeSkipAsync(id, now, AsRunReason.MissedSlot, cancellationToken).ConfigureAwait(false);
                this.DeleteCheckpoints(id);
                return id;
            }

            this._development = Task.Run(() => this.RunDevelopmentAsync(id, now, day.HardOutAt, feedId), CancellationToken.None);
            handedOver = true;
            return id;
        }
        finally
        {
            // The background run owns the gate once started; every other end releases it here.
            if (!handedOver)
            {
                this._gate.Release();
            }
        }
    }

    /// <summary>
    /// Runs the workflow for one programme under its backstop: inside the run's activity and log scope and under the backstop, the speech
    /// readiness check sets <see cref="PrepareProgramme.SpeechReady"/> of the start message, then the workflow runs.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="startAt">The programme start.</param>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="cancellationToken">The caller's token; it and the host stopping token cancel the run without a record.</param>
    /// <returns>The outcome; a skip has been recorded through the as-run log.</returns>
    /// <exception cref="OperationCanceledException">The host stops or the caller cancelled.</exception>
    public Task<ProgrammeOutcome> RunAsync(string programmeId, DateTimeOffset startAt, DateTimeOffset hardOutAt, CancellationToken cancellationToken) =>
        this.RunAsync(programmeId, startAt, hardOutAt, feedId: null, resumed: false, checkpoint: null, cancellationToken);

    /// <summary>The one run path; only how the run is opened depends on <paramref name="resumed"/> and <paramref name="checkpoint"/>.</summary>
    private async Task<ProgrammeOutcome> RunAsync(
        string programmeId,
        DateTimeOffset startAt,
        DateTimeOffset hardOutAt,
        string? feedId,
        bool resumed,
        StoredCheckpoint? checkpoint,
        CancellationToken cancellationToken)
    {
        using Activity? activity = DirectorApp.Source.StartActivity(ActivityName);
        activity?.SetTag(ProgrammeIdKey, programmeId);
        using IDisposable? scope = this._logger.BeginScope(new Dictionary<string, object> { [ProgrammeIdKey] = programmeId });
        this._gate.Hold(programmeId, ProgrammePhase.Preparing);
        this._newsroom.Reset();

        // The backstop is set on every start; the stop token joins the caller's token and the host stop.
        using CancellationTokenSource backstop = new(this._settings.PreparationLead, this._time);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this._stopping);
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, backstop.Token);

        ProgrammeOutcome? outcome = null;
        bool failed = false;
        try
        {
            // Opened inside the run's activity; the disposal waits for the end of the run.
            StreamingRun run = await this.OpenAsync(programmeId, startAt, hardOutAt, feedId, resumed, checkpoint, end.Token).ConfigureAwait(false);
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
            await this._asRun.RecordProgrammeSkipAsync(programmeId, startAt, reason, cancellationToken).ConfigureAwait(false);
            outcome = ProgrammeOutcome.Skipped(programmeId, reason);
        }
        else if (outcome.Status == ProgrammeStatus.Written)
        {
            // Set before the hand-over, so playout's own phases come after it.
            this._gate.Hold(programmeId, ProgrammePhase.WaitingToAir);
            this._playout.Enqueue(programmeId);
        }

        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Preparation ended: {Status}, reason {Reason}.", outcome.Status, outcome.Reason);
        }

        return outcome;
    }

    /// <summary>The <c>missed_slot</c> rule: now + lead later than <c>hard_out_at</c> − <c>MinimumLength</c>.</summary>
    private bool MissesSlot(ProgrammeDay day) =>
        this._time.GetUtcNow() + this._settings.PreparationLead > day.HardOutAt - this._settings.MinimumLength;

    /// <summary>
    /// One preparation under the programme gate, which the caller holds: an exception while the host and the caller go on ends the
    /// programme with <c>workflow_failed</c>. A programme that has its running order or its record needs no checkpoint any more; a host
    /// stop keeps them for the next start. A written programme keeps the gate until playout ends it; any other end releases it, after the
    /// record, so that a mute of the programme finds it ended.
    /// </summary>
    /// <exception cref="Exception">The record of the failure cannot be written either.</exception>
    private async Task PrepareAsync(string programmeId, DateTimeOffset startAt, Func<Task<ProgrammeOutcome?>> prepare, CancellationToken cancellationToken)
    {
        ProgrammeOutcome? outcome = null;
        try
        {
            outcome = await prepare().ConfigureAwait(false);
            this.DeleteCheckpoints(programmeId);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && !this._stopping.IsCancellationRequested)
        {
            this._logger.LogError(ex, "Preparation of {ProgrammeId} failed.", programmeId);

            // The release gives its notice only for a gate with a holder, and the failure can come before the run took it.
            this._gate.Hold(programmeId, ProgrammePhase.Preparing);
            await this._asRun.RecordProgrammeSkipAsync(programmeId, startAt, AsRunReason.WorkflowFailed, cancellationToken).ConfigureAwait(false);
            this.DeleteCheckpoints(programmeId);
        }
        finally
        {
            if (outcome?.Status != ProgrammeStatus.Written)
            {
                this._gate.Release();
            }
        }
    }

    /// <summary>The checks of a scheduled day, in the order in which they decide, and its run.</summary>
    /// <returns>The outcome; null when the programme had ended or had its running order before.</returns>
    private async Task<ProgrammeOutcome?> PrepareDayAsync(ProgrammeDay day, CancellationToken cancellationToken)
    {
        if (this._orders.ProgrammeIds().Contains(day.ProgrammeId))
        {
            this.LogNotResumed(day.ProgrammeId, RunningOrderExists);
            return null;
        }

        if (this._index.TerminalProgrammes().ContainsKey(day.ProgrammeId))
        {
            this.LogNotResumed(day.ProgrammeId, ProgrammeEnded);
            return null;
        }

        if (this.MissesSlot(day))
        {
            return await this.RefuseAsync(day, AsRunReason.MissedSlot, cancellationToken).ConfigureAwait(false);
        }

        int starts = await this._counter.ReadAsync(day.ProgrammeId, cancellationToken).ConfigureAwait(false);
        if (starts >= PreparationCounter.MaxStarts)
        {
            return await this.RefuseAsync(day, AsRunReason.PreparationFailed, cancellationToken).ConfigureAwait(false);
        }

        bool resumed = starts > 0;
        StoredCheckpoint? checkpoint = resumed ? await this.ReadUsableCheckpointAsync(day.ProgrammeId, cancellationToken).ConfigureAwait(false) : null;
        if (checkpoint is { Finished: true })
        {
            // The run ended without a running order or a record. A resume of it would wait for a message that never comes.
            return await this.RefuseAsync(day, AsRunReason.WorkflowFailed, cancellationToken).ConfigureAwait(false);
        }

        // Counted before the run opens, so that a kill at any later moment has used this start.
        await this._counter.WriteAsync(day.ProgrammeId, starts + 1, cancellationToken).ConfigureAwait(false);
        return await this.RunAsync(day.ProgrammeId, day.StartAt, day.HardOutAt, feedId: null, resumed, checkpoint, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends a scheduled day without a run: records the skip with its reason.</summary>
    private async Task<ProgrammeOutcome> RefuseAsync(ProgrammeDay day, AsRunReason reason, CancellationToken cancellationToken)
    {
        // The release gives its notice only for a gate with a holder, and that notice ends a mute of the programme.
        this._gate.Hold(day.ProgrammeId, ProgrammePhase.Preparing);
        this.LogNotResumed(day.ProgrammeId, RecordJson.NameOf(reason));
        await this._asRun.RecordProgrammeSkipAsync(day.ProgrammeId, day.StartAt, reason, cancellationToken).ConfigureAwait(false);
        return ProgrammeOutcome.Skipped(day.ProgrammeId, reason);
    }

    /// <summary>Reads the newest checkpoint; null when there is none, when it cannot be read or when another build wrote it.</summary>
    private async Task<StoredCheckpoint?> ReadUsableCheckpointAsync(string programmeId, CancellationToken cancellationToken)
    {
        try
        {
            StoredCheckpoint? newest = await this._checkpoints.ReadNewestAsync(programmeId, cancellationToken).ConfigureAwait(false);
            if (newest?.Build == BuildStamp.Current)
            {
                return newest;
            }

            this.LogNotResumed(programmeId, newest is null ? NoCheckpoint : OtherBuild);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this.LogNotResumed(programmeId, CheckpointDamaged, ex);
            return null;
        }
    }

    /// <summary>
    /// Opens the run: from the checkpoint when there is one, with the start message that the checkpoint holds; else, and when the
    /// workflow package refuses the checkpoint, from the beginning with a new readiness check of the speech host.
    /// </summary>
    private async Task<StreamingRun> OpenAsync(
        string programmeId,
        DateTimeOffset startAt,
        DateTimeOffset hardOutAt,
        string? feedId,
        bool resumed,
        StoredCheckpoint? checkpoint,
        CancellationToken cancellationToken)
    {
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

        // What an earlier run left is of no use to this one.
        this.DeleteCheckpoints(programmeId);
        bool ready = await this._readiness.IsReadyAsync(cancellationToken).ConfigureAwait(false);
        if (!ready)
        {
            // The whole run makes no call then, so no call reports the failure.
            this._newsroom.Fail(PersonaId.Voice);
        }

        PrepareProgramme start = new(programmeId, startAt, hardOutAt, ready, feedId);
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
    /// Deletes the checkpoints of a programme. A failure is logged and does not end the preparation: the next start of the host tries
    /// again, and a run numbers its own checkpoints after those that stay.
    /// </summary>
    private void DeleteCheckpoints(string programmeId)
    {
        string folder = this._paths.ProgrammeCheckpoints(programmeId);
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning("Checkpoints of {ProgrammeId} not deleted ({Failure}).", programmeId, ex.GetType().Name);
        }
    }

    /// <summary>The background part of a development run; every failure is contained and logged.</summary>
    private async Task RunDevelopmentAsync(string programmeId, DateTimeOffset startAt, DateTimeOffset hardOutAt, string? feedId)
    {
        try
        {
            await this.PrepareAsync(
                programmeId,
                startAt,
                async () => await this.RunAsync(programmeId, startAt, hardOutAt, feedId, resumed: false, checkpoint: null, this._stopping).ConfigureAwait(false),
                this._stopping).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (this._stopping.IsCancellationRequested)
        {
            if (this._logger.IsEnabled(LogLevel.Information))
            {
                this._logger.LogInformation("Development run {ProgrammeId} cancelled by the host stop.", programmeId);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Development run {ProgrammeId} failed.", programmeId);
        }
    }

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
