// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Security.AccessControl;
using System.Security.Principal;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the restart rule of a scheduled preparation (<c>PreparationCounter.programme_id</c>,
/// <c>PreparationCounter.starts</c>), on the fake clock of the programme rig (06:45, slot 07:00).
/// </summary>
public sealed class PreparationCounterTests
{
    private const string ProgrammeId = "2026-12-15";
    private const string CounterOne = """{"programme_id":"2026-12-15","starts":1}""";
    private const string CounterFive = """{"programme_id":"2026-12-15","starts":5}""";

    /// <summary>The first start writes <c>starts</c> 1 before the run begins: the run reads the counter file already written.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_FirstStart_WritesStartsOneBeforeTheRunAsync()
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        using ProgrammeRig rig = await StartAsync(seen);

        // Act
        await PrepareAsync(rig);

        // Assert
        Assert.Equal([CounterOne], seen);
        Assert.Equal(CounterOne, await ReadCounterAsync(rig));
    }

    /// <summary>
    /// A restart during preparation (no running order, no programme-level record) starts the run again as the next start, up to the fifth.
    /// </summary>
    /// <param name="before">The counter file before the start.</param>
    /// <param name="after">The counter file that the run finds.</param>
    [Theory]
    [InlineData(CounterOne, """{"programme_id":"2026-12-15","starts":2}""")]
    [InlineData("""{"programme_id":"2026-12-15","starts":4}""", CounterFive)]
    public async Task PrepareScheduledAsync_RestartDuringPreparation_StartsTheRunAgainAsync(string before, string after)
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        using ProgrammeRig rig = await StartAsync(seen);
        await WriteCounterAsync(rig, before);

        // Act
        await PrepareAsync(rig);

        // Assert
        Assert.Equal([after], seen);
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(ProgrammeId));
    }

    /// <summary>
    /// A running order or a programme-level record for the programme: no run, the counter is unchanged and no record is added.
    /// </summary>
    /// <param name="runningOrder">Whether a running order exists; otherwise a programme-level record does.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareScheduledAsync_RunningOrderOrProgrammeRecordExists_StartsNoRunAsync(bool runningOrder)
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        using ProgrammeRig rig = await StartAsync(seen);
        await WriteCounterAsync(rig, CounterOne);
        if (runningOrder)
        {
            await rig.Services.GetRequiredService<RunningOrderStore>().WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)) with { ProgrammeId = ProgrammeId }, TestContext.Current.CancellationToken);
        }
        else
        {
            await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(ProgrammeId, PlayoutRig.StartAt, AsRunReason.NewsOmitted, TestContext.Current.CancellationToken);
        }

        // Act
        await PrepareAsync(rig);

        // Assert
        Assert.Empty(seen);
        Assert.Equal(CounterOne, await ReadCounterAsync(rig));
        Assert.Equal(runningOrder ? 0 : 1, rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(ProgrammeId).Count);
    }

    /// <summary>
    /// No start left: a start that reads <c>starts</c> 5 with no running order and no programme-level record starts no run and records
    /// <c>preparation_failed</c>.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_StartsFiveAndNothingWritten_RecordsPreparationFailedAsync()
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        using ProgrammeRig rig = await StartAsync(seen);
        await WriteCounterAsync(rig, CounterFive);

        // Act
        await PrepareAsync(rig);

        // Assert
        Assert.Empty(seen);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(ProgrammeId));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationFailed), (record.Kind, record.Outcome, record.Reason));
        Assert.Equal(CounterFive, await ReadCounterAsync(rig));
    }

    /// <summary>The starts are counted for each block: a block whose earlier one has no start left gets its own first start.</summary>
    [Fact]
    public async Task PrepareAsync_TwoBlocks_EachHasItsOwnStartsAsync()
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        using ProgrammeRig rig = await StartAsync(seen);
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();
        PreparationCounter counter = rig.Services.GetRequiredService<PreparationCounter>();
        await counter.WriteAsync("2026-12-15T0700", 5, TestContext.Current.CancellationToken);

        // Act
        await runner.PrepareAsync(rig.Scheduled with { Id = "2026-12-15T0700" }, TestContext.Current.CancellationToken);
        await runner.PrepareAsync(rig.Scheduled with { Id = "2026-12-15T0730" }, TestContext.Current.CancellationToken);

        // Assert
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15T0700"));
        Assert.Equal(AsRunReason.PreparationFailed, record.Reason);
        Assert.Equal(["""{"programme_id":"2026-12-15T0730","starts":1}"""], seen);
    }

    /// <summary>
    /// A counter file that is cut or has no <c>starts</c> does not show how many runs started: one more run starts, and it is counted as
    /// the last one.
    /// </summary>
    /// <param name="counter">The content of the counter file.</param>
    [Theory]
    [InlineData("""{"programme_id":"2026-12-15","st""")]
    [InlineData("""{"programme_id":"2026-12-15"}""")]
    public async Task PrepareScheduledAsync_DamagedCounter_StartsTheLastRunAsync(string counter)
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        using ProgrammeRig rig = await StartAsync(seen);
        await WriteCounterAsync(rig, counter);

        // Act
        await PrepareAsync(rig);

        // Assert
        Assert.Equal([CounterFive], seen);
        Assert.Equal(CounterFive, await ReadCounterAsync(rig));
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(ProgrammeId));
        Assert.Contains("Preparation counter of 2026-12-15 not readable (JsonException); it counts as 4 starts.", rig.Host.Logs.Messages);
    }

    /// <summary>A counter file that cannot be read, because it is held open or its access is denied, leaves one start.</summary>
    /// <param name="denied">Whether the access is denied; otherwise the file is held open without sharing.</param>
    /// <param name="failure">The exception type in the log line.</param>
    [Theory]
    [InlineData(false, "IOException")]
    [InlineData(true, "UnauthorizedAccessException")]
    public async Task ReadAsync_CounterCannotBeRead_LeavesOneStartAsync(bool denied, string failure)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await WriteCounterAsync(rig, CounterOne);
        using FileStream? held = denied ? null : new(rig.CounterPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (denied)
        {
            DenyRead(rig.CounterPath);
        }

        // Act
        int starts = await rig.Services.GetRequiredService<PreparationCounter>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(4, starts);
        Assert.Contains($"Preparation counter of 2026-12-15 not readable ({failure}); it counts as 4 starts.", rig.Host.Logs.Messages);
    }

    /// <summary>Takes the right to read the content of a file from the account of the test; the file stays visible.</summary>
    private static void DenyRead(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using WindowsIdentity account = WindowsIdentity.GetCurrent();
            FileInfo file = new(path);
            FileSecurity security = file.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(account.User!, FileSystemRights.ReadData, AccessControlType.Deny));
            file.SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.None);
        }
    }

    /// <summary>Starts a rig whose workflow is one probe executor that reads the counter file when the run begins.</summary>
    private static Task<ProgrammeRig> StartAsync(ConcurrentQueue<string> seen) =>
        ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(sp => _ =>
        {
            StateRootPaths paths = sp.GetRequiredService<StateRootPaths>();
            RunningOrderStore orders = sp.GetRequiredService<RunningOrderStore>();
            Func<string, string, ValueTask<CounterProbe>> factory = (id, _) => ValueTask.FromResult(new CounterProbe(id, paths, orders, seen));
            ExecutorBinding probe = factory.BindExecutor("probe");
            return new WorkflowBuilder(probe).WithOutputFrom(probe).Build();
        }));

    private static Task PrepareAsync(ProgrammeRig rig) =>
        rig.Services.GetRequiredService<PreparationRunner>().PrepareAsync(rig.Scheduled, TestContext.Current.CancellationToken);

    private static Task<string> ReadCounterAsync(ProgrammeRig rig) => File.ReadAllTextAsync(rig.CounterPath, TestContext.Current.CancellationToken);

    private static Task WriteCounterAsync(ProgrammeRig rig, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.CounterPath)!);
        return File.WriteAllTextAsync(rig.CounterPath, json, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Reads the counter file of its programme when the run begins, writes a running order and ends written.
    /// </summary>
    private sealed class CounterProbe(string id, StateRootPaths paths, RunningOrderStore orders, ConcurrentQueue<string> seen) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            seen.Enqueue(await File.ReadAllTextAsync(paths.Preparation(message.ProgrammeId), cancellationToken).ConfigureAwait(false));
            await orders.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)) with { ProgrammeId = message.ProgrammeId }, cancellationToken).ConfigureAwait(false);
            return ProgrammeOutcome.Written(message.ProgrammeId);
        }
    }
}
