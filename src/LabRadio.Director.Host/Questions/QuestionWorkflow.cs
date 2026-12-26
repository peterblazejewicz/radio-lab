// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Questions;

/// <summary>The workflow of one question: a port that takes the question as a request, then the end executor with the answer as the output.</summary>
internal static class QuestionWorkflow
{
    /// <summary>The workflow name.</summary>
    public const string Name = "labradio.question";

    /// <summary>The id of the request port.</summary>
    public const string PortId = "question";

    /// <summary>The id of the end executor.</summary>
    public const string EndId = "question-end";

    /// <summary>The span tag of the question id, which is the id of the request.</summary>
    public const string QuestionIdKey = "question_id";

    /// <summary>Builds the workflow of one question.</summary>
    /// <returns>The workflow.</returns>
    public static Microsoft.Agents.AI.Workflows.Workflow Build()
    {
        RequestPort<Question, Answer> port = RequestPort.Create<Question, Answer>(PortId);
        QuestionEndExecutor end = new(EndId);
        return new WorkflowBuilder(port)
            .AddEdge(port, end)
            .WithOutputFrom(end)
            .WithName(Name)
            .WithOpenTelemetry()
            .Build();
    }
}
