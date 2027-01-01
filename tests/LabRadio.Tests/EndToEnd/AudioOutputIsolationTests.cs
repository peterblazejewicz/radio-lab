// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.AudioOutput.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using static LabRadio.Tests.Support.DayChecks;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// The first hour of a broadcast, with the audio output agent beside it on the same sink, and the same hour without the agent. The director
/// has no connection to the agent, so this holds as long as it gets none through the sink. It fails when the director runs a command of the
/// sink: that command shows in the hour without the agent, what depends on the mute gives another running order or record, and a wait for a
/// command that hangs does not end. A director that asks the agent over the network is not seen here, because neither has the address of the other.
/// </summary>
public sealed class AudioOutputIsolationTests : IDisposable
{
    private readonly string _agentFolder = Directory.CreateTempSubdirectory("labradio-audio-output-isolation-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._agentFolder, recursive: true);

    /// <summary>The speaker is muted for the second half of the hour; what is played then has the same records as with sound.</summary>
    /// <param name="agent">What the agent does from the mute on: it runs, it has stopped, or the command of the mute hangs.</param>
    [Theory]
    [InlineData("runs")]
    [InlineData("stops")]
    [InlineData("hangs")]
    public async Task Broadcast_WithAudioOutputAgent_HasTheSameOrdersAndRecordsAsync(string agent)
    {
        // Arrange
        ScriptedSink alone = new();
        ScriptedSink shared = new();
        if (agent == "hangs")
        {
            shared.Before = command => command == "set-mute 47 1" ? Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken) : Task.CompletedTask;
        }

        // Act
        string[] without = await AirAsync(alone, _ => Task.CompletedTask);
        FakeTimeProvider time = new(SimulatedBroadcast.At(6));
        using AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._agentFolder, shared, time);
        string[] with = await AirAsync(shared, async broadcast =>
        {
            await broadcast.RunToAsync(SimulatedBroadcast.At(7, 30)).ConfigureAwait(false);
            time.Advance(TimeSpan.FromMinutes(90));
            Task mute = host.Services.GetRequiredService<Speaker>().MuteAsync(TestContext.Current.CancellationToken);
            await Eventually.HoldsAsync(() => shared.Changes.Count > 0).ConfigureAwait(false);
            if (agent != "hangs")
            {
                await mute.ConfigureAwait(false);
            }

            if (agent == "stops")
            {
                host.Dispose();
            }
        });

        // Assert
        Assert.Equal(without, with);
        Assert.Empty(alone.Commands);
        Assert.Equal(["set-mute 47 1"], shared.Changes);
        Assert.Equal(agent != "hangs", shared.Muted);
    }

    /// <summary>Airs the hour without a gap and gives the text of each running order and of the as-run log.</summary>
    /// <param name="sink">The sound system of the machine, on which every program that the director starts runs.</param>
    /// <param name="during">What happens before the hour goes on to its end.</param>
    private static async Task<string[]> AirAsync(ScriptedSink sink, Func<SimulatedBroadcast, Task> during)
    {
        BroadcastContent content = new() { News = BroadcastContent.NewStories(SimulatedBroadcast.At(6)), IsNewKnown = true };
        content.Aired.AddRange([.. BroadcastContent.LongEpisodes, .. BroadcastContent.ShortEpisodes]);
        using SimulatedBroadcast broadcast = await SimulatedBroadcast.StartAsync(SimulatedBroadcast.At(6), OneBlock, content, builder => builder.Services.AddSingleton<IProcessRunner>(sink)).ConfigureAwait(false);
        await during(broadcast).ConfigureAwait(false);
        await broadcast.RunToAsync(broadcast.Blocks[^1].End).ConfigureAwait(false);
        Assert.Empty(AirFaultsOf(broadcast.Blocks, broadcast.Left().Records));
        string stateRoot = broadcast.Host.Host.StateRoot;
        string[] files = [.. Directory.GetFiles(Path.Combine(stateRoot, "running-orders")).Order(StringComparer.Ordinal), Path.Combine(stateRoot, "as-run", "as-run.jsonl")];
        return [.. files.Select(file => Path.GetFileName(file) + "\n" + File.ReadAllText(file))];
    }

    private static void OneBlock(IDictionary<string, string?> values)
    {
        BroadcastContent.AddShows(values);
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        values[ProgrammeSettings.OnAirEndKey] = "08:00";
        DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, [.. BroadcastContent.Shows.Select(s => s.Id)], Repeats: null));
    }
}
