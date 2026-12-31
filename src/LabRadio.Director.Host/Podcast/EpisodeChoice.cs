// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.ObjectModel;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.Podcast;

/// <summary>A show with the episodes of its store.</summary>
/// <param name="Show">The podcast feed.</param>
/// <param name="Episodes">The episodes; null when the store is unreadable.</param>
internal sealed record ShowEpisodes(FeedDefinition Show, IReadOnlyList<EpisodeRecord>? Episodes);

/// <summary>An episode that a programme may play.</summary>
/// <param name="Show">The podcast feed of the episode.</param>
/// <param name="Episode">The record of the episode.</param>
/// <param name="IsStored">Whether its file is stored; else its enclosure was never requested.</param>
/// <param name="IsReplay">Whether the episode has aired in a scheduled programme.</param>
internal sealed record EpisodeCandidate(FeedDefinition Show, EpisodeRecord Episode, bool IsStored, bool IsReplay);

/// <summary>What one block does with the episodes of its day; the blocks of a development run have a day of their own, the run.</summary>
/// <param name="Block">The block.</param>
/// <param name="Records">The as-run records of the block, those of its fill included. A block with none but those of fill and of silences has not begun its own part.</param>
/// <param name="Held">The episodes that the block holds until it ends: what its preparation has chosen, then what its running order and its fill order name; none after its end.</param>
/// <param name="Planned">The episodes that a repeat of the block takes: what its preparation has chosen, then what its running order names without the fill, also after its end.</param>
internal sealed record BlockEpisodes(
    Block Block,
    IReadOnlyList<AsRunEntry> Records,
    IReadOnlyList<ChosenEpisode> Held,
    IReadOnlyList<ChosenEpisode> Planned);

/// <summary>
/// Orders the episodes that a block may play next, from the stores of its shows, the as-run log and what the blocks hold. The shows take
/// turns: the one with the oldest last airing first, a show that never aired before all others, a tie in list order. A failed play in a
/// scheduled programme uses the turn as an airing does, and an episode that another block holds counts as an airing now. The shows of
/// which this block has taken an episode come after all others, in the order in which it took them. A lasting show of which no run has
/// played an episode is left out, unless the run names it; a run that names a show considers no other. Of a show come first the episodes
/// that have not aired in a scheduled programme, the newest first (see <see cref="EffectiveTime.NewestFirst"/>), then the replays: the
/// stored episodes of a lasting show that aired, the one that aired longest ago first. A development run has the aired episodes in their
/// places among the others. An episode may play when no block holds it, and when it has not started on the day and no start of it is still
/// to come, for a repeat block at most one; when its age is within the age limit, if the show has one; when its play did not fail in two
/// scheduled programmes, or in the block that this one repeats; when its file is stored, or its enclosure has never been requested, so no
/// URL is requested twice, and has a URL that may be requested, so an episode that can never be downloaded does not keep an older one from
/// being chosen; when its known seconds fit into the time left; and when the size that the feed states for a file still to be requested is
/// within the limit.
/// </summary>
internal static class EpisodeChoice
{
    /// <summary>The most starts of an episode or a story on one broadcast day, planned, repeated or as fill.</summary>
    public const int MaxStartsPerDay = 2;

    /// <summary>The reason of a lasting show of which no run has played an episode.</summary>
    public const string NotPlayedReason = "not_played";

    /// <summary>The reason of a show with no episode that may play.</summary>
    public const string NoEpisodeReason = "no_episode";

    /// <summary>The reason of a show whose newest episode that is otherwise free to play does not fit before the hard out.</summary>
    public const string TooLongReason = "too_long";

    /// <summary>The reason of a show whose newest episode that is otherwise free to play has a stated size over the limit.</summary>
    public const string TooLargeReason = "too_large";

    /// <summary>The reason of a show whose episode store cannot be read.</summary>
    public const string StoreUnreadableReason = "store_unreadable";

    /// <summary>
    /// Gives the episodes that a block may play next: from its own shows, or for a repeat those of its block. When a repeat has taken none
    /// of its shows yet and may try none of those, it chooses from the shows of its block from then on.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="namedFeedId">The feed id of the one show that a development run may play; null for none.</param>
    /// <param name="stores">The shows with their episodes, in any order.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="playedFeedIds">The feeds of which any run has played an episode.</param>
    /// <param name="held">The episodes that other blocks hold.</param>
    /// <param name="taken">The episodes that this block has taken, in the order in which it took them.</param>
    /// <param name="day">The blocks of the broadcast day, or of the development run, this one included.</param>
    /// <param name="now">The current time, from which the age is counted.</param>
    /// <param name="timeLeft">The time that the block still has for an episode.</param>
    /// <param name="maxBytes">The largest size of an enclosure that may be requested.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <param name="mayTry">Whether the block may try an episode now.</param>
    /// <param name="isFromShows">Whether a repeat chooses from the shows, from the last call for the block; false at the first one.</param>
    /// <returns>The episodes in the order in which to try them, each show that has none with its reason, and whether a repeat chooses from the shows.</returns>
    public static (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver, bool IsFromShows) Next(
        Block block,
        string? namedFeedId,
        IReadOnlyList<ShowEpisodes> stores,
        IReadOnlyList<EpisodeAiring> airings,
        IReadOnlySet<string> playedFeedIds,
        IReadOnlyList<ChosenEpisode> held,
        IReadOnlyList<ChosenEpisode> taken,
        IReadOnlyList<BlockEpisodes> day,
        DateTimeOffset now,
        TimeSpan timeLeft,
        long maxBytes,
        Func<string, bool> isStored,
        Func<EpisodeCandidate, bool> mayTry,
        bool isFromShows)
    {
        // What the choice file of this block names is no start to come for the block itself.
        BlockEpisodes[] others = [.. day.Select(b => b.Block.Id == block.Id ? b with { Held = [], Planned = [] } : b)];
        BlockEpisodes? earlier = others.FirstOrDefault(b => b.Block.Id == block.Repeats);
        IReadOnlyList<string> feedIds = namedFeedId is not null ? [namedFeedId] : (earlier?.Block ?? block).Shows;
        ShowEpisodes[] shows = [.. feedIds.Join(stores, id => id, s => s.Show.Id, (_, show) => show)];
        if (earlier is not null && !isFromShows)
        {
            IReadOnlyList<EpisodeCandidate> repeated = Repeat(earlier, shows, airings, taken, others, timeLeft, isStored);
            if (taken.Any(t => feedIds.Contains(t.FeedId)) || repeated.Any(mayTry))
            {
                return (repeated, [], IsFromShows: false);
            }
        }

        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) =
            Choose(block, namedFeedId, shows, airings, playedFeedIds, held, taken, others, now, timeLeft, maxBytes, isStored);
        return (candidates, passedOver, IsFromShows: earlier is not null);
    }

    /// <summary>
    /// Gives the bulletins that a block may play in the place of its news: the episodes of the dated shows, by the rules for the episodes of
    /// a block. A repeat takes no bulletin over from the block that it repeats, so of the starts of a bulletin on the day only those that
    /// were made count.
    /// </summary>
    /// <param name="block">The block, which has taken no bulletin yet.</param>
    /// <param name="namedFeedId">The feed id of the one show that a development run may play; null for none.</param>
    /// <param name="stores">The shows with their episodes, in any order.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="held">The episodes that other blocks hold.</param>
    /// <param name="day">The blocks of the broadcast day, or of the development run.</param>
    /// <param name="now">The current time, from which the age is counted.</param>
    /// <param name="timeLeft">The time that the block has for an episode.</param>
    /// <param name="maxBytes">The largest size of an enclosure that may be requested.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The bulletins in the order in which to try them, and each dated show that has none, with its reason.</returns>
    public static (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) Bulletins(
        Block block,
        string? namedFeedId,
        IReadOnlyList<ShowEpisodes> stores,
        IReadOnlyList<EpisodeAiring> airings,
        IReadOnlyList<ChosenEpisode> held,
        IReadOnlyList<BlockEpisodes> day,
        DateTimeOffset now,
        TimeSpan timeLeft,
        long maxBytes,
        Func<string, bool> isStored) =>
        Choose(
            block,
            namedFeedId,
            [.. stores.Where(s => s.Show.Kind == ShowKind.Dated)],
            airings,
            ReadOnlySet<string>.Empty,
            held,
            taken: [],
            [.. day.Select(b => b with { Held = [], Planned = [] })],
            now,
            timeLeft,
            maxBytes,
            isStored);

    /// <summary>Orders the episodes that a block may play next.</summary>
    /// <param name="block">The block: its id, which in a development run skips the aired check, and whether it is a repeat.</param>
    /// <param name="namedFeedId">The feed id of the one show that a development run may play; null for none.</param>
    /// <param name="shows">The shows of the block, or of the block that it repeats, in the order of the timetable.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="playedFeedIds">The feeds of which any run has played an episode.</param>
    /// <param name="held">The episodes that other blocks hold.</param>
    /// <param name="taken">The episodes that this block has taken, in the order in which it took them.</param>
    /// <param name="day">The blocks of the broadcast day, or of the development run.</param>
    /// <param name="now">The current time, from which the age is counted.</param>
    /// <param name="timeLeft">The time that the block still has for an episode.</param>
    /// <param name="maxBytes">The largest size of an enclosure that may be requested.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The episodes in the order in which to try them, and each show that has none, with its reason.</returns>
    public static (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) Choose(
        Block block,
        string? namedFeedId,
        IReadOnlyList<ShowEpisodes> shows,
        IReadOnlyList<EpisodeAiring> airings,
        IReadOnlySet<string> playedFeedIds,
        IReadOnlyList<ChosenEpisode> held,
        IReadOnlyList<ChosenEpisode> taken,
        IReadOnlyList<BlockEpisodes> day,
        DateTimeOffset now,
        TimeSpan timeLeft,
        long maxBytes,
        Func<string, bool> isStored)
    {
        bool development = ProgrammeIds.IsDevelopment(block.Id);
        List<EpisodeCandidate> candidates = [];
        List<(string FeedId, string Reason)> passedOver = [];

        // The sorts are stable, so equal turns keep the order of the list.
        foreach ((FeedDefinition show, IReadOnlyList<EpisodeRecord>? episodes) in shows
            .Where(s => namedFeedId is null || s.Show.Id == namedFeedId)
            .OrderBy(s => LastTaken(s.Show.Id))
            .ThenBy(s => LastTurn(s.Show.Id)))
        {
            if (namedFeedId is null && show.Kind == ShowKind.Lasting && !playedFeedIds.Contains(show.Id))
            {
                passedOver.Add((show.Id, NotPlayedReason));
                continue;
            }

            if (episodes is null)
            {
                passedOver.Add((show.Id, StoreUnreadableReason));
                continue;
            }

            int before = candidates.Count;
            string? reason = null;
            foreach (EpisodeRecord episode in InOrder(show, episodes))
            {
                bool stored = IsStored(episode);
                if ((stored ? episode.Seconds : episode.FeedSeconds) is { } seconds && !Fits(timeLeft, seconds))
                {
                    reason ??= TooLongReason;
                }
                else if (!stored && episode.FeedBytes > maxBytes)
                {
                    reason ??= TooLargeReason;
                }
                else
                {
                    candidates.Add(new EpisodeCandidate(show, episode, stored, LastPlay(show.Id, episode.EpisodeId) is not null));
                }
            }

            if (candidates.Count == before)
            {
                passedOver.Add((show.Id, reason ?? NoEpisodeReason));
            }
        }

        return (candidates, passedOver);

        // The place of the last episode that this block has taken of a show; -1, which sorts first, when it has taken none.
        int LastTaken(string feedId) =>
            taken.Index().Where(t => t.Item.FeedId == feedId).Select(t => t.Index).DefaultIfEmpty(-1).Max();

        // Now for a show with a held episode, else the later of the last airing and the last failed play; null, which sorts first, for none.
        DateTimeOffset? LastTurn(string feedId) =>
            held.Any(h => h.FeedId == feedId)
                ? now
                : airings.Where(a => a.FeedId == feedId).SelectMany(a => new[] { a.LastPlayedAt, a.LastFailedAt }).Max();

        DateTimeOffset? LastPlay(string feedId, string episodeId) =>
            airings.FirstOrDefault(a => a.FeedId == feedId && a.EpisodeId == episodeId)?.LastPlayedAt;

        bool IsStored(EpisodeRecord episode) => episode.Sha256 is { } sha256 && isStored(sha256);

        // The episodes of a show that nothing but their length or their size can keep off the air: the new ones, then the replays.
        IEnumerable<EpisodeRecord> InOrder(FeedDefinition show, IReadOnlyList<EpisodeRecord> episodes)
        {
            EpisodeRecord[] free = [.. episodes.Where(e => IsFree(show, e))];
            return EffectiveTime.NewestFirst(free.Where(e => development || LastPlay(show.Id, e.EpisodeId) is null))
                .Concat(free
                    .Where(e => !development && show.Kind == ShowKind.Lasting && IsStored(e) && LastPlay(show.Id, e.EpisodeId) is not null)
                    .OrderBy(e => LastPlay(show.Id, e.EpisodeId)));
        }

        bool IsFree(FeedDefinition show, EpisodeRecord episode) =>
            (show.MaxItemAge is not { } maxAge || EffectiveTime.Of(episode.PublishedAt, episode.FetchedAt) >= now - maxAge)
            && !EpisodeAiring.HasFailedTwice(airings, show.Id, episode.EpisodeId)
            && (IsStored(episode) || (episode.RequestedAt is null && MayBeRequested(show, episode)))
            && MayStart(new ChosenEpisode(show.Id, episode.EpisodeId));

        bool MayStart(ChosenEpisode episode)
        {
            if (held.Contains(episode) || taken.Contains(episode))
            {
                return false;
            }

            (int started, int toCome) = StartsOf(episode, day);
            return started + toCome < (block.Repeats is null ? 1 : MaxStartsPerDay)
                && !day.Any(b => b.Block.Id == block.Repeats && HasFailedIn(b, episode));
        }
    }

    /// <summary>
    /// Gives the episodes that the repeat of a block may play next: those that the earlier block names, in its order. An episode is left out
    /// when the repeat has taken it already, when it failed to play in the earlier block or in two scheduled programmes, when it has started
    /// <see cref="MaxStartsPerDay"/> times on the day, when its file is not stored, when it is of a dated show, and when it does not fit into
    /// the time left.
    /// </summary>
    /// <param name="earlier">The block that is repeated.</param>
    /// <param name="shows">The shows of that block.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="taken">The episodes that the repeat has taken.</param>
    /// <param name="day">The blocks of the broadcast day.</param>
    /// <param name="timeLeft">The time that the repeat still has for an episode.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The episodes, all of them stored, in the order of air.</returns>
    public static IReadOnlyList<EpisodeCandidate> Repeat(
        BlockEpisodes earlier,
        IReadOnlyList<ShowEpisodes> shows,
        IReadOnlyList<EpisodeAiring> airings,
        IReadOnlyList<ChosenEpisode> taken,
        IReadOnlyList<BlockEpisodes> day,
        TimeSpan timeLeft,
        Func<string, bool> isStored)
    {
        List<EpisodeCandidate> candidates = [];
        foreach (ChosenEpisode chosen in earlier.Planned.Except(taken))
        {
            if (shows.FirstOrDefault(s => s.Show.Id == chosen.FeedId) is { Show: { Kind: ShowKind.Lasting } show, Episodes: { } episodes }
                && episodes.FirstOrDefault(e => e.EpisodeId == chosen.EpisodeId) is { Sha256: { } sha256, Seconds: { } seconds } episode
                && isStored(sha256)
                && Fits(timeLeft, seconds)
                && StartsOf(chosen, day).Started < MaxStartsPerDay
                && !HasFailedIn(earlier, chosen)
                && !EpisodeAiring.HasFailedTwice(airings, chosen.FeedId, chosen.EpisodeId))
            {
                candidates.Add(new EpisodeCandidate(show, episode, IsStored: true, EpisodeAiring.HasAired(airings, chosen.FeedId, chosen.EpisodeId)));
            }
        }

        return candidates;
    }

    /// <summary>
    /// Counts the starts of an episode on a broadcast day: those that the as-run log has, and those that are still to come. One is to come
    /// for each block that holds the episode and has not started it, and one for the repeat, until it begins, of a block that names the
    /// episode; fill and silence do not begin it, and a repeat that already holds the episode gives no second one. A block that is no repeat may take an episode with no start at all;
    /// fill, and a repeat block that chooses from the shows, one with fewer than <see cref="MaxStartsPerDay"/> starts in all; a repeat
    /// block that takes an episode of the block it repeats looks only at the starts that were made.
    /// </summary>
    /// <param name="episode">The episode.</param>
    /// <param name="day">The blocks of the broadcast day, or of the development run.</param>
    /// <returns>The starts that were made and the starts to come.</returns>
    public static (int Started, int ToCome) StartsOf(ChosenEpisode episode, IReadOnlyList<BlockEpisodes> day)
    {
        int started = 0;
        int toCome = 0;
        foreach (BlockEpisodes block in day)
        {
            int starts = block.Records.Count(r => r.Event == AsRunEvent.Started && r.Kind == EntryKind.Episode && r.FeedId == episode.FeedId && r.RefIds.Contains(episode.EpisodeId));
            bool hasBegun = block.Records.Any(r => r.IsProgrammeLevel || r.EntryIndex < RunningOrder.FillIndexBase);
            bool isRepeatToCome = !hasBegun && day.Any(b => b.Block.Id == block.Block.Repeats && b.Planned.Contains(episode));
            started += starts;
            if (starts == 0 && (block.Held.Contains(episode) || isRepeatToCome))
            {
                toCome++;
            }
        }

        return (started, toCome);
    }

    /// <summary>
    /// The time that a block has left for its next episode: its length without the fit allowance, which is kept free for its other parts,
    /// and without the episodes that it has taken, each with a gap before and after it.
    /// </summary>
    /// <param name="block">The block: its planned start and its end.</param>
    /// <param name="fitAllowance">The time kept free besides the episodes.</param>
    /// <param name="entryGap">The gap after each entry.</param>
    /// <param name="takenSeconds">The seconds of each episode taken, with those of its link when the length of the link is known.</param>
    /// <returns>The time left; negative when nothing is left.</returns>
    public static TimeSpan TimeLeft(Block block, TimeSpan fitAllowance, TimeSpan entryGap, IReadOnlyList<double> takenSeconds) =>
        block.End - block.PlannedStart - fitAllowance - TimeSpan.FromSeconds(takenSeconds.Sum()) - (takenSeconds.Count * 2 * entryGap);

    /// <summary>Whether an episode fits into the time that a block has left.</summary>
    /// <param name="timeLeft">The time left.</param>
    /// <param name="seconds">The seconds of the episode.</param>
    /// <returns>True when it fits, also when it takes all of the time.</returns>
    public static bool Fits(TimeSpan timeLeft, double seconds) => TimeSpan.FromSeconds(seconds) <= timeLeft;

    /// <summary>
    /// Orders the episodes for a programme that takes one of them, from the stores of the shows and the as-run log. The lasting shows
    /// take turns: the show with the oldest last airing first, a show that never aired before all others, a tie in list order; a failed
    /// play in a scheduled programme uses the turn as an airing does. The dated shows come after them in list order. A lasting show of
    /// which no run has played an episode is left out, unless the run names it; a run that names a show considers no other. Within a show
    /// the newest episode comes first (see <see cref="EffectiveTime.NewestFirst"/>). An episode may play when its age is within the age
    /// limit, if the show has one; when it has not aired in a scheduled programme, a check that a development run skips; when its play
    /// did not fail in two scheduled programmes; when its file is stored, or its enclosure has never been requested, so no URL is
    /// requested twice, and has a URL that may be requested, so an episode that can never be downloaded does not keep an older one from
    /// being chosen; when it fits before the hard out on its known seconds; and when the size that the feed states for a file still to be
    /// requested is within the limit. After all of these come the replays of a scheduled programme: the stored episodes of the lasting
    /// shows that aired and that fit, the one that aired longest ago first, of any age, without those that failed twice. A development
    /// run has the aired episodes in their places among the others.
    /// </summary>
    /// <param name="window">The programme: its id, which for a development run skips the aired check, its times and the show it names, if any.</param>
    /// <param name="shows">The shows in list order.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="playedFeedIds">The feeds of which any run has played an episode.</param>
    /// <param name="now">The current time, from which the age is counted.</param>
    /// <param name="fitAllowance">The time kept free between the start and the hard out besides the episode.</param>
    /// <param name="maxBytes">The largest size of an enclosure that may be requested.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The episodes in the order in which to try them, and each show that has none but replays, with its reason.</returns>
    public static (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) Choose(
        PrepareProgramme window,
        IReadOnlyList<ShowEpisodes> shows,
        IReadOnlyList<EpisodeAiring> airings,
        IReadOnlySet<string> playedFeedIds,
        DateTimeOffset now,
        TimeSpan fitAllowance,
        long maxBytes,
        Func<string, bool> isStored)
    {
        bool development = ProgrammeIds.IsDevelopment(window.ProgrammeId);
        List<EpisodeCandidate> candidates = [];
        List<(string FeedId, string Reason)> passedOver = [];

        // The sorts are stable, so equal turns, and the dated shows, which have none, keep the order of the list.
        foreach ((FeedDefinition show, IReadOnlyList<EpisodeRecord>? episodes) in shows
            .Where(s => window.FeedId is null || s.Show.Id == window.FeedId)
            .OrderBy(s => s.Show.Kind == ShowKind.Dated)
            .ThenBy(s => s.Show.Kind == ShowKind.Dated ? null : LastTurn(s.Show.Id)))
        {
            if (window.FeedId is null && show.Kind == ShowKind.Lasting && !playedFeedIds.Contains(show.Id))
            {
                passedOver.Add((show.Id, NotPlayedReason));
                continue;
            }

            if (episodes is null)
            {
                passedOver.Add((show.Id, StoreUnreadableReason));
                continue;
            }

            int before = candidates.Count;
            string? reason = null;
            foreach (EpisodeRecord episode in EffectiveTime.NewestFirst(episodes.Where(e => IsFree(show, e))))
            {
                bool stored = IsStored(episode);
                if ((stored ? episode.Seconds : episode.FeedSeconds) is { } seconds && !Fits(window, fitAllowance, seconds))
                {
                    reason ??= TooLongReason;
                }
                else if (!stored && episode.FeedBytes > maxBytes)
                {
                    reason ??= TooLargeReason;
                }
                else
                {
                    candidates.Add(new EpisodeCandidate(show, episode, stored, EpisodeAiring.HasAired(airings, show.Id, episode.EpisodeId)));
                }
            }

            if (candidates.Count == before)
            {
                passedOver.Add((show.Id, reason ?? NoEpisodeReason));
            }
        }

        if (!development)
        {
            candidates.AddRange(shows
                .Where(s => s.Show.Kind == ShowKind.Lasting)
                .SelectMany(s => s.Episodes ?? [], (s, episode) => (s.Show, Episode: episode, LastPlayedAt: LastPlay(s.Show.Id, episode.EpisodeId)))
                .Where(r => r.LastPlayedAt is not null
                    && !EpisodeAiring.HasFailedTwice(airings, r.Show.Id, r.Episode.EpisodeId)
                    && r.Episode.Seconds is { } seconds && Fits(window, fitAllowance, seconds)
                    && IsStored(r.Episode))
                .OrderBy(r => r.LastPlayedAt)
                .Select(r => new EpisodeCandidate(r.Show, r.Episode, IsStored: true, IsReplay: true)));
        }

        return (candidates, passedOver);

        // The later of the last airing and the last failed play; null, which sorts first, when there is neither.
        DateTimeOffset? LastTurn(string feedId) =>
            airings.Where(a => a.FeedId == feedId).SelectMany(a => new[] { a.LastPlayedAt, a.LastFailedAt }).Max();

        DateTimeOffset? LastPlay(string feedId, string episodeId) =>
            airings.FirstOrDefault(a => a.FeedId == feedId && a.EpisodeId == episodeId)?.LastPlayedAt;

        bool IsStored(EpisodeRecord episode) => episode.Sha256 is { } sha256 && isStored(sha256);

        // Whether nothing but its length or its size can keep the episode off the air.
        bool IsFree(FeedDefinition show, EpisodeRecord episode) =>
            (show.MaxItemAge is not { } maxAge || EffectiveTime.Of(episode.PublishedAt, episode.FetchedAt) >= now - maxAge)
            && (development || !EpisodeAiring.HasAired(airings, show.Id, episode.EpisodeId))
            && !EpisodeAiring.HasFailedTwice(airings, show.Id, episode.EpisodeId)
            && (IsStored(episode) || (episode.RequestedAt is null && MayBeRequested(show, episode)));
    }

    /// <summary>Whether an episode fits: the programme start plus the fit allowance plus its seconds is at most the hard out.</summary>
    /// <param name="window">The programme start and the hard out.</param>
    /// <param name="fitAllowance">The time kept free besides the episode.</param>
    /// <param name="seconds">The seconds of the episode.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(PrepareProgramme window, TimeSpan fitAllowance, double seconds) =>
        window.StartAt + fitAllowance + TimeSpan.FromSeconds(seconds) <= window.HardOutAt;

    /// <summary>Whether an episode failed to play in a block; one that was cut by a stop of the host, or left out, did not.</summary>
    private static bool HasFailedIn(BlockEpisodes block, ChosenEpisode episode) =>
        block.Records.Any(r => r.Reason == AsRunReason.PlayerFailed && r.FeedId == episode.FeedId && r.RefIds.Contains(episode.EpisodeId));

    private static bool MayBeRequested(FeedDefinition show, EpisodeRecord episode) =>
        show.FailedEnclosureCheck(Uri.TryCreate(episode.EnclosureUrl, UriKind.Absolute, out Uri? url) ? url : null) is null;
}
