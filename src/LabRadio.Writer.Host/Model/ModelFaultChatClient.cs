// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ClientModel;
using Microsoft.Extensions.AI;

namespace LabRadio.Writer.Host.Model;

/// <summary>Turns each fault of the model server adapter into a <see cref="ModelFaultException"/>, or into the cancellation once the caller has cancelled; it sits directly over the adapter, below the span of the chat call.</summary>
/// <param name="inner">The model server adapter.</param>
internal sealed class ModelFaultChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Whatever the adapter threw: its text would reach the spans of the call.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex)
        {
            throw Fault(ex);
        }
    }

    private static ModelFaultException Fault(Exception ex) => ex switch
    {
        // The adapter reports a failure with no HTTP response as status 0.
        ClientResultException { Status: not 0 } status => new ModelFaultException(ModelFaultKind.Error, $"HTTP {status.Status}"),
        ClientResultException or HttpRequestException or IOException => new ModelFaultException(ModelFaultKind.Unreachable, ex.GetType().Name),
        OperationCanceledException => new ModelFaultException(ModelFaultKind.Timeout, ex.GetType().Name),
        _ => new ModelFaultException(ModelFaultKind.Error, ex.GetType().Name),
    };
}
