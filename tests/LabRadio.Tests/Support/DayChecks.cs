// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Tests.Support;

/// <summary>The checks of what a day has left behind, whatever happened in it.</summary>
internal static class DayChecks
{
    /// <summary>The longest time between two entries that is no silence.</summary>
    private static readonly TimeSpan s_longestGap = TimeSpan.FromSeconds(10);

    /// <summary>Reads a running order or a fill order.</summary>
    /// <param name="text">The text of its file.</param>
    /// <returns>The order.</returns>
    public static RunningOrder Parse(string text) => JsonSerializer.Deserialize<RunningOrder>(text, RecordJson.Options)!;

    /// <summary>The ids of the episodes of a running order.</summary>
    /// <param name="order">The running order.</param>
    /// <returns>The ids in air order.</returns>
    public static IEnumerable<string> EpisodesOf(RunningOrder order) => order.Entries.Where(e => e.Kind == EntryKind.Episode).SelectMany(e => e.RefIds);

    /// <summary>Whether an entry is one of the fill order.</summary>
    /// <param name="entryIndex">Its index.</param>
    /// <returns>True for one of the fill order.</returns>
    public static bool IsOfFillOrder(int? entryIndex) => entryIndex >= 100_000;

    /// <summary>Whether an entry is content and no phrase of the station.</summary>
    /// <param name="kind">Its kind.</param>
    /// <returns>True for content.</returns>
    public static bool IsContent(EntryKind kind) => kind is EntryKind.NewsItem or EntryKind.PairJapanese or EntryKind.PairEnglish or EntryKind.Episode;

    /// <summary>The news that was on air: the stories, and the bulletins of the dated show in the place of them.</summary>
    /// <param name="day">What the day left behind.</param>
    /// <returns>The block and the id of each, in the order of air.</returns>
    public static IEnumerable<(string BlockId, string RefId)> NewsOf(DayLeft day) =>
        day.Records.Where(r => r.Event == AsRunEvent.Started && (r.Kind == EntryKind.NewsItem || r.FeedId == BroadcastContent.BulletinShow.Id))
            .SelectMany(r => r.RefIds, (r, refId) => (r.ProgrammeId, refId));

    /// <summary>
    /// The checks of a day with restarts: one running order for each block, the one that was written first; no record twice, none beside a
    /// record of the whole block and none that is not of the running order or the fill order; no content entry started or played twice and no
    /// item, pair or episode in two places, but for fill that repeats what a block before it has aired and for a block that repeats the
    /// episodes of another one; at most two enclosure requests for each preparation, over all its starts, and none for an episode again.
    /// </summary>
    /// <param name="day">What the day left behind.</param>
    /// <returns>One line for each fault.</returns>
    public static List<string> FaultsOf(DayLeft day)
    {
        List<string> faults = [];
        Dictionary<string, RunningOrder> orders = [];
        foreach (RunningOrder order in day.Orders.Select(Parse))
        {
            if (!day.BlockIds.Contains(order.ProgrammeId))
            {
                faults.Add($"{order.ProgrammeId} is no block and has a running order.");
            }
            else if (!orders.TryAdd(order.ProgrammeId, order))
            {
                faults.Add($"{order.ProgrammeId} has a second running order.");
            }
        }

        faults.AddRange(day.BlockIds.Except(orders.Keys).Select(id => $"{id} has no running order."));
        foreach (RunningOrder fill in day.Fills.Select(Parse))
        {
            orders[fill.ProgrammeId] = orders[fill.ProgrammeId] with { Entries = [.. orders[fill.ProgrammeId].Entries, .. fill.Entries] };
        }

        faults.AddRange(day.Written.Select(w => w.Text).Except(day.Orders).Select(text => $"The running order of {Parse(text).ProgrammeId} is not the one that was written first."));

        AsRunEntry[] records = [.. day.Records.Where(r => day.BlockIds.Contains(r.ProgrammeId) && r.Event != AsRunEvent.Silence)];
        faults.AddRange(records.GroupBy(r => (r.ProgrammeId, r.EntryIndex, r.Event)).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.ProgrammeId} has {g.Count()} records {g.Key.Event} of {(g.Key.EntryIndex is { } index ? "entry " + index : "the block")}."));
        faults.AddRange(records.GroupBy(r => r.ProgrammeId).Where(g => g.Any(r => r.IsProgrammeLevel) && !g.All(r => r.IsProgrammeLevel))
            .Select(g => $"{g.Key} has a record of its own beside those of its entries."));
        faults.AddRange(records.Where(r => !r.IsProgrammeLevel && orders.TryGetValue(r.ProgrammeId, out RunningOrder? order)
                && !order.Entries.Any(e => e.Index == r.EntryIndex && e.Kind == r.Kind && e.RefIds.SequenceEqual(r.RefIds)))
            .Select(r => $"{r.ProgrammeId} has a record of entry {r.EntryIndex} that is not that of its running order."));
        if (day.UnreadableRecords > 0)
        {
            faults.Add($"The as-run log has {day.UnreadableRecords} line(s) that cannot be read.");
        }

        // What the end of a block left out of its fill order is free again.
        (string BlockId, RunningOrderEntry Entry)[] content =
        [
            .. orders.Values.SelectMany(o => o.Entries, (o, e) => (BlockId: o.ProgrammeId, Entry: e))
                .Where(c => IsContent(c.Entry.Kind) && (!IsOfFillOrder(c.Entry.Index) || HasStarted(c))),
        ];
        Dictionary<string, DateTimeOffset> writtenAt = day.Written.ToDictionary(w => Parse(w.Text).ProgrammeId, w => w.At);
        (string BlockId, RunningOrderEntry Entry)[] repeats = [.. content.Where(c => IsRepeatByFill(c) || IsPlannedRepeat(c))];

        // Both sentences of a pair name the pair, so the Japanese one stands for it.
        faults.AddRange(content.Except(repeats).Where(c => c.Entry.Kind != EntryKind.PairEnglish).SelectMany(c => c.Entry.RefIds, (c, refId) => (c.BlockId, RefId: refId))
            .GroupBy(c => c.RefId).Where(g => g.Count() > 1).Select(g => $"{g.Key} is in {string.Join(" and ", g.Select(c => c.BlockId))}."));
        faults.AddRange(records.Where(r => r.Event == AsRunEvent.Started && IsContent(r.Kind) && !repeats.Any(c => c.BlockId == r.ProgrammeId && c.Entry.Index == r.EntryIndex)).SelectMany(r => r.RefIds, (r, refId) => (r.Kind, RefId: refId))
            .GroupBy(r => r).Where(g => g.Count() > 1).Select(g => $"{g.Key.RefId} started {g.Count()} times."));
        faults.AddRange(content.DistinctBy(c => c.Entry.AudioKey).Select(c => (c.Entry, Plays: day.Played.Count(p => p == c.Entry.AudioKey))).Where(c => c.Plays > 1 + repeats.Count(r => r.Entry.AudioKey == c.Entry.AudioKey))
            .Select(c => $"{string.Join(", ", c.Entry.RefIds)} played {c.Plays} times."));

        // A request belongs to the preparation that had chosen its episode at a kill, which may have cut the download, else to the block
        // whose running order names the episode.
        (string EpisodeId, string? BlockId)[] requests =
        [
            .. day.Requested.Select(r => (r, day.Chosen.Where(c => c.EpisodeId == r).Select(c => c.BlockId).FirstOrDefault()
                ?? orders.Values.FirstOrDefault(o => EpisodesOf(o).Contains(r))?.ProgrammeId)),
        ];
        faults.AddRange(requests.GroupBy(r => r.BlockId).Where(g => g.Key is not null && g.Count() > 2).Select(g => $"The preparation of {g.Key} sent {g.Count()} enclosure requests."));
        faults.AddRange(requests.GroupBy(r => r.EpisodeId).Where(g => g.Count() > 1).Select(g => $"{g.Key} was requested {g.Count()} times."));
        faults.AddRange(requests.Where(r => r.BlockId is null).Select(r => $"{r.EpisodeId} was requested for no block."));
        return faults;

        // Fill of a later block may repeat what the blocks before it had on air, when they had ended before it was chosen: when its running
        // order was written or, for an entry of the fill order, at its start.
        bool IsRepeatByFill((string BlockId, RunningOrderEntry Entry) fill)
        {
            (string BlockId, RunningOrderEntry Entry)[] before =
            [
                .. content.Where(c => c != fill && c.Entry.Kind == fill.Entry.Kind && c.Entry.RefIds.SequenceEqual(fill.Entry.RefIds) && string.CompareOrdinal(c.BlockId, fill.BlockId) <= 0),
            ];
            return fill.Entry.Fill && before.Length > 0 && before.All(c => WasOnAir(c, ChosenAt(fill)));
        }

        // A block of the second half repeats the episodes of its block of the first half, but no bulletin.
        bool IsPlannedRepeat((string BlockId, RunningOrderEntry Entry) repeat) =>
            repeat.Entry is { Kind: EntryKind.Episode, Fill: false } && repeat.Entry.FeedId != BroadcastContent.BulletinShow.Id && day.Repeats.TryGetValue(repeat.BlockId, out string? source)
            && content.Any(c => c.BlockId == source && c.Entry.Kind == EntryKind.Episode && c.Entry.RefIds.SequenceEqual(repeat.Entry.RefIds));

        DateTimeOffset ChosenAt((string BlockId, RunningOrderEntry Entry) fill) => IsOfFillOrder(fill.Entry.Index)
            ? records.First(r => r.ProgrammeId == fill.BlockId && r.EntryIndex == fill.Entry.Index).At
            : writtenAt[fill.BlockId];

        bool WasOnAir((string BlockId, RunningOrderEntry Entry) entry, DateTimeOffset at) =>
            HasStarted(entry) && records.Where(r => r.ProgrammeId == entry.BlockId).All(r => r.At <= at);

        bool HasStarted((string BlockId, RunningOrderEntry Entry) entry) =>
            records.Any(r => r.ProgrammeId == entry.BlockId && r.EntryIndex == entry.Entry.Index && r.Event == AsRunEvent.Started);
    }

    /// <summary>
    /// The checks of a day on air: at most 10 s from the end of an entry to the start of the next one, unless a record of the silence says the
    /// same; each block starts from 60 s before to 10 s after its planned start, with the ident; the day has one sign-off, which starts at
    /// most 60 s before its end; no silence is recorded before it; and no episode starts more than twice.
    /// </summary>
    /// <param name="blocks">The blocks of the day.</param>
    /// <param name="records">The as-run records of the day, in the order of the log.</param>
    /// <returns>One line for each fault.</returns>
    public static List<string> AirFaultsOf(IReadOnlyList<Block> blocks, IReadOnlyList<AsRunEntry> records)
    {
        AsRunEntry[] silences = [.. records.Where(r => r.Event == AsRunEvent.Silence)];
        List<string> faults =
        [
            .. GapsOf(records).Where(g => g.To - g.From > s_longestGap && !silences.Any(s => s.At == g.From && Math.Abs(s.Seconds!.Value - (g.To - g.From).TotalSeconds) < 0.001))
                .Select(g => $"Nothing was on air from {g.From:HH:mm:ss} to {g.To:HH:mm:ss}."),
        ];
        AsRunEntry[] started = [.. records.Where(r => r.Event == AsRunEvent.Started)];
        foreach (Block block in blocks)
        {
            if (started.FirstOrDefault(r => r.ProgrammeId == block.Id) is not { } first)
            {
                faults.Add($"{block.Id} did not start.");
                continue;
            }

            double late = (first.At - block.PlannedStart).TotalSeconds;
            if (late is < -60 or > 10)
            {
                faults.Add($"{block.Id} started at {first.At:HH:mm:ss}.");
            }

            if (first.Kind != EntryKind.Ident)
            {
                faults.Add($"{block.Id} started with {first.Kind}.");
            }
        }

        AsRunEntry[] signOffs = [.. started.Where(r => r.Kind == EntryKind.SignOff)];
        if (signOffs.Length != 1)
        {
            faults.Add($"The day had {signOffs.Length} sign-offs.");
        }

        faults.AddRange(signOffs.Where(r => (blocks[^1].End - r.At).TotalSeconds is < 0 or > 60).Select(r => $"The day signed off at {r.At:HH:mm:ss}."));
        faults.AddRange(silences.Where(r => !signOffs.Any(s => s.At <= r.At))
            .Select(r => string.Create(CultureInfo.InvariantCulture, $"A silence of {r.Seconds:F0} s is recorded at {r.At:HH:mm:ss}: {r.Reason}.")));
        faults.AddRange(started.Where(r => r.Kind == EntryKind.Episode).SelectMany(r => r.RefIds).GroupBy(id => id).Where(g => g.Count() > 2).Select(g => $"{g.Key} started {g.Count()} times in the day."));
        return faults;
    }

    /// <summary>
    /// The times between the end of each entry that was on air and the start of the next one. One that failed was on air when that took more
    /// than the longest gap. After an entry that a kill has cut there is no such time, because its end is not in the log.
    /// </summary>
    /// <param name="records">The as-run records, in the order of the log.</param>
    /// <returns>The times in order.</returns>
    public static IEnumerable<(DateTimeOffset From, DateTimeOffset To)> GapsOf(IReadOnlyList<AsRunEntry> records)
    {
        DateTimeOffset? silentFrom = null;
        DateTimeOffset startedAt = default;
        foreach (AsRunEntry record in records.Where(r => r.EntryIndex is not null))
        {
            if (record.Event == AsRunEvent.Started)
            {
                startedAt = record.At;
            }
            else if (record.Outcome == AsRunOutcome.Played || (record.Outcome == AsRunOutcome.Failed && record.At - startedAt > s_longestGap))
            {
                if (silentFrom is { } from)
                {
                    yield return (from, startedAt);
                }

                silentFrom = record.At;
            }
            else if (record.Outcome == AsRunOutcome.Interrupted)
            {
                silentFrom = null;
            }
        }
    }

    /// <summary>The check of the requests: at most 20 to one host on one UTC day.</summary>
    /// <param name="requests">The host and the time of each request.</param>
    /// <returns>One line for each fault.</returns>
    public static List<string> RequestFaultsOf(IEnumerable<(string Host, DateTimeOffset At)> requests) =>
        [.. requests.GroupBy(r => (r.Host, Day: r.At.UtcDateTime.Date)).Where(g => g.Count() > 20).Select(g => $"{g.Key.Host} had {g.Count()} requests on {g.Key.Day:yyyy-MM-dd}.")];
}

/// <summary>What a day with restarts left behind, for the checks of <see cref="DayChecks.FaultsOf"/>.</summary>
/// <param name="BlockIds">The blocks of the day.</param>
/// <param name="Orders">The text of every running order in the last state root.</param>
/// <param name="Fills">The text of every fill order there.</param>
/// <param name="Written">The text of each running order as it was when its preparation had ended, and the time of that.</param>
/// <param name="Records">The as-run records.</param>
/// <param name="UnreadableRecords">The lines of the as-run log that cannot be read.</param>
/// <param name="Chosen">The episodes that each preparation had chosen at a kill.</param>
/// <param name="Requested">The episode of each enclosure request that reached the server, from every host.</param>
/// <param name="Played">The audio key of each play that began, in every host.</param>
internal sealed record DayLeft(
    IReadOnlyList<string> BlockIds,
    IReadOnlyList<string> Orders,
    IReadOnlyList<string> Fills,
    IReadOnlyList<(string Text, DateTimeOffset At)> Written,
    IReadOnlyList<AsRunEntry> Records,
    int UnreadableRecords,
    IReadOnlyList<(string BlockId, string EpisodeId)> Chosen,
    IReadOnlyList<string> Requested,
    IReadOnlyList<string> Played)
{
    /// <summary>Gets the block that each repeating block repeats, by the id of the repeating one.</summary>
    public IReadOnlyDictionary<string, string> Repeats { get; init; } = new Dictionary<string, string>();
}
