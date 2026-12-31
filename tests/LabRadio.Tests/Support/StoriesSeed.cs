// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>Writes recorded stories into a director state root: invented titles, and generated silence in the place of each recording.</summary>
internal static class StoriesSeed
{
    /// <summary>The announcement of the first story that <see cref="WriteAsync"/> writes.</summary>
    public const string FirstLink = "And now, Placeholder story 1, a story in Japanese.";

    /// <summary>
    /// Writes one story for each length, numbered from 1, and then the list. A recording has a few samples only; its record states the length.
    /// </summary>
    /// <param name="stateRoot">The director state root.</param>
    /// <param name="seconds">The lengths by the records.</param>
    /// <returns>The stories, in the order of the list.</returns>
    public static async Task<StoryRecord[]> WriteAsync(string stateRoot, params double[] seconds)
    {
        StateRootPaths paths = new(stateRoot);
        string folder = Path.GetDirectoryName(paths.StoryFile(string.Empty))!;
        StoryRecord[] stories = [.. seconds.Select((length, index) => Record(index + 1, TestClips.Write(folder, channels: 1, PairPoolSeed.SampleRate, samples: index + 1), length))];
        await JsonLines.WriteAllAsync(paths.Stories, stories, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return stories;
    }

    /// <summary>Appends a <c>started</c> line of a story in a scheduled block of its own to the as-run log.</summary>
    /// <param name="stateRoot">The director state root.</param>
    /// <param name="storyId">The story id.</param>
    /// <param name="at">The time of the start, which is that of the block.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public static Task StartedAsync(string stateRoot, string storyId, DateTimeOffset at)
    {
        AsRunEntry line = new(at.ToString("yyyy-MM-dd'T'HHmm", CultureInfo.InvariantCulture), 1, AsRunEvent.Started, EntryKind.Story, [storyId], at, at, null, null, Fill: true);
        return JsonLines.AppendAsync(new StateRootPaths(stateRoot).AsRun, line, TestContext.Current.CancellationToken);
    }

    /// <summary>A record with invented texts that name the number.</summary>
    /// <param name="number">The number.</param>
    /// <param name="audioKey">The audio key.</param>
    /// <param name="seconds">The length.</param>
    /// <returns>The record.</returns>
    public static StoryRecord Record(int number, string audioKey, double seconds) =>
        new("story-" + number, "おはなし" + number, "Placeholder story " + number, audioKey, seconds, "https://stories.example/" + number, "Credit line of story " + number, "Public domain");
}
