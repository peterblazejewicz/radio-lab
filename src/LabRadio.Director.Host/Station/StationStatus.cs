// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Director.Host.Writer;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Station;

/// <summary>
/// Builds the station status: the broadcast, the blocks of the day, playout, the health probes run at once, fetch health, gate drops, the
/// episode archive and the shows. It changes nothing on disk.
/// </summary>
/// <param name="station">What the station does today.</param>
/// <param name="segments">The segment summary store.</param>
/// <param name="player">The player of the blocks: what playout does with the sink.</param>
/// <param name="control">The pause.</param>
/// <param name="speech">The speech readiness check.</param>
/// <param name="writer">The readiness check of the writer host and of the translator, which also gives the state of each model server.</param>
/// <param name="fetch">The fetch health.</param>
/// <param name="drops">The gate drop rates.</param>
/// <param name="archive">The episode archive: its used size and its number of files.</param>
/// <param name="episodes">The episode store.</param>
/// <param name="asRun">The as-run log: the airings and the shows that have played.</param>
/// <param name="feeds">The feed list: the shows.</param>
/// <param name="archiveSettings">The archive settings: the storage limit.</param>
internal sealed class StationStatus(
    StationDay station,
    SegmentSummaryStore segments,
    BlockPlayer player,
    BroadcastControl control,
    SpeechReadiness speech,
    WriterReadiness writer,
    FetchHealth fetch,
    GateDropRates drops,
    EpisodeArchive archive,
    EpisodeStore episodes,
    AsRunIndex asRun,
    IOptions<FeedListSettings> feeds,
    IOptions<ArchiveSettings> archiveSettings)
{
    private const int SchemaVersion = 6;

    /// <summary>Builds the status.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The reply.</returns>
    public async Task<StatusReply> ReadAsync(CancellationToken cancellationToken)
    {
        // The probes run at once, so the reply waits at most the longest of their timeouts.
        Task<SpeechHealth> speechHealth = speech.CheckAsync(cancellationToken);
        Task<(WriterHealth Writer, ModelServerState ModelServer)> writerHealth = writer.CheckAsync(cancellationToken);
        Task<(WriterHealth? Writer, ModelServerState? ModelServer)> translatorHealth = writer.CheckTranslatorAsync(cancellationToken);
        await Task.WhenAll(speechHealth, writerHealth, translatorHealth).ConfigureAwait(false);
        DayState today = await station.ReadAsync(cancellationToken).ConfigureAwait(false);
        (BroadcastState state, DateTimeOffset? since, IReadOnlyList<BroadcastWork> running) = control.Read();
        IReadOnlyList<BlockReply>? run = today.Run.Count == 0 ? null : await this.BlocksOfAsync(today.Run, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<BlockReply> blocks = await this.BlocksOfAsync(today.Blocks, cancellationToken).ConfigureAwait(false);
        DayReply? day = blocks.Count == 0 ? null : new DayReply(
            today.Blocks[0].Block.BroadcastDay,
            blocks[0].StartAt,
            blocks[^1].EndAt,
            today.OnAir?.Block.Id,
            today.NextStart,
            blocks.Sum(b => b.FilledSeconds),
            today.Silent.TotalSeconds,
            blocks);
        (IReadOnlyList<FeedHealth> feedHealth, IReadOnlyList<EnclosureHostHealth> hosts) = await fetch.ReadAsync(cancellationToken).ConfigureAwait(false);
        (WriterHealth writerHost, ModelServerState modelServer) = await writerHealth.ConfigureAwait(false);
        (WriterHealth? translator, ModelServerState? translatorModelServer) = await translatorHealth.ConfigureAwait(false);
        HealthReply health = new(await speechHealth.ConfigureAwait(false), writerHost, modelServer, translator, translatorModelServer, feedHealth, hosts);
        (ArchiveReply stored, IReadOnlyList<ShowReply> shows) = await this.ReadArchiveAsync(cancellationToken).ConfigureAwait(false);
        return new StatusReply(SchemaVersion, new BroadcastReply(state, since, running, run), day, player.State, health, drops.Read(), stored, shows);
    }

    /// <summary>The blocks of a day or of a run, each with the segments that its build had.</summary>
    private async Task<IReadOnlyList<BlockReply>> BlocksOfAsync(IReadOnlyList<DayBlock> blocks, CancellationToken cancellationToken)
    {
        List<BlockReply> replies = [];
        foreach (DayBlock day in blocks)
        {
            Block block = day.Block;
            SegmentSummary? summary = await segments.ReadAsync(block.Id, cancellationToken).ConfigureAwait(false);
            replies.Add(new BlockReply(
                block.Id,
                block.PlannedStart,
                block.End,
                block.News,
                block.Pairs,
                block.Shows,
                block.Repeats,
                day.State,
                day.Reason,
                day.Filled.TotalSeconds,
                summary is null ? null : [.. summary.Segments.Select(s => new SegmentReply(s.Kind, s.Status, s.Reason))]));
        }

        return replies;
    }

    /// <summary>
    /// Reads the archive and the shows from the episode files, the stores and the as-run log. What a store or the folder holds is null
    /// while it cannot be read, and so are the stock hours when a part of the stock is not known.
    /// </summary>
    private async Task<(ArchiveReply Archive, IReadOnlyList<ShowReply> Shows)> ReadArchiveAsync(CancellationToken cancellationToken)
    {
        string? unnamedFeedId = feeds.Value.UnnamedEpisodeFeedId;
        IReadOnlyList<EpisodeAiring> airings = asRun.EpisodeAirings(unnamedFeedId);
        IReadOnlySet<string> played = asRun.PlayedFeedIds(unnamedFeedId);
        (long UsedBytes, int EpisodeFiles)? usage = archive.ReadUsage();
        double? stockSeconds = usage is null ? null : 0;
        List<ShowReply> shows = [];
        foreach (FeedDefinition show in feeds.Value.Feeds.Where(f => f.Role == FeedRole.Podcast))
        {
            IReadOnlyList<EpisodeRecord>? known = await episodes.TryReadAsync(show.Id, cancellationToken).ConfigureAwait(false);
            stockSeconds += StockEpisodes.Of(show, known ?? [], airings, episodes.IsStored).Sum(e => e.Seconds);
            if (known is null && show.Kind == ShowKind.Lasting)
            {
                stockSeconds = null;
            }

            shows.Add(new ShowReply(
                show.Id,
                show.Kind!.Value,
                played.Contains(show.Id),
                airings.Where(a => a.FeedId == show.Id).Max(a => a.LastPlayedAt),
                known?.Count(e => e.RequestedAt is not null && e.Sha256 is null)));
        }

        double? stockHours = stockSeconds is { } seconds ? Math.Round(TimeSpan.FromSeconds(seconds).TotalHours, 1) : null;
        return (new ArchiveReply(usage?.UsedBytes, archiveSettings.Value.MaxBytes, usage?.EpisodeFiles, stockHours), shows);
    }
}
