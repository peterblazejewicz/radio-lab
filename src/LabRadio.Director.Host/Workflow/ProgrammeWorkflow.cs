// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The programme workflow: <c>Select</c> → news; the news result fans out to the pairs executor and the podcast candidate and goes
/// to <c>RunningOrderExecutor</c>; a barrier holds the two branch results until both have arrived and then passes them to
/// <c>RunningOrderExecutor</c> in one superstep. Each executor is bound by a factory so that every run gets new executor
/// instances and the one <see cref="Microsoft.Agents.AI.Workflows.Workflow"/> object can run again.
/// </summary>
internal static class ProgrammeWorkflow
{
    /// <summary>The workflow name.</summary>
    public const string Name = "labradio.programme";

    /// <summary>The id of <c>Select</c>.</summary>
    public const string SelectId = "select";

    /// <summary>The id of the news executor.</summary>
    public const string NewsId = "news";

    /// <summary>The id of the pairs executor.</summary>
    public const string PairsId = "pairs";

    /// <summary>The id of the podcast candidate.</summary>
    public const string PodcastId = "podcast";

    /// <summary>The id of <c>RunningOrderExecutor</c>.</summary>
    public const string RunningOrderId = "running-order";

    /// <summary>Builds the workflow; the executors are created from the services on first delivery in each run.</summary>
    /// <param name="services">The services that the executor factories resolve from.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow Build(IServiceProvider services)
    {
        ExecutorBinding select = Factory<SelectExecutor>(services).BindExecutor(SelectId);
        ExecutorBinding news = Factory<NewsExecutor>(services).BindExecutor(NewsId);
        ExecutorBinding pairs = Factory<PairsExecutor>(services).BindExecutor(PairsId);
        ExecutorBinding podcast = Factory<PodcastCandidateExecutor>(services).BindExecutor(PodcastId);
        ExecutorBinding runningOrder = Factory<RunningOrderExecutor>(services).BindExecutor(RunningOrderId);
        return new WorkflowBuilder(select)
            .AddEdge(select, news)
            .AddFanOutEdge(news, [pairs, podcast])
            .AddEdge(news, runningOrder)
            .AddFanInBarrierEdge([pairs, podcast], runningOrder)
            .WithOutputFrom(runningOrder)
            .WithName(Name)
            .WithOpenTelemetry()
            .Build();
    }

    private static Func<string, string, ValueTask<T>> Factory<T>(IServiceProvider services)
        where T : Executor =>
        (id, _) => ValueTask.FromResult(ActivatorUtilities.CreateInstance<T>(services, id));
}
