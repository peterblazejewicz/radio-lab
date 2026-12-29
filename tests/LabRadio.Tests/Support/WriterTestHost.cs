// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using A2A;
using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Writer.Host;
using LabRadio.Writer.Host.Agent;
using LabRadio.Writer.Host.Configuration;
using LabRadio.Writer.Host.Model;
using LabRadio.Writer.Host.Replay;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;

namespace LabRadio.Tests.Support;

/// <summary>The writer host under test, its valid test configuration, and its start-up and its service built from that configuration.</summary>
internal sealed class WriterTestHost : IDisposable
{
    /// <summary>The API key of the model server in the test configuration.</summary>
    public const string ModelApiKey = "unit-test-writer-api-key-0123456789";

    /// <summary>The limit of one call in the test configuration, a due time that no other timer of the host has.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(7);

    /// <summary>The placeholder model server address, for tests that make no model call.</summary>
    private static readonly Uri s_modelPlaceholder = new("http://127.0.0.1:18082/");

    /// <summary>The hand-written tokenizer of the tests, in the file format of the real one.</summary>
    private static readonly string s_tokenizerFile = Path.Combine(AppContext.BaseDirectory, "Fixtures", "tokenizer", "small-tokenizer.json");

    private readonly WebApplication _app;

    private WriterTestHost(WebApplication app, ListLoggerProvider logs)
    {
        this._app = app;
        this.Logs = logs;
    }

    /// <summary>Gets the log messages of the host.</summary>
    public ListLoggerProvider Logs { get; }

    /// <summary>Gets the services of the host.</summary>
    public IServiceProvider Services => this._app.Services;

    /// <summary>Builds the writer host from a configuration and starts it.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="time">The clock, or null for the system clock.</param>
    /// <param name="configure">More changes to the builder, for example more telemetry.</param>
    /// <param name="useTestServer">Whether the host runs in a test server; otherwise it listens on its addresses.</param>
    /// <returns>The running host.</returns>
    public static async Task<WriterTestHost> StartAsync(
        IDictionary<string, string?> values,
        TimeProvider? time = null,
        Action<WebApplicationBuilder>? configure = null,
        bool useTestServer = true)
    {
        ListLoggerProvider logs = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.AddWriter();
        SkipLogExport(builder);
        builder.Services.AddSingleton(LoadTokenizer());
        builder.Services.AddSingleton(time ?? TimeProvider.System);
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        app.MapWriter();
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return new WriterTestHost(app, logs);
    }

    /// <summary>Creates a client of the host.</summary>
    /// <param name="controlToken">The bearer token of every request; null for none.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(string? controlToken = HostTestConfig.ControlToken)
    {
        HttpClient client = this._app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = controlToken is null ? null : new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, controlToken);
        return client;
    }

    /// <summary>Sends one request through the A2A client agent, as another host does, and reads the reply.</summary>
    /// <param name="client">A client of the host.</param>
    /// <param name="request">The request envelope.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The reply envelope.</returns>
    public static async Task<WriteEnvelope> WriteAsync(HttpClient client, WriteEnvelope request, CancellationToken cancellationToken)
    {
        A2AAgent agent = new(new A2AHttpJsonClient(new Uri(client.BaseAddress!, WriteEnvelope.AgentPath), client));
        AgentRunOptions options = new()
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [SpeechEnvelope.OpMetadataKey] = request.Op,
                [SpeechEnvelope.VersionMetadataKey] = request.Version,
            },
        };
        AgentResponse response = await agent.RunAsync(WriteEnvelopeCodec.Serialize(request), session: null, options, cancellationToken).ConfigureAwait(false);
        Assert.True(WriteEnvelopeCodec.TryParseReply(response.Text, out WriteEnvelope? reply), response.Text);
        return reply;
    }

    /// <inheritdoc/>
    public void Dispose() => ((IDisposable)this._app).Dispose();

    /// <summary>A complete, valid configuration of the writer host.</summary>
    /// <param name="stateRoot">The state root folder.</param>
    /// <param name="modelBaseUrl">The model server base URL, or null for a placeholder.</param>
    /// <returns>The configuration values.</returns>
    public static Dictionary<string, string?> ValidConfig(string stateRoot, Uri? modelBaseUrl = null)
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(stateRoot);
        values[HostSettings.PublicBaseUrlKey] = "http://writer.example:18083";
        values[ModelSettings.RoleKey] = ModelSettings.WriterRole;
        values[ModelSettings.ModeKey] = ModelSettings.LiveMode;
        values[ModelSettings.BaseUrlKey] = (modelBaseUrl ?? s_modelPlaceholder).ToString();
        values[ModelSettings.ApiKeyKey] = ModelApiKey;
        values[ModelSettings.FileKey] = "test-model.gguf";
        values[ModelSettings.MaxOutputTokensKey] = "128";
        values[ModelSettings.CallTimeoutKey] = CallTimeout.ToString("c", CultureInfo.InvariantCulture);
        values[ModelSettings.ProbeTimeoutKey] = "00:00:03";
        return values;
    }

    /// <summary>Changes a valid configuration into that of a host with the role <c>translator</c>, which has another model, token cap and a tokenizer file.</summary>
    /// <param name="values">The configuration values.</param>
    public static void UseTranslatorRole(Dictionary<string, string?> values)
    {
        values[ModelSettings.RoleKey] = ModelSettings.TranslatorRole;
        values[ModelSettings.TokenizerFileKey] = s_tokenizerFile;
        values[ModelSettings.FileKey] = "test-translator.gguf";
        values[ModelSettings.MaxOutputTokensKey] = "200";
    }

    /// <summary>Loads the tokenizer of the tests, which takes the place of the real one because its hash is not the pinned one.</summary>
    /// <returns>The encoder.</returns>
    public static UnigramEncoder LoadTokenizer() =>
        UnigramEncoder.Load(s_tokenizerFile, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(s_tokenizerFile))));

    /// <summary>Runs the writer host through <see cref="StartupExit"/> with only error logs collected; a host that starts stops at once.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="configure">More changes to the builder, for example another prompt.</param>
    /// <returns>The exit code and the error log lines.</returns>
    public static async Task<(int ExitCode, IReadOnlyCollection<string> Errors)> RunStartupAsync(IDictionary<string, string?> values, Action<WebApplicationBuilder>? configure = null)
    {
        ListLoggerProvider errors = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(errors);
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        builder.AddWriter();
        SkipLogExport(builder);
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        int exitCode = await StartupExit.RunAsync(app, () =>
        {
            app.MapWriter();
            app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication);
        }).ConfigureAwait(false);
        return (exitCode, errors.Messages);
    }

    /// <summary>Builds the service over a model server, with the corpus in a state root.</summary>
    /// <param name="http">The HTTP client of the model server.</param>
    /// <param name="stateRoot">The state root folder.</param>
    /// <param name="modelBaseUrl">The model server base URL.</param>
    /// <param name="time">The clock of the limit and of the records.</param>
    /// <param name="loggerFactory">The logger factory, or null for none.</param>
    /// <param name="change">Changes to the configuration values.</param>
    /// <returns>The service.</returns>
    public static WriterService CreateService(
        HttpClient http,
        string stateRoot,
        Uri modelBaseUrl,
        TimeProvider time,
        ILoggerFactory? loggerFactory = null,
        Action<Dictionary<string, string?>>? change = null)
    {
        Dictionary<string, string?> values = ValidConfig(stateRoot, modelBaseUrl);
        change?.Invoke(values);
        ModelSettings settings = new();
        Assert.Empty(settings.Populate(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
        ILoggerFactory loggers = loggerFactory ?? NullLoggerFactory.Instance;
        ReplayCorpus corpus = new(stateRoot, loggers.CreateLogger<ReplayCorpus>());
        UnigramEncoder? encoder = settings.Role == ModelSettings.TranslatorRole ? LoadTokenizer() : null;
        return new WriterService(http, WriterPrompt.ForRole(settings.Role), encoder, corpus, Options.Create(settings), time, loggers);
    }

    /// <summary>Sends no log line to the collector, which no test has: the refused export would hold the end of each host for seconds.</summary>
    private static void SkipLogExport(WebApplicationBuilder builder) => builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(null, LogLevel.None);
}
