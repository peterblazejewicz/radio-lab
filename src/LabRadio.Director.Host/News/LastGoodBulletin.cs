// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.News;

/// <summary>The last good bulletin; its <c>audio_key</c>s are kept from pruning.</summary>
/// <param name="BuildTime">When the ready run ended.</param>
/// <param name="ProgrammeId">The programme id of the run.</param>
/// <param name="DateLine">Its own date line text.</param>
/// <param name="Source">The source name.</param>
/// <param name="EnglishText">The item texts in order.</param>
/// <param name="RefIds">The item ids in order.</param>
/// <param name="Entries">The rendered news entries as aired.</param>
internal sealed record LastGoodBulletin(
    DateTimeOffset BuildTime,
    string ProgrammeId,
    string DateLine,
    string Source,
    IReadOnlyList<string> EnglishText,
    IReadOnlyList<string> RefIds,
    IReadOnlyList<SegmentEntry> Entries);

/// <summary>
/// The store of <c>news/last-good-bulletin.json</c>: atomic write and read, one at a time under one lock, because an open reader can make
/// the write fail; and <see cref="ResolveAsync"/>, the one last-good-bulletin function of the news fallback.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="director">The director settings: the segment limit of a stored entry.</param>
/// <param name="logger">The logger.</param>
internal sealed class LastGoodBulletinStore(StateRootPaths paths, IOptions<DirectorSettings> director, ILogger<LastGoodBulletinStore> logger) : IDisposable
{
    /// <summary>The oldest last good bulletin that may air, counted from its build time (policy value).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(48);

    private readonly DirectorSettings _director = director.Value;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>
    /// The news fallback: the stored bulletin with its own date line when it is at most <see cref="MaxAge"/> old, every
    /// entry's WAV is in <c>audio/</c> and valid and every entry lasts more than 0 s and at most the segment limit;
    /// else omitted. Both carry the fresh-news failure as the reason.
    /// </summary>
    /// <param name="freshFailureReason">Why fresh news failed.</param>
    /// <param name="now">The current time.</param>
    /// <param name="newsroom">The reports of the work for the block, which get that of an unreadable bulletin.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A fallback or an omitted news segment.</returns>
    public async Task<SegmentResult> ResolveAsync(SegmentReason freshFailureReason, DateTimeOffset now, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        try
        {
            LastGoodBulletin? bulletin = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (bulletin is not null && now - bulletin.BuildTime <= MaxAge && bulletin.Entries.All(entry => paths.ValidAudioFile(entry.AudioKey) is not null) && this.AllEntriesAllowed(bulletin.Entries))
            {
                return new SegmentResult(SegmentKind.News, SegmentStatus.Fallback, freshFailureReason, bulletin.Entries);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The result does not tell this from no bulletin, so the caller cannot report it.
            newsroom.Fail(PersonaId.StoryChoice);
            logger.LogWarning("Last good bulletin not readable ({Failure}); news is omitted.", ex.GetType().Name);
        }

        return new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, freshFailureReason, []);
    }

    /// <summary>Writes the bulletin; only a scheduled run that ends ready calls it.</summary>
    /// <param name="bulletin">The bulletin.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public async Task WriteAsync(LastGoodBulletin bulletin, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await AtomicFile.WriteJsonAsync(paths.LastGoodBulletin, bulletin, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Reads the bulletin.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The bulletin, or null when there is none.</returns>
    public async Task<LastGoodBulletin?> ReadAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await AtomicFile.ReadJsonAsync<LastGoodBulletin>(paths.LastGoodBulletin, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Whether every entry's length is allowed as a segment. An entry stored before the limit was lowered can be longer: it counts
    /// like a missing WAV, with one warning that names the setting and the seconds, never the text.
    /// </summary>
    private bool AllEntriesAllowed(IReadOnlyList<SegmentEntry> entries)
    {
        SegmentEntry? outside = entries.FirstOrDefault(entry => !this._director.AllowsSegment(entry.Seconds));
        if (outside is null)
        {
            return true;
        }

        logger.LogWarning("Last good bulletin entry of {Seconds} s is outside (0 s, {Key}]; news is omitted.", outside.Seconds, DirectorSettings.SegmentLimitKey);
        return false;
    }
}
