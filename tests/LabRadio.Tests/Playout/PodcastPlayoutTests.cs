// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// A running order with an ident, a link, an episode and a sign-off airs every entry: the episode from its MP3 file with the
/// podcast gain as the volume, the other entries from their WAV files, and the as-run log carries the new kinds.
/// </summary>
public sealed class PodcastPlayoutTests
{
    private const string ProgrammeId = "2026-12-20";
    private const string EpisodeId = "https://podcast.example/episodes/0001";
    private const string EpisodeKey = "9999999999999999999999999999999999999999999999999999999999999999";
    private const string LeadInFilePrefix = "lead-in-";
    private const string Mp3Extension = ".mp3";
    private const string WavExtension = ".wav";

    private const string RunningOrderJson = """
        {"programme_id":"2026-12-20","start_at":"2026-12-20T07:00:00+00:00","hard_out_at":"2026-12-20T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented ident.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"link","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":4.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented link.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"episode","audio_key":"9999999999999999999999999999999999999999999999999999999999999999","seconds":600.0,"gap_after":0.5,"gain_db":-12.0,"display_text":"An invented episode title.","credit":"Invented Podcast","ref_ids":["https://podcast.example/episodes/0001"]},
        {"index":3,"unit":2,"kind":"sign_off","audio_key":"1111111111111111111111111111111111111111111111111111111111111111","seconds":3.0,"gap_after":0.0,"gain_db":-6.0,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}
        """;

    /// <summary>
    /// The episode plays from <c>episodes/&lt;audio_key&gt;.mp3</c> with volume 10^(-12/20), the link and the other entries from
    /// <c>audio/&lt;audio_key&gt;.wav</c> with 10^(-6/20); the as-run records have kinds <c>link</c> and <c>episode</c>, the
    /// episode's ref ids are its episode id, and the episode file is unchanged.
    /// </summary>
    [Fact]
    public async Task AirAsync_LinkAndEpisodeEntries_PlaysEpisodeFromMp3WithPodcastGainAndRecordsKindsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        Directory.CreateDirectory(Path.Combine(rig.StateRoot, "running-orders"));
        await File.WriteAllTextAsync(Path.Combine(rig.StateRoot, "running-orders", ProgrammeId + ".json"), RunningOrderJson, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(rig.Paths.Episodes);
        string episodePath = Path.Combine(rig.StateRoot, "episodes", EpisodeKey + Mp3Extension);
        await File.WriteAllBytesAsync(episodePath, [1, 2, 3, 4, 5, 6, 7, 8], TestContext.Current.CancellationToken);
        byte[] hashBefore = SHA256.HashData(await File.ReadAllBytesAsync(episodePath, TestContext.Current.CancellationToken));

        // Act
        await rig.AirAsync(ProgrammeId);

        // Assert
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.Equal(5, plays.Count);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[0].Path), StringComparison.Ordinal);
        Assert.Equal(
            [
                Path.Combine(rig.StateRoot, "audio", new string('a', 64) + WavExtension),
                Path.Combine(rig.StateRoot, "audio", new string('b', 64) + WavExtension),
                episodePath,
                Path.Combine(rig.StateRoot, "audio", new string('1', 64) + WavExtension),
            ],
            plays.Skip(1).Select(p => p.Path));
        Assert.Equal([0.5011872336272722, 0.5011872336272722, 0.25118864315095801, 0.5011872336272722], plays.Skip(1).Select(p => p.Volume));
        IReadOnlyList<AsRunEntry> records = rig.Records(ProgrammeId);
        Assert.Equal([0, 1, 2, 3], records.Select(r => r.EntryIndex ?? -1));
        Assert.All(records, r => Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Played), (r.Event, r.Outcome)));
        Assert.All(records, r => Assert.True(r.At <= new DateTimeOffset(2026, 12, 20, 22, 0, 0, TimeSpan.Zero)));
        Assert.Equal([EntryKind.Ident, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff], records.Select(r => r.Kind));
        Assert.Equal([EpisodeId], records[2].RefIds);
        Assert.Empty(records[1].RefIds);
        Assert.Equal(hashBefore, SHA256.HashData(await File.ReadAllBytesAsync(episodePath, TestContext.Current.CancellationToken)));
    }
}
