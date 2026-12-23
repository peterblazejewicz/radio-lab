// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>The playout and mute parts of the <c>status</c> reply (values as literals).</summary>
public sealed class StatusPlayoutTests
{
    /// <summary>With nothing to air, playout is idle with no entry.</summary>
    [Fact]
    public async Task Status_NothingToAir_PlayoutIsIdleAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("""{"state":"idle","entry_index":null,"kind":null,"unit":null}""", reply.Structured!.Value.GetProperty("playout").GetRawText());
    }

    /// <summary>While the readiness probe plays, playout is probing with no entry.</summary>
    [Fact]
    public async Task Status_ProbeRuns_PlayoutIsProbingAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Hang();
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt),
            root => StateSeed.RunningOrderAsync(root, StationRig.Order),
            runner);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("""{"state":"probing","entry_index":null,"kind":null,"unit":null}""", reply.Structured!.Value.GetProperty("playout").GetRawText());
    }

    /// <summary>While an entry plays, playout is airing with its index, kind and unit.</summary>
    [Fact]
    public async Task Status_EntryOnAir_PlayoutIsAiringWithTheEntryAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAiringAsync(new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt), entriesPlayed: 4);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("""{"state":"airing","entry_index":4,"kind":"news_item","unit":2}""", reply.Structured!.Value.GetProperty("playout").GetRawText());
    }

    /// <summary>Mute on during an entry leaves playout airing with the same entry, and gives mute on for the programme with its change time.</summary>
    [Fact]
    public async Task Status_MuteOnDuringAnEntry_PlayoutStaysAiringAndMuteIsOnAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAiringAsync(new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt), entriesPlayed: 4);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await client.CallAsync("mute");

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert: the text block keeps the server's bytes; the transport escapes "+" in the structured content.
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        JsonElement status = text.RootElement;
        Assert.Equal("""{"state":"airing","entry_index":4,"kind":"news_item","unit":2}""", status.GetProperty("playout").GetRawText());
        Assert.Equal("""{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T07:00:00+00:00"}""", status.GetProperty("mute").GetRawText());
    }

    /// <summary>With no change of mute since start-up and no mute file, mute is off with no programme and no change time.</summary>
    [Fact]
    public async Task Status_NoMuteChange_MuteIsOffWithNoChangeTimeAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("""{"on":false,"programme_id":null,"changed_at":null}""", reply.Structured!.Value.GetProperty("mute").GetRawText());
    }
}
