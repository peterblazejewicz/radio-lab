// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Programme;

/// <summary>The preparation counter file <c>programmes/&lt;programme_id&gt;.preparation.json</c>.</summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="Starts">How many scheduled runs started for the programme.</param>
internal sealed record PreparationCounterFile(string ProgrammeId, int Starts);

/// <summary>
/// The restart rule of a scheduled preparation: a counter of its started runs, written atomically before each start, limits them. A
/// development run has no counter.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of an unreadable counter.</param>
internal sealed class PreparationCounter(StateRootPaths paths, ILogger<PreparationCounter> logger)
{
    /// <summary>The most scheduled runs of one programme: the first start and four resumes (policy value).</summary>
    public const int MaxStarts = 5;

    /// <summary>Reads how many scheduled runs of a programme started.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>
    /// The starts; 0 when no file exists. An unreadable, damaged or incomplete file gives one less than <see cref="MaxStarts"/>: the
    /// true count is not known, so one fault does not end the day and the limit still holds.
    /// </returns>
    public async Task<int> ReadAsync(string programmeId, CancellationToken cancellationToken)
    {
        try
        {
            PreparationCounterFile? file = await AtomicFile.ReadJsonAsync<PreparationCounterFile>(paths.Preparation(programmeId), cancellationToken).ConfigureAwait(false);
            return file?.Starts ?? 0;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            const int Assumed = MaxStarts - 1;
            logger.LogWarning("Preparation counter of {ProgrammeId} not readable ({Failure}); it counts as {Starts} starts.", programmeId, ex.GetType().Name, Assumed);
            return Assumed;
        }
    }

    /// <summary>Writes the counter atomically.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="starts">The starts.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(string programmeId, int starts, CancellationToken cancellationToken) =>
        AtomicFile.WriteJsonAsync(paths.Preparation(programmeId), new PreparationCounterFile(programmeId, starts), cancellationToken);
}
