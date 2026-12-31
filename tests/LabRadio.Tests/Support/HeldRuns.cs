// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Support;

/// <summary>
/// Preparations that overlap in the order that a test gives them. The workflow of each run has two steps: the first one passes the start
/// message on, so that the run has a checkpoint; the second one reports its start and waits until the test ends the run or the run is
/// cancelled.
/// </summary>
internal sealed class HeldRuns
{
    private readonly ConcurrentQueue<string> _started = new();
    private readonly ConcurrentQueue<string> _cancelled = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ProgrammeOutcome>> _ends = new();

    /// <summary>Gets the ids of the runs whose second step has started, in order.</summary>
    public IReadOnlyList<string> Started => [.. this._started];

    /// <summary>Gets the ids of the runs whose step has seen the cancellation of its run, in order.</summary>
    public IReadOnlyList<string> Cancelled => [.. this._cancelled];

    /// <summary>Gets or sets a value indicating whether a cancelled step still waits until the test ends its run.</summary>
    public bool HoldsCancelled { get; set; }

    /// <summary>Makes every run of a host a held one.</summary>
    /// <param name="services">The services of the host.</param>
    public void Register(IServiceCollection services) =>
        services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => this.Build());

    /// <summary>Builds the workflow of one held run.</summary>
    /// <returns>The workflow.</returns>
    public Microsoft.Agents.AI.Workflows.Workflow Build()
    {
        Func<string, string, ValueTask<PassingStep>> first = (id, _) => ValueTask.FromResult(new PassingStep(id));
        Func<string, string, ValueTask<HeldStep>> second = (id, _) => ValueTask.FromResult(new HeldStep(id, this));
        ExecutorBinding passing = first.BindExecutor("passing");
        ExecutorBinding held = second.BindExecutor("held");
        return new WorkflowBuilder(passing).AddEdge(passing, held).WithOutputFrom(held).Build();
    }

    /// <summary>Ends a run, now or when it starts.</summary>
    /// <param name="programmeId">The programme id of the run.</param>
    /// <param name="outcome">What the step yields; null for a run with nothing to air.</param>
    public void End(string programmeId, ProgrammeOutcome? outcome = null) =>
        this.EndOf(programmeId).TrySetResult(outcome ?? ProgrammeOutcome.Skipped(programmeId, AsRunReason.ContentOmitted));

    /// <summary>Makes the step of a run throw, now or when it starts.</summary>
    /// <param name="programmeId">The programme id of the run.</param>
    public void Fail(string programmeId) => this.EndOf(programmeId).TrySetException(new InvalidOperationException("The step fails."));

    private TaskCompletionSource<ProgrammeOutcome> EndOf(string programmeId) =>
        this._ends.GetOrAdd(programmeId, _ => new TaskCompletionSource<ProgrammeOutcome>(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>The first step of a two-step workflow: it passes the start message on.</summary>
    /// <param name="id">The executor id.</param>
    internal sealed class PassingStep(string id) : Executor<PrepareProgramme, PrepareProgramme>(id)
    {
        /// <inheritdoc/>
        public override ValueTask<PrepareProgramme> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(message);
    }

    private sealed class HeldStep(string id, HeldRuns runs) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            Task<ProgrammeOutcome> end = runs.EndOf(message.ProgrammeId).Task;
            runs._started.Enqueue(message.ProgrammeId);
            try
            {
                return await end.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                runs._cancelled.Enqueue(message.ProgrammeId);
                if (!runs.HoldsCancelled)
                {
                    throw;
                }

                return await end.ConfigureAwait(false);
            }
        }
    }
}
