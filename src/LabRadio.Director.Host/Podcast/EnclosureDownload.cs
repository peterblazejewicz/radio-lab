// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Security.Cryptography;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Downloads the enclosure of an episode through the etiquette provider of its host into the episode store's part file. The request
/// time is written to the store before the request is sent, so a crash after the send still counts the URL as requested. Only a 200
/// answer of type <c>audio/mpeg</c> has its body read; the body is hashed and counted as it is written, and flushed to disk. The
/// caller's token is the only time bound of the request. The answer's status and type, the size cap, the redirect rules and a transport
/// error end as a failed download; any other exception passes to the caller, also a cancellation of no token of the caller. On every
/// failure the part file is discarded.
/// </summary>
/// <param name="store">The episode store: the part file and the request time.</param>
/// <param name="providers">The etiquette providers of the hosts.</param>
/// <param name="settings">The podcast settings: the redirect limit and the size cap.</param>
/// <param name="time">The clock of the request time.</param>
/// <param name="logger">The logger.</param>
internal sealed class EnclosureDownload(EpisodeStore store, FetchEtiquetteRegistry providers, IOptions<PodcastSettings> settings, TimeProvider time, ILogger<EnclosureDownload> logger)
{
    /// <summary>The only media type of an enclosure that is stored.</summary>
    public const string MediaType = "audio/mpeg";

    /// <summary>Downloads the enclosure of an episode into its part file.</summary>
    /// <param name="feed">The podcast feed: its id and enclosure hosts.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="cancellationToken">The caller's token; it bounds the headers and the body.</param>
    /// <returns>The SHA-256 of the stored bytes and the path of the complete part file; null when the download failed.</returns>
    public async Task<(string Sha256, string PartPath)?> DownloadAsync(FeedDefinition feed, EpisodeRecord episode, CancellationToken cancellationToken)
    {
        PodcastSettings podcast = settings.Value;
        Uri url = new(episode.EnclosureUrl);
        bool complete = false;
        FileStream part = store.OpenPart(episode.EnclosureUrl);
        string partPath = part.Name;
        try
        {
            string sha256;
            await using (part.ConfigureAwait(false))
            {
                using HashingSink sink = new(part);
                FetchExchange exchange = await providers.For(url.Host).DownloadEnclosureAsync(
                    url,
                    sink,
                    MarkRequestedAsync,
                    IsMpegOk,
                    (_, next) => feed.EnclosureHosts.Contains(next.Host, StringComparer.Ordinal),
                    podcast.EnclosureRedirectLimit,
                    podcast.MaxEnclosureBytes,
                    cancellationToken).ConfigureAwait(false);

                // The sender reports an exception of the transport as a failure; a cancellation there came from no token of this
                // download (its request has no timeout of its own), so it is not a download outcome.
                if (exchange.Failure is nameof(OperationCanceledException) or nameof(TaskCanceledException))
                {
                    throw new OperationCanceledException("The enclosure request was cancelled by no token of the download.");
                }

                if (exchange.Status != HttpStatusCode.OK || exchange.Failure is not null)
                {
                    logger.LogWarning("Episode download failed ({Status}, {Failure}).", (int)exchange.Status, exchange.Failure ?? "none");
                    return null;
                }

                part.Flush(flushToDisk: true);
                sha256 = sink.Sha256();
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Episode downloaded: {Bytes} bytes.", sink.Count);
                }
            }

            complete = true;
            return (sha256, partPath);
        }
        finally
        {
            if (!complete)
            {
                this.DiscardPart(episode.EnclosureUrl);
            }
        }

        Task MarkRequestedAsync(CancellationToken token) => store.MarkRequestedAsync(feed.Id, episode.EpisodeId, time.GetUtcNow(), token);
    }

    /// <summary>
    /// Deletes the part file of an enclosure. A failed delete is logged and does not replace the failure that led here; the start-up
    /// sweep deletes leftover part files.
    /// </summary>
    /// <param name="enclosureUrl">The enclosure URL.</param>
    public void DiscardPart(string enclosureUrl)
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
        response.StatusCode == HttpStatusCode.OK && string.Equals(response.Content.Headers.ContentType?.MediaType, MediaType, StringComparison.OrdinalIgnoreCase);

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
