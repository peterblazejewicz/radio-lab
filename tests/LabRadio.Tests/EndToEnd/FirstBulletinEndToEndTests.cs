// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// The first bulletin end to end: the feed source reads the fake
/// feed, a development trigger prepares through the writer host with a fake model server and the fake speech server, and playout airs it on a scripted player; a
/// <see cref="TrackingTimeProvider"/> that moves only for playout's entry gaps and the scripted plays is the only clock.
/// </summary>
public sealed class FirstBulletinEndToEndTests
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);

    /// <summary>
    /// A trigger inside the on-air hours writes <c>running-orders/2026-12-15.1.json</c>, and the as-run log holds <c>ended</c>
    /// <c>played</c> for the ident, every news entry and the sign-off of <c>2026-12-15.1</c>.
    /// </summary>
    [Fact]
    public async Task PostPrepare_FeedModelAndSpeechUp_AirsTheFirstBulletinAsync()
    {
        // Arrange
        using FakeFeedServer feed = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterHostRig writer = await WriterHostRig.StartAsync();
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech.BaseUrl,
            new FakeAudioPlayer(),
            time,
            adjust: values =>
            {
                DirectorTestHost.ServeOnlyFirstFeed(values, feed.FeedUrl);
                values[WriterClientSettings.BaseUrlKey] = writer.BaseUrl.ToString();
            },
            configure: builder =>
            {
                feed.PinFeedClient(builder.Services);
                builder.Services.AddFeedSourceService();
                builder.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(time, TimeSpan.FromSeconds(5)));
            });
        StateRootPaths paths = new(host.StateRoot);
        await Eventually.HoldsAsync(() => File.Exists(paths.Items(DirectorTestHost.MainichiFeedId)));
        AsRunIndex reader = host.Services.GetRequiredService<AsRunIndex>();
        RunningOrderStore orders = host.Services.GetRequiredService<RunningOrderStore>();

        // Act
        using HttpResponseMessage response = await host.PostAsync("/control/prepare");

        // The clock stands still while the feed is read and the programme is prepared, so no timeout of that work can expire
        // because the clock ran ahead of slow I/O; it moves only for playout: by each entry gap once playout waits on it, then to the sign-off.
        await Eventually.HoldsAsync(() => orders.ProgrammeIds().Contains("2026-12-15.1"));
        RunningOrder written = (await orders.ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken))!;
        foreach (RunningOrderEntry entry in written.Entries.Where(e => e.GapAfter > 0))
        {
            await time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter));
        }

        await time.AdvanceToTheLastMinuteAsync(written.HardOutAt);

        await Eventually.HoldsAsync(() => AllPlayed(orders, reader));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            """{"outcome":"started","programme_id":"2026-12-15.1","blocks":[{"id":"2026-12-15.1","start_at":"2026-12-15T06:45:00+00:00","end_at":"2026-12-15T07:45:00+00:00"}]}""",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(File.Exists(Path.Combine(host.StateRoot, "running-orders", "2026-12-15.1.json")));
        RunningOrder order = (await orders.ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken))!;
        Assert.Equal(EntryKind.Ident, order.Entries[0].Kind);
        Assert.Equal(EntryKind.SignOff, order.Entries[^1].Kind);
        Assert.Contains(order.Entries, e => e.Kind == EntryKind.NewsItem);
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-15.1");
        Assert.All(order.Entries, e => Assert.Contains(records, r => r.EntryIndex == e.Index && r.Event == AsRunEvent.Ended && r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>Whether the development programme's running order exists and every entry has an <c>ended</c> <c>played</c> record.</summary>
    private static bool AllPlayed(RunningOrderStore orders, AsRunIndex reader)
    {
        if (!orders.ProgrammeIds().Contains("2026-12-15.1"))
        {
            return false;
        }

        RunningOrder? order = orders.ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-15.1");
        return order?.Entries.All(e => records.Any(r => r.EntryIndex == e.Index && r.Event == AsRunEvent.Ended && r.Outcome == AsRunOutcome.Played)) == true;
    }
}
