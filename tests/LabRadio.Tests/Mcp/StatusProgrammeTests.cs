// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>The programme of the <c>status</c> reply in each of its six phases, over a hand-written state root (values as literals).</summary>
public sealed class StatusProgrammeTests
{
    /// <summary>A block of the timetable with nothing written for it is not prepared, with the times of the timetable.</summary>
    [Fact]
    public async Task Status_NothingOfTheDay_IsNotPreparedAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("not_prepared");

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "not_prepared", "2026-12-15T22:00:00+00:00");
    }

    /// <summary>A block of the timetable whose preparation runs is preparing, with the times of the timetable.</summary>
    [Fact]
    public async Task Status_PreparationRuns_IsPreparingAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("preparing");

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "preparing", "2026-12-15T22:00:00+00:00");
    }

    /// <summary>
    /// A running order with an entry to air is waiting to air, with the times of the running order: held by playout before its start,
    /// and held by no one past its hard out.
    /// </summary>
    /// <param name="form">The form: <c>held</c> or <c>unheld_past_hard_out</c>.</param>
    [Theory]
    [InlineData("held")]
    [InlineData("unheld_past_hard_out")]
    public async Task Status_RunningOrderWithAnEntryToAir_IsWaitingToAirAsync(string form)
    {
        // Arrange
        using DirectorTestHost host = form == "held" ? await StationRig.StartInPhaseAsync("waiting_to_air") : await StationRig.StartUnheldPastHardOutAsync();

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "waiting_to_air", "2026-12-15T08:00:00+00:00");
    }

    /// <summary>
    /// A programme whose last entry has only its <c>started</c> record has not ended: held by no one, it is waiting to air. The state is
    /// written after the host has started, so playout does not take the programme and end that entry.
    /// </summary>
    [Fact]
    public async Task Status_LastEntryOnlyStarted_IsWaitingToAirAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new TrackingTimeProvider(PlayoutRig.StartAt + TimeSpan.FromMinutes(30)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()));
        await StationRig.PlayoutIdleAsync(host);
        await StateSeed.RunningOrderAsync(host.StateRoot, StationRig.Order);
        AsRunEntry[] played = [.. StationRig.Order.Entries.Select(e => StationRig.Played(StationRig.Order, e.Index, PlayoutRig.StartAt))];
        await StationRig.RecordsAsync(host.StateRoot, [.. played[..^1], played[^1] with { Event = AsRunEvent.Started, Outcome = null }]);

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "waiting_to_air", "2026-12-15T08:00:00+00:00");
    }

    /// <summary>A programme on air is airing.</summary>
    [Fact]
    public async Task Status_ProgrammeOnAir_IsAiringAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("airing");

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "airing", "2026-12-15T08:00:00+00:00");
    }

    /// <summary>A programme whose every entry has a record has ended.</summary>
    [Fact]
    public async Task Status_EveryEntryRecorded_IsEndedAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("ended");

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "ended", "2026-12-15T08:00:00+00:00");
    }

    /// <summary>A block of the timetable with a programme-level record is skipped with its reason.</summary>
    [Fact]
    public async Task Status_ProgrammeLevelRecord_IsSkippedWithItsReasonAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("skipped");

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        AssertProgramme(programme, "skipped", "2026-12-15T22:00:00+00:00", "hard_out");
    }

    /// <summary>The running order of a development run gives its id and the development mark.</summary>
    [Fact]
    public async Task Status_DevelopmentRunningOrder_IsMarkedDevelopmentAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromMinutes(30)),
            root => StateSeed.RunningOrderAsync(root, StationRig.Order with { ProgrammeId = "2026-12-15.1" }));

        // Act
        JsonElement programme = await ProgrammeAsync(host);

        // Assert
        Assert.Equal("2026-12-15.1", programme.GetProperty("programme_id").GetString());
        Assert.True(programme.GetProperty("development").GetBoolean());
    }

    private static async Task<JsonElement> ProgrammeAsync(DirectorTestHost host)
    {
        using McpTestClient client = await McpTestClient.ConnectAsync(host).ConfigureAwait(false);
        McpReply reply = await client.CallAsync("status").ConfigureAwait(false);
        Assert.False(reply.IsError);
        return reply.Structured!.Value.GetProperty("programme");
    }

    private static void AssertProgramme(JsonElement programme, string phase, string hardOutAt, string? skipReason = null)
    {
        Assert.Equal("2026-12-15T0700", programme.GetProperty("programme_id").GetString());
        Assert.False(programme.GetProperty("development").GetBoolean());
        Assert.Equal("2026-12-15T07:00:00+00:00", programme.GetProperty("start_at").GetString());
        Assert.Equal(hardOutAt, programme.GetProperty("hard_out_at").GetString());
        Assert.Equal(phase, programme.GetProperty("phase").GetString());
        Assert.Equal(skipReason, programme.GetProperty("skip_reason").GetString());
        Assert.Equal(JsonValueKind.Null, programme.GetProperty("segments").ValueKind);
    }
}
