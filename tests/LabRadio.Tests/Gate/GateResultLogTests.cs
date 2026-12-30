// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the gate result log <c>gate/gate-results.jsonl</c>.</summary>
public sealed class GateResultLogTests : IDisposable
{
    private const string FeedId = "mainichi-en";
    private static readonly DateTimeOffset s_at = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-gate-log-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each appended row carries <c>programme_id</c>, <c>feed_id</c> and <c>at</c>.</summary>
    [Fact]
    public async Task AppendAsync_Result_WritesOneRowWithProgrammeFeedAndTimeAsync()
    {
        // Arrange
        GateResultLog log = new(new StateRootPaths(this._stateRoot));
        GateResult result = new("item-1", GateVerdict.Drop, GateRule.Name, "Kobe", 2, "2026-12-15", FeedId, s_at);

        // Act
        await log.AppendAsync(result, TestContext.Current.CancellationToken);

        // Assert
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(this._stateRoot, "gate", "gate-results.jsonl"), TestContext.Current.CancellationToken);
        using JsonDocument row = JsonDocument.Parse(Assert.Single(lines));
        Assert.Equal("2026-12-15", row.RootElement.GetProperty("programme_id").GetString());
        Assert.Equal(FeedId, row.RootElement.GetProperty("feed_id").GetString());
        Assert.Equal("2026-12-15T06:45:00+00:00", row.RootElement.GetProperty("at").GetString());
        Assert.Equal("drop", row.RootElement.GetProperty("verdict").GetString());
        Assert.Equal("name", row.RootElement.GetProperty("rule").GetString());
    }

    /// <summary>Rows that many callers append at once are all in the file, each on a line of its own.</summary>
    [Fact]
    public async Task AppendAsync_ManyCallersAtOnce_KeepsEveryRowAsync()
    {
        // Arrange
        GateResultLog log = new(new StateRootPaths(this._stateRoot));
        GateResult[] results = [.. Enumerable.Range(1, 20).Select(i => new GateResult($"item-{i}", GateVerdict.Pass, null, null, 3, "2026-12-15", FeedId, s_at))];

        // Act
        await Task.WhenAll(results.Select(result => log.AppendAsync(result, TestContext.Current.CancellationToken)));

        // Assert
        (IReadOnlyList<GateResult> rows, int skipped) = this.ReadRows();
        Assert.Equal(0, skipped);
        Assert.Equal(results.ToHashSet(), rows.ToHashSet());
        Assert.Equal(20, (await File.ReadAllLinesAsync(Path.Combine(this._stateRoot, "gate", "gate-results.jsonl"), TestContext.Current.CancellationToken)).Length);
    }

    /// <summary>After a row that could not be written and one whose caller gave up, the next row is written.</summary>
    [Fact]
    public async Task AppendAsync_AfterFailedAndCancelledRow_WritesNextRowAsync()
    {
        // Arrange
        GateResultLog log = new(new StateRootPaths(this._stateRoot));
        GateResult result = new("item-1", GateVerdict.Pass, null, null, 3, "2026-12-15", FeedId, s_at);
        string file = Path.Combine(this._stateRoot, "gate", "gate-results.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        // Act
        Exception? failed;
        using (new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            failed = await Record.ExceptionAsync(() => log.AppendAsync(result, TestContext.Current.CancellationToken));
        }

        Exception? cancelled = await Record.ExceptionAsync(() => log.AppendAsync(result, new CancellationToken(canceled: true)));
        await log.AppendAsync(result, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<IOException>(failed);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelled);
        Assert.Equal(result, Assert.Single(this.ReadRows().Records));
    }

    /// <summary>
    /// Over a scheduled run of the first news feed and a development run of the fallback news feed, every gate row, passed or
    /// dropped, carries the feed id and the programme id of its run.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FirstFeedAndFallbackFeedRuns_EveryGateRowCarriesItsRunsFeedAndProgrammeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("Kawa opened 9 docks."), ModelStep.Reply("The park opens."), ModelStep.Reply("Kawa opened 9 piers."));

        // Act
        await rig.Create<NewsExecutor>("news").HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Docks open")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window(programmeId: "2026-12-15")),
            TestContext.Current.CancellationToken);
        await rig.Create<NewsExecutor>("news").HandleAsync(
            new SelectedItems([ProgrammeRig.NipponItem("c", "Park opens"), ProgrammeRig.NipponItem("d", "Piers open")], DirectorTestHost.NipponFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window(programmeId: "2026-12-15.1")),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                ("https://feed.example/a", GateVerdict.Pass, "mainichi-en", "2026-12-15"),
                ("https://feed.example/b", GateVerdict.Drop, "mainichi-en", "2026-12-15"),
                ("https://news.example/c", GateVerdict.Pass, "nippon-en", "2026-12-15.1"),
                ("https://news.example/d", GateVerdict.Drop, "nippon-en", "2026-12-15.1"),
            ],
            rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows.Select(r => (r.ItemId, r.Verdict, r.FeedId, r.ProgrammeId)));
    }

    /// <summary>The rows of the log file and the number of its lines that do not parse.</summary>
    private (IReadOnlyList<GateResult> Records, int Skipped) ReadRows() =>
        JsonLines.ReadCounted<GateResult>(new StateRootPaths(this._stateRoot).GateResults, NullLogger.Instance);
}
