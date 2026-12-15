// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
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

/// <summary>The store of <c>news/last-good-bulletin.json</c> (FR-023, research.md R18): atomic write and read.</summary>
/// <param name="paths">The state-root layout.</param>
internal sealed class LastGoodBulletinStore(StateRootPaths paths)
{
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
}
