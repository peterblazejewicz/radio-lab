// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The programme workflow (research.md R2): <c>Select</c> → news → <c>RunningOrderExecutor</c>, each bound by a factory so that every
/// run gets new executor instances and the one <see cref="Microsoft.Agents.AI.Workflows.Workflow"/> object can run again.
/// </summary>
internal static class ProgrammeWorkflow
{
    /// <summary>The workflow name.</summary>
    public const string Name = "labradio.programme";

    /// <summary>The id of <c>Select</c>.</summary>
    public const string SelectId = "select";

    /// <summary>The id of the news executor.</summary>
    public const string NewsId = "news";

    /// <summary>The id of <c>RunningOrderExecutor</c>.</summary>
    public const string RunningOrderId = "running-order";

    /// <summary>Builds the workflow; the executors are created from the services on first delivery in each run.</summary>
    /// <param name="services">The services that the executor factories resolve from.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow Build(IServiceProvider services)
    {
        ExecutorBinding select = Factory<SelectExecutor>(services).BindExecutor(SelectId);
        ExecutorBinding news = Factory<NewsExecutor>(services).BindExecutor(NewsId);
        ExecutorBinding runningOrder = Factory<RunningOrderExecutor>(services).BindExecutor(RunningOrderId);
        return new WorkflowBuilder(select)
            .AddEdge(select, news)
            .AddEdge(news, runningOrder)
            .WithOutputFrom(runningOrder)
            .WithName(Name)
            .WithOpenTelemetry()
            .Build();
    }

    private static Func<string, string, ValueTask<T>> Factory<T>(IServiceProvider services)
        where T : Executor =>
        (id, _) => ValueTask.FromResult(ActivatorUtilities.CreateInstance<T>(services, id));
}
