// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Mcp;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Writer;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Station;

/// <summary>
/// Builds the station status: the current programme, playout, mute, the two health probes run at once, fetch health, gate drops, the
/// episode archive and the shows. It changes nothing on disk.
/// </summary>
/// <param name="current">The current-programme resolver.</param>
/// <param name="playout">The playout service.</param>
/// <param name="mute">The mute control.</param>
/// <param name="speech">The speech readiness check.</param>
/// <param name="writer">The writer readiness check, which also gives the state of the model server.</param>
/// <param name="fetch">The fetch health.</param>
/// <param name="drops">The gate drop rates.</param>
/// <param name="archive">The episode archive: its used size and its number of files.</param>
/// <param name="episodes">The episode store.</param>
/// <param name="asRun">The as-run log: the airings and the shows that have played.</param>
/// <param name="feeds">The feed list: the shows.</param>
/// <param name="archiveSettings">The archive settings: the storage limit.</param>
/// <param name="logger">The logger of an episode store that cannot be opened.</param>
internal sealed class StationStatus(
    CurrentProgrammeResolver current,
    PlayoutService playout,
    MuteControl mute,
    SpeechReadiness speech,
    WriterReadiness writer,
    FetchHealth fetch,
    GateDropRates drops,
    EpisodeArchive archive,
    EpisodeStore episodes,
    AsRunReader asRun,
    IOptions<FeedListSettings> feeds,
    IOptions<ArchiveSettings> archiveSettings,
    ILogger<StationStatus> logger)
{
    /// <summary>Builds the status.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The reply.</returns>
    public async Task<StatusReply> ReadAsync(CancellationToken cancellationToken)
    {
        // Both probes run at once, so the reply waits at most the longer of their two timeouts.
        Task<SpeechHealth> speechHealth = speech.CheckAsync(cancellationToken);
        Task<(WriterHealth Writer, ModelServerState ModelServer)> writerHealth = writer.CheckAsync(cancellationToken);
        await Task.WhenAll(speechHealth, writerHealth).ConfigureAwait(false);
        CurrentProgramme programme = await current.ResolveAsync(cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<FeedHealth> feedHealth, IReadOnlyList<EnclosureHostHealth> hosts) = await fetch.ReadAsync(cancellationToken).ConfigureAwait(false);
        (WriterHealth writerHost, ModelServerState modelServer) = await writerHealth.ConfigureAwait(false);
        HealthReply health = new(await speechHealth.ConfigureAwait(false), writerHost, modelServer, feedHealth, hosts);
        (ArchiveReply stored, IReadOnlyList<ShowReply> shows) = await this.ReadArchiveAsync(cancellationToken).ConfigureAwait(false);
        return new StatusReply(StationTools.SchemaVersion, ProgrammeOf(programme), playout.State, mute.State, health, drops.Read(), stored, shows);
    }

    /// <summary>The programme of the reply; null before the first programme.</summary>
    private static ProgrammeReply? ProgrammeOf(CurrentProgramme programme) =>
        programme.ProgrammeId is not { } id
            ? null
            : new ProgrammeReply(
                id,
                ProgrammeIds.IsDevelopment(id),
                programme.StartAt!.Value,
                programme.HardOutAt!.Value,
                programme.Phase!.Value,
                programme.SkipReason,
                programme.Segments is { } summary ? [.. summary.Segments.Select(s => new SegmentReply(s.Kind, s.Status, s.Reason))] : null);

    /// <summary>
    /// Reads the archive and the shows from the episode files, the stores and one read of the as-run log. What a store or the folder
    /// holds is null while it cannot be read, and so are the stock hours when a part of the stock is not known.
    /// </summary>
    private async Task<(ArchiveReply Archive, IReadOnlyList<ShowReply> Shows)> ReadArchiveAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<AsRunEntry> records = asRun.Records();
        string? unnamedFeedId = feeds.Value.UnnamedEpisodeFeedId;
        IReadOnlyList<EpisodeAiring> airings = AsRunReader.EpisodeAirings(records, unnamedFeedId);
        IReadOnlySet<string> played = AsRunReader.PlayedFeedIds(records, unnamedFeedId);
        (long UsedBytes, int EpisodeFiles)? usage = archive.ReadUsage();
        double? stockSeconds = usage is null ? null : 0;
        List<ShowReply> shows = [];
        foreach (FeedDefinition show in feeds.Value.Feeds.Where(f => f.Role == FeedRole.Podcast))
        {
            IReadOnlyList<EpisodeRecord>? known = await this.ReadEpisodesAsync(show.Id, cancellationToken).ConfigureAwait(false);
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

    /// <summary>The episodes of a show; null when its store is malformed, which the store logs, or cannot be opened.</summary>
    private async Task<IReadOnlyList<EpisodeRecord>?> ReadEpisodesAsync(string feedId, CancellationToken cancellationToken)
    {
        try
        {
            return await episodes.ReadAsync(feedId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Episode store of {FeedId} not read ({Failure}).", feedId, ex.GetType().Name);
            return null;
        }
    }
}
