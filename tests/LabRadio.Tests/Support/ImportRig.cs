// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Pairs.Import;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Shared.Processes;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>The result of one import run.</summary>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Console">The console lines of the run.</param>
/// <param name="Log">The import log records that the run appended.</param>
/// <param name="Messages">The log messages of the run.</param>
internal sealed record ImportResult(int ExitCode, IReadOnlyList<string> Console, IReadOnlyList<JsonElement> Log, IReadOnlyCollection<string> Messages)
{
    /// <summary>The import log records of one event.</summary>
    /// <param name="name">The event name.</param>
    /// <returns>The records in order.</returns>
    public IReadOnlyList<JsonElement> Events(string name) => [.. this.Log.Where(r => r.GetProperty(Field(nameof(ClipRecord.Event))).GetString() == name)];

    /// <summary>The clip record of an audio id; fails when there is not exactly one.</summary>
    /// <param name="audioId">The audio id.</param>
    /// <returns>The record.</returns>
    public JsonElement Clip(long audioId) => Assert.Single(this.Events(ImportLog.ClipEvent), r => r.GetProperty(Field(nameof(ClipRecord.AudioId))).GetInt64() == audioId);

    private static string Field(string property) => StateJson.Options.PropertyNamingPolicy!.ConvertName(property);
}

/// <summary>
/// The import under test: an import state root alone in a temporary parent folder, the export fixtures in
/// <c>import/exports/</c>, a fake FFmpeg file outside the parent, the fake clock, the fake clip server and the scripted runner, and
/// the import settings through the production key constants. A run advances the fake clock by each delay the import waits, but
/// never by a request timeout: a test that needs a timeout advances it itself.
/// </summary>
internal sealed class ImportRig : IDisposable
{
    /// <summary>The fake-clock start of every rig.</summary>
    public static readonly DateTimeOffset Start = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The request timeout of the rig: no crawl delay, backoff or <c>Retry-After</c> of the tests equals it.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(97);

    private const int MaxTimers = 400;

    private readonly string _rigRoot;

    private ImportRig(string rigRoot, FakeClipServer server, TrackingTimeProvider time)
    {
        this._rigRoot = rigRoot;
        this.Server = server;
        this.Time = time;
        this.Parent = Path.Combine(rigRoot, "parent");
        this.StateRoot = Path.Combine(this.Parent, "root");
        this.FfmpegPath = Path.Combine(rigRoot, "tools", "ffmpeg.exe");
        string exports = new ImportPaths(this.StateRoot).Exports;
        Directory.CreateDirectory(exports);
        Directory.CreateDirectory(Path.GetDirectoryName(this.FfmpegPath)!);
        File.WriteAllBytes(this.FfmpegPath, []);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tatoeba")))
        {
            File.Copy(file, Path.Combine(exports, Path.GetFileName(file)));
        }

        this.Settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [ImportSettings.ClipHostKey] = server.Origin.GetLeftPart(UriPartial.Authority),
            [ImportSettings.RedirectLimitKey] = "5",
            [ImportSettings.MaxClipBytesKey] = "1048576",
            [ImportSettings.LoudnessFloorKey] = "-22",
            [ImportSettings.RequestTimeoutKey] = RequestTimeout.ToString("c", CultureInfo.InvariantCulture),
            [ImportSettings.FfmpegPathKey] = this.FfmpegPath,
            [ImportSettings.StateRootKey] = this.StateRoot,
        };
    }

    /// <summary>Gets the temporary parent folder; it holds only <see cref="StateRoot"/>.</summary>
    public string Parent { get; }

    /// <summary>Gets the import state root.</summary>
    public string StateRoot { get; }

    /// <summary>Gets the path of the fake FFmpeg file, outside <see cref="Parent"/>.</summary>
    public string FfmpegPath { get; }

    /// <summary>Gets the fake clip server.</summary>
    public FakeClipServer Server { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the scripted runner, the fake loudness tool.</summary>
    public ScriptedProcessRunner Runner { get; } = new();

    /// <summary>Gets the import settings of the next run; a test may change or remove a key.</summary>
    public Dictionary<string, string?> Settings { get; }

    /// <summary>Gets or sets services added after the rig's own, for an answer that the clip server cannot send; null adds none.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; set; }

    /// <summary>Gets the path of the pair pool.</summary>
    public string PoolPath => new ImportPaths(this.StateRoot).Pool;

    /// <summary>Starts a rig with its clip server.</summary>
    /// <returns>The rig.</returns>
    public static async Task<ImportRig> StartAsync()
    {
        TrackingTimeProvider time = new(Start);
        FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return new ImportRig(Directory.CreateTempSubdirectory("labradio-import-").FullName, server, time);
    }

    /// <summary>The path of a file or folder under the state root.</summary>
    /// <param name="relative">The relative path, with <c>/</c>.</param>
    /// <returns>The full path.</returns>
    public string Under(string relative) => Path.Combine(this.StateRoot, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Reads the pool records.</summary>
    /// <returns>The records, by pair id.</returns>
    public IReadOnlyList<PairRecord> Pool() =>
        [.. File.ReadAllLines(this.PoolPath).Where(l => l.Length > 0).Select(l => JsonSerializer.Deserialize<PairRecord>(l, StateJson.Options)!).OrderBy(r => r.PairId)];

    /// <summary>Runs the import once to its exit, with the test's token.</summary>
    /// <returns>The result.</returns>
    public Task<ImportResult> RunAsync() => this.RunWithInterruptAsync(TestContext.Current.CancellationToken);

    /// <summary>Runs the import once to its exit.</summary>
    /// <param name="interrupt">The run's token, for Ctrl+C.</param>
    /// <returns>The result.</returns>
    public async Task<ImportResult> RunWithInterruptAsync(CancellationToken interrupt)
    {
        string logPath = new ImportPaths(this.StateRoot).Log;
        int before = File.Exists(logPath) ? File.ReadAllLines(logPath).Length : 0;
        using ListLoggerProvider logs = new();
        using StringWriter console = new();
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(this.Settings).Build();
        Task<int> run = ImportApp.RunAsync(
            configuration,
            services =>
            {
                services.AddSingleton<TimeProvider>(this.Time);
                services.AddSingleton<IProcessRunner>(this.Runner);
                services.AddLogging(logging => logging.AddProvider(logs));
                this.Server.PinClipClient(services);
                this.ConfigureServices?.Invoke(services);
            },
            console,
            interrupt);
        await this.Time.AdvanceTimersUntilAsync(run, MaxTimers, ignore: RequestTimeout).ConfigureAwait(false);
        int exitCode = await run.ConfigureAwait(false);
        IReadOnlyList<JsonElement> log = File.Exists(logPath)
            ? [.. File.ReadAllLines(logPath).Skip(before).Select(l => JsonElement.Parse(l))]
            : [];
        string[] lines = console.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return new ImportResult(exitCode, [.. lines.Select(l => l.TrimEnd('\r'))], log, [.. logs.Messages]);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Server.Dispose();
        this.Time.Dispose();
        Directory.Delete(this._rigRoot, recursive: true);
    }
}
