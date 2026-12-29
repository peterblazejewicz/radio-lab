// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host;
using LabRadio.Writer.Host.Model;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.DataProtection;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the start of the writer host: the checks of the persona cards and of the prompts, the addresses it listens on and what it does not register.</summary>
public sealed class WriterStartupTests : IDisposable
{
    private const int ConfigExitCode = 78;

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-startup-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A faulty persona card stops start-up with exit 78 and one line that names the card and the field.</summary>
    [Fact]
    public async Task Start_FaultyPersonaCard_Exits78AndNamesTheCardAndTheFieldAsync()
    {
        // Arrange
        PersonaCards cards = WithNewsWriting("\"llm\"", "\"human\"");

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await this.StartAsync(translator: false, builder => builder.Services.AddSingleton(cards));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Equal("Start-up check failed: Card news_writing: kind: is not a known value.", Assert.Single(errors));
    }

    /// <summary>Valid persona cards whose callable skills are not the operations of the host stop start-up with exit 78 and one line that names the difference.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>; the skill <c>write</c> is on a card of this role only.</param>
    /// <param name="expected">The line.</param>
    [Theory]
    [InlineData(false, "Start-up check failed: Operation write: no card of the host writer has it as a callable skill.")]
    [InlineData(true, "Start-up check failed: Callable skill write: it is no operation of the host translator.")]
    public async Task Start_CallableSkillsNotTheOperations_Exits78Async(bool translator, string expected)
    {
        // Arrange
        PersonaCards cards = WithNewsWriting("\"writer\"", "\"translator\"");

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await this.StartAsync(translator, builder => builder.Services.AddSingleton(cards));

        // Assert
        Assert.Empty(cards.Failures);
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Equal(expected, Assert.Single(errors));
    }

    /// <summary>Each prompt of a role that is not the frozen one stops start-up with exit 78 and one line that names its operation and both hashes, and no text of the prompt.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>; its prompt has no sections.</param>
    /// <param name="op">The operation of the prompt.</param>
    /// <param name="frozenHash">The hash of the frozen prompt.</param>
    [Theory]
    [InlineData(false, "write", "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c")]
    [InlineData(false, "translate", "15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed")]
    [InlineData(true, "translate", "4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549")]
    public async Task Start_PromptNotTheFrozenOne_Exits78Async(bool translator, string op, string frozenHash)
    {
        // Arrange
        WriterPrompt changed = WriterPrompt.FromBytes(
            Encoding.UTF8.GetBytes("[system]\nchanged-instructions\n[user]\nTitle: {title}\n"),
            frozenHash,
            hasSections: !translator);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await this.StartWithPromptAsync(translator, op, changed);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains($"The writer prompt SHA-256 is {changed.Hash}, not the frozen {frozenHash}.", line, StringComparison.Ordinal);
        Assert.Contains($"operation {op}", line, StringComparison.Ordinal);
        Assert.DoesNotContain("changed-instructions", line, StringComparison.Ordinal);
    }

    /// <summary>A chat prompt without its section lines stops start-up with a line that names its operation, also when its hash is the expected one.</summary>
    /// <param name="op">The operation of the prompt.</param>
    [Theory]
    [InlineData("write")]
    [InlineData("translate")]
    public async Task Start_ChatPromptWithNoSections_Exits78Async(string op)
    {
        // Arrange
        byte[] bytes = Encoding.UTF8.GetBytes("Title: {title}\n");
        WriterPrompt changed = WriterPrompt.FromBytes(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)), hasSections: true);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await this.StartWithPromptAsync(translator: false, op, changed);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains("has no [system] line", line, StringComparison.Ordinal);
        Assert.Contains($"operation {op}", line, StringComparison.Ordinal);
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

    /// <summary>The persona cards with one text replaced in the card of the news writing.</summary>
    private static PersonaCards WithNewsWriting(string text, string replacement) =>
        PersonaCards.FromFiles(PersonaCards.EmbeddedFiles()
            .Select(f => f.Name == "news_writing.json" ? (f.Name, f.Text.Replace(text, replacement, StringComparison.Ordinal)) : f));

    /// <summary>Starts a host of a role with one prompt in place of the frozen one.</summary>
    private Task<(int ExitCode, IReadOnlyCollection<string> Errors)> StartWithPromptAsync(bool translator, string op, WriterPrompt prompt)
    {
        Dictionary<string, WriterPrompt> prompts = new(WriterPrompt.ForRole(translator ? "translator" : "writer")) { [op] = prompt };
        return this.StartAsync(translator, builder => builder.Services.AddSingleton<IReadOnlyDictionary<string, WriterPrompt>>(prompts));
    }

    /// <summary>Starts a host of a role with the tokenizer of the tests.</summary>
    private Task<(int ExitCode, IReadOnlyCollection<string> Errors)> StartAsync(bool translator, Action<WebApplicationBuilder> configure)
    {
        Dictionary<string, string?> values = WriterTestHost.ValidConfig(this._stateRoot);
        if (translator)
        {
            WriterTestHost.UseTranslatorRole(values);
        }

        return WriterTestHost.RunStartupAsync(values, builder =>
        {
            builder.Services.AddSingleton(WriterTestHost.LoadTokenizer());
            configure(builder);
        });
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
