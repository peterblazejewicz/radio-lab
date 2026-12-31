// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Personas;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Podcast;

/// <summary>The end of an enclosure download: a complete part file, or the reason the podcast is omitted; never both, never neither.</summary>
internal sealed record EnclosureOutcome
{
    private EnclosureOutcome((string Sha256, string PartPath)? part, SegmentReason? failure, bool isHostRefused)
    {
        this.Part = part;
        this.Failure = failure;
        this.IsHostRefused = isHostRefused;
    }

    /// <summary>Gets the SHA-256 of the stored bytes and the path of the complete part file; null when the download failed.</summary>
    public (string Sha256, string PartPath)? Part { get; }

    /// <summary>Gets the reason the podcast is omitted; null when the download ended with a complete part file.</summary>
    public SegmentReason? Failure { get; }

    /// <summary>
    /// Gets a value indicating whether the host takes no request now, so another enclosure on it would get none either; false also when
    /// only the path of this enclosure is disallowed.
    /// </summary>
    public bool IsHostRefused { get; }

    /// <summary>Gets a value indicating whether the download ended with a complete part file; else it failed with a reason.</summary>
    [MemberNotNullWhen(true, nameof(Part))]
    [MemberNotNullWhen(false, nameof(Failure))]
    public bool IsComplete => this.Part is not null;

    /// <summary>A download that ended with a complete part file.</summary>
    /// <param name="sha256">The SHA-256 of the stored bytes.</param>
    /// <param name="partPath">The path of the part file.</param>
    /// <returns>The outcome.</returns>
    public static EnclosureOutcome Complete(string sha256, string partPath) => new((sha256, partPath), null, isHostRefused: false);

    /// <summary>A failed download.</summary>
    /// <param name="reason">The reason the podcast is omitted.</param>
    /// <param name="isHostRefused">Whether the host takes no request now.</param>
    /// <returns>The outcome.</returns>
    public static EnclosureOutcome Failed(SegmentReason reason, bool isHostRefused) => new(null, reason, isHostRefused);
}

/// <summary>
/// Downloads the enclosure of an episode through the etiquette provider of its host into the episode store's part file. A URL that is
/// not <c>https</c>, carries user info, names a port other than the default or is not on an enclosure host of the feed fails with no
/// request and no part file. A redirect is followed only to a URL that passes the same checks, within the redirect limit. The request
/// time is written to the store before the request is sent, so a crash after the send still counts the URL as requested; when a feed read
/// has dropped the episode or changed its URL by then, nothing is sent and the download fails with no request time. A stopped,
/// held or capped host and a path that robots.txt disallows get no request and no request time. A stopped host omits the podcast as a
/// stopped source; every other failure as a failed download. Only a 200 answer of type <c>audio/mpeg</c> whose stated length is within
/// the size cap has its body read; the body is hashed and counted as it is written, cut at the first byte over the cap, must match a
/// stated length, and is flushed to disk. There is no retry. A download takes at most a third of the podcast budget; at that limit it is a
/// failed download, and its host is held as after any failed request. Any exception other than a transport error passes to the caller,
/// also a cancellation of no token of the caller. On every failure the part file is discarded. The outcome of a sent request is logged
/// with the host of the enclosure URL, never its path or query, the status and the bytes written, a complete one with its ids. A requested
/// episode that ends without a complete part file, a cancelled download included, is not requested again: its loss is logged once with the
/// feed id, the episode id and the outcome. The caller hands a complete part file to <see cref="StoreAsync"/>, which measures and keeps it.
/// </summary>
/// <param name="store">The episode store: the part file and the request time.</param>
/// <param name="providers">The etiquette providers of the hosts.</param>
/// <param name="meter">The meter of a downloaded file.</param>
/// <param name="settings">The podcast settings: the redirect limit and the size cap.</param>
/// <param name="programme">The programme settings: the podcast budget.</param>
/// <param name="time">The clock of the request time.</param>
/// <param name="logger">The logger.</param>
internal sealed class EnclosureDownload(EpisodeStore store, FetchEtiquetteRegistry providers, IEpisodeMeter meter, IOptions<PodcastSettings> settings, IOptions<ProgrammeSettings> programme, TimeProvider time, ILogger<EnclosureDownload> logger)
{
    private const string ShortBodyFailure = "short_body";

    /// <summary>The logged outcome of a redirect that the daily request cap of its host refused.</summary>
    private const string DailyCapOutcome = "daily_cap";

    /// <summary>The logged outcome of a download that a cancellation or an unexpected exception ended, or of its measuring.</summary>
    private const string InterruptedOutcome = "interrupted";

    /// <summary>The logged outcome of a downloaded episode that the meter cannot read.</summary>
    private const string UnreadableOutcome = "unreadable";

    /// <summary>The podcast budget over the time limit of one download: two downloads that hang leave a third for the measuring and for a stored episode.</summary>
    private const int BudgetShares = 3;

    /// <summary>Gets the most time that one download takes, its wait for the host included.</summary>
    public TimeSpan TimeLimit => programme.Value.PodcastBudget / BudgetShares;

    /// <summary>Downloads the enclosure of an episode into its part file.</summary>
    /// <param name="feed">The podcast feed: its id and enclosure hosts.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="newsroom">The reports of the work for the block that needs the episode, or for the stock.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation is raised and holds no host.</param>
    /// <returns>The complete part file, or the reason the podcast is omitted.</returns>
    public async Task<EnclosureOutcome> DownloadAsync(FeedDefinition feed, EpisodeRecord episode, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        using PersonaWork work = newsroom.Begin(PersonaId.Recordings);
        PodcastSettings podcast = settings.Value;
        Uri url = new(episode.EnclosureUrl);
        if (!Sendable(url))
        {
            logger.LogWarning("Enclosure URL not sent: it must be https on the default port, with no user info, on an enclosure host of the feed.");
            return EnclosureOutcome.Failed(SegmentReason.DownloadFailed, isHostRefused: false);
        }

        long? statedLength = null;
        bool complete = false;
        bool requested = false;
        bool superseded = false;
        string outcome = InterruptedOutcome;
        FileStream part = store.OpenPart(episode.EnclosureUrl);
        string partPath = part.Name;
        try
        {
            string sha256;
            await using (part.ConfigureAwait(false))
            {
                using HashingSink sink = new(part);
                FetchExchange exchange = await providers.DownloadEnclosureAsync(
                    url,
                    sink,
                    MarkRequestedAsync,
                    response =>
                    {
                        statedLength = response.Content.Headers.ContentLength;
                        return IsMpegOk(response);
                    },
                    (_, next) => Sendable(next),
                    podcast.EnclosureRedirectLimit,
                    podcast.MaxEnclosureBytes,
                    this.TimeLimit,
                    cancellationToken).ConfigureAwait(false);

                string? failure = exchange.Failure ?? (statedLength is { } length && sink.Count != length ? ShortBodyFailure : null);
                outcome = failure ?? (exchange.Refused ? DailyCapOutcome : ((int)exchange.Status).ToString(CultureInfo.InvariantCulture));
                bool hostRefused = !requested && (exchange.Refused || failure != RobotsPolicy.DisallowedFailure);
                if (failure == FetchEtiquette.HostStoppedFailure)
                {
                    return EnclosureOutcome.Failed(SegmentReason.SourceStopped, hostRefused);
                }

                if (exchange.Status != HttpStatusCode.OK || failure is not null)
                {
                    logger.LogWarning("Episode download failed from {Host} ({Status}, {Failure}, {Bytes} bytes).", url.Host, (int)exchange.Status, failure ?? "none", sink.Count);
                    return EnclosureOutcome.Failed(SegmentReason.DownloadFailed, hostRefused);
                }

                part.Flush(flushToDisk: true);
                sha256 = sink.Sha256();
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Episode downloaded from {Host} ({Status}, {Bytes} bytes): feed {FeedId}, episode {EpisodeId}.", url.Host, (int)exchange.Status, sink.Count, feed.Id, episode.EpisodeId);
                }
            }

            complete = true;

            // The episode is not counted here, but when its file is stored.
            work.Done();
            return EnclosureOutcome.Complete(sha256, partPath);
        }
        catch (InvalidOperationException) when (superseded)
        {
            work.Undo();
            logger.LogInformation("Enclosure not requested: a feed read dropped the episode or changed its URL.");
            return EnclosureOutcome.Failed(SegmentReason.DownloadFailed, isHostRefused: false);
        }
        finally
        {
            if (!complete)
            {
                this.DiscardPart(episode.EnclosureUrl);
                if (requested)
                {
                    this.LogLost(feed.Id, episode.EpisodeId, outcome);
                }
            }
        }

        async Task MarkRequestedAsync(CancellationToken token)
        {
            try
            {
                await store.MarkRequestedAsync(feed.Id, episode.EpisodeId, episode.EnclosureUrl, time.GetUtcNow(), token).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                superseded = true;
                throw;
            }

            requested = true;
        }

        bool Sendable(Uri target) => feed.FailedEnclosureCheck(target) is null;
    }

    /// <summary>
    /// Measures a downloaded part file, commits it and writes its record. A part file that is not committed is deleted, and an episode
    /// that gets no record of its file is logged as lost.
    /// </summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="part">The complete part file of its download.</param>
    /// <param name="newsroom">The reports of the work for the block that needs the episode, or for the stock.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The measured seconds; null when the file cannot be read.</returns>
    public async Task<double?> StoreAsync(string feedId, EpisodeRecord episode, (string Sha256, string PartPath) part, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        using PersonaWork work = newsroom.Begin(PersonaId.Recordings);
        bool committed = false;
        bool recorded = false;
        string outcome = InterruptedOutcome;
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

            // The commit keeps a file that is there, so a damaged one goes first.
            if (store.IsStored(part.Sha256) && !await store.IsIntactAsync(part.Sha256, cancellationToken).ConfigureAwait(false))
            {
                work.Fault();
                store.DeleteEpisodeFile(part.Sha256);
            }

            store.CommitPart(episode.EnclosureUrl, part.Sha256);
            committed = true;

            // A committed file always gets its record, so no token cancels the write; a cancellation meanwhile still ends the run.
            await store.MarkStoredAsync(feedId, episode.EpisodeId, part.Sha256, measured.Seconds, CancellationToken.None).ConfigureAwait(false);
            recorded = true;
            work.Add(1);
            work.Done();
            cancellationToken.ThrowIfCancellationRequested();
            return measured.Seconds;
        }
        finally
        {
            if (!committed)
            {
                this.DiscardPart(episode.EnclosureUrl);
            }

            if (!recorded)
            {
                this.LogLost(feedId, episode.EpisodeId, outcome);
            }
        }
    }

    /// <summary>Logs the loss of an episode that was requested and has no stored file; it is not requested again.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="episodeId">The episode id.</param>
    /// <param name="outcome">What ended its download, its measuring or its storing.</param>
    private void LogLost(string feedId, string episodeId, string outcome) =>
        logger.LogWarning("Episode lost: feed {FeedId}, episode {EpisodeId}, {Outcome}.", feedId, episodeId, outcome);

    /// <summary>
    /// Deletes the part file of an enclosure. A failed delete is logged and does not replace the failure that led here; the start-up
    /// sweep deletes leftover part files.
    /// </summary>
    /// <param name="enclosureUrl">The enclosure URL.</param>
    private void DiscardPart(string enclosureUrl)
    {
        try
        {
            store.DiscardPart(enclosureUrl);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Part file of a failed download not deleted ({Failure}); the next start-up deletes it.", ex.GetType().Name);
        }
    }

    private static bool IsMpegOk(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.OK && string.Equals(response.Content.Headers.ContentType?.MediaType, EpisodeStore.MediaType, StringComparison.OrdinalIgnoreCase);

    /// <summary>A write-only stream that hashes and counts the bytes it passes to its target; it leaves the target open.</summary>
    /// <param name="target">The target.</param>
    private sealed class HashingSink(Stream target) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        /// <summary>Gets the bytes written.</summary>
        public long Count { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <summary>The lower-case hexadecimal SHA-256 of the bytes written.</summary>
        /// <returns>The 64 characters.</returns>
        public string Sha256() => Convert.ToHexStringLower(this._hash.GetCurrentHash());

        public override void Flush() => target.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => this.Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            this._hash.AppendData(buffer);
            this.Count += buffer.Length;
            target.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            this.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            this._hash.AppendData(buffer.Span);
            this.Count += buffer.Length;
            return target.WriteAsync(buffer, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this._hash.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
