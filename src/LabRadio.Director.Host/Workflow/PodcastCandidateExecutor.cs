// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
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
/// The podcast candidate: it removes the files of dated shows that are done, then takes episodes for the block one after another, until none
/// fits into the time left or <c>Programme:PodcastBudget</c> ends. The order is that of <see cref="EpisodeChoice"/>. When the block has news
/// and the news result is omitted, one bulletin of a dated show takes the place of the news: it comes before all other episodes, and its
/// download and its time count as those of any other. A repeat takes the episodes that the running order of its block names, stored ones only;
/// when none of them can play, or there is no running order, it chooses from the shows of that block. Each episode is written to the choice
/// file of the block before anything is done with it, with its download when it needs one, so that no other block takes it and a restart counts
/// the download. The file check, the request and the measuring come after that, so another preparation can choose meanwhile. After a failed or
/// refused download, a file that cannot be read, or one whose measured seconds do not fit, the episode is free again and the next one has its
/// turn; a downloaded file that does not fit is kept for a later programme. One preparation makes at most two downloads, its earlier starts
/// included; then only stored episodes count. A download counts when its request time was written: an episode of a held or stopped host, one
/// whose path robots.txt disallows, or one that a feed read dropped meanwhile, is no download, and a host that takes no request now is not
/// asked again in the run. Before each download the archive makes room for an episode of the size limit; when it cannot, the run sends no
/// request. With no meter available it sends no request either. Preparations download one after the other: a run that waits for another one as
/// long as a download may take sends no request any more. The news result starts it, and only its status counts. It ends with exactly one
/// <see cref="SegmentResult"/>, ready with one entry for each episode in the order of air, each with its show, or omitted with the reason of
/// the last episode tried. When the budget or an unexpected failure cuts it, the episodes that are ready air and the one that is not is free
/// again; only a cancelled run token propagates, and then the choices stay for the next start. It makes no <c>speak</c> call. It logs each show
/// that gave no episode with its reason, each episode tried, each fit check with its numbers, the source of the seconds and the verdict, the
/// measured seconds against the feed's, and each episode that is to air.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="store">The episode store.</param>
/// <param name="archive">The archive of episode files: the room for a download.</param>
/// <param name="download">The enclosure download, which also measures and stores the file.</param>
/// <param name="meter">The meter of a downloaded file, without which no request is sent.</param>
/// <param name="asRun">The as-run log: the airings and the shows that have played.</param>
/// <param name="reservations">The episodes that the blocks hold, and the choice file of the block.</param>
/// <param name="phrases">The recordings of the links, which take time of the block.</param>
/// <param name="locks">The locks that every run shares: one episode download at a time.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="feeds">The feed list: the shows.</param>
/// <param name="programme">The programme settings: the podcast budget and the gap after each entry.</param>
/// <param name="podcast">The podcast settings: the fit allowance and the size cap.</param>
/// <param name="time">The clock of the podcast budget and of the episode age.</param>
/// <param name="logger">The logger.</param>
internal sealed class PodcastCandidateExecutor(
    string id,
    EpisodeStore store,
    EpisodeArchive archive,
    EnclosureDownload download,
    IEpisodeMeter meter,
    AsRunIndex asRun,
    Reservations reservations,
    PhraseIndex phrases,
    CallLocks locks,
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
    internal const string NewKind = "new";

    /// <summary>The logged kind of an episode that has aired in a scheduled programme.</summary>
    internal const string ReplayKind = "replay";

    /// <summary>The most downloads of one preparation.</summary>
    private const int MaxDownloads = 2;

    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly FeedDefinition[] _shows = [.. feeds.Value.Feeds.Where(f => f.Role == FeedRole.Podcast)];

    /// <inheritdoc/>
    public override async ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource budget = new(this._programme.PodcastBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        Progress? progress = null;
        SegmentReason? cut = null;
        try
        {
            // Read before any awaited call: executors of one superstep share a state store without a lock.
            PrepareProgramme window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            progress = new Progress(window, newsroom.For(window.ProgrammeId)) { NeedsBulletin = window.Block.News && message.Status == SegmentStatus.Omitted };
            await this.PrepareAsync(progress, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            logger.LogWarning("{Key} expired.", ProgrammeSettings.PodcastBudgetKey);
            cut = SegmentReason.BudgetExhausted;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Podcast candidate failed ({Failure}).", ex.GetType().Name);
            cut = SegmentReason.ExecutorFailed;
        }

        if (cut is not null && progress is not null)
        {
            await this.FreeNotReadyAsync(progress, cancellationToken).ConfigureAwait(false);
        }

        SegmentResult result = progress is { Ready.Count: > 0 }
            ? new SegmentResult(SegmentKind.Podcast, SegmentStatus.Ready, null, progress.Ready)
            : new SegmentResult(SegmentKind.Podcast, SegmentStatus.Omitted, cut ?? progress!.Reason, []);
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Podcast segment {Status} ({Reason}).", result.Status, result.Reason?.ToString() ?? "none");
        }

        return result;
    }

    private static ChosenEpisode ChosenOf(EpisodeCandidate candidate) => new(candidate.Show.Id, candidate.Episode.EpisodeId);

    /// <summary>Removes the dated files that are done, then takes episodes until there is none that may be tried.</summary>
    private async Task PrepareAsync(Progress progress, CancellationToken cancellationToken)
    {
        // Open from the tidying of the archive until the last episode, so that whatever ends the segment in between shows as a failure. The
        // removals and the downloads are not the work of the choice, and one that fails does not make the choice fail.
        using PersonaWork choice = progress.Newsroom.Begin(PersonaId.PodcastChoice);
        await archive.RemoveDatedAsync(progress.Newsroom, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            TimeSpan timeLeft = EpisodeChoice.TimeLeft(progress.Window.Block, podcast.Value.FitAllowance, this._programme.EntryGap, progress.TakenSeconds);
            IReadOnlyList<EpisodeCandidate> open = await this.ChooseNextAsync(progress, timeLeft, cancellationToken).ConfigureAwait(false);
            if (open.Count == 0)
            {
                choice.Done();
                return;
            }

            if (await this.MakeReadyAsync(progress, open, timeLeft, cancellationToken).ConfigureAwait(false))
            {
                choice.Add(1);
            }
            else
            {
                progress.Failed.Add(ChosenOf(open[0]));
            }
        }
    }

    /// <summary>
    /// Chooses the next episode of the block and writes it to the choice file after those that are ready, with its download when it needs
    /// one. An episode that the block chose before and did not get ready is free from then on.
    /// </summary>
    /// <returns>The episodes that the block may try, the chosen one first; empty when it has chosen none.</returns>
    private async Task<IReadOnlyList<EpisodeCandidate>> ChooseNextAsync(Progress progress, TimeSpan timeLeft, CancellationToken cancellationToken)
    {
        Block block = progress.Window.Block;
        List<ShowEpisodes> stores = [];
        foreach (FeedDefinition show in this._shows)
        {
            stores.Add(new ShowEpisodes(show, await store.TryReadAsync(show.Id, cancellationToken).ConfigureAwait(false)));
        }

        IReadOnlyList<EpisodeCandidate> candidates = [];
        IReadOnlyList<(string FeedId, string Reason)> passedOver = [];
        EpisodeCandidate[] open = await reservations.ChooseAsync(block, (held, own) => Task.FromResult(Choose(held, own)), cancellationToken).ConfigureAwait(false);
        foreach ((string feedId, string reason) in passedOver)
        {
            this.LogPassedOver(progress, feedId, reason);
        }

        if (open.Length == 0)
        {
            // The other shows with a candidate had episodes to try and none came through.
            foreach (EpisodeCandidate candidate in candidates)
            {
                this.LogPassedOver(progress, candidate.Show.Id, EpisodeChoice.NoEpisodeReason);
            }
        }

        return open;

        (Choices Own, EpisodeCandidate[] Open) Choose(HeldChoices held, Choices own)
        {
            int downloads = progress.Downloads ??= own.Downloads;
            IReadOnlyList<ChosenEpisode> taken = progress.Taken;
            string? unnamedFeedId = feeds.Value.UnnamedEpisodeFeedId;
            IReadOnlyList<EpisodeAiring> airings = asRun.EpisodeAirings(unnamedFeedId);
            ChosenEpisode[] heldByOthers = [.. held.Episodes.Select(h => h.Episode)];
            DateTimeOffset now = time.GetUtcNow();
            (candidates, passedOver, progress.IsFromShows) = EpisodeChoice.Next(
                block,
                progress.Window.FeedId,
                stores,
                airings,
                asRun.PlayedFeedIds(unnamedFeedId),
                heldByOthers,
                taken,
                held.Day,
                now,
                timeLeft,
                podcast.Value.MaxEnclosureBytes,
                store.IsStored,
                MayTry,
                progress.IsFromShows);
            if (progress.NeedsBulletin)
            {
                (IReadOnlyList<EpisodeCandidate> bulletins, IReadOnlyList<(string FeedId, string Reason)> withoutBulletin) = EpisodeChoice.Bulletins(
                    block,
                    progress.Window.FeedId,
                    stores,
                    airings,
                    heldByOthers,
                    held.Day,
                    now,
                    timeLeft,
                    podcast.Value.MaxEnclosureBytes,
                    store.IsStored);
                candidates = [.. bulletins, .. candidates];
                passedOver = [.. passedOver, .. withoutBulletin];
            }

            EpisodeCandidate[] tryable = [.. candidates.Where(MayTry)];
            return (
                own with
                {
                    Episodes = [.. taken, .. tryable.Take(1).Select(ChosenOf)],
                    Downloads = tryable is [{ IsStored: false }, ..] ? downloads + 1 : downloads,
                },
                tryable);

            bool MayTry(EpisodeCandidate candidate) =>
                !progress.Failed.Contains(ChosenOf(candidate))
                && (candidate.IsStored
                    || (progress.MayDownload && downloads < MaxDownloads && !progress.RefusedHosts.Contains(new Uri(candidate.Episode.EnclosureUrl).Host)));
        }
    }

    /// <summary>Makes the chosen episode ready: its stored file is intact, or a download brings a file that fits.</summary>
    /// <param name="progress">The state of the run, which gets the ready episode, or the reason why it is not ready.</param>
    /// <param name="open">The episodes that the block may try, the chosen one first.</param>
    /// <param name="timeLeft">The time that the block has for the episode.</param>
    /// <param name="cancellationToken">The token of the step.</param>
    /// <returns>True when the episode is ready.</returns>
    private async Task<bool> MakeReadyAsync(Progress progress, IReadOnlyList<EpisodeCandidate> open, TimeSpan timeLeft, CancellationToken cancellationToken)
    {
        (FeedDefinition show, EpisodeRecord episode, bool isStored, bool isReplay) = open[0];
        string? intactSha256 = await this.FindIntactAsync(progress, open, cancellationToken).ConfigureAwait(false);
        if (isStored)
        {
            if (episode.Sha256 != intactSha256)
            {
                progress.Reason = SegmentReason.EpisodeUnreadable;
                return false;
            }

            this.LogTried(episode);
            double seconds = episode.Seconds!.Value;
            _ = this.Fits(progress.Window, timeLeft, seconds, MeasuredSecondsSource);
            this.LogToAir(show.Id, episode, isReplay, "stored");
            using PersonaWork taken = progress.Newsroom.Begin(PersonaId.Recordings);
            taken.Add(1);
            taken.Done();
            await this.AddReadyAsync(progress, show, episode, episode.Sha256!, seconds, isReplay, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (!meter.IsAvailable)
        {
            // No download starts then, so no download reports the failure. One report is enough for all episodes of the run.
            progress.Newsroom.Fail(PersonaId.Recordings);
            progress.MayDownload = false;
            progress.Reason = SegmentReason.EpisodeUnreadable;
            return false;
        }

        if (!await this.WaitForTurnAsync(cancellationToken).ConfigureAwait(false))
        {
            progress.MayDownload = false;
            return false;
        }

        try
        {
            return await this.DownloadAsync(progress, open[0], timeLeft, intactSha256, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = locks.Enclosures.Release();
        }
    }

    /// <summary>Waits until no other run downloads an episode, at most as long as one download takes, so that time is left for a stored one.</summary>
    /// <returns>True when this run may download.</returns>
    private async Task<bool> WaitForTurnAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(download.TimeLimit, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            await locks.Enclosures.WaitAsync(linked.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Another preparation still downloads an episode after {Limit}; this one sends no request.", download.TimeLimit);
            return false;
        }
    }

    /// <summary>Makes the chosen episode ready by a download: the archive has room for it and the file fits.</summary>
    /// <returns>True when the episode is ready.</returns>
    private async Task<bool> DownloadAsync(Progress progress, EpisodeCandidate chosen, TimeSpan timeLeft, string? intactSha256, CancellationToken cancellationToken)
    {
        (FeedDefinition show, EpisodeRecord episode, _, bool isReplay) = chosen;

        // When the download fails, the first intact stored episode has its turn, so its file must outlive the room made here.
        progress.MayDownload = await archive.MakeRoomAsync(podcast.Value.MaxEnclosureBytes, intactSha256, progress.Newsroom, cancellationToken).ConfigureAwait(false);
        if (!progress.MayDownload)
        {
            return false;
        }

        this.LogTried(episode);
        if (episode.FeedSeconds is { } feedSeconds)
        {
            _ = this.Fits(progress.Window, timeLeft, feedSeconds, FeedSecondsSource);
        }

        EnclosureOutcome downloaded = await download.DownloadAsync(show, episode, progress.Newsroom, cancellationToken).ConfigureAwait(false);
        EpisodeRecord? now = null;
        while (!downloaded.IsComplete
            && (now = await this.ReadEpisodeAsync(show.Id, episode.EpisodeId, cancellationToken).ConfigureAwait(false)) is { RequestedAt: null }
            && now.EnclosureUrl != episode.EnclosureUrl)
        {
            // A feed read changed the URL before the request, so nothing was sent.
            episode = now;
            downloaded = await download.DownloadAsync(show, episode, progress.Newsroom, cancellationToken).ConfigureAwait(false);
        }

        if (!downloaded.IsComplete)
        {
            if (now is { RequestedAt: not null })
            {
                progress.Downloads++;
            }
            else if (downloaded.IsHostRefused)
            {
                progress.RefusedHosts.Add(new Uri(episode.EnclosureUrl).Host);
            }

            progress.Reason = downloaded.Failure.Value;
            return false;
        }

        progress.Downloads++;
        if (await download.StoreAsync(show.Id, episode, downloaded.Part.Value, progress.Newsroom, cancellationToken).ConfigureAwait(false) is not { } measured)
        {
            progress.Reason = SegmentReason.EpisodeUnreadable;
            return false;
        }

        if (!this.Fits(progress.Window, timeLeft, measured, MeasuredSecondsSource))
        {
            progress.Reason = SegmentReason.EpisodeTooLong;
            return false;
        }

        this.LogToAir(show.Id, episode, isReplay, "not stored");
        await this.AddReadyAsync(progress, show, episode, downloaded.Part.Value.Sha256, measured, isReplay, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Finds the first stored episode with an intact file. It reads each file once in a run, and all files that it reads in one call are one
    /// piece of work.
    /// </summary>
    /// <returns>The SHA-256 of the file; null for none.</returns>
    private async Task<string?> FindIntactAsync(Progress progress, IReadOnlyList<EpisodeCandidate> open, CancellationToken cancellationToken)
    {
        PersonaWork? check = null;
        try
        {
            string? intactSha256 = null;
            foreach ((FeedDefinition show, EpisodeRecord episode, _, _) in open.Where(c => c.IsStored))
            {
                string sha256 = episode.Sha256!;
                if (!progress.IntactFiles.TryGetValue(sha256, out bool isIntact))
                {
                    check ??= progress.Newsroom.Begin(PersonaId.Recordings);
                    isIntact = await store.IsIntactAsync(sha256, cancellationToken).ConfigureAwait(false);
                    progress.IntactFiles.Add(sha256, isIntact);
                    if (!isIntact)
                    {
                        check.Fault();
                        logger.LogWarning("Episode file damaged: feed {FeedId}, episode {EpisodeId}.", show.Id, episode.EpisodeId);
                    }
                }

                if (isIntact)
                {
                    intactSha256 = sha256;
                    break;
                }
            }

            check?.Done();
            return intactSha256;
        }
        finally
        {
            check?.Dispose();
        }
    }

    /// <summary>Adds an episode to those that are ready, and its seconds, with those of its link when the link has a recording, to the time taken.</summary>
    private async Task AddReadyAsync(Progress progress, FeedDefinition show, EpisodeRecord episode, string sha256, double seconds, bool isReplay, CancellationToken cancellationToken)
    {
        progress.Ready.Add(new SegmentEntry(EntryKind.Episode, sha256, seconds, TextOf(show, episode), episode.Credit, [episode.EpisodeId], episode.PublisherLink, FeedId: show.Id, Replay: isReplay));
        PhraseEntry? link = await phrases.LookupAsync(RunningOrderExecutor.PodcastLink(show.ShowTitle!, show.Publisher!), cancellationToken).ConfigureAwait(false);
        progress.TakenSeconds.Add(seconds + (link?.Seconds ?? 0));
        progress.NeedsBulletin &= show.Kind != ShowKind.Dated;
    }

    /// <summary>The text of an episode on page and display.</summary>
    internal static string TextOf(FeedDefinition show, EpisodeRecord episode) => show.ShowTitle + ": " + episode.Title;

    /// <summary>Frees the episode that a cut run had chosen and did not get ready. When that cannot be written, the episodes that are ready air all the same.</summary>
    private async Task FreeNotReadyAsync(Progress progress, CancellationToken cancellationToken)
    {
        try
        {
            _ = await reservations.ChooseAsync(progress.Window.Block, (_, own) => Task.FromResult((own with { Episodes = progress.Taken }, true)), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Episodes of {BlockId} that are not ready stay chosen ({Failure}).", progress.Window.ProgrammeId, ex.GetType().Name);
        }
    }

    /// <summary>The record of an episode as it is now; null when the store no longer holds it.</summary>
    private async Task<EpisodeRecord?> ReadEpisodeAsync(string feedId, string episodeId, CancellationToken cancellationToken) =>
        (await store.ReadAsync(feedId, cancellationToken).ConfigureAwait(false))?.FirstOrDefault(e => e.EpisodeId == episodeId);

    /// <summary>Logs once in a run that a show has given no episode.</summary>
    private void LogPassedOver(Progress progress, string feedId, string reason)
    {
        if (progress.Ready.All(e => e.FeedId != feedId) && progress.PassedOver.Add(feedId) && logger.IsEnabled(LogLevel.Information))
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
    /// Whether the episode fits into the time left. Logs the numbers, with the time that is kept free or taken as the allowance, the source
    /// of the seconds and the verdict.
    /// </summary>
    private bool Fits(PrepareProgramme window, TimeSpan timeLeft, double seconds, string source)
    {
        bool fits = EpisodeChoice.Fits(timeLeft, seconds);
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Podcast fit: start {StartAt:O} + allowance {Allowance} + {Seconds} s ({Source}) against hard out {HardOutAt:O}: {Verdict}.",
                window.StartAt,
                window.HardOutAt - window.StartAt - timeLeft,
                seconds,
                source,
                window.HardOutAt,
                fits ? "fits" : "too long");
        }

        return fits;
    }

    /// <summary>The state of one run of the step, which keeps what is ready when the run is cut.</summary>
    /// <param name="window">The programme window.</param>
    /// <param name="newsroom">The reports of the work for the block.</param>
    private sealed class Progress(PrepareProgramme window, NewsroomReports newsroom)
    {
        /// <summary>Gets the programme window.</summary>
        public PrepareProgramme Window => window;

        /// <summary>Gets the reports of the work for the block.</summary>
        public NewsroomReports Newsroom => newsroom;

        /// <summary>Gets the entries of the episodes that are ready, in the order of air.</summary>
        public List<SegmentEntry> Ready { get; } = [];

        /// <summary>Gets the episodes that are ready.</summary>
        public IReadOnlyList<ChosenEpisode> Taken => [.. this.Ready.Select(e => new ChosenEpisode(e.FeedId!, e.RefIds[0]))];

        /// <summary>Gets the seconds that each ready episode takes with its link.</summary>
        public List<double> TakenSeconds { get; } = [];

        /// <summary>Gets the episodes that were chosen and could not be made ready.</summary>
        public HashSet<ChosenEpisode> Failed { get; } = [];

        /// <summary>Gets each stored file that was read, by its SHA-256, and whether it is intact.</summary>
        public Dictionary<string, bool> IntactFiles { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the hosts that take no request now.</summary>
        public HashSet<string> RefusedHosts { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the shows that the log names as passed over.</summary>
        public HashSet<string> PassedOver { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets a value indicating whether a download may start: the meter is there and the archive has room.</summary>
        public bool MayDownload { get; set; } = true;

        /// <summary>Gets or sets the downloads of the preparation, those of its earlier starts included; null until the choice file is read.</summary>
        public int? Downloads { get; set; }

        /// <summary>Gets or sets a value indicating whether a bulletin of a dated show is still to take the place of the news.</summary>
        public bool NeedsBulletin { get; set; }

        /// <summary>Gets or sets a value indicating whether a repeat chooses from the shows, because no episode of its block can play.</summary>
        public bool IsFromShows { get; set; }

        /// <summary>Gets or sets the reason of the last episode that could not be made ready.</summary>
        public SegmentReason Reason { get; set; } = SegmentReason.NoEpisode;
    }
}
