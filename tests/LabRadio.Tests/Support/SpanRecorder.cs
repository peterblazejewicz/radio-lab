// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Director.Host.Programme;
using OpenTelemetry;

namespace LabRadio.Tests.Support;

/// <summary>Keeps each ended span; one that more than one host exports is kept for each of them.</summary>
internal sealed class SpanRecorder : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<Activity> _ended = new();

    /// <summary>Gets the ended spans, in the order of their ends.</summary>
    public IEnumerable<Activity> Ended => this._ended;

    /// <summary>The ended spans of the trace of one preparation. The recorder also sees the spans of tests that run at the same time.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The spans; empty while the span of the preparation has not ended.</returns>
    public Activity[] OfPreparation(string programmeId)
    {
        Activity? root = this._ended.FirstOrDefault(s => s.DisplayName == PreparationRunner.ActivityName && s.GetTagItem(PreparationRunner.ProgrammeIdKey) as string == programmeId);
        return root is null ? [] : [.. this._ended.Where(s => s.TraceId == root.TraceId).Distinct()];
    }

    /// <summary>Everything that a span exports: its name, status, tags and events.</summary>
    /// <param name="span">The span.</param>
    /// <returns>The text.</returns>
    public static string Describe(Activity span) => string.Join(
        '\n',
        [
            span.DisplayName,
            span.StatusDescription,
            .. span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"),
            .. span.Events.Select(DescribeEvent),
        ]);

    /// <summary>The name and the tags of an event of a span.</summary>
    /// <param name="e">The event.</param>
    /// <returns>The text.</returns>
    public static string DescribeEvent(ActivityEvent e) => string.Join('\n', [e.Name, .. e.Tags.Select(tag => $"{tag.Key}={tag.Value}")]);

    /// <inheritdoc/>
    public override void OnEnd(Activity data) => this._ended.Enqueue(data);
}
