// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Threading.Channels;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>
/// One subscriber of the newsroom status. The states wait here until it reads them, so a slow one never holds up a report. One that lets too
/// many wait has fallen behind and gets no later ones, because they would follow a gap.
/// </summary>
/// <param name="status">The status, which publishes to this subscriber inside its lock.</param>
internal sealed class NewsroomSubscription(NewsroomStatus status) : IDisposable
{
    /// <summary>
    /// The most states that wait. A preparation can make more changes, two for each episode whose path robots.txt disallows, but its file work
    /// between them gives a client that reads the time to take them.
    /// </summary>
    private const int MaxWaiting = 1024;

    private readonly Channel<ImmutableArray<PersonaState>> _changes = Channel.CreateBounded<ImmutableArray<PersonaState>>(MaxWaiting);
    private readonly CancellationTokenSource _fellBehind = new();

    /// <summary>Gets the states to read, the oldest first.</summary>
    public ChannelReader<ImmutableArray<PersonaState>> Changes => this._changes.Reader;

    /// <summary>Gets the token that is cancelled when the subscriber has fallen behind. What is registered on it runs on another thread than the report.</summary>
    public CancellationToken FellBehind => this._fellBehind.Token;

    /// <summary>Lets states wait for the subscriber.</summary>
    /// <param name="states">The states.</param>
    public void Publish(ImmutableArray<PersonaState> states)
    {
        if (!this._fellBehind.IsCancellationRequested && !this._changes.Writer.TryWrite(states))
        {
            _ = this._fellBehind.CancelAsync();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => status.Leave(this);
}
