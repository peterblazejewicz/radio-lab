// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.News;

/// <summary>The last good bulletin (data-model.md <c>LastGoodBulletin</c>); its <c>audio_key</c>s are kept from pruning.</summary>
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
/// The store of <c>news/last-good-bulletin.json</c> (FR-023, research.md R18): atomic write and read, and <see cref="ResolveAsync"/>, the one
/// last-good-bulletin function of the news fallback (FR-024).
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger.</param>
internal sealed class LastGoodBulletinStore(StateRootPaths paths, ILogger<LastGoodBulletinStore> logger)
{
    /// <summary>The oldest last good bulletin that may air, counted from its build time (policy value, FR-024).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(48);

    /// <summary>
    /// The news fallback (FR-024): the stored bulletin with its own date line when it is at most <see cref="MaxAge"/> old and every
    /// entry's WAV is in <c>audio/</c> with a valid RIFF size; else omitted. Both carry the fresh-news failure as the reason.
    /// </summary>
    /// <param name="freshFailureReason">Why fresh news failed.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A fallback or an omitted news segment.</returns>
    public async Task<SegmentResult> ResolveAsync(SegmentReason freshFailureReason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            LastGoodBulletin? bulletin = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (bulletin is not null && now - bulletin.BuildTime <= MaxAge && bulletin.Entries.All(this.HasValidWav))
            {
                return new SegmentResult(SegmentKind.News, SegmentStatus.Fallback, freshFailureReason, bulletin.Entries);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("Last good bulletin not readable ({Failure}); news is omitted.", ex.GetType().Name);
        }

        return new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, freshFailureReason, []);
    }

    /// <summary>Writes the bulletin; only a scheduled run that ends ready calls it.</summary>
    /// <param name="bulletin">The bulletin.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(LastGoodBulletin bulletin, CancellationToken cancellationToken) =>
        AtomicFile.WriteJsonAsync(paths.LastGoodBulletin, bulletin, cancellationToken);

    /// <summary>Reads the bulletin.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The bulletin, or null when there is none.</returns>
    public Task<LastGoodBulletin?> ReadAsync(CancellationToken cancellationToken) =>
        AtomicFile.ReadJsonAsync<LastGoodBulletin>(paths.LastGoodBulletin, cancellationToken);

    /// <summary>Whether an entry's audio id is valid and its WAV is in <c>audio/</c> with a valid RIFF size.</summary>
    private bool HasValidWav(SegmentEntry entry) =>
        SpeechEnvelopeCodec.IsValidId(entry.AudioKey)
        && File.Exists(paths.AudioFile(entry.AudioKey))
        && AudioDownloader.HasValidRiffSize(paths.AudioFile(entry.AudioKey));
}
