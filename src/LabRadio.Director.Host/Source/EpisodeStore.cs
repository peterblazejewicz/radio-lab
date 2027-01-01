// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The episode store <c>source/&lt;feed_id&gt;/episodes.json</c> of the podcast feed and the only writer of the episodes folder.
/// The store file is written whole and atomically under one lock. A store file that does not parse, lacks a required field, or holds
/// only one of <c>sha256</c> and <c>seconds</c> is unreadable: it is logged and kept as it is, because renaming it aside would lose
/// the requested marks and let a URL be requested twice. An episode file is named by the SHA-256 of its bytes and never changed.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="podcast">The podcast settings: the number of never requested episodes that the store of a show keeps.</param>
/// <param name="logger">The logger of an unreadable store and of the skipped items.</param>
internal sealed class EpisodeStore(StateRootPaths paths, IOptions<PodcastSettings> podcast, ILogger<EpisodeStore> logger) : IDisposable
{
    /// <summary>The only media type of an enclosure that is stored: the merge and the download accept no other.</summary>
    public const string MediaType = "audio/mpeg";

    /// <summary>The check logged when an item has no enclosure with a URL.</summary>
    private const string NoEnclosureCheck = "no_enclosure";

    /// <summary>The check logged when an enclosure type is not <c>audio/mpeg</c>.</summary>
    private const string TypeNotMpegCheck = "type_not_mpeg";

    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Reads the stored episodes of a feed.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The episodes in store order; empty when the feed has no store; null when the store is unreadable.</returns>
    public async Task<IReadOnlyList<EpisodeRecord>?> ReadAsync(string feedId, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.ReadLockedAsync(feedId, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Reads the stored episodes of a feed for a caller that goes on without them; a store that cannot be opened is logged and may be
    /// readable the next time.
    /// </summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The episodes in store order; empty when the feed has no store; null when the store is unreadable or cannot be opened.</returns>
    public async Task<IReadOnlyList<EpisodeRecord>?> TryReadAsync(string feedId, CancellationToken cancellationToken)
    {
        try
        {
            return await this.ReadAsync(feedId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Episode store of {FeedId} not read ({Failure}).", feedId, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Merges a read of the podcast feed into the store. An item whose first enclosure has a URL that may be requested, by the check of the
    /// feed definition, and is of type <c>audio/mpeg</c> (parameters ignored, case ignored) is added with the show, credit, publisher link
    /// and terms date of the feed definition; a known episode id gets the title, feed seconds and stated size of the read, and its URL
    /// only while the episode was never requested; the rest stays. Any other item is skipped; one line per failed check gives the number of
    /// these items. Every requested episode stays in the store, and of the others the newest up to the configured number, in the order in
    /// which episodes are chosen. The file is written only when it changes.
    /// </summary>
    /// <param name="feed">The podcast feed definition.</param>
    /// <param name="document">The parsed feed body.</param>
    /// <param name="fetchedAt">The time of the read, stored as <c>fetched_at</c> of each new episode.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>True when the merge ran; false when the store is unreadable (logged once, the file kept as it is).</returns>
    public async Task<bool> MergeAsync(FeedDefinition feed, FeedDocument document, DateTimeOffset fetchedAt, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<EpisodeRecord> stored;
            try
            {
                stored = await this.ReadLockedAsync(feed.Id, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return false;
            }

            List<EpisodeRecord> episodes = [.. stored];
            Dictionary<string, int> indexes = new(StringComparer.Ordinal);
            for (int i = 0; i < episodes.Count; i++)
            {
                indexes.TryAdd(episodes[i].EpisodeId, i);
            }

            List<string> failedChecks = [];
            foreach (FeedItem item in document.Items)
            {
                if (!document.Enclosures.TryGetValue(item.ItemId, out FeedEnclosure? enclosure))
                {
                    failedChecks.Add(NoEnclosureCheck);
                    continue;
                }

                if (FailedCheck(feed, enclosure) is { } check)
                {
                    failedChecks.Add(check);
                    continue;
                }

                if (indexes.TryGetValue(item.ItemId, out int index))
                {
                    EpisodeRecord known = episodes[index];
                    episodes[index] = known with
                    {
                        Title = item.Title,
                        EnclosureUrl = known.RequestedAt is null ? enclosure.Url : known.EnclosureUrl,
                        FeedSeconds = enclosure.FeedSeconds,
                        FeedBytes = enclosure.Length,
                    };
                    continue;
                }

                indexes.Add(item.ItemId, episodes.Count);
                episodes.Add(new EpisodeRecord(
                    item.ItemId,
                    feed.ShowTitle!,
                    item.Title,
                    enclosure.Url,
                    enclosure.FeedSeconds,
                    item.PublishedAt,
                    fetchedAt,
                    feed.Credit!,
                    feed.PublisherLink!.OriginalString,
                    feed.TermsCheckedOn!.Value,
                    FeedBytes: enclosure.Length));
            }

            FeedReader.LogSkipped(logger, feed.Id, failedChecks);
            HashSet<string> dropped =
            [
                .. EffectiveTime.NewestFirst(episodes.Where(e => e.RequestedAt is null))
                    .Skip(podcast.Value.MaxEpisodesPerShow)
                    .Select(e => e.EpisodeId),
            ];
            episodes.RemoveAll(e => e.RequestedAt is null && dropped.Contains(e.EpisodeId));
            if (!episodes.SequenceEqual(stored))
            {
                await AtomicFile.WriteJsonAsync(paths.EpisodeStore(feed.Id), new StoreFile(episodes), cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Sets the time of the enclosure request of an episode; the whole file is in place when the task completes.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="episodeId">The episode id.</param>
    /// <param name="enclosureUrl">The enclosure URL to be requested.</param>
    /// <param name="requestedAt">The time of the request.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    /// <exception cref="JsonException">The store is unreadable; nothing is written.</exception>
    /// <exception cref="InvalidOperationException">The store holds no such episode, or a feed read has changed its URL; nothing is written.</exception>
    public Task MarkRequestedAsync(string feedId, string episodeId, string enclosureUrl, DateTimeOffset requestedAt, CancellationToken cancellationToken) =>
        this.UpdateAsync(
            feedId,
            episodeId,
            e => e.EnclosureUrl == enclosureUrl ? e with { RequestedAt = requestedAt } : throw new InvalidOperationException("The episode has another enclosure URL."),
            cancellationToken);

    /// <summary>Sets the stored file of an episode: its SHA-256 and its measured seconds, together.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="episodeId">The episode id.</param>
    /// <param name="sha256">The SHA-256 of the stored file (64 lower-case hexadecimal characters).</param>
    /// <param name="seconds">The measured seconds.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    /// <exception cref="JsonException">The store is unreadable; nothing is written.</exception>
    /// <exception cref="InvalidOperationException">The store holds no such episode; nothing is written.</exception>
    public Task MarkStoredAsync(string feedId, string episodeId, string sha256, double seconds, CancellationToken cancellationToken) =>
        this.UpdateAsync(feedId, episodeId, e => e with { Sha256 = sha256, Seconds = seconds }, cancellationToken);

    /// <summary>Creates the part file of an enclosure, named by the SHA-256 of its URL, as the sink of its download.</summary>
    /// <param name="enclosureUrl">The enclosure URL.</param>
    /// <returns>The empty part file, open for writing.</returns>
    public FileStream OpenPart(string enclosureUrl)
    {
        Directory.CreateDirectory(paths.Episodes);
        return new FileStream(this.PartPath(enclosureUrl), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true);
    }

    /// <summary>
    /// Commits a complete part file by renaming it to the episode file of its SHA-256. An episode file of that SHA-256 already holds the
    /// same bytes: it is kept unchanged and the part is deleted.
    /// </summary>
    /// <param name="enclosureUrl">The enclosure URL of the part file.</param>
    /// <param name="sha256">The SHA-256 of the part's bytes (64 lower-case hexadecimal characters).</param>
    public void CommitPart(string enclosureUrl, string sha256)
    {
        string part = this.PartPath(enclosureUrl);
        string target = paths.EpisodeFile(sha256);
        if (File.Exists(target))
        {
            File.Delete(part);
            return;
        }

        File.Move(part, target, overwrite: false);
    }

    /// <summary>Deletes the part file of a failed download; nothing happens when there is none.</summary>
    /// <param name="enclosureUrl">The enclosure URL of the part file.</param>
    public void DiscardPart(string enclosureUrl) => File.Delete(this.PartPath(enclosureUrl));

    /// <summary>Whether the episode file of a SHA-256 is present.</summary>
    /// <param name="sha256">The SHA-256 of the file (64 lower-case hexadecimal characters).</param>
    /// <returns>True when the file exists.</returns>
    public bool IsStored(string sha256) => File.Exists(paths.EpisodeFile(sha256));

    /// <summary>Whether the bytes of an episode file have the SHA-256 of its name.</summary>
    /// <param name="sha256">The SHA-256 of the file (64 lower-case hexadecimal characters).</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>False when the bytes differ or the file cannot be read.</returns>
    public async Task<bool> IsIntactAsync(string sha256, CancellationToken cancellationToken)
    {
        try
        {
            using FileStream file = File.OpenRead(paths.EpisodeFile(sha256));
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false)) == sha256;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The same as a piece of work of the persona that supplies the recordings, which fails when the file is damaged.</summary>
    /// <param name="sha256">The SHA-256 of the file (64 lower-case hexadecimal characters).</param>
    /// <param name="reports">The reports of the work for the block that asks.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>False when the bytes differ or the file cannot be read.</returns>
    public async Task<bool> IsIntactAsync(string sha256, NewsroomReports reports, CancellationToken cancellationToken)
    {
        using PersonaWork check = reports.Begin(PersonaId.Recordings);
        bool isIntact = await this.IsIntactAsync(sha256, cancellationToken).ConfigureAwait(false);
        if (!isIntact)
        {
            check.Fault();
        }

        check.Done();
        return isIntact;
    }

    /// <summary>Deletes an episode file; nothing happens when there is none.</summary>
    /// <param name="sha256">The SHA-256 of the file (64 lower-case hexadecimal characters).</param>
    public void DeleteEpisodeFile(string sha256) => File.Delete(paths.EpisodeFile(sha256));

    /// <summary>Gets the feed ids of every episode store, those of shows that are no longer configured included.</summary>
    /// <returns>The feed ids; empty when there is no store.</returns>
    /// <exception cref="UnauthorizedAccessException">A folder cannot be listed, so it is not known whether it holds a store.</exception>
    public IReadOnlyList<string> FeedIds() =>
        Directory.Exists(paths.Source)
            ? [.. Directory.EnumerateDirectories(paths.Source).Select(f => Path.GetFileName(f)).Where(id => Directory.EnumerateFiles(Path.Combine(paths.Source, id)).Contains(paths.EpisodeStore(id)))]
            : [];

    /// <summary>Gets the episode files and the part files.</summary>
    /// <returns>The files with their sizes; empty when there is no episodes folder.</returns>
    public IReadOnlyList<FileInfo> Files() =>
        Directory.Exists(paths.Episodes)
            ? [.. new DirectoryInfo(paths.Episodes).EnumerateFiles().Where(f => f.Extension == StateRootPaths.Mp3Extension)]
            : [];

    /// <summary>Deletes the part files that interrupted downloads left behind, also those of earlier builds (<c>*.part</c>); the episode files stay.</summary>
    public void DeletePartFiles()
    {
        if (!Directory.Exists(paths.Episodes))
        {
            return;
        }

        foreach (string part in Directory.EnumerateFiles(paths.Episodes, "*" + StateRootPaths.EpisodePartSuffix)
            .Concat(Directory.EnumerateFiles(paths.Episodes, "*" + StateRootLayout.PartExtension)))
        {
            File.Delete(part);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>The first failed check of an enclosure, or null when it passes.</summary>
    private static string? FailedCheck(FeedDefinition feed, FeedEnclosure enclosure)
    {
        if (feed.FailedEnclosureCheck(Uri.TryCreate(enclosure.Url, UriKind.Absolute, out Uri? url) ? url : null) is { } check)
        {
            return check;
        }

        string? mediaType = enclosure.Type?.Split(';')[0].Trim();
        return string.Equals(mediaType, MediaType, StringComparison.OrdinalIgnoreCase) ? null : TypeNotMpegCheck;
    }

    private string PartPath(string enclosureUrl) =>
        paths.EpisodePart(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(enclosureUrl))));

    /// <summary>Replaces one episode and writes the whole file; the caller's change is applied under the lock.</summary>
    private async Task UpdateAsync(string feedId, string episodeId, Func<EpisodeRecord, EpisodeRecord> change, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<EpisodeRecord> episodes = [.. await this.ReadLockedAsync(feedId, cancellationToken).ConfigureAwait(false)];
            int index = episodes.FindIndex(e => e.EpisodeId == episodeId);
            if (index < 0)
            {
                throw new InvalidOperationException("The episode store holds no episode with this id.");
            }

            episodes[index] = change(episodes[index]);
            await AtomicFile.WriteJsonAsync(paths.EpisodeStore(feedId), new StoreFile(episodes), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Reads the store; the caller holds the lock. An unreadable store is logged and left as it is.</summary>
    /// <exception cref="JsonException">The store is unreadable.</exception>
    private async Task<IReadOnlyList<EpisodeRecord>> ReadLockedAsync(string feedId, CancellationToken cancellationToken)
    {
        string path = paths.EpisodeStore(feedId);
        try
        {
            StoreFile? file = await AtomicFile.ReadJsonAsync<StoreFile>(path, cancellationToken).ConfigureAwait(false);
            if (file?.Episodes.Any(e => (e.Sha256 is null) != (e.Seconds is null)) == true)
            {
                throw new JsonException("An episode holds only one of sha256 and seconds.");
            }

            return file?.Episodes ?? [];
        }
        catch (JsonException)
        {
            logger.LogError("Episode store {Path} is unreadable; it is kept as it is until it is repaired.", paths.Relative(path));
            throw;
        }
    }

    /// <summary>The file shape: <c>{"episodes":[EpisodeRecord, ...]}</c>.</summary>
    /// <param name="Episodes">The episodes.</param>
    internal sealed record StoreFile(IReadOnlyList<EpisodeRecord> Episodes);
}
