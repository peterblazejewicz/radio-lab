// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>Reads the as-run log. A line that does not parse is skipped and counted.</summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="logger">The logger of skipped lines.</param>
internal sealed class AsRunReader(StateRootPaths paths, ILogger<AsRunReader> logger)
{
    /// <summary>
    /// Whether a programme has ended: it has a programme-level record, or each entry of its running order has an <c>ended</c> record,
    /// whatever its outcome. With no running order only a programme-level record ends it.
    /// </summary>
    /// <param name="records">The records of the programme.</param>
    /// <param name="order">The running order of the programme; null when it is missing or unreadable.</param>
    /// <returns>True when the programme has ended.</returns>
    public static bool HasEnded(IReadOnlyList<AsRunEntry> records, RunningOrder? order) =>
        records.Any(r => r.IsProgrammeLevel)
        || order?.Entries.All(e => records.Any(r => r.EntryIndex == e.Index && r.Event == AsRunEvent.Ended)) == true;

    /// <summary>
    /// Finds the last airing and the failed plays of each episode in the <c>ended</c> <c>episode</c> records of scheduled programmes; a
    /// development run does not count. A failed play is a record with the reason that the player failed.
    /// </summary>
    /// <param name="records">The records of the as-run log.</param>
    /// <param name="unnamedFeedId">The feed for which a record without a feed id counts, null for none; builds before the feed id wrote such records.</param>
    /// <returns>One airing for each episode of each feed that played or failed.</returns>
    public static IReadOnlyList<EpisodeAiring> EpisodeAirings(IEnumerable<AsRunEntry> records, string? unnamedFeedId) =>
    [
        .. Scheduled(records)
            .Where(r => r.Event == AsRunEvent.Ended && r.Kind == EntryKind.Episode)
            .Where(r => r.Outcome == AsRunOutcome.Played || (r.Outcome == AsRunOutcome.Failed && r.Reason == AsRunReason.PlayerFailed))
            .SelectMany(r => r.RefIds, (r, episodeId) => (FeedId: r.FeedId ?? unnamedFeedId, EpisodeId: episodeId, Record: r))
            .Where(r => r.FeedId is not null)
            .GroupBy(r => (FeedId: r.FeedId!, r.EpisodeId), r => r.Record)
            .Select(episode =>
            {
                AsRunEntry[] failed = [.. episode.Where(r => r.Outcome == AsRunOutcome.Failed)];
                return new EpisodeAiring(
                    episode.Key.FeedId,
                    episode.Key.EpisodeId,
                    episode.Where(r => r.Outcome == AsRunOutcome.Played).Max(r => (DateTimeOffset?)r.At),
                    failed.Select(r => r.ProgrammeId).Distinct(StringComparer.Ordinal).Count(),
                    failed.Max(r => (DateTimeOffset?)r.At));
            }),
    ];

    /// <summary>Finds the feeds of which any run, a development run included, has played an episode to its end.</summary>
    /// <param name="records">The records of the as-run log.</param>
    /// <param name="unnamedFeedId">The feed for which a record without a feed id counts, null for none; builds before the feed id wrote such records.</param>
    /// <returns>The feed ids.</returns>
    public static IReadOnlySet<string> PlayedFeedIds(IEnumerable<AsRunEntry> records, string? unnamedFeedId) =>
        Played(records, EntryKind.Episode).Select(r => r.FeedId ?? unnamedFeedId).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets every record, in file order.</summary>
    /// <returns>The records.</returns>
    public IReadOnlyList<AsRunEntry> Records() => JsonLines.Read<AsRunEntry>(paths.AsRun, logger);

    /// <summary>Gets the records of one programme, in file order.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The records.</returns>
    public IReadOnlyList<AsRunEntry> RecordsOf(string programmeId) =>
        [.. this.Records().Where(r => r.ProgrammeId == programmeId)];

    /// <summary>Gets the programmes made terminal by a programme-level record.</summary>
    /// <returns>The programme ids.</returns>
    public IReadOnlySet<string> TerminalProgrammes() =>
        this.Records().Where(r => r.IsProgrammeLevel).Select(r => r.ProgrammeId).ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets the ids of every programme with a record.</summary>
    /// <returns>The programme ids.</returns>
    public IReadOnlySet<string> ProgrammeIds() =>
        this.Records().Select(r => r.ProgrammeId).ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets the item ids that any run played: the ref ids of <c>ended</c> <c>news_item</c> records with outcome <c>played</c>.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> PlayedItemIds() => Played(this.Records(), EntryKind.NewsItem).SelectMany(r => r.RefIds).ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets the aired item ids: the item ids that a scheduled programme played; a development run's plays do not count.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> AiredItemIds() =>
        Played(Scheduled(this.Records()), EntryKind.NewsItem).SelectMany(r => r.RefIds).ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets the item ids that a scheduled programme played in the last hours.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="window">The oldest age of an airing that counts.</param>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> AiredItemIdsWithin(DateTimeOffset now, TimeSpan window) =>
        Played(Scheduled(this.Records()), EntryKind.NewsItem).Where(r => now - r.At <= window).SelectMany(r => r.RefIds).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Gets the airings of each pair: the <c>ended</c> <c>pair_japanese</c> records with outcome <c>played</c>, per ref id. The English
    /// entry of a pair is not counted, so a pair aired with its Japanese clip alone counts as one airing too.
    /// </summary>
    /// <param name="scheduledOnly">True to count scheduled programmes only; false to count every run, development runs included.</param>
    /// <returns>The count per pair id; a pair with no airing is absent.</returns>
    public IReadOnlyDictionary<string, int> PairAirings(bool scheduledOnly)
    {
        IEnumerable<AsRunEntry> records = this.Records();
        return Played(scheduledOnly ? Scheduled(records) : records, EntryKind.PairJapanese)
            .SelectMany(r => r.RefIds)
            .CountBy(id => id, StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);
    }

    private static IEnumerable<AsRunEntry> Scheduled(IEnumerable<AsRunEntry> records) =>
        records.Where(r => !Programme.ProgrammeIds.IsDevelopment(r.ProgrammeId));

    private static IEnumerable<AsRunEntry> Played(IEnumerable<AsRunEntry> records, EntryKind kind) =>
        records.Where(r => r.Event == AsRunEvent.Ended && r.Outcome == AsRunOutcome.Played && r.Kind == kind);
}
