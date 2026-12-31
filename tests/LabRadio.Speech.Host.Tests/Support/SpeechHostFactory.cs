// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Speech.Host.Assets;
using LabRadio.Speech.Host.Configuration;
using LabRadio.Speech.Host.Synthesis;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Speech.Host.Tests.Support;

/// <summary>
/// The real speech host on a test server, with the fake synthesiser and the fixed test profile in place of the model
/// and the asset check. The model folder holds only the hand-written token subset; with the real asset check it also
/// holds small stand-in model files, and the manifest pins their hashes.
/// </summary>
internal sealed class SpeechHostFactory : WebApplicationFactory<Program>
{
    public const string ControlToken = "unit-test-control-token-0123456789-abcdef";
    public const string WrongToken = "unit-test-wrong-token-0123456789-abcdefgh";
    public const string PublicBaseUrl = "http://localhost:18081";

    private readonly string _root = Directory.CreateTempSubdirectory("labradio-speech-host-").FullName;
    private readonly Dictionary<string, string?> _settings;
    private readonly AssetManifest? _manifest;

    public SpeechHostFactory(Action<Dictionary<string, string?>>? change = null, bool realAssetCheck = false)
    {
        string modelDir = Directory.CreateDirectory(Path.Combine(this._root, "model")).FullName;
        this.ModelDir = modelDir;
        File.Copy(TestAssets.TokensSubset, Path.Combine(modelDir, AssetManifest.TokensFile));
        if (realAssetCheck)
        {
            this._manifest = TestAssets.CreateManifest(modelDir);
        }

        this.StateRoot = Directory.CreateDirectory(Path.Combine(this._root, "state")).FullName;
        this._settings = new()
        {
            [HostSettings.ControlTokenKey] = ControlToken,
            [HostSettings.PortKey] = "18081",
            [HostSettings.StateRootKey] = this.StateRoot,
            [HostSettings.OtlpEndpointKey] = "http://127.0.0.1:4317",
            [HostSettings.OtlpHeadersKey] = HostSettings.OtlpApiKeyHeader + "=test-key",
            [HostSettings.PublicBaseUrlKey] = PublicBaseUrl,
            [SpeechSettings.ModelDirKey] = modelDir,
            [SpeechSettings.EspeakDataDirKey] = TestAssets.EspeakDataDir,
            [SpeechSettings.SidKey] = "0",
            [SpeechSettings.SpeedKey] = "1.0",
            [SpeechSettings.NumThreadsKey] = "1",
            [SpeechSettings.HardLimitKey] = "00:01:00",
            [SpeechSettings.MaxCharactersKey] = "50",
        };
        change?.Invoke(this._settings);
    }

    public FakeSynthesiser Synthesiser { get; } = new();

    /// <summary>Gets the error log lines of the host, each with the text of its exception, if any.</summary>
    public ConcurrentQueue<string> Errors { get; } = new();

    public string StateRoot { get; }

    /// <summary>Gets the configuration values of the host.</summary>
    public IReadOnlyDictionary<string, string?> Settings => this._settings;

    /// <summary>Gets the model folder.</summary>
    public string ModelDir { get; }

    /// <summary>Gets a value indicating whether the host has resolved the synthesiser.</summary>
    public bool SynthesiserResolved { get; private set; }

    /// <summary>Creates a client that sends the given bearer token (null: no header) and records each status code.</summary>
    public (HttpClient Client, StatusRecorder Recorder) CreateTokenClient(string? token)
    {
        StatusRecorder recorder = new(token);
        return (this.CreateDefaultClient(recorder), recorder);
    }

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach ((string key, string? value) in this._settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(new ErrorLog(this.Errors)));

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ISynthesiser>(_ =>
            {
                this.SynthesiserResolved = true;
                return this.Synthesiser;
            });
            if (this._manifest is null)
            {
                services.AddSingleton(TestAssets.Profile);
            }
            else
            {
                services.AddSingleton(this._manifest);
            }
        });
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            this.Synthesiser.Dispose();
            if (Directory.Exists(this._root))
            {
                Directory.Delete(this._root, recursive: true);
            }
        }
    }

    /// <summary>Collects the error log lines.</summary>
    private sealed class ErrorLog(ConcurrentQueue<string> errors) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (this.IsEnabled(logLevel))
            {
                errors.Enqueue(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
            }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Sets the bearer header and records the status code of every response.</summary>
    internal sealed class StatusRecorder(string? token) : DelegatingHandler
    {
        public List<HttpStatusCode> Codes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, token);
            }

            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            this.Codes.Add(response.StatusCode);
            return response;
        }
    }
}
