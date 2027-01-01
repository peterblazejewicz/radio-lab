// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Connections;

namespace LabRadio.Tests.Support;

/// <summary>Records each endpoint that the server binds, in place of a socket, and accepts no connection.</summary>
internal sealed class RecordingListenerFactory : IConnectionListenerFactory
{
    private readonly ConcurrentQueue<EndPoint> _bound = new();

    public IReadOnlyCollection<EndPoint> Bound => this._bound;

    public ValueTask<IConnectionListener> BindAsync(EndPoint endpoint, CancellationToken cancellationToken = default)
    {
        this._bound.Enqueue(endpoint);
        return new(new ClosedListener(endpoint));
    }

    private sealed class ClosedListener(EndPoint endpoint) : IConnectionListener
    {
        public EndPoint EndPoint => endpoint;

        public ValueTask<ConnectionContext?> AcceptAsync(CancellationToken cancellationToken = default) => new((ConnectionContext?)null);

        public ValueTask UnbindAsync(CancellationToken cancellationToken = default) => default;

        public ValueTask DisposeAsync() => default;
    }
}
