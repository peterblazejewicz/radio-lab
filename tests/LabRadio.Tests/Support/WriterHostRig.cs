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
    private readonly Dictionary<string, string?> _values;
    private OpenRequests _requests;
    private WriterTestHost _host;

    private WriterHostRig(WriterTestHost host, Dictionary<string, string?> values, FakeTimeProvider time, OpenRequests requests, FakeModelServer model, string stateRoot)
    {
        this._host = host;
        this._values = values;
        this._requests = requests;
        this.Time = time;
        this.Model = model;
        this.StateRoot = stateRoot;
    }

    /// <summary>Gets the base URL of the writer host, which a restart changes.</summary>
    public Uri BaseUrl => new(this._host.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());

    /// <summary>Gets the clock of the writer host.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>Gets the log messages of the writer host since its last start.</summary>
    public ListLoggerProvider Logs => this._host.Logs;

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
        FakeTimeProvider time = new(ProgrammeRig.Now);
        WriterTestHost host = await StartHostAsync(values, time, requests).ConfigureAwait(false);
        return new WriterHostRig(host, values, time, requests, model, stateRoot);
    }

    /// <summary>Ends the writer host with its open requests and starts a new one on the same state root, on another port.</summary>
    /// <returns>A task that completes when the new host listens.</returns>
    public async Task RestartAsync()
    {
        this.CutOpenRequests();
        this._host.Dispose();
        this._requests = new OpenRequests();
        this._host = await StartHostAsync(this._values, this.Time, this._requests).ConfigureAwait(false);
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

    private static Task<WriterTestHost> StartHostAsync(Dictionary<string, string?> values, FakeTimeProvider time, OpenRequests requests) =>
        WriterTestHost.StartAsync(
            values,
            time,
            builder =>
            {
                builder.Services.AddSingleton<IConnectionListenerFactory, FreePortListenerFactory>();
                builder.Services.AddSingleton<IStartupFilter>(requests);
            },
            useTestServer: false);

    /// <summary>Knows the open requests of one host.</summary>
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
