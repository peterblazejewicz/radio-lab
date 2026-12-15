// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Preparation from a replay corpus (US5 independent test, SC-009: same results): a programme prepared against the fake writer in
/// <c>live</c> mode records the corpus; 2 preparations in <c>replay</c> mode from the same items and that corpus give the same briefs,
/// <c>GateResult</c>s and <c>RunningOrder</c> entries, with no request to the model server.
/// </summary>
public sealed class ReplayPreparationTests
{
    /// <summary>2 of 2 replay preparations equal the live preparation that recorded the corpus.</summary>
    [Fact]
    public async Task RunAsync_SameItemsAndCorpusTwice_GiveTheSameResultsAsync()
    {
        // Arrange
        FeedItem[] items =
        [
            ProgrammeRig.Item("a", "Hall opens"),
            ProgrammeRig.Item("b", "Halls open"),
            ProgrammeRig.Item("c", "Docks open"),
            ProgrammeRig.Item("d", "Parks open"),
        ];
        using ProgrammeRig live = await ProgrammeRig.StartAsync();
        await live.StoreAsync(items);
        live.Model.Script(
            ModelStep.Reply("The hall opens."),
            ModelStep.Reply("Kawa opened 9 halls."),
            ModelStep.Reply("Docks open today.", reasoning: "I should restate it."),
            ModelStep.Reply("The parks are open."));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), await live.RunAsync("2026-12-15.1"));
        using ProgrammeRig replay = await ProgrammeRig.StartAsync(values => values[WriterSettings.ModeKey] = WriterSettings.ReplayMode);
        await replay.StoreAsync(items);
        string corpus = new StateRootPaths(replay.Host.StateRoot).WriterReplay;
        Directory.CreateDirectory(Path.GetDirectoryName(corpus)!);
        File.Copy(new StateRootPaths(live.Host.StateRoot).WriterReplay, corpus);
        byte[] copied = await File.ReadAllBytesAsync(corpus, TestContext.Current.CancellationToken);

        // Act
        ProgrammeOutcome first = await replay.RunAsync("2026-12-15.1");
        ProgrammeOutcome second = await replay.RunAsync("2026-12-15.2");

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), first);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), second);
        Prepared recorded = await ReadAsync(live, "2026-12-15.1");
        Assert.Equal(["The hall opens.", "The parks are open."], recorded.Briefs);
        Assert.Equal([GateVerdict.Pass, GateVerdict.Drop, GateVerdict.Pass], recorded.Gate.Select(g => g.Verdict));
        foreach (string programmeId in new[] { "2026-12-15.1", "2026-12-15.2" })
        {
            Prepared replayed = await ReadAsync(replay, programmeId);
            Assert.Equal(recorded.Briefs, replayed.Briefs);
            Assert.Equal(recorded.Gate, replayed.Gate);
            Assert.Equal(recorded.Entries, replayed.Entries);
        }

        Assert.Empty(replay.Model.Requests);
        Assert.Empty(replay.Model.HealthRequests);
        Assert.Equal(copied, await File.ReadAllBytesAsync(corpus, TestContext.Current.CancellationToken));
    }

    /// <summary>The briefs, gate results (without programme id and time) and running-order entries (as JSON) of one programme.</summary>
    private static async Task<Prepared> ReadAsync(ProgrammeRig rig, string programmeId)
    {
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false))!;
        GateResult[] gate = [.. rig.Services.GetRequiredService<GateResultLog>().ReadLatest()
            .Where(r => r.ProgrammeId == programmeId)
            .Select(r => r with { ProgrammeId = string.Empty, At = default })];
        return new Prepared(
            [.. order.Entries.Where(e => e.Kind == EntryKind.NewsItem).Select(e => e.DisplayText)],
            gate,
            JsonSerializer.Serialize(order.Entries, RecordJson.Options));
    }

    private sealed record Prepared(string[] Briefs, GateResult[] Gate, string Entries);
}
