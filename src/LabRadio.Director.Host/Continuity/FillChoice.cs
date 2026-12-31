// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Stories;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Continuity;

/// <summary>The time that a piece of fill is for.</summary>
/// <param name="Block">The block: its id gives the turn of the pairs, and the last one keeps the time of its sign-off free.</param>
/// <param name="TimeLeft">The time until the end of the block.</param>
/// <param name="LeadInDue">Whether the lead-in is due before the piece.</param>
/// <param name="IsLate">Whether the block is still in preparation after its start, so that a short piece lets it start soon.</param>
/// <param name="HasIdentPlayed">Whether the ident of the block has played; before it no synthetic voice airs.</param>
internal sealed record FillGap(Block Block, TimeSpan TimeLeft, bool LeadInDue, bool IsLate, bool HasIdentPlayed);

/// <summary>What fill is chosen from.</summary>
/// <param name="Shows">The configured shows with their episodes.</param>
/// <param name="Airings">The airings of the as-run log.</param>
/// <param name="PlayedFeedIds">The feeds of which any run, a development run included, has played an episode.</param>
/// <param name="Stories">The recorded stories that may play, in the order of their list.</param>
/// <param name="StoryStarts">The last start of each story in a scheduled block, by its id; one that never started is absent.</param>
/// <param name="Pairs">The pairs that may play: within the level, with a valid clip.</param>
/// <param name="PairAirings">The airing count per pair id in invariant decimal form.</param>
internal sealed record FillMaterial(
    IReadOnlyList<ShowEpisodes> Shows,
    IReadOnlyList<EpisodeAiring> Airings,
    IReadOnlySet<string> PlayedFeedIds,
    IReadOnlyList<StoryRecord> Stories,
    IReadOnlyDictionary<string, DateTimeOffset> StoryStarts,
    IReadOnlyList<PairRecord> Pairs,
    IReadOnlyDictionary<string, int> PairAirings)
{
    /// <summary>Reads what fill is chosen from as it is now.</summary>
    /// <param name="blockId">The id of the block that the fill is for.</param>
    /// <param name="feeds">The feed list, which gives the lasting shows.</param>
    /// <param name="episodes">The episode stores.</param>
    /// <param name="stories">The list of the recorded stories.</param>
    /// <param name="pool">The pool of sentence pairs.</param>
    /// <param name="asRun">The index of the as-run log.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The material; a show whose store cannot be read has no episodes.</returns>
    public static async Task<FillMaterial> ReadAsync(string blockId, FeedListSettings feeds, EpisodeStore episodes, StoryStore stories, PairPool pool, AsRunIndex asRun, CancellationToken cancellationToken)
    {
        List<ShowEpisodes> shows = [];
        foreach (FeedDefinition show in feeds.Feeds.Where(f => f.Kind == ShowKind.Lasting))
        {
            shows.Add(new ShowEpisodes(show, await episodes.TryReadAsync(show.Id, cancellationToken).ConfigureAwait(false)));
        }

        // As in the pairs of a block, only a development run counts the pairs that development runs have aired.
        return new FillMaterial(
            shows,
            asRun.EpisodeAirings(feeds.UnnamedEpisodeFeedId),
            asRun.PlayedFeedIds(feeds.UnnamedEpisodeFeedId),
            stories.Read(),
            asRun.StoryStarts().ToDictionary(s => s.Key, s => s.Value.Max(), StringComparer.Ordinal),
            pool.Read().Candidates,
            asRun.PairAirings(scheduledOnly: !ProgrammeIds.IsDevelopment(blockId)));
    }
}

/// <summary>
/// Chooses one piece of fill: recorded material that closes a gap of the broadcast. It is the first of these that fits: a stored episode of a
/// lasting show that has played before, the one that aired longest ago first and one that has not aired only after all of those; then a
/// recorded story, one that has not aired first and then the one that aired longest ago; then sentence pairs, as many as fit, those with
/// the fewest airings first. While a block is late the pairs come first, then the short stories. A piece has its link when that has a
/// recording. Before the ident has played a piece is an episode or a story without its link or one Japanese clip. The choice reads no store,
/// no log and no clock, and it changes nothing.
/// </summary>
/// <param name="director">The director settings: the lead-in and the play margin.</param>
/// <param name="programme">The programme settings: the gaps.</param>
/// <param name="playout">The playout settings: the gains and the gap after which a lead-in is due.</param>
/// <param name="isIntact">Whether the episode file of a SHA-256 is there and undamaged. It is asked only for an episode that would else be taken.</param>
/// <param name="findRecording">Finds the recording of a link, of the sign-off or of an English sentence; null when there is none.</param>
internal sealed class FillChoice(
    IOptions<DirectorSettings> director,
    IOptions<ProgrammeSettings> programme,
    IOptions<PlayoutSettings> playout,
    Func<string, CancellationToken, Task<bool>> isIntact,
    Func<string, CancellationToken, Task<PhraseEntry?>> findRecording)
{
    /// <summary>The longest story that bridges a late block (policy value).</summary>
    private static readonly TimeSpan s_maxBridge = TimeSpan.FromMinutes(5);

    /// <summary>Reports the pairs, the episodes and the stories of a piece that is taken, as work of the persona that supplies them.</summary>
    /// <param name="piece">The entries of the piece.</param>
    /// <param name="reports">The reports of the work for the block.</param>
    public static void ReportSupply(IReadOnlyList<RunningOrderEntry> piece, NewsroomReports reports)
    {
        using PersonaWork recordings = reports.Begin(PersonaId.Recordings);
        recordings.Add(piece.Count(e => e.Kind is EntryKind.PairJapanese or EntryKind.Episode or EntryKind.Story));
        recordings.Done();
    }

    /// <summary>Chooses the next piece.</summary>
    /// <param name="gap">The time to fill.</param>
    /// <param name="material">What there is to choose from.</param>
    /// <param name="held">What the blocks hold, and the starts of the day.</param>
    /// <param name="own">What the block of the gap holds itself, when <paramref name="held"/> does not have it.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The entries of one unit, numbered from 0; null when nothing fits.</returns>
    public async Task<IReadOnlyList<RunningOrderEntry>?> ChooseAsync(FillGap gap, FillMaterial material, HeldChoices held, Choices own, CancellationToken cancellationToken)
    {
        // The sign-off airs only with a recording.
        RunningOrderEntry[] after = gap.Block.Last && await findRecording(RunningOrderExecutor.SignOff, cancellationToken).ConfigureAwait(false) is { } signOff
            ? [new RunningOrderEntry(0, 0, EntryKind.SignOff, signOff.Id, signOff.Seconds, 0, 0, RunningOrderExecutor.SignOff, null, [])]
            : [];

        return gap.IsLate
            ? await PairsAsync().ConfigureAwait(false) ?? await StoryAsync(s_maxBridge).ConfigureAwait(false)
                ?? await EpisodeAsync().ConfigureAwait(false) ?? await StoryAsync(TimeSpan.MaxValue).ConfigureAwait(false)
            : await EpisodeAsync().ConfigureAwait(false) ?? await StoryAsync(TimeSpan.MaxValue).ConfigureAwait(false) ?? await PairsAsync().ConfigureAwait(false);

        async Task<IReadOnlyList<RunningOrderEntry>?> EpisodeAsync()
        {
            foreach ((FeedDefinition show, EpisodeRecord episode, DateTimeOffset? lastPlayedAt) in material.Shows
                .Where(s => s.Show.Kind == ShowKind.Lasting && material.PlayedFeedIds.Contains(s.Show.Id))
                .SelectMany(s => (s.Episodes ?? []).Where(e => e is { Sha256: not null, Seconds: not null }), (s, episode) => (s.Show, Episode: episode, LastPlayedAt: LastPlay(s.Show.Id, episode.EpisodeId)))
                .Where(e => MayPlay(new ChosenEpisode(e.Show.Id, e.Episode.EpisodeId)))
                .OrderBy(e => e.LastPlayedAt is null)
                .ThenBy(e => e.LastPlayedAt)
                .ThenByDescending(e => EffectiveTime.Of(e.Episode.PublishedAt, e.Episode.FetchedAt)))
            {
                SegmentEntry entry = new(
                    EntryKind.Episode,
                    episode.Sha256!,
                    episode.Seconds!.Value,
                    PodcastCandidateExecutor.TextOf(show, episode),
                    show.Credit,
                    [episode.EpisodeId],
                    show.PublisherLink!.OriginalString,
                    show.Id,
                    Replay: lastPlayedAt is not null);
                double showGainDb = show.Gain ?? 0;

                // First without the link, because the look for its recording reads a file.
                if (Fitting([entry], showGainDb) is not null
                    && Fitting([.. await LinkAsync(RunningOrderExecutor.PodcastLink(show.ShowTitle!, show.Publisher!)).ConfigureAwait(false), entry], showGainDb) is { } piece
                    && await isIntact(entry.AudioKey, cancellationToken).ConfigureAwait(false))
                {
                    return piece;
                }
            }

            return null;
        }

        bool MayPlay(ChosenEpisode episode)
        {
            (int started, int toCome) = EpisodeChoice.StartsOf(episode, held.Day);
            return started + toCome < EpisodeChoice.MaxStartsPerDay
                && !held.Episodes.Any(h => h.Episode == episode)
                && !own.Episodes.Contains(episode)
                && !EpisodeAiring.HasFailedTwice(material.Airings, episode.FeedId, episode.EpisodeId);
        }

        DateTimeOffset? LastPlay(string feedId, string episodeId) =>
            material.Airings.FirstOrDefault(a => a.FeedId == feedId && a.EpisodeId == episodeId)?.LastPlayedAt;

        async Task<IReadOnlyList<RunningOrderEntry>?> StoryAsync(TimeSpan longest)
        {
            // A story that never started sorts before every start; those keep the order of the list.
            foreach (StoryRecord story in material.Stories
                .Where(s => s.Seconds <= longest.TotalSeconds && MayStart(s.Id))
                .OrderBy(s => material.StoryStarts.GetValueOrDefault(s.Id)))
            {
                SegmentEntry entry = new(EntryKind.Story, story.AudioKey, story.Seconds, story.Title, story.Credit, [story.Id], story.Source);

                // First without the link, as for an episode.
                if (Fitting([entry], showGainDb: 0) is not null
                    && Fitting([.. await LinkAsync(RunningOrderExecutor.StoryLink(story.TitleEn)).ConfigureAwait(false), entry], showGainDb: 0) is { } piece)
                {
                    return piece;
                }
            }

            return null;
        }

        // A block that holds a story can still start it, so its starts to come need no count.
        bool MayStart(string storyId) =>
            !held.Stories.Contains(storyId)
            && !own.Stories.Contains(storyId)
            && held.Day.Sum(b => b.Records.Count(r => r.Event == AsRunEvent.Started && r.Kind == EntryKind.Story && r.RefIds.Contains(storyId))) < EpisodeChoice.MaxStartsPerDay;

        async Task<IReadOnlyList<RunningOrderEntry>?> PairsAsync()
        {
            PairRecord[] free =
            [
                .. PairSelection.Ranked(
                    gap.Block.Id,
                    [.. material.Pairs.Where(p => !held.Pairs.Contains(PairRecord.RefId(p.PairId)) && !own.Pairs.Contains(PairRecord.RefId(p.PairId)))],
                    material.PairAirings),
            ];
            for (int count = gap.HasIdentPlayed ? Math.Min(free.Length, PairSelection.MaxPairs) : 1; count > 1; count--)
            {
                if (await PairPieceAsync(PairSelection.InAirOrder(free.Take(count))).ConfigureAwait(false) is { } piece)
                {
                    return piece;
                }
            }

            foreach (PairRecord pair in free)
            {
                if (await PairPieceAsync([pair]).ConfigureAwait(false) is { } piece)
                {
                    return piece;
                }
            }

            return null;
        }

        // The Japanese clips alone before the ident has played, and when an English sentence has no recording.
        async Task<IReadOnlyList<RunningOrderEntry>?> PairPieceAsync(IReadOnlyList<PairRecord> pairs)
        {
            IReadOnlyList<SegmentEntry> link = await LinkAsync(RunningOrderExecutor.PairsLink(pairs.Count)).ConfigureAwait(false);
            IReadOnlyList<RunningOrderEntry>? clips = Fitting([.. link, .. pairs.Select(PairsExecutor.Japanese)], showGainDb: 0);
            if (clips is null || !gap.HasIdentPlayed)
            {
                return clips;
            }

            List<SegmentEntry> both = [.. link];
            foreach (PairRecord pair in pairs)
            {
                if (await findRecording(pair.En, cancellationToken).ConfigureAwait(false) is not { } english)
                {
                    return clips;
                }

                both.Add(PairsExecutor.Japanese(pair));
                both.Add(PairsExecutor.English(pair, english));
            }

            return Fitting(both, showGainDb: 0);
        }

        // The link of a piece; none before the ident has played, and none without a recording.
        async Task<IReadOnlyList<SegmentEntry>> LinkAsync(string text) =>
            gap.HasIdentPlayed && await findRecording(text, cancellationToken).ConfigureAwait(false) is { } link
                ? [new SegmentEntry(EntryKind.Link, link.Id, link.Seconds, text, null, [])]
                : [];

        // The entries as one unit, the last one with a gap because something follows it; null when they do not fit.
        IReadOnlyList<RunningOrderEntry>? Fitting(IReadOnlyList<SegmentEntry> entries, double showGainDb)
        {
            RunningOrderEntry[] unit =
            [
                .. entries.Select((e, index) => new RunningOrderEntry(
                    index,
                    0,
                    e.Kind,
                    e.AudioKey,
                    e.Seconds,
                    (index == entries.Count - 1 ? programme.Value.EntryGap : programme.Value.GapBetween(e.Kind, entries[index + 1].Kind)).TotalSeconds,
                    playout.Value.GainOf(e.Kind, showGainDb),
                    e.DisplayText,
                    e.Credit,
                    e.RefIds,
                    e.PublisherLink,
                    e.FeedId,
                    e.Replay,
                    Fill: true)),
            ];
            return UnitFit.Length([.. unit, .. after], gap.LeadInDue, director.Value.LeadIn, director.Value.Margin, playout.Value.IdleGapLimit) <= gap.TimeLeft
                ? unit
                : null;
        }
    }
}
