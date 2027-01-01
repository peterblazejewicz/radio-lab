// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// Seven days with one block each on one director host with fakes for the writer, speech, feeds and enclosure and a scripted player
/// on one fake clock: each day the source's items enter the item store through its merge, then the preparation of the block runs and
/// playout airs the running order. The fourth day's preparation starts at 21:44, past the missed-slot limit; the sixth day has items
/// of the fallback news feed only. Test configuration: zone <c>Etc/UTC</c>, block 07:00–22:00, lead 15 min, join window 14 days.
/// </summary>
public sealed class AsRunJoinTests
{
    private const int Days = 7;
    private const int MissedSlotDay = 3;
    private const int FallbackFeedDay = 5;
    private const int ItemsPerDay = 2;
    private const int SampledItems = 10;

    private static readonly DateOnly s_firstDay = new(2026, 12, 15);
    private static readonly TimeOnly s_preparedAt = new(6, 46);
    private static readonly TimeOnly s_lateStart = new(21, 44);
    private static readonly (long PairId, int JaLength)[] s_pool = [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)];

    /// <summary>Invented titles and the briefs that restate them, two per news day.</summary>
    private static readonly (string Title, string Brief)[] s_items =
    [
        ("Hall opens", "The hall opens."),
        ("Bridge gets lights", "The bridge gets lights."),
        ("Market expands", "The market expands."),
        ("Library extends hours", "The library extends its hours."),
        ("Ferry adds a run", "The ferry adds a run."),
        ("Park plants trees", "The park plants trees."),
        ("Museum adds a wing", "The museum adds a wing."),
        ("Station gets lifts", "The station gets lifts."),
        ("School opens a garden", "The school opens a garden."),
        ("Port buys cranes", "The port buys cranes."),
        ("Theatre paints its hall", "The theatre paints its hall."),
        ("Zoo digs a pond", "The zoo digs a pond."),
    ];

    /// <summary>
    /// Over 7 days, among them 1 skipped day, each day has one <c>ended</c> record per entry of its running order and of its fill order, and
    /// one programme-level record on the skipped day, which has fill alone: 7 of 7; and the first 10 of the 12 <c>news_item</c> records, in day order and log order within a
    /// day, each join by their <c>ref_ids</c> to a stored item of a news feed: 10 of 10.
    /// </summary>
    [Fact]
    public async Task ProgrammeDays_SevenWithOneMissedSlot_EndEveryEntryOnceAndJoinTenNewsItemsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            DirectorTestHost.AddDayBlock,
            now: At(s_firstDay, s_preparedAt),
            configure: builder => builder.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(
                (TrackingTimeProvider)sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IOptions<DirectorSettings>>().Value.Margin)));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_pool);
        ItemStore store = rig.Services.GetRequiredService<ItemStore>();
        RunningOrderStore orders = rig.Services.GetRequiredService<RunningOrderStore>();
        AsRunIndex reader = rig.Services.GetRequiredService<AsRunIndex>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        int itemNumber = 0;

        // Act
        for (int day = 0; day < Days; day++)
        {
            DateOnly localDay = s_firstDay.AddDays(day);
            Block block = BlockOf(rig, localDay);
            if (day == MissedSlotDay)
            {
                // The host was down until late in the day: no fetch, and the preparation starts past the missed-slot limit.
                rig.Time.SetUtcNow(At(localDay, s_lateStart));
                await rig.PrepareAndAirAsync(block);
                continue;
            }

            rig.Time.SetUtcNow(At(localDay, s_preparedAt));
            DateTimeOffset now = rig.Time.GetUtcNow();
            string feedId = day == FallbackFeedDay ? DirectorTestHost.NipponFeedId : DirectorTestHost.MainichiFeedId;
            List<FeedItem> items = [];
            for (int i = 0; i < ItemsPerDay; i++, itemNumber++)
            {
                items.Add(Item(feedId, itemNumber, now.AddHours(-1).AddMinutes(-i), now.AddMinutes(-30)));
                rig.Model.Script(ModelStep.Reply(s_items[itemNumber].Brief));
            }

            await store.MergeAsync(feedId, items, ct);
            await rig.SeedEpisodesAsync(rig.Episode(day + 1));
            rig.Enclosures.Script(ProgrammeRig.EnclosurePathPrefix + (day + 1) + ".mp3", ClipAnswer.Bytes(GeneratedMp3.Build(25, block.Id)));

            await rig.PrepareAndAirAsync(block);
        }

        // Assert
        int completeDays = 0;
        int skippedDays = 0;
        List<AsRunEntry> newsItems = [];
        for (int day = 0; day < Days; day++)
        {
            string programmeId = BlockOf(rig, s_firstDay.AddDays(day)).Id;
            IReadOnlyList<AsRunEntry> records = reader.RecordsOf(programmeId);
            RunningOrder? order = await orders.ReadAsync(programmeId, ct);
            RunningOrder? fill = await orders.ReadFillAsync(programmeId, ct);
            AsRunEntry[] ended = [.. records.Where(r => r.Event == AsRunEvent.Ended && r.EntryIndex is not null)];
            bool complete = ended.Select(r => r.EntryIndex!.Value).Order().SequenceEqual((order?.Entries ?? []).Concat(fill?.Entries ?? []).Select(e => e.Index).Order())
                && records.Where(r => r.Event == AsRunEvent.Started).Select(r => r.EntryIndex).Order()
                    .SequenceEqual(ended.Where(r => r.Outcome == AsRunOutcome.Played).Select(r => r.EntryIndex).Order());
            if (order is null)
            {
                Assert.Equal(AsRunReason.MissedSlot, Assert.Single(records, r => r.IsProgrammeLevel).Reason);
                Assert.NotNull(fill);
            }

            completeDays += complete ? 1 : 0;
            skippedDays += order is null ? 1 : 0;
            newsItems.AddRange(ended.Where(r => r.Kind == EntryKind.NewsItem));
        }

        int joined = 0;
        foreach (AsRunEntry record in newsItems.Take(SampledItems))
        {
            string itemId = Assert.Single(record.RefIds);
            FeedItem? item = await store.GetItemAsync(DirectorTestHost.MainichiFeedId, itemId, ct) ?? await store.GetItemAsync(DirectorTestHost.NipponFeedId, itemId, ct);
            joined += item?.ItemId == itemId ? 1 : 0;
        }

        Assert.Equal((7, 1, 12, 10), (completeDays, skippedDays, newsItems.Count, joined));
    }

    /// <summary>
    /// A bulletin built on the first day, whose block then does not air, airs two days later, 48 h after its build, because that day has no new
    /// item. The feed then stops listing its item; a merge 14 days after that preparation keeps it, so each <c>ref_ids</c> value of the
    /// <c>news_item</c> record still joins to a stored item.
    /// </summary>
    [Fact]
    public async Task ProgrammeDays_LastGoodBulletinAiredLater_JoinsItsItemsAJoinWindowLaterAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            DirectorTestHost.AddDayBlock,
            now: At(s_firstDay, s_preparedAt),
            configure: builder => builder.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(
                (TrackingTimeProvider)sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IOptions<DirectorSettings>>().Value.Margin)));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_pool);
        ItemStore store = rig.Services.GetRequiredService<ItemStore>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateOnly laterDay = s_firstDay.AddDays(2);
        DateTimeOffset now = rig.Time.GetUtcNow();
        await store.MergeAsync(DirectorTestHost.MainichiFeedId, [Item(DirectorTestHost.MainichiFeedId, 0, now.AddHours(-1), now.AddMinutes(-30))], ct);
        rig.Model.Script(ModelStep.Reply(s_items[0].Brief));
        await rig.Services.GetRequiredService<PreparationRunner>().PrepareAsync(BlockOf(rig, s_firstDay), ct);
        await rig.Services.GetRequiredService<Reservations>().ReleaseAsync(BlockOf(rig, s_firstDay).Id);

        // Act
        rig.Time.SetUtcNow(At(laterDay, s_preparedAt));
        await rig.PrepareAndAirAsync(BlockOf(rig, laterDay));
        rig.Time.SetUtcNow(At(laterDay.AddDays(14), s_preparedAt));
        await store.MergeAsync(DirectorTestHost.MainichiFeedId, [], ct);

        // Assert: the records are from the file, because the director does not keep those of 14 days ago.
        IReadOnlyList<AsRunEntry> records = JsonLines.Read<AsRunEntry>(new StateRootPaths(rig.Host.StateRoot).AsRun, NullLogger.Instance);
        AsRunEntry aired = Assert.Single(records, r => r is { Kind: EntryKind.NewsItem, Event: AsRunEvent.Ended, Outcome: AsRunOutcome.Played });
        Assert.Equal((BlockOf(rig, laterDay).Id, "https://feed.example/k6-0"), (aired.ProgrammeId, Assert.Single(aired.RefIds)));
        foreach (string itemId in aired.RefIds)
        {
            FeedItem? item = await store.GetItemAsync(DirectorTestHost.MainichiFeedId, itemId, ct);
            Assert.Equal(itemId, item?.ItemId);
        }
    }

    /// <summary>The one block of a day.</summary>
    private static Block BlockOf(ProgrammeRig rig, DateOnly localDay) => Assert.Single(rig.Services.GetRequiredService<Timetable>().BlocksOf(localDay));

    private static DateTimeOffset At(DateOnly day, TimeOnly time) => new(day.ToDateTime(time), TimeSpan.Zero);

    private static FeedItem Item(string feedId, int number, DateTimeOffset publishedAt, DateTimeOffset fetchedAt)
    {
        (string sourceName, string origin) = feedId == DirectorTestHost.NipponFeedId
            ? (DirectorTestHost.NipponSourceName, "https://news.example/")
            : (DirectorTestHost.MainichiSourceName, "https://feed.example/");
        string id = origin + "k6-" + number;
        return new FeedItem(id, feedId, sourceName, s_items[number].Title, "A lead.", publishedAt, fetchedAt, origin + "articles/k6-" + number);
    }
}
