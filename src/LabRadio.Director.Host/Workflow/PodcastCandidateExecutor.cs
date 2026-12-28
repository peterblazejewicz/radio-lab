// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The podcast candidate: it deletes the episode files that retention names, orders the episodes of all shows (see
/// <see cref="EpisodeChoice"/>) and takes the first one that it can make ready, under <c>Programme:PodcastBudget</c>: a stored file, or
/// an enclosure that it downloads and measures. After a failed or refused download, a file that cannot be read, or one whose measured
/// seconds do not fit before the hard out, it takes the next one; a downloaded file that does not fit is kept for a later programme. One
/// programme makes at most two downloads, its earlier runs included; then only stored episodes count. A download counts when its request
/// time was written: an episode of a held or stopped host, one whose path robots.txt disallows, or one that a feed read dropped meanwhile,
/// is no download, and a host that takes no request now is not asked again in the run. With no meter available it sends no request. A result of any kind and status only starts it.
/// It ends with exactly one <see cref="SegmentResult"/>, ready with one episode entry that names its show, or omitted with the reason of
/// the last episode tried; only a cancelled run token propagates. It makes no <c>speak</c> call. It logs each show passed over with its
/// reason, each episode tried, each fit check with its numbers, the source of the seconds and the verdict, the measured seconds against
/// the feed's, and the episode that is to air.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="store">The episode store.</param>
/// <param name="download">The enclosure download.</param>
/// <param name="meter">The meter of a downloaded file.</param>
/// <param name="asRun">The as-run log: the airings and the shows that have played.</param>
/// <param name="feeds">The feed list: the shows.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="podcast">The podcast settings: the fit allowance and the size cap.</param>
/// <param name="time">The clock of the podcast budget and of the episode age.</param>
/// <param name="logger">The logger.</param>
internal sealed class PodcastCandidateExecutor(
    string id,
    EpisodeStore store,
    EnclosureDownload download,
    IEpisodeMeter meter,
    AsRunReader asRun,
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

    /// <summary>The logged outcome of a downloaded episode that the meter cannot read.</summary>
    private const string UnreadableOutcome = "unreadable";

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

    private static SegmentResult Ready(FeedDefinition show, EpisodeRecord episode, string sha256, double seconds) =>
        new(SegmentKind.Podcast, SegmentStatus.Ready, null, [new SegmentEntry(EntryKind.Episode, sha256, seconds, show.ShowTitle + ": " + episode.Title, episode.Credit, [episode.EpisodeId], episode.PublisherLink, FeedId: show.Id)]);

    /// <summary>Sweeps the episode files, orders the episodes of the shows and takes the first one whose file is or can be made ready.</summary>
    private async Task<SegmentResult> PrepareAsync(PrepareProgramme window, CancellationToken cancellationToken)
    {
        // One read of the as-run log serves the sweep and the choice, so both see the same aired episodes.
        IReadOnlyList<AsRunEntry> records = asRun.Records();
        string? unnamedFeedId = feeds.Value.UnnamedEpisodeFeedId;
        IReadOnlyList<EpisodeAiring> airings = AsRunReader.EpisodeAirings(records, unnamedFeedId);
        await EpisodeRetention.SweepAsync(store, [.. this._shows.Select(s => s.Id)], airings, cancellationToken).ConfigureAwait(false);
        List<ShowEpisodes> shows = [];
        foreach (FeedDefinition show in this._shows)
        {
            shows.Add(new ShowEpisodes(show, await store.ReadAsync(show.Id, cancellationToken).ConfigureAwait(false)));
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

        // The candidates of a show follow each other, so the shows before the one that plays had episodes to try and none came through.
        string? played = result.Entries.Select(e => e.FeedId).SingleOrDefault();
        foreach (string feedId in candidates.Select(c => c.Show.Id).TakeWhile(id => id != played).Distinct(StringComparer.Ordinal))
        {
            this.LogPassedOver(feedId, EpisodeChoice.NoEpisodeReason);
        }

        return result;

        // The downloads of earlier runs of a scheduled programme; a development run counts only its own.
        int EarlierDownloads() => ProgrammeIds.IsDevelopment(window.ProgrammeId)
            ? 0
            : shows.SelectMany(s => s.Episodes ?? []).Count(e => e.RequestedAt >= window.StartAt - this._programme.PreparationLead);
    }

    /// <summary>Takes the first candidate that is stored, or that a download within the limit makes ready.</summary>
    private async Task<SegmentResult> WalkAsync(PrepareProgramme window, IReadOnlyList<EpisodeCandidate> candidates, int downloads, CancellationToken cancellationToken)
    {
        HashSet<string> refusedHosts = new(StringComparer.Ordinal);
        SegmentReason reason = SegmentReason.NoEpisode;
        foreach ((FeedDefinition show, EpisodeRecord candidate, bool isStored) in candidates)
        {
            EpisodeRecord episode = candidate;
            if (isStored)
            {
                this.LogTried(episode);
                double seconds = episode.Seconds!.Value;
                _ = this.Fits(window, seconds, MeasuredSecondsSource);
                this.LogToAir(show.Id, episode, "stored");
                return Ready(show, episode, episode.Sha256!, seconds);
            }

            if (downloads >= MaxDownloads || refusedHosts.Contains(new Uri(episode.EnclosureUrl).Host))
            {
                continue;
            }

            if (!meter.IsAvailable)
            {
                reason = SegmentReason.EpisodeUnreadable;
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
            if (await this.StoreAsync(show.Id, episode, downloaded.Part.Value, cancellationToken).ConfigureAwait(false) is not { } measured)
            {
                reason = SegmentReason.EpisodeUnreadable;
            }
            else if (!this.Fits(window, measured, MeasuredSecondsSource))
            {
                reason = SegmentReason.EpisodeTooLong;
            }
            else
            {
                this.LogToAir(show.Id, episode, "not stored");
                return Ready(show, episode, downloaded.Part.Value.Sha256, measured);
            }
        }

        return Omitted(reason);
    }

    /// <summary>The record of an episode as it is now; null when the store no longer holds it.</summary>
    private async Task<EpisodeRecord?> ReadEpisodeAsync(string feedId, string episodeId, CancellationToken cancellationToken) =>
        (await store.ReadAsync(feedId, cancellationToken).ConfigureAwait(false))?.FirstOrDefault(e => e.EpisodeId == episodeId);

    /// <summary>
    /// Measures a downloaded part file, commits it and writes its record. A part file that is not committed is deleted, and an episode
    /// that gets no record of its file is logged as lost.
    /// </summary>
    /// <returns>The measured seconds; null when the file cannot be read.</returns>
    private async Task<double?> StoreAsync(string feedId, EpisodeRecord episode, (string Sha256, string PartPath) part, CancellationToken cancellationToken)
    {
        bool committed = false;
        bool recorded = false;
        string outcome = EnclosureDownload.InterruptedOutcome;
        try
        {
            if (await meter.MeasureAsync(part.PartPath, cancellationToken).ConfigureAwait(false) is not { } measured)
            {
                outcome = UnreadableOutcome;
                return null;
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Podcast episode measured: {Seconds} s; feed seconds {FeedSeconds}.", measured.Seconds, (object?)episode.FeedSeconds ?? "none");
            }

            store.CommitPart(episode.EnclosureUrl, part.Sha256);
            committed = true;

            // A committed file always gets its record, so no token cancels the write; a cancellation meanwhile still ends the run.
            await store.MarkStoredAsync(feedId, episode.EpisodeId, part.Sha256, measured.Seconds, CancellationToken.None).ConfigureAwait(false);
            recorded = true;
            cancellationToken.ThrowIfCancellationRequested();
            return measured.Seconds;
        }
        finally
        {
            if (!committed)
            {
                download.DiscardPart(episode.EnclosureUrl);
            }

            if (!recorded)
            {
                download.LogLost(feedId, episode.EpisodeId, outcome);
            }
        }
    }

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

    private void LogToAir(string feedId, EpisodeRecord episode, string stored)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Episode to air: feed {FeedId}, episode {EpisodeId}, {Kind}, {Stored}.", feedId, episode.EpisodeId, NewKind, stored);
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
