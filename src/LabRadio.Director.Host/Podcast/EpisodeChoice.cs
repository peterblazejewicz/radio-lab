// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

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

/// <summary>
/// Orders the episodes that a programme may play, from the stores of the shows and the as-run log. The lasting shows take turns: the
/// show with the oldest last airing first, a show that never aired before all others, a tie in list order; a failed play in a scheduled
/// programme uses the turn as an airing does. The dated shows come after them in list order. A lasting show of which no run has played an
/// episode is left out, unless the run names it; a run that names a show considers no other. Within a show the newest episode comes
/// first (see <see cref="EffectiveTime.NewestFirst"/>). An episode may play when its age is within the age limit, if the show has one;
/// when it has not aired in a scheduled programme, a check that a development run skips; when its play did not fail in two scheduled
/// programmes; when its file is stored, or its enclosure has never been requested, so no URL is requested twice, and has a URL that may be
/// requested, so an episode that can never be downloaded does not keep an older one from being chosen; when it fits before the hard out on its
/// known seconds; and when the size that the feed states for a file still to be requested is within the limit. After all of these come the
/// replays of a scheduled programme: the stored episodes of the lasting shows that aired and that fit, the one that aired longest ago first,
/// of any age, without those that failed twice. A development run has the aired episodes in their places among the others.
/// </summary>
internal static class EpisodeChoice
{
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

    /// <summary>Orders the episodes that a programme may play.</summary>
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

        static bool MayBeRequested(FeedDefinition show, EpisodeRecord episode) =>
            show.FailedEnclosureCheck(Uri.TryCreate(episode.EnclosureUrl, UriKind.Absolute, out Uri? url) ? url : null) is null;
    }

    /// <summary>Whether an episode fits: the programme start plus the fit allowance plus its seconds is at most the hard out.</summary>
    /// <param name="window">The programme start and the hard out.</param>
    /// <param name="fitAllowance">The time kept free besides the episode.</param>
    /// <param name="seconds">The seconds of the episode.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(PrepareProgramme window, TimeSpan fitAllowance, double seconds) =>
        window.StartAt + fitAllowance + TimeSpan.FromSeconds(seconds) <= window.HardOutAt;
}
