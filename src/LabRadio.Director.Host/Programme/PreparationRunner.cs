// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Runs preparations through the programme workflow and maps their outcome (FR-033, FR-035, FR-037, FR-045, FR-048; research.md R4,
/// R23): written puts the programme id on the playout channel (research.md R21); skipped, an error event or no output is recorded as
/// one programme-level as-run record; a run past its backstop is <c>preparation_timeout</c>; a run cancelled by the host stop records
/// nothing. A caller holds the programme gate for each scheduled or development run; the runner releases it unless the run wrote a
/// running order, which playout then releases when it ends the programme. As a hosted service its stop waits for a development run.
/// </summary>
internal sealed class PreparationRunner : IHostedService
{
    /// <summary>The name of the activity around one preparation run.</summary>
    public const string ActivityName = "prepare_programme";

    /// <summary>The tag and log scope key of the programme id.</summary>
    public const string ProgrammeIdKey = "programme_id";

    private readonly Microsoft.Agents.AI.Workflows.Workflow _workflow;
    private readonly AsRunLog _asRun;
    private readonly AsRunReader _reader;
    private readonly RunningOrderStore _orders;
    private readonly PreparationCounter _counter;
    private readonly ProgrammeGate _gate;
    private readonly ProgrammeClock _clock;
    private readonly SpeechReadiness _readiness;
    private readonly PlayoutService _playout;
    private readonly ProgrammeSettings _settings;
    private readonly TimeProvider _time;
    private readonly CancellationToken _stopping;
    private readonly ILogger<PreparationRunner> _logger;
    private Task _development = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="PreparationRunner"/> class.</summary>
    /// <param name="workflow">The programme workflow, built once.</param>
    /// <param name="asRun">The as-run log service.</param>
    /// <param name="reader">The as-run reader.</param>
    /// <param name="orders">The running-order store.</param>
    /// <param name="counter">The preparation counter.</param>
    /// <param name="gate">The programme gate.</param>
    /// <param name="clock">The programme clock.</param>
    /// <param name="readiness">The speech readiness check.</param>
    /// <param name="playout">The playout service; this runner is the only producer of its channel.</param>
    /// <param name="settings">The programme settings.</param>
    /// <param name="time">The clock of the backstop.</param>
    /// <param name="lifetime">The host lifetime; its stopping token cancels every run.</param>
    /// <param name="logger">The logger.</param>
    public PreparationRunner(
        Microsoft.Agents.AI.Workflows.Workflow workflow,
        AsRunLog asRun,
        AsRunReader reader,
        RunningOrderStore orders,
        PreparationCounter counter,
        ProgrammeGate gate,
        ProgrammeClock clock,
        SpeechReadiness readiness,
        PlayoutService playout,
        IOptions<ProgrammeSettings> settings,
        TimeProvider time,
        IHostApplicationLifetime lifetime,
        ILogger<PreparationRunner> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(lifetime);
        this._workflow = workflow;
        this._asRun = asRun;
        this._reader = reader;
        this._orders = orders;
        this._counter = counter;
        this._gate = gate;
        this._clock = clock;
        this._readiness = readiness;
        this._playout = playout;
        this._settings = settings.Value;
        this._time = time;
        this._stopping = lifetime.ApplicationStopping;
        this._logger = logger;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Waits for the development run, if any; the host stopping token has already cancelled it.</summary>
    /// <param name="cancellationToken">The shutdown timeout token.</param>
    /// <returns>A task that completes when the run's task has ended.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => this._development.WaitAsync(cancellationToken);

    /// <summary>
    /// The scheduled preparation of a local day; the caller holds the programme gate. A day with a running order or a programme-level
    /// record starts nothing; a slot too late for the minimum length records <c>missed_slot</c>; a counter at
    /// <see cref="PreparationCounter.MaxStarts"/> records <c>preparation_failed</c>; else the counter is written and one run starts.
    /// </summary>
    /// <param name="localDay">The local on-air day.</param>
    /// <param name="cancellationToken">The scheduler's token.</param>
    /// <returns>A task that completes when the run has ended.</returns>
    public async Task PrepareScheduledAsync(DateOnly localDay, CancellationToken cancellationToken)
    {
        ProgrammeOutcome? outcome = null;
        try
        {
            ProgrammeDay day = this._clock.Day(localDay);
            if (this._orders.ProgrammeIds().Contains(day.ProgrammeId) || this._reader.TerminalProgrammes().Contains(day.ProgrammeId))
            {
                if (this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation("Programme {ProgrammeId} already has a running order or a programme-level record.", day.ProgrammeId);
                }

                return;
            }

            if (this.MissesSlot(day))
            {
                await this._asRun.RecordProgrammeSkipAsync(day.ProgrammeId, day.StartAt, AsRunReason.MissedSlot, cancellationToken).ConfigureAwait(false);
                return;
            }

            int starts = await this._counter.ReadAsync(day.ProgrammeId, cancellationToken).ConfigureAwait(false);
            if (starts >= PreparationCounter.MaxStarts)
            {
                await this._asRun.RecordProgrammeSkipAsync(day.ProgrammeId, day.StartAt, AsRunReason.PreparationFailed, cancellationToken).ConfigureAwait(false);
                return;
            }

            await this._counter.WriteAsync(day.ProgrammeId, starts + 1, cancellationToken).ConfigureAwait(false);
            outcome = await this.RunAsync(day.ProgrammeId, day.StartAt, day.HardOutAt, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.ReleaseUnlessWritten(outcome);
        }
    }

    /// <summary>
    /// Starts a development run (FR-037) of the on-air day; the caller holds the programme gate and hands it to this call. The id is the day's id with the next
    /// sequence number; <c>start_at</c> is now and <c>hard_out_at</c> the day's. A slot too late for the minimum length records
    /// <c>missed_slot</c> under the development id; else the run goes on in the background, cancelled by the host stop.
    /// </summary>
    /// <param name="day">The current on-air day.</param>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The development id.</returns>
    public async Task<string> StartDevelopmentAsync(ProgrammeDay day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(day);
        bool handedOver = false;
        try
        {
            int sequence = 1 + this._orders.ProgrammeIds().Concat(this._reader.ProgrammeIds())
                .Select(id => ProgrammeIds.SequenceOf(id, day.ProgrammeId) ?? 0)
                .DefaultIfEmpty(0)
                .Max();
            string id = ProgrammeIds.Development(day.ProgrammeId, sequence);
            DateTimeOffset now = this._time.GetUtcNow();
            if (this.MissesSlot(day))
            {
                await this._asRun.RecordProgrammeSkipAsync(id, now, AsRunReason.MissedSlot, cancellationToken).ConfigureAwait(false);
                return id;
            }

            this._development = Task.Run(() => this.RunDevelopmentAsync(id, now, day.HardOutAt), CancellationToken.None);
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
    /// readiness check (FR-047) sets <see cref="PrepareProgramme.SpeechReady"/> of the start message, then the workflow runs.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="startAt">The programme start.</param>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="cancellationToken">The caller's token; it and the host stopping token cancel the run without a record.</param>
    /// <returns>The outcome; a skip has been recorded through the as-run log.</returns>
    /// <exception cref="OperationCanceledException">The host stops or the caller cancelled.</exception>
    public async Task<ProgrammeOutcome> RunAsync(string programmeId, DateTimeOffset startAt, DateTimeOffset hardOutAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(programmeId);
        using Activity? activity = DirectorApp.Source.StartActivity(ActivityName);
        activity?.SetTag(ProgrammeIdKey, programmeId);
        using IDisposable? scope = this._logger.BeginScope(new Dictionary<string, object> { [ProgrammeIdKey] = programmeId });

        // The backstop is set on every start (research.md R4); the stop token joins the caller's token and the host stop.
        using CancellationTokenSource backstop = new(this._settings.PreparationLead, this._time);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this._stopping);
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, backstop.Token);

        ProgrammeOutcome? outcome = null;
        bool failed = false;
        try
        {
            bool ready = await this._readiness.IsReadyAsync(end.Token).ConfigureAwait(false);
            PrepareProgramme start = new(programmeId, startAt, hardOutAt, ready);

            // The disposal waits for the end of the run and releases the workflow for the next run.
            StreamingRun run = await InProcessExecution.RunStreamingAsync(this._workflow, start, sessionId: programmeId, cancellationToken).ConfigureAwait(false);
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
            // The backstop or the stop ended the readiness check or the run; the outcome is decided below.
        }

        // The host stop records nothing: the restart rule decides the next start (research.md R23).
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
        }
        else if (outcome.Status == ProgrammeStatus.Written)
        {
            this._playout.Enqueue(programmeId);
        }

        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Preparation ended: {Status}, reason {Reason}.", outcome.Status, outcome.Reason);
        }

        return outcome;
    }

    /// <summary>The <c>missed_slot</c> rule (FR-033): now + lead later than <c>hard_out_at</c> − <c>MinimumLength</c>.</summary>
    private bool MissesSlot(ProgrammeDay day) =>
        this._time.GetUtcNow() + this._settings.PreparationLead > day.HardOutAt - this._settings.MinimumLength;

    /// <summary>The background part of a development run; every failure is contained and logged.</summary>
    private async Task RunDevelopmentAsync(string programmeId, DateTimeOffset startAt, DateTimeOffset hardOutAt)
    {
        ProgrammeOutcome? outcome = null;
        try
        {
            outcome = await this.RunAsync(programmeId, startAt, hardOutAt, this._stopping).ConfigureAwait(false);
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
        finally
        {
            this.ReleaseUnlessWritten(outcome);
        }
    }

    /// <summary>A written programme keeps the gate until playout ends it; any other end releases it.</summary>
    private void ReleaseUnlessWritten(ProgrammeOutcome? outcome)
    {
        if (outcome?.Status != ProgrammeStatus.Written)
        {
            this._gate.Release();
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
