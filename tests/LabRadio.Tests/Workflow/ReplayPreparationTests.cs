// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Configuration;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Preparation from a replay corpus (same results): a programme prepared with the writer host in
/// <c>live</c> mode records the corpus; 2 preparations with a writer host in <c>replay</c> mode from the same items and that corpus give the same briefs,
/// <c>GateResult</c>s and <c>RunningOrder</c> entries, with no request to the model server.
/// </summary>
public sealed class ReplayPreparationTests
{
    /// <summary>
    /// 2 of 2 replay preparations equal the live preparation that recorded the corpus, but the item that a check dropped in the first one does
    /// not come to the check in the second one, although both are development runs. One between them, while the first still holds its items,
    /// gets none of them and has nothing to air.
    /// </summary>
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
        using ProgrammeRig live = await ProgrammeRig.StartAsync(writerHost: await WriterHostRig.StartAsync());
        await live.StoreAsync(items);
        live.WriterHost.Model.Script(
            ModelStep.Reply("The hall opens."),
            ModelStep.Reply("Kawa opened 9 halls."),
            ModelStep.Reply("Docks open today.", reasoning: "I should restate it."),
            ModelStep.Reply("The parks are open."));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), await live.RunAsync("2026-12-15.1"));
        using ProgrammeRig replay = await ProgrammeRig.StartAsync(writerHost: await WriterHostRig.StartAsync(ModelSettings.ReplayMode));
        await replay.StoreAsync(items);
        string corpus = replay.WriterHost.CorpusPath;
        Directory.CreateDirectory(Path.GetDirectoryName(corpus)!);
        File.Copy(live.WriterHost.CorpusPath, corpus);
        byte[] copied = await File.ReadAllBytesAsync(corpus, TestContext.Current.CancellationToken);

        // Act
        ProgrammeOutcome first = await replay.RunAsync("2026-12-15.1");
        ProgrammeOutcome between = await replay.RunAsync("2026-12-15.2");
        await replay.Services.GetRequiredService<Reservations>().ReleaseAsync("2026-12-15.1");
        await replay.Services.GetRequiredService<Reservations>().ReleaseAsync("2026-12-15.2");
        ProgrammeOutcome second = await replay.RunAsync("2026-12-15.3");

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), first);
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15.2", AsRunReason.ContentOmitted), between);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.3"), second);
        Prepared recorded = await ReadAsync(live, "2026-12-15.1");
        Assert.Equal(["The hall opens.", "The parks are open."], recorded.Briefs);
        Assert.Equal([GateVerdict.Pass, GateVerdict.Drop, GateVerdict.Pass], recorded.Gate.Select(g => g.Verdict));
        foreach ((string programmeId, GateResult[] gate) in new[] { ("2026-12-15.1", recorded.Gate), ("2026-12-15.3", [recorded.Gate[0], recorded.Gate[2]]) })
        {
            Prepared replayed = await ReadAsync(replay, programmeId);
            Assert.Equal(recorded.Briefs, replayed.Briefs);
            Assert.Equal(gate, replayed.Gate);
            Assert.Equal(recorded.Entries, replayed.Entries);
        }

        Assert.Empty(replay.WriterHost.Model.Requests);
        Assert.Empty(replay.WriterHost.Model.HealthRequests);
        Assert.Equal(copied, await File.ReadAllBytesAsync(corpus, TestContext.Current.CancellationToken));
    }

    /// <summary>The briefs, gate results (without programme id and time) and running-order entries (as JSON) of one programme.</summary>
    private static async Task<Prepared> ReadAsync(ProgrammeRig rig, string programmeId)
    {
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false))!;
        GateResult[] gate = [.. rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows
            .Where(r => r.ProgrammeId == programmeId)
            .Select(r => r with { ProgrammeId = string.Empty, At = default })];
        return new Prepared(
            [.. order.Entries.Where(e => e.Kind == EntryKind.NewsItem).Select(e => e.DisplayText)],
            gate,
            JsonSerializer.Serialize(order.Entries, RecordJson.Options));
    }

    private sealed record Prepared(string[] Briefs, GateResult[] Gate, string Entries);
}
