// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The podcast candidate: it chooses the episode of the programme from the episode store, reuses its stored file or downloads and
/// measures it, under <c>Programme:PodcastBudget</c>. A result of any kind and status only starts it. It ends with exactly one
/// <see cref="SegmentResult"/>, ready with one episode entry or omitted with a reason; only a cancelled run token propagates. It makes
/// no <c>speak</c> call.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="store">The episode store.</param>
/// <param name="download">The enclosure download.</param>
/// <param name="meter">The meter of a downloaded file.</param>
/// <param name="paths">The state-root layout: the stored episode files.</param>
/// <param name="feeds">The feed list: the podcast feed.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="time">The clock of the podcast budget.</param>
/// <param name="logger">The logger.</param>
internal sealed class PodcastCandidateExecutor(
    string id,
    EpisodeStore store,
    EnclosureDownload download,
    IEpisodeMeter meter,
    StateRootPaths paths,
    IOptions<FeedListSettings> feeds,
    IOptions<ProgrammeSettings> programme,
    TimeProvider time,
    ILogger<PodcastCandidateExecutor> logger) : Executor<SegmentResult, SegmentResult>(id)
{
    private readonly ProgrammeSettings _programme = programme.Value;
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
            _ = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            result = await this.PrepareAsync(linked.Token).ConfigureAwait(false);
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
        catch (Exception ex)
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

    /// <summary>Chooses the episode and makes its file ready: the stored file, or a download that is measured and then committed.</summary>
    private async Task<SegmentResult> PrepareAsync(CancellationToken cancellationToken)
    {
        if (this._feed is not { } feed || await store.ReadAsync(feed.Id, cancellationToken).ConfigureAwait(false) is not { } episodes)
        {
            return Omitted(SegmentReason.NoEpisode);
        }

        if (EpisodeChoice.Choose(episodes, this.IsStored) is not { } episode)
        {
            return Omitted(SegmentReason.NoEpisode);
        }

        if (episode.Sha256 is { } stored && this.IsStored(stored))
        {
            return Ready(episode, stored, episode.Seconds!.Value);
        }

        if (await download.DownloadAsync(feed, episode, cancellationToken).ConfigureAwait(false) is not { } part)
        {
            return Omitted(SegmentReason.DownloadFailed);
        }

        bool committed = false;
        try
        {
            if (await meter.MeasureAsync(part.PartPath, cancellationToken).ConfigureAwait(false) is not { } measured)
            {
                return Omitted(SegmentReason.EpisodeUnreadable);
            }

            store.CommitPart(episode.EnclosureUrl, part.Sha256);
            committed = true;

            // A committed file always gets its record, so no token cancels the write; a cancellation meanwhile still ends the run.
            await store.MarkStoredAsync(feed.Id, episode.EpisodeId, part.Sha256, measured.Seconds, CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return Ready(episode, part.Sha256, measured.Seconds);
        }
        finally
        {
            if (!committed)
            {
                download.DiscardPart(episode.EnclosureUrl);
            }
        }
    }

    private bool IsStored(string sha256) => File.Exists(paths.EpisodeFile(sha256));
}
