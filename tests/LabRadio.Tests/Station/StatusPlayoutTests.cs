// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>The playout part of the status (values as literals).</summary>
public sealed class StatusPlayoutTests
{
    /// <summary>With nothing to air, playout is idle with no entry.</summary>
    [Fact]
    public async Task Status_NothingToAir_PlayoutIsIdleAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"state":"idle","entry_index":null,"kind":null,"unit":null}""", reply.GetProperty("playout").GetRawText());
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

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"state":"probing","entry_index":null,"kind":null,"unit":null}""", reply.GetProperty("playout").GetRawText());
    }

    /// <summary>While an entry plays, playout is airing with its index, kind and unit.</summary>
    [Fact]
    public async Task Status_EntryOnAir_PlayoutIsAiringWithTheEntryAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAiringAsync(new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt), entriesPlayed: 4);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"state":"airing","entry_index":4,"kind":"news_item","unit":2}""", reply.GetProperty("playout").GetRawText());
    }
}
