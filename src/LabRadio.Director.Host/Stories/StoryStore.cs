// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Director.Host.Stories;

/// <summary>
/// Reads the list of the recorded stories of the state root. A story is left out when its line cannot be read or a field of it is missing or
/// empty, when a line above it has the same id, and when its recording is missing or damaged. The log has the number of these, never a title.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="logger">The logger.</param>
internal sealed class StoryStore(StateRootPaths paths, ILogger<StoryStore> logger)
{
    /// <summary>Reads the list once.</summary>
    /// <returns>The stories that may play, in the order of the list; none when there is no list or it cannot be read.</returns>
    public IReadOnlyList<StoryRecord> Read()
    {
        string file = Path.GetFileName(paths.Stories);
        try
        {
            (IReadOnlyList<StoryRecord> records, int skipped) = JsonLines.ReadCounted<StoryRecord>(paths.Stories, NullLogger.Instance);
            HashSet<string> ids = new(StringComparer.Ordinal);
            StoryRecord[] stories = [.. records.Where(r => HasEveryField(r) && ids.Add(r.Id) && this.HasRecording(r))];
            int leftOut = skipped + records.Count - stories.Length;
            if (leftOut > 0)
            {
                logger.LogWarning("{File}: {Count} story line(s) left out.", file, leftOut);
            }

            return stories;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("{File}: read failed ({Failure}).", file, ex.GetType().Name);
            return [];
        }
    }

    private static bool HasEveryField(StoryRecord story) =>
        !new[] { story.Id, story.Title, story.TitleEn, story.Source, story.Credit, story.Licence }.Any(string.IsNullOrWhiteSpace)
        && SpeechEnvelopeCodec.IsValidId(story.AudioKey)
        && story.Seconds > 0;

    private bool HasRecording(StoryRecord story)
    {
        try
        {
            return StoredWav.TryReadSeconds(paths.StoryFile(story.AudioKey), out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
