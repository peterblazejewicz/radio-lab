// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Writer.Host.Configuration;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// The writer host on a real loopback port, with a state root and a clock of its own and a fake model server behind it, for the tests
/// that join it with the director host.
/// </summary>
internal sealed class WriterHostRig : IDisposable
{
    private readonly WriterTestHost _host;
    private readonly OpenRequests _requests;

    private WriterHostRig(WriterTestHost host, OpenRequests requests, FakeModelServer model, string stateRoot)
    {
        this._host = host;
        this._requests = requests;
        this.Model = model;
        this.StateRoot = stateRoot;
        this.BaseUrl = new Uri(host.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());
    }

    /// <summary>Gets the base URL of the writer host.</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gets the fake model server.</summary>
    public FakeModelServer Model { get; }

    /// <summary>Gets the state root folder of the writer host (deleted on dispose).</summary>
    public string StateRoot { get; }

    /// <summary>Gets the agent that the writer host serves.</summary>
    public AIAgent Agent => this._host.Services.GetRequiredKeyedService<AIAgent>(WriteEnvelope.AgentName);

    /// <summary>Gets the path of the corpus of the writer host.</summary>
    public string CorpusPath => Path.Combine(this.StateRoot, "replay", "writer.jsonl");

    /// <summary>Starts the model server and the writer host.</summary>
    /// <param name="mode">The mode of the writer host.</param>
    /// <returns>The rig.</returns>
    public static async Task<WriterHostRig> StartAsync(string mode = ModelSettings.LiveMode)
    {
        FakeModelServer model = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-writer-host-").FullName;
        Dictionary<string, string?> values = WriterTestHost.ValidConfig(stateRoot, model.BaseUrl);
        values[ModelSettings.ModeKey] = mode;
        OpenRequests requests = new();
        WriterTestHost host = await WriterTestHost.StartAsync(
            values,
            new FakeTimeProvider(ProgrammeRig.Now),
            builder =>
            {
                builder.Services.AddSingleton<IConnectionListenerFactory, FreePortListenerFactory>();
                builder.Services.AddSingleton<IStartupFilter>(requests);
            },
            useTestServer: false).ConfigureAwait(false);
        return new WriterHostRig(host, requests, model, stateRoot);
    }

    /// <summary>Closes the connection of every open request, as the end of the caller's process does.</summary>
    public void CutOpenRequests() => this._requests.Cut();

    /// <inheritdoc/>
    public void Dispose()
    {
        this._host.Dispose();
        this.Model.Dispose();
        Directory.Delete(this.StateRoot, recursive: true);
    }

    /// <summary>Knows the open requests of the host.</summary>
    private sealed class OpenRequests : IStartupFilter
    {
        private readonly ConcurrentDictionary<HttpContext, bool> _open = new();

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                this._open[context] = true;
                try
                {
                    await following(context).ConfigureAwait(false);
                }
                finally
                {
                    this._open.TryRemove(context, out _);
                }
            });
            next(app);
        };

        public void Cut()
        {
            foreach (HttpContext context in this._open.Keys)
            {
                context.Abort();
            }
        }
    }

    /// <summary>Binds each address on a free port in place of the configured one, so that hosts of different tests can run at once.</summary>
    private sealed class FreePortListenerFactory(IOptions<SocketTransportOptions> options, ILoggerFactory loggerFactory) : IConnectionListenerFactory
    {
        private readonly SocketTransportFactory _sockets = new(options, loggerFactory);

        public ValueTask<IConnectionListener> BindAsync(EndPoint endpoint, CancellationToken cancellationToken = default) =>
            this._sockets.BindAsync(new IPEndPoint(((IPEndPoint)endpoint).Address, 0), cancellationToken);
    }
}
