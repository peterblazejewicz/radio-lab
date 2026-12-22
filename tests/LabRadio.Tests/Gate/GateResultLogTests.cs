// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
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
        GateResultLog log = new(new StateRootPaths(this._stateRoot), NullLogger<GateResultLog>.Instance);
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

    /// <summary>Readers dedupe by (<c>programme_id</c>, <c>item_id</c>); the last row wins.</summary>
    [Fact]
    public async Task ReadLatest_RepeatedItem_KeepsTheLastRowAsync()
    {
        // Arrange
        GateResultLog log = new(new StateRootPaths(this._stateRoot), NullLogger<GateResultLog>.Instance);
        GateResult first = new("item-1", GateVerdict.Drop, GateRule.Overlap, "a b c d e f g h", 8, "2026-12-15.1", FeedId, s_at);
        GateResult other = new("item-2", GateVerdict.Pass, null, null, 3, "2026-12-15.1", FeedId, s_at);
        GateResult again = first with { Verdict = GateVerdict.Pass, Rule = null, Token = null, OverlapScore = 2, At = s_at.AddMinutes(5) };
        GateResult otherProgramme = first with { ProgrammeId = "2026-12-15" };
        await log.AppendAsync(first, TestContext.Current.CancellationToken);
        await log.AppendAsync(other, TestContext.Current.CancellationToken);
        await log.AppendAsync(again, TestContext.Current.CancellationToken);
        await log.AppendAsync(otherProgramme, TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<GateResult> rows = log.ReadLatest();

        // Assert
        Assert.Equal(3, rows.Count);
        Assert.Contains(again, rows);
        Assert.Contains(other, rows);
        Assert.Contains(otherProgramme, rows);
        Assert.DoesNotContain(first, rows);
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
            rig.Services.GetRequiredService<GateResultLog>().ReadLatest().Select(r => (r.ItemId, r.Verdict, r.FeedId, r.ProgrammeId)));
    }
}
