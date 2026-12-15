// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Programme;

/// <summary>The preparation counter file <c>programmes/&lt;programme_id&gt;.preparation.json</c> (data-model.md PreparationCounter).</summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="Starts">How many scheduled runs started for the programme.</param>
internal sealed record PreparationCounterFile(string ProgrammeId, int Starts);

/// <summary>
/// The restart rule of a scheduled preparation (FR-035): the counter of started runs, written atomically before each start; a
/// development run has none.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of an unreadable counter.</param>
internal sealed class PreparationCounter(StateRootPaths paths, ILogger<PreparationCounter> logger)
{
    /// <summary>The most scheduled runs of one programme: the first start and one restart (policy value, FR-035).</summary>
    public const int MaxStarts = 2;

    /// <summary>Reads how many scheduled runs of a programme started.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>
    /// The starts; 0 when no file exists. An unreadable or incomplete file gives <see cref="MaxStarts"/>: it cannot show that a start
    /// is left, so no further run starts (fail closed).
    /// </returns>
    public async Task<int> ReadAsync(string programmeId, CancellationToken cancellationToken)
    {
        try
        {
            PreparationCounterFile? file = await AtomicFile.ReadJsonAsync<PreparationCounterFile>(paths.Preparation(programmeId), cancellationToken).ConfigureAwait(false);
            return file?.Starts ?? 0;
        }
        catch (JsonException)
        {
            logger.LogWarning("Preparation counter of {ProgrammeId} not readable; no further run starts.", programmeId);
            return MaxStarts;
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
