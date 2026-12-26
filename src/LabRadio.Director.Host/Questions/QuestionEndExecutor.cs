// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Questions;

/// <summary>
/// The end of a question: it puts the question id on its span and gives the answer as the output. It takes the response of the port and
/// not the bare <see cref="Answer"/>, which the port sends too, because only the response holds the id of its request.
/// </summary>
/// <param name="id">The executor id.</param>
internal sealed class QuestionEndExecutor(string id) : Executor<ExternalResponse, Answer>(id)
{
    /// <inheritdoc/>
    public override ValueTask<Answer> HandleAsync(ExternalResponse message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        Activity.Current?.SetTag(QuestionWorkflow.QuestionIdKey, message.RequestId);

        // The port refuses a response that holds no answer.
        return ValueTask.FromResult(message.Data.As<Answer>()!);
    }
}
