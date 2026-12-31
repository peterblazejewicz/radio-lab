// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Support;

/// <summary>Writes state-root files that an earlier run would have left: a last good bulletin with its WAVs, and phrase index entries.</summary>
internal static class StateSeed
{
    /// <summary>The date line of the stored bulletin: an earlier day than any programme of the tests.</summary>
    public static readonly string StoredDateLine = DateLine.For(new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);

    /// <summary>Stores a last good bulletin of three entries (date line, attribution, one item) with their WAVs.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="buildTime">The build time.</param>
    /// <returns>The stored bulletin.</returns>
    public static async Task<LastGoodBulletin> BulletinAsync(string stateRoot, DateTimeOffset buildTime)
    {
        StateRootPaths paths = new(stateRoot);
        SegmentEntry[] entries =
        [
            new(EntryKind.DateLine, new string('a', 64), 3.5, StoredDateLine, null, []),
            new(EntryKind.Attribution, new string('b', 64), 1.5, DateLine.Attribution("The Mainichi"), null, []),
            new(EntryKind.NewsItem, new string('c', 64), 4.25, "The ferry adds a late run.", "The Mainichi", ["https://feed.example/old"]),
        ];
        foreach (SegmentEntry entry in entries)
        {
            await WavAsync(paths, entry.AudioKey).ConfigureAwait(false);
        }

        LastGoodBulletin bulletin = new(buildTime, "2026-12-13", StoredDateLine, "The Mainichi", ["The ferry adds a late run."], ["https://feed.example/old"], entries);
        await new LastGoodBulletinStore(paths, TestSettings.Director(TestSettings.Configuration(stateRoot)), TestSettings.CreateNewsroomStatus(TimeProvider.System), NullLogger<LastGoodBulletinStore>.Instance).WriteAsync(bulletin, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return bulletin;
    }

    /// <summary>Appends the as-run record of a news item that a programme played.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="itemId">The item id.</param>
    /// <param name="at">The time of the play.</param>
    /// <returns>A task that completes when the record is written.</returns>
    public static Task PlayedItemAsync(string stateRoot, string programmeId, string itemId, DateTimeOffset at) =>
        JsonLines.AppendAsync(
            new StateRootPaths(stateRoot).AsRun,
            new AsRunEntry(programmeId, 3, AsRunEvent.Ended, EntryKind.NewsItem, [itemId], at, at, AsRunOutcome.Played, null),
            TestContext.Current.CancellationToken);

    /// <summary>Stores a continuity text in the phrase index with its WAV, as an earlier <c>speak</c> would have.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="text">The continuity text.</param>
    /// <returns>The audio id.</returns>
    public static async Task<string> PhraseAsync(string stateRoot, string text)
    {
        StateRootPaths paths = new(stateRoot);
        string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("stored:" + text)));
        await WavAsync(paths, id).ConfigureAwait(false);
        await new PhraseIndex(paths, TestSettings.CreateSpeechFiles(stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance).UpdateAsync(text, id, 2.5, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>Writes a hand-written running order, as a preparation would have, so a director that starts adopts and airs it.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="order">The running order.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public static Task RunningOrderAsync(string stateRoot, RunningOrder order) =>
        new RunningOrderStore(new StateRootPaths(stateRoot)).WriteAsync(order, TestContext.Current.CancellationToken);

    private static async Task WavAsync(StateRootPaths paths, string id)
    {
        Directory.CreateDirectory(paths.Audio);
        await File.WriteAllBytesAsync(paths.AudioFile(id), TestClips.Build(1, StoredWav.SampleRate, 2400), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
