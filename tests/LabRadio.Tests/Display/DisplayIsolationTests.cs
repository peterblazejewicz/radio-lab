// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Display;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Display;

/// <summary>
/// Tests that a display has no effect on a programme: a whole day, from the preparation to the sign-off, on a fake clock with a scripted
/// player, once with a display in some state and once without one.
/// </summary>
public sealed class DisplayIsolationTests
{
    private const string Absent = "absent";
    private const string Stopped = "stopped";
    private const string Slow = "slow";

    /// <summary>The time from the preparation to the start of the programme, which is also the time limit of the preparation.</summary>
    private static readonly TimeSpan s_lead = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The running order and the as-run log are byte for byte those of a day without a display, whose host does not even read the pool for
    /// it at the start. An absent display sends nothing. A display that stops drops its request in the middle of a Japanese sentence and
    /// sends no other one. A slow display leaves a reply unread from before the preparation, and its request in the middle of that sentence
    /// is served, held in its read of the pool, until the programme has ended.
    /// </summary>
    /// <param name="display">The state of the display.</param>
    [Theory]
    [InlineData(Absent)]
    [InlineData(Stopped)]
    [InlineData(Slow)]
    public async Task Programme_DisplayAbsentStoppedOrSlow_HasTheSameOrderAndAsRunLogAsync(string display)
    {
        // Arrange
        (byte[] Order, byte[] AsRun) without = await AirAsync(display: null);

        // Act
        (byte[] Order, byte[] AsRun) with = await AirAsync(display);

        // Assert
        Assert.Equal(without.Order, with.Order);
        Assert.Equal(without.AsRun, with.AsRun);
    }

    /// <summary>Prepares and airs the programme of a day, checks that every entry played, and gives its running order and its as-run log.</summary>
    /// <param name="display">The state of the display; null for a host without one.</param>
    private static async Task<(byte[] Order, byte[] AsRun)> AirAsync(string? display)
    {
        CancellationToken ending = TestContext.Current.CancellationToken;
        DisplayStateTests.PoolReads reads = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock, builder =>
        {
            builder.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(
                (TrackingTimeProvider)sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IOptions<DirectorSettings>>().Value.Margin));
            reads.Register(builder);
            if (display is null)
            {
                builder.Services.Remove(builder.Services.Single(d => d.ImplementationType == typeof(PairPoolWarmUp)));
            }
        }).ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        bool asks = display is Stopped or Slow;
        using HttpResponseMessage? unread = display == Slow ? await SendAsync(rig.Host, ending).ConfigureAwait(false) : null;

        await rig.PrepareScheduledAsync().ConfigureAwait(false);
        byte[] orderFile = await File.ReadAllBytesAsync(rig.OrderPath, ending).ConfigureAwait(false);
        RunningOrder order = JsonSerializer.Deserialize<RunningOrder>(orderFile, RecordJson.Options)!;
        RunningOrderEntry sentence = order.Entries.First(e => e.Kind == EntryKind.PairJapanese);
        reads.HeldId = sentence.RefIds[0];

        // The probe of the sink is the first play, so one play more than the entries before the sentence comes first.
        ScriptedAudioPlayer player = (ScriptedAudioPlayer)rig.Services.GetRequiredService<IAudioPlayer>();
        player.Script([.. Enumerable.Repeat(ScriptedResult.Played, sentence.Index + 1), ScriptedResult.Held]);

        // The preparation set the first timer with this due time; the next one is the wait of playout for the start.
        await rig.Time.WaitForTimerAsync(s_lead, ending).ConfigureAwait(false);
        await rig.Time.AdvanceTimerAsync(s_lead).ConfigureAwait(false);
        foreach (RunningOrderEntry entry in order.Entries.Take(sentence.Index))
        {
            if (asks)
            {
                await DisplayStateTests.ReadAsync(rig.Host).ConfigureAwait(false);
            }

            await PassGapAsync(rig, entry).ConfigureAwait(false);
        }

        await player.WaitForHeldAsync(ending).ConfigureAwait(false);
        using CancellationTokenSource stop = new();
        Task<HttpResponseMessage>? inTheSentence = asks ? SendAsync(rig.Host, stop.Token) : null;
        if (asks)
        {
            await reads.WaitForHeldAsync().ConfigureAwait(false);
        }

        if (display == Stopped)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            reads.Release();
            await ((Task)inTheSentence!).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        player.ReleaseHeld();
        foreach (RunningOrderEntry entry in order.Entries.Skip(sentence.Index))
        {
            await PassGapAsync(rig, entry).ConfigureAwait(false);
        }

        await rig.Time.AdvanceToTheLastMinuteAsync(order.HardOutAt).ConfigureAwait(false);
        await Eventually.HoldsAsync(() => rig.Services.GetRequiredService<AsRunIndex>().HasEnded(order.ProgrammeId, order)
            && rig.Services.GetRequiredService<BlockPlayer>().Current is null).ConfigureAwait(false);
        if (display == Slow)
        {
            Assert.False(inTheSentence!.IsCompleted);
            reads.Release();
            using HttpResponseMessage late = await inTheSentence.ConfigureAwait(false);
            Assert.Contains($"\"entry_index\":{sentence.Index},", await late.Content.ReadAsStringAsync(ending).ConfigureAwait(false), StringComparison.Ordinal);
            Assert.Contains("\"phase\":\"idle\"", await unread!.Content.ReadAsStringAsync(ending).ConfigureAwait(false), StringComparison.Ordinal);
        }

        AsRunEntry[] ended = [.. rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(order.ProgrammeId).Where(r => r.Event == AsRunEvent.Ended)];
        Assert.Equal(order.Entries.Select(e => (int?)e.Index), ended.Select(r => r.EntryIndex));
        Assert.All(ended, r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        return (orderFile, await File.ReadAllBytesAsync(new StateRootPaths(rig.Host.StateRoot).AsRun, ending).ConfigureAwait(false));
    }

    /// <summary>Moves the clock over the gap after an entry, once playout waits in it.</summary>
    private static Task PassGapAsync(ProgrammeRig rig, RunningOrderEntry entry) =>
        entry.GapAfter > 0 ? rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter)) : Task.CompletedTask;

    /// <summary>Asks for the state and gives the reply with its body unread.</summary>
    private static async Task<HttpResponseMessage> SendAsync(DirectorTestHost host, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/control/display");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HostTestConfig.ControlToken);
        return await host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
    }
}
