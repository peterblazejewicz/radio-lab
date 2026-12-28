// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ClientModel;
using LabRadio.Contracts;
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
        ClientResultException { Status: not 0 } status => new ModelFaultException(WriteErrorCode.ModelError, $"HTTP {status.Status}"),
        HttpRequestException { StatusCode: { } status } => new ModelFaultException(WriteErrorCode.ModelError, $"HTTP {(int)status}"),
        ClientResultException or HttpRequestException or IOException => new ModelFaultException(WriteErrorCode.ModelUnreachable, ex.GetType().Name),
        OperationCanceledException => new ModelFaultException(WriteErrorCode.ModelTimeout, ex.GetType().Name),
        _ => new ModelFaultException(WriteErrorCode.ModelError, ex.GetType().Name),
    };
}
