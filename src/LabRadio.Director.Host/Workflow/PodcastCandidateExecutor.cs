// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The podcast candidate: it removes the files of dated shows that are done, orders the episodes of all shows (see
/// <see cref="EpisodeChoice"/>) and takes the first one that it can make ready, under <c>Programme:PodcastBudget</c>: an intact stored file, or
/// an enclosure that it downloads and measures. After a failed or refused download, a file that cannot be read, or one whose measured
/// seconds do not fit before the hard out, it takes the next one; a downloaded file that does not fit is kept for a later programme. One
/// programme makes at most two downloads, its earlier runs included; then only stored episodes count. A download counts when its request
/// time was written: an episode of a held or stopped host, one whose path robots.txt disallows, or one that a feed read dropped meanwhile,
/// is no download, and a host that takes no request now is not asked again in the run. Before each download the archive makes room for an
/// episode of the size limit; when it cannot, the run sends no request. With no meter available it sends no request either. A result of
/// any kind and status only starts it. It ends with exactly one <see cref="SegmentResult"/>, ready with one episode entry that names its
/// show, or omitted with the reason of the last episode tried; only a cancelled run token propagates. It makes no <c>speak</c> call. It
/// logs each show passed over with its reason, each episode tried, each fit check with its numbers, the source of the seconds and the
/// verdict, the measured seconds against the feed's, and the episode that is to air.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="store">The episode store.</param>
/// <param name="archive">The archive of episode files: the room for a download.</param>
/// <param name="download">The enclosure download, which also measures and stores the file.</param>
/// <param name="meter">The meter of a downloaded file, without which no request is sent.</param>
/// <param name="asRun">The as-run log: the airings and the shows that have played.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="feeds">The feed list: the shows.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="podcast">The podcast settings: the fit allowance and the size cap.</param>
/// <param name="time">The clock of the podcast budget and of the episode age.</param>
/// <param name="logger">The logger.</param>
internal sealed class PodcastCandidateExecutor(
    string id,
    EpisodeStore store,
    EpisodeArchive archive,
    EnclosureDownload download,
    IEpisodeMeter meter,
    AsRunReader asRun,
    NewsroomStatus newsroom,
    IOptions<FeedListSettings> feeds,
    IOptions<ProgrammeSettings> programme,
    IOptions<PodcastSettings> podcast,
    TimeProvider time,
    ILogger<PodcastCandidateExecutor> logger) : Executor<SegmentResult, SegmentResult>(id)
{
    private const string FeedSecondsSource = "feed";
    private const string MeasuredSecondsSource = "measured";

    /// <summary>The logged kind of an episode that has not aired in a scheduled programme.</summary>
    private const string NewKind = "new";

    /// <summary>The logged kind of an episode that has aired in a scheduled programme.</summary>
    private const string ReplayKind = "replay";

    /// <summary>The most downloads of one programme.</summary>
    private const int MaxDownloads = 2;

    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly TimeSpan _fitAllowance = podcast.Value.FitAllowance;
    private readonly FeedDefinition[] _shows = [.. feeds.Value.Feeds.Where(f => f.Role == FeedRole.Podcast)];

    /// <inheritdoc/>
    public override async ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource budget = new(this._programme.PodcastBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        SegmentResult result;
        try
        {
            // Read before any awaited call: executors of one superstep share a state store without a lock.
            PrepareProgramme window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            result = await this.PrepareAsync(window, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            logger.LogWarning("{Key} expired.", ProgrammeSettings.PodcastBudgetKey);
            result = Omitted(SegmentReason.BudgetExhausted);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Podcast candidate failed ({Failure}).", ex.GetType().Name);
            result = Omitted(SegmentReason.ExecutorFailed);
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Podcast segment {Status} ({Reason}).", result.Status, result.Reason?.ToString() ?? "none");
        }

        return result;
    }

    private static SegmentResult Omitted(SegmentReason reason) => new(SegmentKind.Podcast, SegmentStatus.Omitted, reason, []);

    private static SegmentResult Ready(FeedDefinition show, EpisodeRecord episode, string sha256, double seconds, bool isReplay) =>
        new(SegmentKind.Podcast, SegmentStatus.Ready, null, [new SegmentEntry(EntryKind.Episode, sha256, seconds, show.ShowTitle + ": " + episode.Title, episode.Credit, [episode.EpisodeId], episode.PublisherLink, FeedId: show.Id, Replay: isReplay)]);

    /// <summary>
    /// Removes the dated files that are done, orders the episodes of the shows and takes the first one whose file is or can be made ready.
    /// </summary>
    private async Task<SegmentResult> PrepareAsync(PrepareProgramme window, CancellationToken cancellationToken)
    {
        // Open from the tidying of the archive until there is an episode or none, so that whatever ends the segment in between shows as a
        // failure. The removals and the downloads are not the work of the choice, and one that fails does not make the choice fail.
        using PersonaWork choice = newsroom.Begin(PersonaId.PodcastChoice);
        await archive.RemoveDatedAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<AsRunEntry> records = asRun.Records();
        string? unnamedFeedId = feeds.Value.UnnamedEpisodeFeedId;
        IReadOnlyList<EpisodeAiring> airings = AsRunReader.EpisodeAirings(records, unnamedFeedId);
        List<ShowEpisodes> shows = [];
        foreach (FeedDefinition show in this._shows)
        {
            shows.Add(new ShowEpisodes(show, await store.TryReadAsync(show.Id, cancellationToken).ConfigureAwait(false)));
        }

        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = EpisodeChoice.Choose(
            window,
            shows,
            airings,
            AsRunReader.PlayedFeedIds(records, unnamedFeedId),
            time.GetUtcNow(),
            this._fitAllowance,
            podcast.Value.MaxEnclosureBytes,
            store.IsStored);
        foreach ((string feedId, string reason) in passedOver)
        {
            this.LogPassedOver(feedId, reason);
        }

        SegmentResult result = await this.WalkAsync(window, candidates, EarlierDownloads(), cancellationToken).ConfigureAwait(false);
        choice.Add(result.Entries.Count);
        choice.Done();

        // The other shows with a candidate before the episode that plays had episodes to try and none came through.
        SegmentEntry? played = result.Entries.SingleOrDefault();
        foreach (string feedId in candidates
            .TakeWhile(c => c.Show.Id != played?.FeedId || c.Episode.EpisodeId != played.RefIds[0])
            .Select(c => c.Show.Id)
            .Where(id => id != played?.FeedId)
            .Distinct(StringComparer.Ordinal))
        {
            this.LogPassedOver(feedId, EpisodeChoice.NoEpisodeReason);
        }

        return result;

        // The downloads of earlier runs of a scheduled programme; a development run counts only its own.
        int EarlierDownloads() => ProgrammeIds.IsDevelopment(window.ProgrammeId)
            ? 0
            : shows.SelectMany(s => s.Episodes ?? []).Count(e => e.RequestedAt >= window.StartAt - this._programme.PreparationLead);
    }

    /// <summary>Takes the first candidate that has an intact stored file, or that a download within the limit makes ready.</summary>
    private async Task<SegmentResult> WalkAsync(PrepareProgramme window, IReadOnlyList<EpisodeCandidate> candidates, int downloads, CancellationToken cancellationToken)
    {
        HashSet<string> refusedHosts = new(StringComparer.Ordinal);
        SegmentReason reason = SegmentReason.NoEpisode;

        // The walk ends at the first stored episode with an intact file, so that file must outlive the room made for the downloads before it.
        string? fallbackSha256 = null;
        using PersonaWork? check = candidates.Any(c => c.IsStored) ? newsroom.Begin(PersonaId.Recordings) : null;
        foreach (EpisodeCandidate stored in candidates.Where(c => c.IsStored))
        {
            if (await store.IsIntactAsync(stored.Episode.Sha256!, cancellationToken).ConfigureAwait(false))
            {
                fallbackSha256 = stored.Episode.Sha256;
                break;
            }

            check?.Fault();
            logger.LogWarning("Episode file damaged: feed {FeedId}, episode {EpisodeId}.", stored.Show.Id, stored.Episode.EpisodeId);
        }

        check?.Done();

        bool hasRoom = true;
        bool isMissingMeterReported = false;
        foreach ((FeedDefinition show, EpisodeRecord candidate, bool isStored, bool isReplay) in candidates)
        {
            EpisodeRecord episode = candidate;
            if (isStored && episode.Sha256 != fallbackSha256)
            {
                reason = SegmentReason.EpisodeUnreadable;
                continue;
            }

            if (isStored)
            {
                this.LogTried(episode);
                double seconds = episode.Seconds!.Value;
                _ = this.Fits(window, seconds, MeasuredSecondsSource);
                this.LogToAir(show.Id, episode, isReplay, "stored");
                using PersonaWork taken = newsroom.Begin(PersonaId.Recordings);
                taken.Add(1);
                taken.Done();
                return Ready(show, episode, episode.Sha256!, seconds, isReplay);
            }

            if (!hasRoom || downloads >= MaxDownloads || refusedHosts.Contains(new Uri(episode.EnclosureUrl).Host))
            {
                continue;
            }

            if (!meter.IsAvailable)
            {
                if (!isMissingMeterReported)
                {
                    // No download starts then, so no download reports the failure. One report is enough for all episodes of the run.
                    newsroom.Fail(PersonaId.Recordings);
                    isMissingMeterReported = true;
                }

                reason = SegmentReason.EpisodeUnreadable;
                continue;
            }

            hasRoom = await archive.MakeRoomAsync(podcast.Value.MaxEnclosureBytes, fallbackSha256, cancellationToken).ConfigureAwait(false);
            if (!hasRoom)
            {
                continue;
            }

            this.LogTried(episode);
            if (episode.FeedSeconds is { } feedSeconds)
            {
                _ = this.Fits(window, feedSeconds, FeedSecondsSource);
            }

            EnclosureOutcome downloaded = await download.DownloadAsync(show, episode, cancellationToken).ConfigureAwait(false);
            EpisodeRecord? now = null;
            while (!downloaded.IsComplete
                && (now = await this.ReadEpisodeAsync(show.Id, episode.EpisodeId, cancellationToken).ConfigureAwait(false)) is { RequestedAt: null }
                && now.EnclosureUrl != episode.EnclosureUrl)
            {
                // A feed read changed the URL before the request, so nothing was sent.
                episode = now;
                downloaded = await download.DownloadAsync(show, episode, cancellationToken).ConfigureAwait(false);
            }

            if (!downloaded.IsComplete)
            {
                if (now is { RequestedAt: not null })
                {
                    downloads++;
                }
                else if (downloaded.IsHostRefused)
                {
                    refusedHosts.Add(new Uri(episode.EnclosureUrl).Host);
                }

                reason = downloaded.Failure.Value;
                continue;
            }

            downloads++;
            if (await download.StoreAsync(show.Id, episode, downloaded.Part.Value, cancellationToken).ConfigureAwait(false) is not { } measured)
            {
                reason = SegmentReason.EpisodeUnreadable;
            }
            else if (!this.Fits(window, measured, MeasuredSecondsSource))
            {
                reason = SegmentReason.EpisodeTooLong;
            }
            else
            {
                this.LogToAir(show.Id, episode, isReplay, "not stored");
                return Ready(show, episode, downloaded.Part.Value.Sha256, measured, isReplay);
            }
        }

        return Omitted(reason);
    }

    /// <summary>The record of an episode as it is now; null when the store no longer holds it.</summary>
    private async Task<EpisodeRecord?> ReadEpisodeAsync(string feedId, string episodeId, CancellationToken cancellationToken) =>
        (await store.ReadAsync(feedId, cancellationToken).ConfigureAwait(false))?.FirstOrDefault(e => e.EpisodeId == episodeId);

    private void LogPassedOver(string feedId, string reason)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Show passed over: feed {FeedId}, {Reason}.", feedId, reason);
        }
    }

    private void LogTried(EpisodeRecord episode)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Podcast episode tried: {EpisodeId}.", episode.EpisodeId);
        }
    }

    private void LogToAir(string feedId, EpisodeRecord episode, bool isReplay, string stored)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Episode to air: feed {FeedId}, episode {EpisodeId}, {Kind}, {Stored}.", feedId, episode.EpisodeId, isReplay ? ReplayKind : NewKind, stored);
        }
    }

    /// <summary>
    /// Whether the episode fits: the programme start plus the fit allowance plus its seconds is at most the hard out. Logs the numbers,
    /// the source of the seconds and the verdict.
    /// </summary>
    private bool Fits(PrepareProgramme window, double seconds, string source)
    {
        bool fits = EpisodeChoice.Fits(window, this._fitAllowance, seconds);
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Podcast fit: start {StartAt:O} + allowance {Allowance} + {Seconds} s ({Source}) against hard out {HardOutAt:O}: {Verdict}.",
                window.StartAt,
                this._fitAllowance,
                seconds,
                source,
                window.HardOutAt,
                fits ? "fits" : "too long");
        }

        return fits;
    }
}
