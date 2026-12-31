// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for <see cref="CheckpointStore"/> and <see cref="BuildStamp"/>: the file form and order, what a cut write and a damaged file
/// give, a write that fails, the form that the workflow package gives to the checkpoints of real runs, and the kill of a process that
/// writes checkpoints.
/// </summary>
public sealed partial class CheckpointStoreTests : IDisposable
{
    private const string ProgrammeId = "2026-12-15";

    /// <summary>The environment variable that names the state root of the explicit writer test.</summary>
    private const string WriterRootVariable = "LABRADIO_TEST_CHECKPOINT_ROOT";

    /// <summary>A state root of this test's own; the store creates it, so a test that does not write leaves no folder.</summary>
    private readonly string _stateRoot = Path.Combine(Path.GetTempPath(), "labradio-checkpoints-" + Path.GetRandomFileName());
    private readonly ListLoggerProvider _logs = new();
    private readonly LoggerFactory _loggers;
    private readonly CheckpointStore _store;

    /// <summary>Initializes a new instance of the <see cref="CheckpointStoreTests"/> class with a store on a state root that does not exist yet.</summary>
    public CheckpointStoreTests()
    {
        this._loggers = new LoggerFactory([this._logs]);
        this._store = this.NewStore(this._stateRoot);
    }

    private string Folder => Path.Combine(this._stateRoot, "checkpoints", ProgrammeId);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        if (Directory.Exists(this._stateRoot))
        {
            Directory.Delete(this._stateRoot, recursive: true);
        }
    }

    /// <summary>
    /// A checkpoint is one file of the programme's folder, named by a six-digit sequence and an id of letters and digits; it holds the
    /// build stamp and the package's JSON unchanged, and nothing else.
    /// </summary>
    [Fact]
    public async Task CreateCheckpointAsync_FirstCheckpoint_WritesTheContractFileAsync()
    {
        // Arrange
        JsonElement value = PackageCheckpoint(step: 1, queued: """{"pairs":[{}]}""");

        // Act
        CheckpointInfo info = await this._store.CreateCheckpointAsync(ProgrammeId, value);

        // Assert
        Assert.Equal(ProgrammeId, info.SessionId);
        Assert.Matches("^[A-Za-z0-9]+$", info.CheckpointId);
        string file = Assert.Single(Directory.EnumerateFileSystemEntries(this.Folder));
        Assert.Equal("000001-" + info.CheckpointId + ".json", Path.GetFileName(file));
        using JsonDocument written = JsonDocument.Parse(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
        Assert.Equal(["build", "checkpoint"], written.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(BuildStamp.Current, written.RootElement.GetProperty("build").GetString());
        Assert.True(JsonElement.DeepEquals(value, written.RootElement.GetProperty("checkpoint")));
    }

    /// <summary>With no folder of the programme the index is empty and there is no newest checkpoint.</summary>
    [Fact]
    public async Task RetrieveIndexAsync_NoFolder_IsEmptyAsync()
    {
        // Arrange
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // Act
        IEnumerable<CheckpointInfo> index = await this._store.RetrieveIndexAsync(ProgrammeId);
        StoredCheckpoint? newest = await this._store.ReadNewestAsync(ProgrammeId, cancellationToken);

        // Assert
        Assert.Empty(index);
        Assert.Null(newest);
        Assert.False(Directory.Exists(this.Folder));
    }

    /// <summary>
    /// The index lists the checkpoints of the programme oldest first, by the number of the sequence and not by the text of the file
    /// name, whether or not a parent is given; another programme's checkpoints and files with another form of name are not in it.
    /// </summary>
    [Fact]
    public async Task RetrieveIndexAsync_SeveralFiles_ListsOldestFirstAsync()
    {
        // Arrange
        this.WriteFile("1000000-c3.json", "{}");
        this.WriteFile("999999-b2.json", "{}");
        this.WriteFile("000002-a1.json", "{}");
        this.WriteFile("notes-a.json", "{}");
        this.WriteFile("choices.json", "{}");
        this.WriteFile("000009-.json", "{}");
        await this._store.CreateCheckpointAsync("2026-12-16", PackageCheckpoint(step: 0, queued: "{}"));

        // Act
        IEnumerable<CheckpointInfo> index = await this._store.RetrieveIndexAsync(ProgrammeId);
        IEnumerable<CheckpointInfo> withParent = await this._store.RetrieveIndexAsync(ProgrammeId, new CheckpointInfo(ProgrammeId, "a1"));

        // Assert
        CheckpointInfo[] expected = [new(ProgrammeId, "a1"), new(ProgrammeId, "b2"), new(ProgrammeId, "c3")];
        Assert.Equal(expected, index);
        Assert.Equal(expected, withParent);
    }

    /// <summary>The next sequence is the highest of the folder plus one, also after files that an earlier run left.</summary>
    [Fact]
    public async Task CreateCheckpointAsync_LeftFiles_GoesOnAfterTheHighestSequenceAsync()
    {
        // Arrange
        this.WriteFile("000003-left1.json", "{}");
        this.WriteFile("000041-left2.json", "{}");

        // Act
        CheckpointInfo first = await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 0, queued: "{}"));
        CheckpointInfo second = await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 1, queued: "{}"));

        // Assert
        Assert.Equal(
            ["000003-left1.json", "000041-left2.json", "000042-" + first.CheckpointId + ".json", "000043-" + second.CheckpointId + ".json"],
            Directory.EnumerateFiles(this.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>A checkpoint is read back by its id, also when it is not the newest; an id that the folder does not hold is an error.</summary>
    [Fact]
    public async Task RetrieveCheckpointAsync_KnownAndUnknownId_GivesTheValueOrThrowsAsync()
    {
        // Arrange
        JsonElement value = PackageCheckpoint(step: 1, queued: """{"pairs":[{}]}""");
        CheckpointInfo older = await this._store.CreateCheckpointAsync(ProgrammeId, value);
        await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 2, queued: "{}"));

        // Act
        JsonElement read = await this._store.RetrieveCheckpointAsync(ProgrammeId, older);
        Exception? unknown = await Record.ExceptionAsync(() => this._store.RetrieveCheckpointAsync(ProgrammeId, new CheckpointInfo(ProgrammeId, "none")).AsTask());

        // Assert
        Assert.True(JsonElement.DeepEquals(value, read));
        Assert.IsType<KeyNotFoundException>(unknown);
    }

    /// <summary>
    /// A write that was cut leaves a temporary file beside the older files: it is not in the index, and the newest whole file is the
    /// one that is read.
    /// </summary>
    [Fact]
    public async Task ReadNewestAsync_TemporaryFileOfACutWrite_ReadsTheNewestWholeFileAsync()
    {
        // Arrange
        CheckpointInfo first = await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 4, queued: """{"pairs":[{}]}"""));
        CheckpointInfo second = await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 5, queued: """{"running-order":[{},{}]}"""));
        this.WriteFile("000003-cut.json.tmp", """{"build":"b","checkp""");

        // Act
        IEnumerable<CheckpointInfo> index = await this._store.RetrieveIndexAsync(ProgrammeId);
        StoredCheckpoint? newest = await this._store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([first, second], index);
        Assert.Equal(new StoredCheckpoint(second, BuildStamp.Current, 5, false), newest);
    }

    /// <summary>
    /// A checkpoint that cannot be written, here because a file sits at the folder's path, costs one log line that names the exception
    /// type and no path; the caller gets its checkpoint info and no exception.
    /// </summary>
    [Fact]
    public async Task CreateCheckpointAsync_FileAtTheFolderPath_LogsOneLineAndReturnsTheInfoAsync()
    {
        // Arrange
        Directory.CreateDirectory(Path.GetDirectoryName(this.Folder)!);
        await File.WriteAllTextAsync(this.Folder, "a file", TestContext.Current.CancellationToken);

        // Act
        CheckpointInfo info = await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 1, queued: "{}"));

        // Assert
        Assert.Equal(ProgrammeId, info.SessionId);
        Assert.Equal("Checkpoint of 2026-12-15 not written (IOException); the preparation goes on without it.", Assert.Single(this._logs.Messages));
        Assert.Empty(await this._store.RetrieveIndexAsync(ProgrammeId));
        Assert.Equal("a file", await File.ReadAllTextAsync(this.Folder, TestContext.Current.CancellationToken));
    }

    /// <summary>A newest file that is cut, or has no build, checkpoint, step number or queue of messages, is damaged.</summary>
    /// <param name="content">The content of the file.</param>
    [Theory]
    [InlineData("")]
    [InlineData("""{"build":"b","checkpoint":{"stepNumber":1,"runnerData":{"queuedMessages":{""")]
    [InlineData("""{"checkpoint":{"stepNumber":1,"runnerData":{"queuedMessages":{}}}}""")]
    [InlineData("""{"build":null,"checkpoint":{"stepNumber":1,"runnerData":{"queuedMessages":{}}}}""")]
    [InlineData("""{"build":"b"}""")]
    [InlineData("""{"build":"b","checkpoint":null}""")]
    [InlineData("""{"build":"b","checkpoint":[]}""")]
    [InlineData("""{"build":"b","checkpoint":{"runnerData":{"queuedMessages":{}}}}""")]
    [InlineData("""{"build":"b","checkpoint":{"stepNumber":1}}""")]
    [InlineData("""{"build":"b","checkpoint":{"stepNumber":1,"runnerData":{}}}""")]
    [InlineData("""{"build":"b","checkpoint":{"stepNumber":1,"runnerData":{"queuedMessages":null}}}""")]
    [InlineData("""{"build":"b","checkpoint":{"stepNumber":1,"runnerData":{"queuedMessages":{"pairs":null}}}}""")]
    public async Task ReadNewestAsync_DamagedFile_ThrowsJsonExceptionAsync(string content)
    {
        // Arrange
        await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 0, queued: "{}"));
        this.WriteFile("000002-damaged.json", content);

        // Act
        Exception? exception = await Record.ExceptionAsync(() => this._store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<JsonException>(exception, exactMatch: false);
    }

    /// <summary>A checkpoint is finished when no receiver has a message; an empty list under a receiver is no message.</summary>
    /// <param name="queued">The queued messages of the package's JSON.</param>
    /// <param name="finished">Whether the run of the checkpoint is finished.</param>
    [Theory]
    [InlineData("{}", true)]
    [InlineData("""{"pairs":[]}""", true)]
    [InlineData("""{"pairs":[],"podcast":[]}""", true)]
    [InlineData("""{"pairs":[],"podcast":[{}]}""", false)]
    [InlineData("""{"pairs":[{}]}""", false)]
    public async Task ReadNewestAsync_QueuedMessages_FinishedWhenNoReceiverHasOneAsync(string queued, bool finished)
    {
        // Arrange
        CheckpointInfo info = await this._store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step: 3, queued));

        // Act
        StoredCheckpoint? newest = await this._store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new StoredCheckpoint(info, BuildStamp.Current, 3, finished), newest);
    }

    /// <summary>
    /// A real run of the programme workflow leaves one checkpoint per superstep. The last one has a step number and an empty queue of
    /// messages and reads as finished; each earlier one has a queued message and does not.
    /// </summary>
    [Fact]
    public async Task ReadNewestAsync_CheckpointsOfARealRun_OnlyTheLastIsFinishedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        CheckpointStore store = rig.Services.GetRequiredService<CheckpointStore>();
        await RunAsync(rig, store);
        List<(int Step, int Messages)> written = [];
        List<(int Step, bool Finished)> read = [];

        // Act
        foreach (string file in CheckpointFiles(rig).Reverse())
        {
            using JsonDocument content = JsonDocument.Parse(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
            JsonElement checkpoint = content.RootElement.GetProperty("checkpoint");
            JsonElement queued = checkpoint.GetProperty("runnerData").GetProperty("queuedMessages");
            written.Add((checkpoint.GetProperty("stepNumber").GetInt32(), queued.EnumerateObject().Sum(receiver => receiver.Value.GetArrayLength())));
            StoredCheckpoint newest = Assert.IsType<StoredCheckpoint>(await store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken));
            read.Add((newest.Step, newest.Finished));

            // The next older file is the newest one of the next read.
            File.Delete(file);
        }

        // Assert
        Assert.Equal([(3, true), (2, false), (1, false), (0, false)], read);
        Assert.Equal([3, 2, 1, 0], written.Select(w => w.Step));
        Assert.Equal(0, written[0].Messages);
        Assert.All(written.Skip(1), w => Assert.True(w.Messages > 0));
    }

    /// <summary>The workflow package resumes from the newest unfinished checkpoint of the store, and the resumed run ends with the outcome.</summary>
    [Fact]
    public async Task ReadNewestAsync_LastCheckpointMissing_ThePackageResumesFromTheOneBeforeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        CheckpointStore store = rig.Services.GetRequiredService<CheckpointStore>();
        await RunAsync(rig, store);
        File.Delete(CheckpointFiles(rig)[^1]);

        // Act
        StoredCheckpoint newest = Assert.IsType<StoredCheckpoint>(await store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken));
        Assert.False(newest.Finished, "A resume of a finished run waits for ever.");
        object output = await OutputOfAsync(await InProcessExecution.ResumeStreamingAsync(
            ProgrammeWorkflow.Build(rig.Services, resumed: true), newest.Info, CheckpointManager.CreateJson(store), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written(ProgrammeId), output);
    }

    /// <summary>The build stamp holds the module version id of every assembly of this repository that the checkpoints of one run name.</summary>
    [Fact]
    public async Task BuildStamp_CheckpointsOfARealRun_CoversEveryNamedAssemblyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();

        // Act
        await RunAsync(rig, rig.Services.GetRequiredService<CheckpointStore>());

        // Assert
        SortedSet<string> named = new(StringComparer.Ordinal);
        foreach (string file in CheckpointFiles(rig))
        {
            named.UnionWith(RepositoryAssembly().Matches(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Select(m => m.Value));
        }

        Assert.Superset(new HashSet<string> { "LabRadio.Contracts", "LabRadio.Director.Host" }, named);
        Assert.All(named, name => Assert.Contains(Assembly.Load(name).ManifestModule.ModuleVersionId.ToString(), BuildStamp.Current, StringComparison.Ordinal));
    }

    /// <summary>The build stamp holds the module version ids of the director host, the contracts, the shared project and the workflow package.</summary>
    [Fact]
    public void BuildStamp_Current_HoldsTheFourModuleVersionIds()
    {
        // Arrange
        Type[] types = [typeof(DirectorApp), typeof(SegmentResult), typeof(AtomicFile), typeof(CheckpointInfo)];

        // Act
        string stamp = BuildStamp.Current;

        // Assert
        Assert.All(types, type => Assert.Contains(type.Module.ModuleVersionId.ToString(), stamp, StringComparison.Ordinal));
    }

    /// <summary>
    /// A process that writes checkpoints without a pause is killed: a new store on its folder lists every checkpoint and reads the
    /// newest one whole. The process is this test program, started again with the explicit writer test only.
    /// </summary>
    [Fact]
    public async Task ReadNewestAsync_WriterProcessKilled_ReadsTheNewestCheckpointAsync()
    {
        // Arrange
        const int SeveralFiles = 5;
        using Process writer = this.StartWriter();
        try
        {
            Task<string> output = writer.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await Eventually.HoldsAsync(() => writer.HasExited || (Directory.Exists(this.Folder) && Directory.EnumerateFiles(this.Folder, "*.json").Count() >= SeveralFiles));
            if (writer.HasExited)
            {
                Assert.Fail("The writer process ended by itself: " + await output.ConfigureAwait(true));
            }

            // Act
            writer.Kill(entireProcessTree: true);
            await writer.WaitForExitAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            await EndAsync(writer);
        }

        CheckpointStore store = this.NewStore(this._stateRoot);
        int listed = (await store.RetrieveIndexAsync(ProgrammeId)).Count();
        StoredCheckpoint? newest = await store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken);
        string newestFile = Directory.EnumerateFiles(this.Folder, "*.json").Max(StringComparer.Ordinal)!;

        // The system can hold the temporary file of a killed writer for a moment after its exit, and the clean-up would fail on it.
        await Eventually.HoldsAsync(this.TemporaryFilesAreDeleted);

        // Assert
        Assert.True(listed >= SeveralFiles, $"{listed} checkpoints");
        Assert.NotNull(newest);
        Assert.Equal($"{newest.Step:D6}-{newest.Info.CheckpointId}.json", Path.GetFileName(newestFile));
        Assert.Equal((listed, BuildStamp.Current, false), (newest.Step, newest.Build, newest.Finished));
    }

    /// <summary>
    /// Writes checkpoints through a store without a pause, each with its sequence as the step number, to the state root of
    /// <c>LABRADIO_TEST_CHECKPOINT_ROOT</c>, until its standard input ends: the test that starts it kills it, and when that test
    /// program is gone too, the input ends and so does this one.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task CreateCheckpointAsync_EnvironmentStateRoot_WritesUntilTheInputEndsAsync()
    {
        // Arrange
        CheckpointStore store = this.NewStore(ReplaySeed.FromEnvironment(WriterRootVariable));
        using Stream input = Console.OpenStandardInput();
        Task ended = Task.Run(input.ReadByte, TestContext.Current.CancellationToken);

        // Act
        int step = 0;
        do
        {
            step++;
            await store.CreateCheckpointAsync(ProgrammeId, PackageCheckpoint(step, """{"pairs":[{}]}"""));
        }
        while (!ended.IsCompleted);

        // Assert
        Assert.Equal(step, (await store.RetrieveIndexAsync(ProgrammeId)).Count());
    }

    /// <summary>A checkpoint in the form of the workflow package, shortened.</summary>
    private static JsonElement PackageCheckpoint(int step, string queued) =>
        JsonElement.Parse($$$"""
            {"stepNumber":{{{step}}},"workflow":{},"runnerData":{"instantiatedExecutors":["news"],"queuedMessages":{{{queued}}},"outstandingRequests":[]},"stateData":{},"edgeStateData":{}}
            """);

    /// <summary>A rig with one news item, a pair pool and a stored episode, so that every record of a full running order is in the run.</summary>
    private static async Task<ProgrammeRig> StartRigAsync()
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync().ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        return rig;
    }

    /// <summary>Runs the programme workflow of the rig once to its end, with its checkpoints in the store; the outcome is written.</summary>
    private static async Task RunAsync(ProgrammeRig rig, CheckpointStore store)
    {
        StreamingRun run = await InProcessExecution.RunStreamingAsync(
            ProgrammeWorkflow.Build(rig.Services, resumed: false), ProgrammeRig.Window(), CheckpointManager.CreateJson(store), ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.Equal(ProgrammeOutcome.Written(ProgrammeId), await OutputOfAsync(run).ConfigureAwait(false));
    }

    /// <summary>The checkpoint files of the rig's programme, oldest first, without the choice file that lies beside them.</summary>
    private static string[] CheckpointFiles(ProgrammeRig rig) =>
        [.. Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "checkpoints", ProgrammeId), "*-*.json").Order(StringComparer.Ordinal)];

    /// <summary>Watches a run to its end and gives its one output; an error event fails the test.</summary>
    private static async Task<object> OutputOfAsync(StreamingRun run)
    {
        List<object> outputs = [];
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                Assert.False(evt is WorkflowErrorEvent or ExecutorFailedEvent, evt.ToString());
                if (evt is WorkflowOutputEvent { Data: { } data })
                {
                    outputs.Add(data);
                }
            }
        }

        return Assert.Single(outputs);
    }

    /// <summary>Ends a process that still runs, so that none outlives its test.</summary>
    private static async Task EndAsync(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    [GeneratedRegex(@"LabRadio(?:\.\w+)+(?=, Version=)")]
    private static partial Regex RepositoryAssembly();

    /// <summary>
    /// Starts this test program again with the writer test only and this test's state root. The program runs as its own executable, or
    /// as an assembly of the <c>dotnet</c> host; the second form names the assembly first.
    /// </summary>
    private Process StartWriter()
    {
        string program = Environment.ProcessPath!;
        ProcessStartInfo start = new(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(typeof(CheckpointStoreTests).Assembly.Location);
        }

        foreach (string argument in new[] { "-explicit", "only", "-method", typeof(CheckpointStoreTests).FullName + "." + nameof(this.CreateCheckpointAsync_EnvironmentStateRoot_WritesUntilTheInputEndsAsync) })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment[WriterRootVariable] = this._stateRoot;
        return Process.Start(start)!;
    }

    /// <summary>Deletes the temporary files of this test's state root as the start-up does; false while one is still held.</summary>
    private bool TemporaryFilesAreDeleted()
    {
        try
        {
            AtomicFile.DeleteTempFiles(this._stateRoot);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private CheckpointStore NewStore(string stateRoot) => new(new StateRootPaths(stateRoot), this._loggers.CreateLogger<CheckpointStore>());

    /// <summary>Writes a file by hand into the programme's folder.</summary>
    private void WriteFile(string name, string content)
    {
        Directory.CreateDirectory(this.Folder);
        File.WriteAllText(Path.Combine(this.Folder, name), content);
    }
}
