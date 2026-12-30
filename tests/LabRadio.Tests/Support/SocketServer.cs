// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>A real server for a host of a test. The port is taken when the host starts, so no other test can take it before.</summary>
internal static class SocketServer
{
    /// <summary>The size of the small buffers of a connection.</summary>
    public const int BufferBytes = 4096;

    /// <summary>
    /// Puts a real server on a free loopback port in the place of the test server. Its buffers are small, so a client that does not read soon
    /// blocks its stream, and its own limit for such a client is off, because that one goes by real time.
    /// </summary>
    public static void UseSocket(WebApplicationBuilder builder) => builder.Services.AddSingleton<IServer>(services =>
    {
        KestrelServerOptions server = new() { ApplicationServices = services };
        server.Limits.MaxResponseBufferSize = BufferBytes;
        server.Limits.MinResponseDataRate = null;
        server.Listen(IPAddress.Loopback, 0);
        SocketTransportOptions sockets = new()
        {
            CreateBoundListenSocket = endpoint =>
            {
                Socket socket = SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);
                socket.SendBufferSize = BufferBytes;
                return socket;
            },
        };
        ILoggerFactory loggers = services.GetRequiredService<ILoggerFactory>();
        return new KestrelServer(Options.Create(server), new SocketTransportFactory(Options.Create(sockets), loggers), loggers);
    });
}
