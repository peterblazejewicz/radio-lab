// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The episode store <c>source/&lt;feed_id&gt;/episodes.json</c> of the podcast feed and the only writer of the episodes folder.
/// The store file is written whole and atomically under one lock. A store file that does not parse, lacks a required field, or holds
/// only one of <c>sha256</c> and <c>seconds</c> is unreadable: it is logged and kept as it is, because renaming it aside would lose
/// the requested marks and let a URL be requested twice. An episode file is named by the SHA-256 of its bytes and never changed.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of an unreadable store.</param>
internal sealed class EpisodeStore(StateRootPaths paths, ILogger<EpisodeStore> logger) : IDisposable
{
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

    /// <summary>Sets the time of the enclosure request of an episode; the whole file is in place when the task completes.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="episodeId">The episode id.</param>
    /// <param name="requestedAt">The time of the request.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    /// <exception cref="JsonException">The store is unreadable; nothing is written.</exception>
    /// <exception cref="InvalidOperationException">The store holds no such episode; nothing is written.</exception>
    public Task MarkRequestedAsync(string feedId, string episodeId, DateTimeOffset requestedAt, CancellationToken cancellationToken) =>
        this.UpdateAsync(feedId, episodeId, e => e with { RequestedAt = requestedAt }, cancellationToken);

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

    /// <summary>Deletes an episode file; nothing happens when there is none.</summary>
    /// <param name="sha256">The SHA-256 of the file (64 lower-case hexadecimal characters).</param>
    public void DeleteEpisodeFile(string sha256) => File.Delete(paths.EpisodeFile(sha256));

    /// <summary>Deletes the part files that interrupted downloads left behind; the episode files stay.</summary>
    public void DeletePartFiles()
    {
        if (!Directory.Exists(paths.Episodes))
        {
            return;
        }

        foreach (string part in Directory.EnumerateFiles(paths.Episodes, "*" + StateRootPaths.PartExtension))
        {
            File.Delete(part);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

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
