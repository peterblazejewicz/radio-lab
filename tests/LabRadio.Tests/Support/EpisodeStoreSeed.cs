// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>
/// Writes a hand-written episode store into a director state root: invented ids on a placeholder origin, placeholder show fields, and
/// an optional stored file of generated MP3 bytes under <c>episodes/&lt;sha256&gt;.mp3</c>.
/// </summary>
internal static class EpisodeStoreSeed
{
    /// <summary>The feed id of the podcast feed of the test feed list.</summary>
    public const string FeedId = "radio-podcast-en";

    /// <summary>The placeholder origin of the episode ids.</summary>
    public const string EpisodeIdOrigin = "https://podcast.example/episodes/";

    /// <summary>The show title of the test feed list.</summary>
    public const string Show = "Example Show";

    /// <summary>The credit line of the test feed list.</summary>
    public const string Credit = "Example credit line";

    /// <summary>The publisher link of the test feed list.</summary>
    public const string PublisherLink = "https://publisher.example/show";

    /// <summary>The terms date of the test feed list.</summary>
    public static readonly DateOnly TermsCheckedOn = new(2000, 1, 1);

    /// <summary>The id of the numbered episode.</summary>
    /// <param name="number">The episode number.</param>
    /// <returns>The id.</returns>
    public static string EpisodeId(int number) => EpisodeIdOrigin + number;

    /// <summary>
    /// A stored episode with placeholder fields. When <paramref name="storedFrames"/> is given, a generated MP3 of that many frames is
    /// written under <c>episodes/&lt;sha256&gt;.mp3</c> and the record carries its SHA-256, its seconds and a request time.
    /// </summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="number">The episode number, for the id and the title.</param>
    /// <param name="enclosureUrl">The enclosure URL, on the origin of the fake enclosure server.</param>
    /// <param name="fetchedAt">The time of the first read.</param>
    /// <param name="feedSeconds">The length of the feed; null for none.</param>
    /// <param name="storedFrames">The frames of the stored file; null for no file.</param>
    /// <param name="tag">The ID3 text that makes the stored file's SHA-256 distinct; null for none.</param>
    /// <returns>The record.</returns>
    public static EpisodeRecord Episode(string stateRoot, int number, Uri enclosureUrl, DateTimeOffset fetchedAt, int? feedSeconds = 60, int? storedFrames = null, string? tag = null)
    {
        EpisodeRecord record = new(
            EpisodeId(number),
            Show,
            "Placeholder episode " + number,
            enclosureUrl.ToString(),
            feedSeconds,
            fetchedAt.AddHours(-1),
            fetchedAt,
            Credit,
            PublisherLink,
            TermsCheckedOn);
        if (storedFrames is not { } frames)
        {
            return record;
        }

        byte[] bytes = GeneratedMp3.Build(frames, tag);
        string sha256 = GeneratedMp3.Sha256(bytes);
        StateRootPaths paths = new(stateRoot);
        Directory.CreateDirectory(paths.Episodes);
        File.WriteAllBytes(paths.EpisodeFile(sha256), bytes);
        return record with { RequestedAt = fetchedAt, Sha256 = sha256, Seconds = GeneratedMp3.Seconds(frames) };
    }

    /// <summary>Writes <c>source/&lt;feed id&gt;/episodes.json</c> with these episodes.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="episodes">The episodes.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public static Task WriteAsync(string stateRoot, params EpisodeRecord[] episodes) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(stateRoot).EpisodeStore(FeedId), new EpisodeStore.StoreFile(episodes), TestContext.Current.CancellationToken);

    /// <summary>Appends one <c>episode</c> as-run line, <c>ended</c> and <c>played</c>, per episode under a programme id.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="at">The time of the lines and the programme start.</param>
    /// <param name="episodeIds">The episode ids.</param>
    /// <returns>A task that completes when the lines are on disk.</returns>
    public static async Task AsRunAsync(string stateRoot, string programmeId, DateTimeOffset at, params string[] episodeIds)
    {
        StateRootPaths paths = new(stateRoot);
        for (int index = 0; index < episodeIds.Length; index++)
        {
            AsRunEntry line = new(programmeId, index, AsRunEvent.Ended, EntryKind.Episode, [episodeIds[index]], at, at, AsRunOutcome.Played, null);
            await JsonLines.AppendAsync(paths.AsRun, line, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }
}
