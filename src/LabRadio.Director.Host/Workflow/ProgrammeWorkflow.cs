// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The programme workflow: <c>Select</c> → news → a switch on the status of the news result. A ready result goes to the pairs executor,
/// the podcast candidate and <c>RunningOrderExecutor</c>; every other one goes to the loader of the last good bulletin, which sends its
/// own result to the same three, so each of them gets one news result on every day. Each branch sends its result straight to
/// <c>RunningOrderExecutor</c>, whose slots join the three results. No barrier edge does the join: the messages that a barrier releases
/// do not survive a checkpoint. Each executor is bound by a factory so that every run gets new executor instances.
/// </summary>
internal static class ProgrammeWorkflow
{
    /// <summary>The workflow name.</summary>
    public const string Name = "labradio.programme";

    /// <summary>The id of <c>Select</c>.</summary>
    public const string SelectId = "select";

    /// <summary>The id of the news executor.</summary>
    public const string NewsId = "news";

    /// <summary>The id of the loader of the last good bulletin.</summary>
    public const string LastGoodBulletinId = "last-good-bulletin";

    /// <summary>The id of the pairs executor.</summary>
    public const string PairsId = "pairs";

    /// <summary>The id of the podcast candidate.</summary>
    public const string PodcastId = "podcast";

    /// <summary>The id of <c>RunningOrderExecutor</c>.</summary>
    public const string RunningOrderId = "running-order";

    /// <summary>Builds the workflow of one run; the executors are created from the services on first delivery in the run.</summary>
    /// <param name="services">The services that the executor factories resolve from.</param>
    /// <param name="resumed">Whether the run continues or replaces an interrupted one.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow Build(IServiceProvider services, bool resumed)
    {
        ExecutorBinding select = Factory<SelectExecutor>(services).BindExecutor(SelectId);
        ExecutorBinding news = Factory<NewsExecutor>(services, resumed).BindExecutor(NewsId);
        ExecutorBinding lastGood = Factory<LastGoodBulletinExecutor>(services).BindExecutor(LastGoodBulletinId);
        ExecutorBinding pairs = Factory<PairsExecutor>(services).BindExecutor(PairsId);
        ExecutorBinding podcast = Factory<PodcastCandidateExecutor>(services).BindExecutor(PodcastId);
        ExecutorBinding runningOrder = Factory<RunningOrderExecutor>(services).BindExecutor(RunningOrderId);
        ExecutorBinding[] consumers = [pairs, podcast, runningOrder];
        return new WorkflowBuilder(select)
            .AddEdge(select, news)
            .AddSwitch(news, route => route
                .AddCase<SegmentResult>(result => result is { Status: SegmentStatus.Ready }, consumers)
                .WithDefault(lastGood))
            .AddFanOutEdge(lastGood, consumers)
            .AddEdge(pairs, runningOrder)
            .AddEdge(podcast, runningOrder)
            .WithOutputFrom(runningOrder)
            .WithName(Name)
            .WithOpenTelemetry()
            .Build();
    }

    private static Func<string, string, ValueTask<T>> Factory<T>(IServiceProvider services, params object[] arguments)
        where T : Executor =>
        (id, _) => ValueTask.FromResult(ActivatorUtilities.CreateInstance<T>(services, [id, .. arguments]));
}
