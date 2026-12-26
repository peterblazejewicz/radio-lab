// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host;
using LabRadio.Writer.Host.Model;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.DataProtection;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the start of the writer host: the prompt check, the addresses it listens on and what it does not register.</summary>
public sealed class WriterStartupTests : IDisposable
{
    private const int ConfigExitCode = 78;

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-startup-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A prompt that is not the frozen one stops start-up with exit 78 and one line that names both hashes and no text of the prompt.</summary>
    [Fact]
    public async Task Start_PromptNotTheFrozenOne_Exits78Async()
    {
        // Arrange
        WriterPrompt changed = WriterPrompt.FromBytes(Encoding.UTF8.GetBytes("[system]\nchanged-instructions\n[user]\nTitle: {title}\n"));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(
            WriterTestHost.ValidConfig(this._stateRoot),
            builder => builder.Services.AddSingleton(changed));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains($"The writer prompt SHA-256 is {changed.Hash}, not the frozen 08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c.", line, StringComparison.Ordinal);
        Assert.DoesNotContain("changed-instructions", line, StringComparison.Ordinal);
    }

    /// <summary>With no list the server binds loopback only; with a list it binds loopback and each listed address, all on the configured port.</summary>
    /// <param name="listed">The listed addresses.</param>
    /// <param name="expected">The endpoints that the server binds.</param>
    [Theory]
    [InlineData(new string[0], new[] { "127.0.0.1:18080" })]
    [InlineData(new[] { "192.0.2.10", "2001:db8::10" }, new[] { "127.0.0.1:18080", "192.0.2.10:18080", "[2001:db8::10]:18080" })]
    public async Task Start_BindList_ListensOnLoopbackAndTheListedAddressesOnlyAsync(string[] listed, string[] expected)
    {
        // Arrange
        Dictionary<string, string?> values = WriterTestHost.ValidConfig(this._stateRoot);
        for (int index = 0; index < listed.Length; index++)
        {
            values[$"LabRadio:WriterHost:BindAddresses:{index}"] = listed[index];
        }

        RecordingListenerFactory listeners = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddWriter();
        builder.Services.AddSingleton<IConnectionListenerFactory>(listeners);
        await using WebApplication app = builder.Build();
        app.MapWriter();

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, listeners.Bound.Select(endpoint => endpoint.ToString()));
    }

    /// <summary>The host registers no data protection, whose start-up would write a key file into the home folder of the account.</summary>
    [Fact]
    public async Task Services_WriterHost_HoldNoDataProtectionProviderAsync()
    {
        // Arrange
        using WriterTestHost host = await WriterTestHost.StartAsync(WriterTestHost.ValidConfig(this._stateRoot));

        // Act
        IDataProtectionProvider? provider = host.Services.GetService<IDataProtectionProvider>();

        // Assert
        Assert.Null(provider);
    }

    /// <summary>Records each endpoint that the server binds, in place of a socket, and accepts no connection.</summary>
    private sealed class RecordingListenerFactory : IConnectionListenerFactory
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
}
