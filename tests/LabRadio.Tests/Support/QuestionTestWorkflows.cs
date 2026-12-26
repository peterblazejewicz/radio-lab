// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Questions;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Support;

/// <summary>
/// Workflows that stand in for the question workflow and wait, fail or end at one point of a session. Each failure is an
/// <see cref="InvalidOperationException"/>.
/// </summary>
internal static class QuestionTestWorkflows
{
    private const string StartId = "start";
    private const string StepId = "step";
    private const string FailureText = "The test workflow fails here.";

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
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsBeforeRequest()
    {
        Func<Question, Question> fail = _ => throw new InvalidOperationException(FailureText);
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

    /// <summary>The question workflow with an end executor that fails.</summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow FailsAtTheEnd()
    {
        Func<ExternalResponse, Answer> fail = _ => throw new InvalidOperationException(FailureText);
        RequestPort<Question, Answer> port = Port();
        ExecutorBinding end = fail.BindAsExecutor(QuestionWorkflow.EndId);
        return new WorkflowBuilder(port).AddEdge(port, end).WithOutputFrom(end).WithOpenTelemetry().Build();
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

    /// <summary>A port that takes a text as its response, so no response can be made from an <see cref="Answer"/>.</summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow TakesAnotherResponseType() =>
        new WorkflowBuilder(RequestPort.Create<Question, string>(QuestionWorkflow.PortId)).WithOpenTelemetry().Build();

    private static RequestPort<Question, Answer> Port() => RequestPort.Create<Question, Answer>(QuestionWorkflow.PortId);
}
