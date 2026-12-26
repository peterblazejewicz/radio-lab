// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Reflection;
using LabRadio.Director.Host.Questions;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Support;

/// <summary>
/// Workflows that stand in for the question workflow and wait, fail or end at one point of a session. A failure is an
/// <see cref="InvalidOperationException"/>, unless the workflow says another one.
/// </summary>
internal static class QuestionTestWorkflows
{
    /// <summary>The text of each failure.</summary>
    public const string FailureText = "The test workflow fails here.";

    private const string StartId = "start";
    private const string StepId = "step";

    /// <summary>The question workflow with a first executor that waits before it sends the question to the port.</summary>
    /// <param name="hold">The hold of the first executor.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow WaitsBeforeRequest(WorkflowHold hold)
    {
        Func<Question, CancellationToken, ValueTask<Question>> wait = async (question, cancellationToken) =>
        {
            await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
            return question;
        };
        ExecutorBinding start = wait.BindAsExecutor(StartId);
        RequestPort<Question, Answer> port = Port();
        QuestionEndExecutor end = new(QuestionWorkflow.EndId);
        return new WorkflowBuilder(start).AddEdge(start, port).AddEdge(port, end).WithOutputFrom(end).WithOpenTelemetry().Build();
    }

    /// <summary>A first executor that fails, so the port behind it never gets the question.</summary>
    /// <param name="hold">The hold of the executor before it fails; null for no wait.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsBeforeRequest(WorkflowHold? hold = null)
    {
        Func<Question, CancellationToken, ValueTask<Question>> fail = async (_, cancellationToken) =>
        {
            if (hold is not null)
            {
                await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException(FailureText);
        };
        ExecutorBinding start = fail.BindAsExecutor(StartId);
        return new WorkflowBuilder(start).AddEdge(start, Port()).WithOpenTelemetry().Build();
    }

    /// <summary>One executor that takes the question and does nothing.</summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow EndsWithoutRequest()
    {
        Action<Question> ignore = _ => { };
        return new WorkflowBuilder(ignore.BindAsExecutor(StartId)).WithOpenTelemetry().Build();
    }

    /// <summary>A first executor that sends the question to the port and to a second executor, which waits and then fails.</summary>
    /// <param name="hold">The hold of the second executor.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsWhileRequestIsOpen(WorkflowHold hold)
    {
        Func<Question, Question> pass = question => question;
        Func<Question, CancellationToken, ValueTask> fail = async (_, cancellationToken) =>
        {
            await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(FailureText);
        };
        ExecutorBinding start = pass.BindAsExecutor(StartId);
        return new WorkflowBuilder(start).AddEdge(start, Port()).AddEdge(start, fail.BindAsExecutor(StepId)).WithOpenTelemetry().Build();
    }

    /// <summary>
    /// A first executor that sends the question to the port and to a second executor, which waits, fails with a <see cref="TimeoutException"/> and
    /// waits again in its disposal, so the session has failed and is not released yet.
    /// </summary>
    /// <param name="failure">The hold before the failure.</param>
    /// <param name="release">The hold in the disposal.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsAndWaitsInTheRelease(WorkflowHold failure, WorkflowHold release)
    {
        Func<Question, Question> pass = question => question;
        ExecutorBinding start = pass.BindAsExecutor(StartId);
        return new WorkflowBuilder(start).AddEdge(start, Port()).AddEdge(start, new SlowReleaseExecutor(failure, release)).WithOpenTelemetry().Build();
    }

    /// <summary>The question workflow with an end executor that fails.</summary>
    /// <param name="hold">The hold of that executor before it fails; null for no wait.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsAtTheEnd(WorkflowHold? hold = null)
    {
        Func<ExternalResponse, CancellationToken, ValueTask<Answer>> fail = async (_, cancellationToken) =>
        {
            if (hold is not null)
            {
                await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            throw new InvalidOperationException(FailureText);
        };
        RequestPort<Question, Answer> port = Port();
        ExecutorBinding end = fail.BindAsExecutor(QuestionWorkflow.EndId);
        return new WorkflowBuilder(port).AddEdge(port, end).WithOutputFrom(end).WithOpenTelemetry().Build();
    }

    /// <summary>
    /// The question workflow with one more executor after the port, and a failure on the edge behind it. No executor fails, so the only
    /// failure event is that of the workflow, and its exception is a wrapper around the original one.
    /// </summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsBetweenExecutors()
    {
        Func<ExternalResponse, ExternalResponse> pass = response => response;
        static bool Fail(object? message) => throw new TargetInvocationException(new InvalidOperationException(FailureText));
        RequestPort<Question, Answer> port = Port();
        ExecutorBinding step = pass.BindAsExecutor(StepId);
        QuestionEndExecutor end = new(QuestionWorkflow.EndId);
        return new WorkflowBuilder(port).AddEdge(port, step).AddEdge<object>(step, end, Fail).WithOutputFrom(end).WithOpenTelemetry().Build();
    }

    /// <summary>The question workflow with one more executor between the port and the end executor; it waits before it passes the response on.</summary>
    /// <param name="hold">The hold of that executor.</param>
    /// <param name="responses">Takes the answer in each response that reaches that executor, before the wait; null keeps none.</param>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow WaitsBeforeOutput(WorkflowHold hold, ConcurrentQueue<Answer>? responses = null)
    {
        Func<ExternalResponse, CancellationToken, ValueTask<ExternalResponse>> wait = async (response, cancellationToken) =>
        {
            responses?.Enqueue(response.Data.As<Answer>()!);
            await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
            return response;
        };
        RequestPort<Question, Answer> port = Port();
        ExecutorBinding step = wait.BindAsExecutor(StepId);
        QuestionEndExecutor end = new(QuestionWorkflow.EndId);
        return new WorkflowBuilder(port).AddEdge(port, step).AddEdge(step, end).WithOutputFrom(end).WithOpenTelemetry().Build();
    }

    /// <summary>The question workflow with one more executor between the port and the end executor, whose disposal fails: the release fails after the output.</summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsInTheRelease()
    {
        RequestPort<Question, Answer> port = Port();
        FailingReleaseExecutor step = new();
        QuestionEndExecutor end = new(QuestionWorkflow.EndId);
        return new WorkflowBuilder(port).AddEdge(port, step).AddEdge(step, end).WithOutputFrom(end).WithOpenTelemetry().Build();
    }

    /// <summary>A port that takes a text as its response, so no response can be made from an <see cref="Answer"/>.</summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow TakesAnotherResponseType() =>
        new WorkflowBuilder(RequestPort.Create<Question, string>(QuestionWorkflow.PortId)).WithOpenTelemetry().Build();

    private static RequestPort<Question, Answer> Port() => RequestPort.Create<Question, Answer>(QuestionWorkflow.PortId);

    /// <summary>An executor that passes the response on and fails in its disposal.</summary>
    private sealed class FailingReleaseExecutor() : Executor<ExternalResponse, ExternalResponse>(StepId), IAsyncDisposable
    {
        public ValueTask DisposeAsync() => throw new InvalidOperationException(FailureText);

        public override ValueTask<ExternalResponse> HandleAsync(ExternalResponse message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(message);
    }

    /// <summary>An executor that waits, fails and waits again in its disposal.</summary>
    /// <param name="failure">The hold before the failure.</param>
    /// <param name="release">The hold in the disposal.</param>
    private sealed class SlowReleaseExecutor(WorkflowHold failure, WorkflowHold release) : Executor<Question>(StepId), IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(release.WaitAsync(CancellationToken.None));

        public override async ValueTask HandleAsync(Question message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            await failure.WaitAsync(cancellationToken).ConfigureAwait(false);
            throw new TimeoutException(FailureText);
        }
    }
}
