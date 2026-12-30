// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>Tests that no text of a feed, a pair or an episode reaches a client of the newsroom stream.</summary>
public sealed class NewsroomLeakTests
{
    /// <summary>
    /// A client of a recorded programme, in which every text from outside holds a marker, gets no marker and no other field than those of the
    /// states, in any event. With faults, the step of the pairs fails after its choice with an exception that holds the marker, so the pairs air
    /// in Japanese only, and the download of the episode, whose URL holds the marker, fails too.
    /// </summary>
    /// <param name="withFaults">Whether the run has faults.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Programme_EveryTextFromOutsideHoldsAMarker_NoEventHasOneAsync(bool withFaults)
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder =>
        {
            if (withFaults)
            {
                builder.Services.AddSingleton<ILogger<PairsExecutor>>(new LineLogger<PairsExecutor>(PairsExecutor.ChosenLogPrefix, () => throw new InvalidOperationException(Marker)));
            }
        });
        if (withFaults)
        {
            rig.Programme.Enclosures.Script(ProgrammeRig.EnclosurePathPrefix + Marker + ".mp3", ClipAnswer.Status(404));
        }

        int before = rig.Changes.Kept.Count - 1;
        using NewsroomStream client = await NewsroomStream.OpenAsync(rig.Programme.Host);
        JsonNode started = await client.NextAsync();
        await client.StatesAsync(1);

        // Act
        RunningOrder order = await rig.RunProgrammeAsync();

        // Assert
        IReadOnlyList<string> states = await client.StatesAsync(rig.Changes.Kept.Count - before);
        Assert.Equal(["type", "threadId", "runId", "protocolVersion"], started.AsObject().Select(field => field.Key));
        Assert.DoesNotContain(states.Append(started.ToJsonString()), text => text.Contains(Marker, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(withFaults ? [PersonaId.Recordings] : [], rig.Changes.Failed);
        Assert.Equal(
            withFaults ? [EntryKind.PairJapanese] : [EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Episode],
            order.Entries.Select(e => e.Kind).Distinct().Intersect([EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Episode]));
        string stored = string.Join('\n', Directory.EnumerateFiles(rig.Programme.Host.StateRoot, "*.json*", SearchOption.AllDirectories).Select(File.ReadAllText));

        // Each of these texts was at hand in the run; the publisher only when the episode airs, because only its link names it.
        string[] texts =
        [
            "Hall opens", "A lead.", "図書館が再開", "Placeholder episode", "Example Show", "Example credit line", "The hall opens.", "The library reopens.",
            .. withFaults ? [] : new[] { "Example Publisher" },
        ];
        Assert.All(texts, text => Assert.Contains(JsonEncodedText.Encode($"{text} {Marker}").ToString(), stored, StringComparison.Ordinal));
        Assert.Contains($"https://feed.example/{Marker}/1", stored, StringComparison.Ordinal);
    }
}
