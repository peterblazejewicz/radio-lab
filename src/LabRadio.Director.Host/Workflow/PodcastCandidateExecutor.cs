// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The podcast candidate: it deletes the episode files that retention names, chooses the episode of the programme from the episode
/// store, reuses its stored file or downloads and measures it, under <c>Programme:PodcastBudget</c>. The episode fits when the
/// programme start plus the fit allowance plus its seconds is at most the hard out: before any request on the measured seconds of a
/// stored file, else on the feed's seconds when the feed gives them, and after a download on the measured seconds; a downloaded file
/// that does not fit is kept for a later programme. With no meter available it sends no request. A result of any kind and status
/// only starts it. It ends with exactly one <see cref="SegmentResult"/>, ready with one episode entry or omitted with a reason; only
/// a cancelled run token propagates. It makes no <c>speak</c> call. It logs the chosen episode id, each fit check with its numbers,
/// the source of the seconds and the verdict, and the measured seconds against the feed's.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="store">The episode store.</param>
/// <param name="download">The enclosure download.</param>
/// <param name="meter">The meter of a downloaded file.</param>
/// <param name="asRun">The as-run log: the episodes that scheduled programmes aired.</param>
/// <param name="feeds">The feed list: the podcast feed.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="podcast">The podcast settings: the fit allowance.</param>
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

    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly TimeSpan _fitAllowance = podcast.Value.FitAllowance;
    private readonly FeedDefinition? _feed = feeds.Value.Feeds.FirstOrDefault(f => f.Role == FeedRole.Podcast);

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

    private static SegmentResult Ready(EpisodeRecord episode, string sha256, double seconds) =>
        new(SegmentKind.Podcast, SegmentStatus.Ready, null, [new SegmentEntry(EntryKind.Episode, sha256, seconds, episode.Show + ": " + episode.Title, episode.Credit, [episode.EpisodeId], episode.PublisherLink)]);

    /// <summary>
    /// Sweeps the episode files, chooses the episode and makes its file ready: the stored file, or a download that is measured and
    /// then committed; each with the fit check.
    /// </summary>
    private async Task<SegmentResult> PrepareAsync(PrepareProgramme window, CancellationToken cancellationToken)
    {
        if (this._feed is not { } feed)
        {
            return Omitted(SegmentReason.NoEpisode);
        }

        // One read of the as-run log serves the sweep and the choice, so both see the same aired episodes.
        IReadOnlyList<EpisodeAiring> airings = AsRunReader.EpisodeAirings(asRun.Records(), feed.Id);
        await EpisodeRetention.SweepAsync(store, feed.Id, airings, cancellationToken).ConfigureAwait(false);
        if (await store.ReadAsync(feed.Id, cancellationToken).ConfigureAwait(false) is not { } episodes
            || EpisodeChoice.Choose(episodes, window.ProgrammeId, airings, time.GetUtcNow(), feed, store.IsStored) is not { } episode)
        {
            return Omitted(SegmentReason.NoEpisode);
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Podcast episode chosen: {EpisodeId}.", episode.EpisodeId);
        }

        string? stored = episode.Sha256 is { } sha256 && store.IsStored(sha256) ? sha256 : null;
        if ((stored is not null ? episode.Seconds : episode.FeedSeconds) is { } seconds
            && !this.Fits(window, seconds, stored is not null ? MeasuredSecondsSource : FeedSecondsSource))
        {
            return Omitted(SegmentReason.EpisodeTooLong);
        }

        if (stored is not null)
        {
            return Ready(episode, stored, episode.Seconds!.Value);
        }

        if (!meter.IsAvailable)
        {
            return Omitted(SegmentReason.EpisodeUnreadable);
        }

        // A stopped host is answered by the download before any request.
        EnclosureOutcome downloaded = await download.DownloadAsync(feed, episode, cancellationToken).ConfigureAwait(false);
        if (!downloaded.IsComplete)
        {
            return Omitted(downloaded.Failure.Value);
        }

        (string Sha256, string PartPath) part = downloaded.Part.Value;

        bool committed = false;
        try
        {
            if (await meter.MeasureAsync(part.PartPath, cancellationToken).ConfigureAwait(false) is not { } measured)
            {
                return Omitted(SegmentReason.EpisodeUnreadable);
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Podcast episode measured: {Seconds} s; feed seconds {FeedSeconds}.", measured.Seconds, (object?)episode.FeedSeconds ?? "none");
            }

            store.CommitPart(episode.EnclosureUrl, part.Sha256);
            committed = true;

            // A committed file always gets its record, so no token cancels the write; a cancellation meanwhile still ends the run.
            await store.MarkStoredAsync(feed.Id, episode.EpisodeId, part.Sha256, measured.Seconds, CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // A file that does not fit stays stored for a later programme.
            return this.Fits(window, measured.Seconds, MeasuredSecondsSource) ? Ready(episode, part.Sha256, measured.Seconds) : Omitted(SegmentReason.EpisodeTooLong);
        }
        finally
        {
            if (!committed)
            {
                download.DiscardPart(episode.EnclosureUrl);
            }
        }
    }

    /// <summary>
    /// Whether the episode fits: the programme start plus the fit allowance plus its seconds is at most the hard out. Logs the numbers,
    /// the source of the seconds and the verdict.
    /// </summary>
    private bool Fits(PrepareProgramme window, double seconds, string source)
    {
        bool fits = window.StartAt + this._fitAllowance + TimeSpan.FromSeconds(seconds) <= window.HardOutAt;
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
