// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// What the as-run log says, kept in memory: the facts of the whole log, and the whole records of the programmes of the last days. Each
/// question first reads the records that were added since the last one, so a record that was written before the question counts, and the
/// log is read whole once.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="time">The clock that says how old a record is.</param>
/// <param name="logger">The logger of skipped lines.</param>
internal sealed class AsRunIndex(StateRootPaths paths, TimeProvider time, ILogger<AsRunIndex> logger)
{
    /// <summary>
    /// The time for which the records of a programme are kept whole after its last one: longer than any programme waits for its end, and a
    /// few days for the one that reads what was on air.
    /// </summary>
    private static readonly TimeSpan s_wholeRecords = TimeSpan.FromDays(8);

    private readonly Lock _lock = new();
    private readonly JsonLinesTail<AsRunEntry> _tail = new(paths.AsRun, logger);

    private readonly HashSet<string> _programmeIds = new(StringComparer.Ordinal);

    // Those with a record that is not one of a silence.
    private readonly HashSet<string> _recordedIds = new(StringComparer.Ordinal);

    // Those with a record that is neither one of a silence nor of an entry of the fill order.
    private readonly HashSet<string> _plannedIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<AsRunEntry>> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AsRunReason?> _terminal = new(StringComparer.Ordinal);
    private readonly HashSet<string> _playedItems = new(StringComparer.Ordinal);
    private readonly HashSet<string?> _playedFeeds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _pairAirings = new(StringComparer.Ordinal);

    // Of scheduled programmes only.
    private readonly Dictionary<string, DateTimeOffset> _airedItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _scheduledPairAirings = new(StringComparer.Ordinal);
    private readonly Dictionary<(string? FeedId, string EpisodeId), (DateTimeOffset? PlayedAt, DateTimeOffset? FailedAt, HashSet<string> FailedProgrammes)> _episodes = [];
    private readonly Dictionary<string, List<DateTimeOffset>> _storyStarts = new(StringComparer.Ordinal);

    /// <summary>Gets how often the log was read from its start.</summary>
    public int CompleteReads
    {
        get
        {
            lock (this._lock)
            {
                return this._tail.CompleteReads;
            }
        }
    }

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
    /// Whether a programme has ended by its records; one whose records are so old that they are not kept whole has ended, whatever they
    /// were, so nothing adds to it any more. Silences end nothing, also when they are that old.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="order">The running order of the programme; null when it is missing or unreadable.</param>
    /// <returns>True when the programme has ended.</returns>
    public bool HasEnded(string programmeId, RunningOrder? order)
    {
        AsRunEntry[] records;
        lock (this._lock)
        {
            this.ReadNew();
            if (!this._records.TryGetValue(programmeId, out List<AsRunEntry>? kept))
            {
                return this._recordedIds.Contains(programmeId);
            }

            records = [.. kept];
        }

        return HasEnded(records, order);
    }

    /// <summary>Whether a programme has any record in the whole log. That of a silence is none: it can come before the programme begins.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>True when it has one.</returns>
    public bool HasRecord(string programmeId)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._recordedIds.Contains(programmeId);
        }
    }

    /// <summary>
    /// Whether a programme has a programme-level record or one of an entry of its running order, in the whole log; a record of an entry of
    /// its fill order is none of them, and that of a silence is not either.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>True when it has one.</returns>
    public bool HasPlannedRecord(string programmeId)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._plannedIds.Contains(programmeId);
        }
    }

    /// <summary>
    /// Gets the whole records of one programme, in file order, while its last one is at most 8 days old. After that the programme has none
    /// here, and <see cref="HasRecord"/> still tells that it had some.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The records.</returns>
    public IReadOnlyList<AsRunEntry> RecordsOf(string programmeId)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return [.. this._records.GetValueOrDefault(programmeId, [])];
        }
    }

    /// <summary>Gets the programmes made terminal by a programme-level record, each with the reason of its last one.</summary>
    /// <returns>The reason per programme id.</returns>
    public IReadOnlyDictionary<string, AsRunReason?> TerminalProgrammes()
    {
        lock (this._lock)
        {
            this.ReadNew();
            return new Dictionary<string, AsRunReason?>(this._terminal, StringComparer.Ordinal);
        }
    }

    /// <summary>Gets the ids of every programme with a record, one of a silence included.</summary>
    /// <returns>The programme ids.</returns>
    public IReadOnlySet<string> ProgrammeIds()
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._programmeIds.ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Gets the item ids that any run played: the ref ids of <c>ended</c> <c>news_item</c> records with outcome <c>played</c>.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> PlayedItemIds()
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._playedItems.ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Gets the aired item ids: the item ids that a scheduled programme played; a development run's plays do not count.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> AiredItemIds()
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._airedItems.Keys.ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Gets the item ids that a scheduled programme played in the last hours.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="window">The oldest age of an airing that counts.</param>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> AiredItemIdsWithin(DateTimeOffset now, TimeSpan window)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._airedItems.Where(i => now - i.Value <= window).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Gets the airings of each pair: the <c>ended</c> <c>pair_japanese</c> records with outcome <c>played</c>, per ref id. The English
    /// entry of a pair is not counted, so a pair aired with its Japanese clip alone counts as one airing too.
    /// </summary>
    /// <param name="scheduledOnly">True to count scheduled programmes only; false to count every run, development runs included.</param>
    /// <returns>The count per pair id; a pair with no airing is absent.</returns>
    public IReadOnlyDictionary<string, int> PairAirings(bool scheduledOnly)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return new Dictionary<string, int>(scheduledOnly ? this._scheduledPairAirings : this._pairAirings, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Gets the last airing and the failed plays of each episode in the <c>ended</c> <c>episode</c> records of scheduled programmes; a
    /// development run does not count. A failed play is a record with the reason that the player failed.
    /// </summary>
    /// <param name="unnamedFeedId">The feed for which a record without a feed id counts, null for none; builds before the feed id wrote such records.</param>
    /// <returns>One airing for each episode of each feed that played or failed.</returns>
    public IReadOnlyList<EpisodeAiring> EpisodeAirings(string? unnamedFeedId)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return
            [
                .. this._episodes
                    .Where(e => (e.Key.FeedId ?? unnamedFeedId) is not null)
                    .GroupBy(e => (FeedId: (e.Key.FeedId ?? unnamedFeedId)!, e.Key.EpisodeId), e => e.Value)
                    .Select(e => new EpisodeAiring(
                        e.Key.FeedId,
                        e.Key.EpisodeId,
                        e.Max(f => f.PlayedAt),
                        e.SelectMany(f => f.FailedProgrammes).Distinct(StringComparer.Ordinal).Count(),
                        e.Max(f => f.FailedAt))),
            ];
        }
    }

    /// <summary>Gets the feeds of which any run, a development run included, has played an episode to its end.</summary>
    /// <param name="unnamedFeedId">The feed for which a record without a feed id counts, null for none; builds before the feed id wrote such records.</param>
    /// <returns>The feed ids.</returns>
    public IReadOnlySet<string> PlayedFeedIds(string? unnamedFeedId)
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._playedFeeds.Select(f => f ?? unnamedFeedId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Gets the times at which a scheduled programme started each story, in file order; a development run does not count.</summary>
    /// <returns>The times per story id; a story that never started is absent.</returns>
    public IReadOnlyDictionary<string, IReadOnlyList<DateTimeOffset>> StoryStarts()
    {
        lock (this._lock)
        {
            this.ReadNew();
            return this._storyStarts.ToDictionary(s => s.Key, IReadOnlyList<DateTimeOffset> (s) => [.. s.Value], StringComparer.Ordinal);
        }
    }

    /// <summary>Reads the records that were added and lets go of the programmes that got too old; the caller holds the lock.</summary>
    private void ReadNew()
    {
        // The record time is an instant kept in the log, so the age of a record is by the wall clock.
        DateTimeOffset oldest = time.GetUtcNow() - s_wholeRecords;
        this._tail.Read(this.StartAgain, record => this.Add(record, oldest));
        this.LetGo(oldest);
    }

    private void StartAgain()
    {
        this._programmeIds.Clear();
        this._recordedIds.Clear();
        this._plannedIds.Clear();
        this._records.Clear();
        this._terminal.Clear();
        this._playedItems.Clear();
        this._playedFeeds.Clear();
        this._pairAirings.Clear();
        this._airedItems.Clear();
        this._scheduledPairAirings.Clear();
        this._episodes.Clear();
        this._storyStarts.Clear();
    }

    /// <summary>
    /// Lets go of the records of each programme whose last one is too old: all at once, because a part of them would look like a programme
    /// that has not ended.
    /// </summary>
    private void LetGo(DateTimeOffset oldest)
    {
        foreach ((string programmeId, List<AsRunEntry> records) in this._records)
        {
            if (records[^1].At < oldest)
            {
                this._records.Remove(programmeId);
            }
        }
    }

    private void Add(AsRunEntry record, DateTimeOffset oldest)
    {
        if (this._programmeIds.Add(record.ProgrammeId))
        {
            // The first read goes over the whole log, so the old programmes leave on the way and not only at its end.
            this.LetGo(oldest);
            this._records.Add(record.ProgrammeId, [record]);
        }
        else if (this._records.TryGetValue(record.ProgrammeId, out List<AsRunEntry>? kept))
        {
            kept.Add(record);
        }

        if (record.Event != AsRunEvent.Silence)
        {
            this._recordedIds.Add(record.ProgrammeId);
        }

        if (record.IsProgrammeLevel || record.EntryIndex < RunningOrder.FillIndexBase)
        {
            this._plannedIds.Add(record.ProgrammeId);
        }

        if (record.IsProgrammeLevel)
        {
            this._terminal[record.ProgrammeId] = record.Reason;
        }

        bool isScheduled = !Programme.ProgrammeIds.IsDevelopment(record.ProgrammeId);
        bool isPlayed = record.Event == AsRunEvent.Ended && record.Outcome == AsRunOutcome.Played;
        bool isFailed = record.Event == AsRunEvent.Ended && record.Outcome == AsRunOutcome.Failed && record.Reason == AsRunReason.PlayerFailed;
        if (record.Kind == EntryKind.Episode && isPlayed)
        {
            this._playedFeeds.Add(record.FeedId);
        }

        foreach (string refId in record.RefIds)
        {
            switch (record.Kind)
            {
                case EntryKind.NewsItem when isPlayed:
                    this._playedItems.Add(refId);
                    if (isScheduled && !(this._airedItems.TryGetValue(refId, out DateTimeOffset airedAt) && airedAt > record.At))
                    {
                        this._airedItems[refId] = record.At;
                    }

                    break;
                case EntryKind.PairJapanese when isPlayed:
                    this._pairAirings[refId] = this._pairAirings.GetValueOrDefault(refId) + 1;
                    if (isScheduled)
                    {
                        this._scheduledPairAirings[refId] = this._scheduledPairAirings.GetValueOrDefault(refId) + 1;
                    }

                    break;
                case EntryKind.Episode when isScheduled && (isPlayed || isFailed):
                    this.AddEpisode(record, refId, isFailed);
                    break;
                case EntryKind.Story when isScheduled && record.Event == AsRunEvent.Started:
                    if (!this._storyStarts.TryGetValue(refId, out List<DateTimeOffset>? starts))
                    {
                        this._storyStarts.Add(refId, starts = []);
                    }

                    starts.Add(record.At);
                    break;
            }
        }
    }

    private void AddEpisode(AsRunEntry record, string episodeId, bool isFailed)
    {
        (string?, string) key = (record.FeedId, episodeId);
        (DateTimeOffset? playedAt, DateTimeOffset? failedAt, HashSet<string> failedProgrammes) = this._episodes.GetValueOrDefault(key, (null, null, []));
        if (isFailed)
        {
            failedAt = failedAt > record.At ? failedAt : record.At;
            failedProgrammes.Add(record.ProgrammeId);
        }
        else
        {
            playedAt = playedAt > record.At ? playedAt : record.At;
        }

        this._episodes[key] = (playedAt, failedAt, failedProgrammes);
    }
}
