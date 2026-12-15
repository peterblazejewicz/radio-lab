// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// The first bulletin end to end (FR-001, FR-028, FR-037; implementation strategy "Stop and validate"): the feed source reads the fake
/// feed, a development trigger prepares through the fake model and speech servers, and playout airs it on a scripted player; a
/// <see cref="FakeTimeProvider"/> driven by <see cref="ClockPump"/> is the only clock.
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
        using FakeModelServer model = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        FakeTimeProvider time = new(s_start);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech.BaseUrl,
            new FakeAudioPlayer(),
            time,
            adjust: values =>
            {
                values[FeedSettings.UrlKey] = feed.FeedUrl.ToString();
                values[WriterSettings.BaseUrlKey] = model.BaseUrl.ToString();
            },
            configure: builder =>
            {
                feed.PinFeedClient(builder.Services);
                builder.Services.AddFeedSourceService();
                builder.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(time, TimeSpan.FromSeconds(5)));
            });
        StateRootPaths paths = new(host.StateRoot);
        await ClockPump.AdvanceUntilAsync(time, () => File.Exists(paths.Items(MainichiFeed.FeedId)), TimeSpan.FromMilliseconds(500), TimeSpan.FromMinutes(1));
        AsRunReader reader = host.Services.GetRequiredService<AsRunReader>();
        RunningOrderStore orders = host.Services.GetRequiredService<RunningOrderStore>();

        // Act
        using HttpResponseMessage response = await host.PostAsync("/control/prepare");
        await ClockPump.AdvanceUntilAsync(time, () => AllPlayed(orders, reader), TimeSpan.FromMilliseconds(500), TimeSpan.FromMinutes(10));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("""{"outcome":"started","programme_id":"2026-12-15.1"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(File.Exists(Path.Combine(host.StateRoot, "running-orders", "2026-12-15.1.json")));
        RunningOrder order = (await orders.ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken))!;
        Assert.Equal(EntryKind.Ident, order.Entries[0].Kind);
        Assert.Equal(EntryKind.SignOff, order.Entries[^1].Kind);
        Assert.Contains(order.Entries, e => e.Kind == EntryKind.NewsItem);
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-15.1");
        Assert.All(order.Entries, e => Assert.Contains(records, r => r.EntryIndex == e.Index && r.Event == AsRunEvent.Ended && r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>Whether the development programme's running order exists and every entry has an <c>ended</c> <c>played</c> record.</summary>
    private static bool AllPlayed(RunningOrderStore orders, AsRunReader reader)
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
