// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Contracts;

/// <summary>Wire tests of the display routes and replies. The values are invented; the expected JSON and routes are literals.</summary>
public sealed class DisplayRecordTests
{
    private const string OnAirReply = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":8,"started_at":"2026-12-15T07:03:12.3456789+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[{"text":"first","reading":"reading placeholder"},{"text":" second"}],"english":null,"credit":"Invented credit line; readings added"},"muted":false,"can_mute":true,"next_start_at":null}""";

    private const string IdleReply = """{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":false,"next_start_at":"2026-12-16T07:00:00+00:00"}""";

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
        Assert.False(state.Muted);
        Assert.True(state.CanMute);
        Assert.Null(state.NextStartAt);
    }

    /// <summary>An idle reply writes its null fields.</summary>
    [Fact]
    public void DisplayState_Idle_WritesNullFields()
    {
        // Arrange
        DisplayState state = new(DisplayPhase.Idle, Cue: null, Entry: null, Muted: false, CanMute: false, new DateTimeOffset(2026, 12, 16, 7, 0, 0, TimeSpan.Zero));

        // Act
        string json = JsonSerializer.Serialize(state, RecordJson.Options);

        // Assert
        Assert.Equal(IdleReply, json);
    }

    /// <summary>The reply to a touch holds the outcome and the mute state after the call.</summary>
    [Fact]
    public void DisplayMuteReply_Muted_WritesOutcomeAndState()
    {
        // Arrange
        DisplayMuteReply reply = new("muted", Muted: true);

        // Act
        string json = JsonSerializer.Serialize(reply, RecordJson.Options);

        // Assert
        Assert.Equal("""{"outcome":"muted","muted":true}""", json);
    }

    /// <summary>The three display routes are those that the director serves and the display asks.</summary>
    [Fact]
    public void DisplayState_Routes_AreThoseOfTheContract()
    {
        // Arrange & Act
        string[] routes = [DisplayState.Route, DisplayState.MuteRoute, DisplayState.UnmuteRoute];

        // Assert
        Assert.Equal(["/control/display", "/control/display/mute", "/control/display/unmute"], routes);
    }
}
