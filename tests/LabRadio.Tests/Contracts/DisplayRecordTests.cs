// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Contracts;

/// <summary>Wire tests of the display route and its replies. The values are invented; the expected JSON and route are literals.</summary>
public sealed class DisplayRecordTests
{
    private const string OnAirReply = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":8,"started_at":"2026-12-15T07:03:12.3456789+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[{"text":"first","reading":"reading placeholder"},{"text":" second"}],"english":null,"credit":"Invented credit line; readings added"},"next_start_local":null}""";

    private const string PausedReply = """{"phase":"idle","cue":null,"entry":null,"next_start_local":null,"paused":true}""";

    private const string IdleReply = """{"phase":"idle","cue":null,"entry":null,"next_start_local":"2026-12-16T07:00:00"}""";

    /// <summary>A reply on air round-trips with every field, and the strict reader reads it.</summary>
    [Fact]
    public void DisplayState_OnAirReply_RoundTripsWithEveryField()
    {
        // Arrange
        DisplayState state = JsonSerializer.Deserialize<DisplayState>(OnAirReply, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(state, RecordJson.Options);

        // Assert
        Assert.Equal(OnAirReply, json);
        Assert.Equal(DisplayPhase.OnAir, state.Phase);
        Assert.Equal(new CueEvent("2026-12-15", 8, new DateTimeOffset(2026, 12, 15, 7, 3, 12, TimeSpan.Zero).AddTicks(3456789)), state.Cue);
        Assert.Equal(EntryKind.PairJapanese, state.Entry!.Kind);
        Assert.Null(state.Entry.Text);
        Assert.Equal([new ReadingPart("first", "reading placeholder"), new ReadingPart(" second")], state.Entry.Japanese);
        Assert.Null(state.Entry.English);
        Assert.Equal("Invented credit line; readings added", state.Entry.Credit);
        Assert.Null(state.NextStartLocal);
        Assert.False(state.Paused);
    }

    /// <summary>In a pause the reply says so in a field that every other reply leaves out.</summary>
    [Fact]
    public void DisplayState_Paused_RoundTripsWithThePause()
    {
        // Arrange
        DisplayState state = JsonSerializer.Deserialize<DisplayState>(PausedReply, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(state, RecordJson.Options);

        // Assert
        Assert.Equal(PausedReply, json);
        Assert.True(state.Paused);
        Assert.Null(state.NextStartLocal);
    }

    /// <summary>An idle reply writes its null fields.</summary>
    [Fact]
    public void DisplayState_Idle_WritesNullFields()
    {
        // Arrange
        DisplayState state = new(DisplayPhase.Idle, Cue: null, Entry: null, new DateTime(2026, 12, 16, 7, 0, 0));

        // Act
        string json = JsonSerializer.Serialize(state, RecordJson.Options);

        // Assert
        Assert.Equal(IdleReply, json);
    }

    /// <summary>The display route is the one that the director serves and the display asks.</summary>
    [Fact]
    public void DisplayState_Route_IsThatOfTheContract()
    {
        // Arrange & Act
        const string Route = DisplayState.Route;

        // Assert
        Assert.Equal("/control/display", Route);
    }
}
