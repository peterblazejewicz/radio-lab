// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Workflow;

/// <summary>The result of one segment of a programme build.</summary>
/// <param name="Kind">The segment.</param>
/// <param name="Status">Its status.</param>
/// <param name="Reason">Its reason, or null.</param>
/// <param name="BulletinBuiltAt">The build time of the last good bulletin of a news fallback; else null.</param>
internal sealed record SegmentSummaryEntry(SegmentKind Kind, SegmentStatus Status, SegmentReason? Reason, DateTimeOffset? BulletinBuiltAt);

/// <summary>The segment results of one programme build.</summary>
/// <param name="ProgrammeId">The programme.</param>
/// <param name="Segments">The news, pairs and podcast results, in that order.</param>
internal sealed record SegmentSummary(string ProgrammeId, IReadOnlyList<SegmentSummaryEntry> Segments);

/// <summary>
/// Reads and writes <c>programmes/&lt;programme_id&gt;.segments.json</c> atomically: the segment results of a build, written before
/// its running order, and also when every segment was omitted and no running order is written.
/// </summary>
/// <param name="paths">The state-root layout.</param>
internal sealed class SegmentSummaryStore(StateRootPaths paths)
{
    /// <summary>Writes the summary of a programme.</summary>
    /// <param name="summary">The summary.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(SegmentSummary summary, CancellationToken cancellationToken) =>
        AtomicFile.WriteJsonAsync(paths.Segments(summary.ProgrammeId), summary, cancellationToken);

    /// <summary>Deletes the summary of a programme; nothing happens when there is no such file.</summary>
    /// <param name="programmeId">The programme.</param>
    public void Remove(string programmeId)
    {
        // The check covers a missing folder, for which a delete throws.
        string path = paths.Segments(programmeId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Reads the summary of a programme.</summary>
    /// <param name="programmeId">The programme.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The summary, or null when the file is missing.</returns>
    public Task<SegmentSummary?> ReadAsync(string programmeId, CancellationToken cancellationToken) =>
        AtomicFile.ReadJsonAsync<SegmentSummary>(paths.Segments(programmeId), cancellationToken);
}
