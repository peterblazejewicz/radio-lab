// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AGUI.Abstractions;
using LabRadio.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>
/// The agent behind the newsroom stream, without a language model. A run gives the states of all personas, then those after each change, and
/// after a quiet time the last ones again. It stays open until the client leaves, falls too far behind or the director stops. It reads nothing
/// of the request and keeps nothing, so its sessions are empty. An agent is for one run, because it cuts one connection.
/// </summary>
/// <param name="status">The status of the newsroom.</param>
/// <param name="time">The clock of the quiet time.</param>
/// <param name="logger">The logger.</param>
/// <param name="cut">Cuts the connection of the client. A client that does not read blocks the run, and nothing else ends that.</param>
/// <param name="stopping">The token that is cancelled when the director stops.</param>
internal sealed class NewsroomStatusAgent(NewsroomStatus status, TimeProvider time, ILogger<NewsroomStatusAgent> logger, Action cut, CancellationToken stopping) : AIAgent
{
    /// <summary>The time without an event after which the client gets the last states again, as a sign of life.</summary>
    private static readonly TimeSpan s_quietTime = TimeSpan.FromSeconds(10);

    /// <summary>Whether the run ends because the agent itself has failed.</summary>
    private bool _failed;

    /// <inheritdoc/>
    public override string? Name => "labradio.newsroom";

    /// <inheritdoc/>
    protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default) => new(new EmptySession());

    /// <inheritdoc/>
    protected override ValueTask<JsonElement> SerializeSessionCoreAsync(AgentSession session, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
        new(JsonElement.Parse("{}"));

    /// <inheritdoc/>
    protected override ValueTask<AgentSession> DeserializeSessionCoreAsync(JsonElement serializedState, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
        new(new EmptySession());

    /// <inheritdoc/>
    protected override Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The newsroom status is a stream without an end.");

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session = null,
        AgentRunOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ImmutableArray<PersonaState> last = [];
        NewsroomSubscription subscription = status.Subscribe();
        try
        {
            // The end of a registration waits for a cut that runs, so none comes when the connection already serves another request.
            using CancellationTokenRegistration behind = subscription.FellBehind.Register(cut);
            using CancellationTokenRegistration stop = stopping.Register(cut);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Newsroom stream started; {Open} open.", status.OpenStreams);
            }

            while (true)
            {
                yield return await NextAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            subscription.Dispose();
            string cause = this._failed ? "the agent failed"
                : stopping.IsCancellationRequested ? "the director stops"
                : subscription.FellBehind.IsCancellationRequested ? "the client fell behind"
                : "the client left";
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Newsroom stream ended ({Cause}); {Open} open.", cause, status.OpenStreams);
            }
        }

        async Task<AgentResponseUpdate> NextAsync()
        {
            try
            {
                using CancellationTokenSource quiet = new(s_quietTime, time);
                using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, quiet.Token);
                try
                {
                    await subscription.Changes.WaitToReadAsync(bounded.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // The quiet time is over. A change that came at the same moment still goes first, below.
                }

                if (subscription.Changes.TryRead(out ImmutableArray<PersonaState> states))
                {
                    last = states;
                }

                // The AG-UI server sends an event only in this place, inside the chat update; in any other it drops the event without an error.
                JsonElement snapshot = JsonSerializer.SerializeToElement(new { Personas = last }, RecordJson.Options);
                return new AgentResponseUpdate(new ChatResponseUpdate { RawRepresentation = new StateSnapshotEvent { Snapshot = snapshot } });
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                this._failed = true;
                logger.LogError("Newsroom stream failed ({Failure}).", ex.GetType().Name);
                throw;
            }
        }
    }

    private sealed class EmptySession : AgentSession;
}
