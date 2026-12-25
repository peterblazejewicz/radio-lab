// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Writer.Host.Model;
using Microsoft.Extensions.AI;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the client that turns a fault of the model call into the code of a reply with a fixed message.</summary>
public sealed class ModelFaultChatClientTests
{
    private const string FaultText = "text-of-the-fault at 192.0.2.7";

    /// <summary>A cancellation that the caller did not ask for is a timeout, a fault of the connection is an unreachable server, and any other fault is an error; no fault keeps its text.</summary>
    /// <param name="fault">The type of the fault of the inner client.</param>
    /// <param name="code">The expected code.</param>
    /// <param name="message">The expected message.</param>
    [Theory]
    [InlineData(typeof(TaskCanceledException), WriteErrorCode.ModelTimeout, "The model call ended before its limit with no answer.")]
    [InlineData(typeof(HttpRequestException), WriteErrorCode.ModelUnreachable, "The model server gave no answer.")]
    [InlineData(typeof(IOException), WriteErrorCode.ModelUnreachable, "The model server gave no answer.")]
    [InlineData(typeof(InvalidOperationException), WriteErrorCode.ModelError, "The model server gave an error or an unreadable reply.")]
    public async Task GetResponseAsync_InnerFault_ThrowsTheCodeWithAFixedMessageAsync(Type fault, WriteErrorCode code, string message)
    {
        // Arrange
        using ModelFaultChatClient client = new(new FailingChatClient((Exception)Activator.CreateInstance(fault, FaultText)!));

        // Act
        ModelFaultException ex = await Assert.ThrowsAsync<ModelFaultException>(() => client.GetResponseAsync("Title: Hall opens", cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(code, ex.Code);
        Assert.Equal(message, ex.Message);
        Assert.Equal(fault.Name, ex.Cause);
        Assert.DoesNotContain(FaultText, ex.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Once the caller has cancelled, every fault is the caller's cancellation, with nothing of the fault in it.</summary>
    /// <param name="fault">The type of the fault of the inner client.</param>
    [Theory]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task GetResponseAsync_CancelledByTheCaller_ThrowsOnlyTheCancellationAsync(Type fault)
    {
        // Arrange
        using ModelFaultChatClient client = new(new FailingChatClient((Exception)Activator.CreateInstance(fault, FaultText)!));
        CancellationToken cancelled = new(canceled: true);

        // Act
        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetResponseAsync("Title: Hall opens", cancellationToken: cancelled));

        // Assert
        Assert.Equal(cancelled, ex.CancellationToken);
        Assert.DoesNotContain(FaultText, ex.ToString(), StringComparison.Ordinal);
    }

    /// <summary>An inner client that fails every call with one exception.</summary>
    private sealed class FailingChatClient(Exception fault) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromException<ChatResponse>(fault);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
