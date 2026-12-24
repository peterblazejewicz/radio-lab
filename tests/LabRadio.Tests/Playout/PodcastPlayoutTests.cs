// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// A running order with an ident, a link, an episode and a sign-off airs every entry: the episode from its MP3 file with the
/// podcast gain as the volume, the other entries from their WAV files, and the as-run log carries the new kinds. The podcast unit
/// is a content unit of its own kind: neither a broken first news unit nor a skipped pairs unit skips it, and a failed link does
/// not skip its episode. Lead-in 0.7 s, margin 5 s, gaps 0.5 s, idle-gap limit 2 s.
/// </summary>
public sealed class PodcastPlayoutTests
{
    private const string ProgrammeId = "2026-12-20";
    private const string EpisodeId = "https://podcast.example/episodes/0001";
    private const string EpisodeKey = "9999999999999999999999999999999999999999999999999999999999999999";
    private const string LeadInFilePrefix = "lead-in-";
    private const string Mp3Extension = ".mp3";
    private const string WavExtension = ".wav";
    private const int LeadInMilliseconds = 700;
    private const int MarginMilliseconds = 5000;
    private const int GapMilliseconds = 500;

    private const string RunningOrderJson = """
        {"programme_id":"2026-12-20","start_at":"2026-12-20T07:00:00+00:00","hard_out_at":"2026-12-20T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented ident.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"link","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":4.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented link.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"episode","audio_key":"9999999999999999999999999999999999999999999999999999999999999999","seconds":600.0,"gap_after":0.5,"gain_db":-12.0,"display_text":"An invented episode title.","credit":"Invented Podcast","ref_ids":["https://podcast.example/episodes/0001"]},
        {"index":3,"unit":2,"kind":"sign_off","audio_key":"1111111111111111111111111111111111111111111111111111111111111111","seconds":3.0,"gap_after":0.0,"gain_db":-6.0,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}
        """;

    private static readonly DateTimeOffset s_distantHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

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

    /// <summary>
    /// A failed date line breaks the first news unit (its rest <c>unit_incomplete</c>); the podcast unit is not a news unit, so after
    /// a passing probe its link and episode play, and the sign-off follows.
    /// </summary>
    [Fact]
    public async Task AirAsync_BrokenFirstNewsUnit_PlaysThePodcastUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_distantHardOut, 10, 60);
        await rig.WriteAsync(order);

        // The probe, the ident, then the date line fails.
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(
            [(AsRunOutcome.Failed, AsRunReason.PlayerFailed), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete)],
            Outcomes(rig, 1, 2, 3));
        Assert.Equal([(AsRunOutcome.Played, null), (AsRunOutcome.Played, null), (AsRunOutcome.Played, null)], Outcomes(rig, 4, 5, 6));
        Assert.Equal([rig.AudioOf(order.Entries[4]), rig.Paths.EpisodeFile(order.Entries[5].AudioKey)], rig.Scripted.Plays.Skip(4).Take(2).Select(p => p.Path));
    }

    /// <summary>
    /// The pairs unit (the link and two 300 s clips) does not fit in the 2 minutes to the hard out and is skipped <c>hard_out</c>;
    /// the podcast unit after it fits on its own and plays, and the sign-off follows.
    /// </summary>
    [Fact]
    public async Task AirAsync_SkippedPairsUnit_PlaysThePodcastUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromMinutes(2),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.PairJapanese, 300, 3, -9),
                PlayoutRig.Entry(3, 1, EntryKind.PairEnglish, 300, 0.5, -3),
                PlayoutRig.Entry(4, 2, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(5, 2, EntryKind.Episode, 60, 0.5),
                PlayoutRig.Entry(6, 3, EntryKind.SignOff, 3, 0),
            ]);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(
            [(AsRunOutcome.Skipped, AsRunReason.HardOut), (AsRunOutcome.Skipped, AsRunReason.HardOut), (AsRunOutcome.Skipped, AsRunReason.HardOut)],
            Outcomes(rig, 1, 2, 3));
        Assert.Equal([(AsRunOutcome.Played, null), (AsRunOutcome.Played, null), (AsRunOutcome.Played, null)], Outcomes(rig, 4, 5, 6));
    }

    /// <summary>
    /// The episode entry at -12 dB plays at the volume 10^(-12/20) and the link at the speech gain of -6 dB at 10^(-6/20); the link
    /// starts 0.5 s after the news unit ends, the episode 0.5 s after the link.
    /// </summary>
    [Fact]
    public async Task AirAsync_PodcastUnit_PlaysEpisodeWithPodcastVolumeAndLinkWithSpeechVolumeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_distantHardOut, 10, 60);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        ScriptedPlay link = rig.Scripted.Plays.Single(p => p.Path == rig.AudioOf(order.Entries[4]));
        ScriptedPlay episode = rig.Scripted.Plays.Single(p => p.Path == rig.Paths.EpisodeFile(order.Entries[5].AudioKey));
        Assert.Equal((0.5011872336272722, 0.25118864315095801), (link.Volume, episode.Volume));

        // The probe 0.7 s; the lead-in and the ident 3.7 s; the gap; the news unit of 14 s with two gaps; its last gap.
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700 + 3700 + 500 + 14000 + 1000 + 500), link.StartedAt);
        Assert.Equal(link.EndedAt + TimeSpan.FromMilliseconds(500), episode.StartedAt);
    }

    /// <summary>
    /// A failed episode ends <c>failed</c>, <c>player_failed</c> after its link played and, like any failed entry, makes
    /// the sink be probed again; the news unit played, so after the passing probe the sign-off fits and plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_EpisodeFails_RecordsPlayerFailedAndPlaysTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_distantHardOut, 10, 60);
        await rig.WriteAsync(order);

        // The probe, the ident, the news unit, the link, then the episode fails.
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, 6), ScriptedResult.Failed]);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal([(AsRunOutcome.Played, null), (AsRunOutcome.Failed, AsRunReason.PlayerFailed), (AsRunOutcome.Played, null)], Outcomes(rig, 4, 5, 6));
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(rig.Scripted.Plays[^2].Path), StringComparison.Ordinal);
        Assert.Equal(rig.AudioOf(order.Entries[6]), rig.Scripted.Plays[^1].Path);
    }

    /// <summary>
    /// A failed link ends <c>failed</c>, <c>player_failed</c>; its unit continues, so the episode plays, the sign-off follows and no
    /// entry is skipped <c>unit_incomplete</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_LinkFails_RecordsPlayerFailedAndStillPlaysTheEpisodeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_distantHardOut, 10, 60);
        await rig.WriteAsync(order);

        // The probe, the ident, the news unit, then the link fails.
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, 5), ScriptedResult.Failed]);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal([(AsRunOutcome.Failed, AsRunReason.PlayerFailed), (AsRunOutcome.Played, null), (AsRunOutcome.Played, null)], Outcomes(rig, 4, 5, 6));
        Assert.DoesNotContain(rig.Records(), r => r.Reason == AsRunReason.UnitIncomplete);
        Assert.Contains(rig.Paths.EpisodeFile(order.Entries[5].AudioKey), rig.Scripted.Plays.Select(p => p.Path));
    }

    /// <summary>
    /// A link that hangs until its limit and is ended there keeps the timeline that the fit check counted: the episode starts one
    /// gap after the link ends, without a lead-in and with no probe before it, plays to its limit and ends by the hard out; the
    /// sign-off no longer fits and is skipped <c>hard_out</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_LinkHangsToItsLimit_PlaysTheEpisodeOnTheCountedTimelineAsync()
    {
        // Arrange
        const int IdentMilliseconds = 3000;
        const int LinkMilliseconds = 4000;
        const int EpisodeMilliseconds = 60000;
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        // The probe; the ident with the lead-in; the link and the episode, each to its limit; every entry with its gap.
        DateTimeOffset hardOut = PlayoutRig.StartAt + TimeSpan.FromMilliseconds(
            LeadInMilliseconds
            + LeadInMilliseconds + IdentMilliseconds + MarginMilliseconds + GapMilliseconds
            + LinkMilliseconds + MarginMilliseconds + GapMilliseconds
            + EpisodeMilliseconds + MarginMilliseconds + GapMilliseconds);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            hardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Episode, 60, 0.5),
                PlayoutRig.Entry(3, 2, EntryKind.SignOff, 3, 0),
            ]);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.PlayedAtLimit, ScriptedResult.Hang, ScriptedResult.PlayedAtLimit);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[0].Path), StringComparison.Ordinal);
        Assert.Equal(
            [rig.AudioOf(order.Entries[0]), rig.AudioOf(order.Entries[1]), rig.Paths.EpisodeFile(order.Entries[2].AudioKey)],
            plays.Skip(1).Select(p => p.Path));
        Assert.Equal(TimeSpan.Zero, plays[3].LeadIn);
        Assert.Equal(plays[2].EndedAt + TimeSpan.FromMilliseconds(GapMilliseconds), plays[3].StartedAt);
        Assert.Equal([(AsRunOutcome.Failed, AsRunReason.PlayerFailed), (AsRunOutcome.Played, null), (AsRunOutcome.Skipped, AsRunReason.HardOut)], Outcomes(rig, 1, 2, 3));
    }

    /// <summary>
    /// A failed link makes the sink be probed before the next unit, not inside its own unit: the episode starts one gap after the
    /// link, the probe runs one gap after the episode, and the sign-off follows the passed probe.
    /// </summary>
    [Fact]
    public async Task AirAsync_LinkFailsAndEpisodePlays_ProbesTheSinkBeforeTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_distantHardOut, 10, 60);
        await rig.WriteAsync(order);

        // The probe, the ident, the news unit, then the link fails.
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, 5), ScriptedResult.Failed]);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.Equal(9, plays.Count);
        Assert.Equal(rig.Paths.EpisodeFile(order.Entries[5].AudioKey), plays[6].Path);
        Assert.Equal(plays[5].EndedAt + TimeSpan.FromMilliseconds(GapMilliseconds), plays[6].StartedAt);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[7].Path), StringComparison.Ordinal);
        Assert.Equal(plays[6].EndedAt + TimeSpan.FromMilliseconds(GapMilliseconds), plays[7].StartedAt);
        Assert.Equal(rig.AudioOf(order.Entries[6]), plays[8].Path);
        Assert.Equal([(AsRunOutcome.Played, null)], Outcomes(rig, 6));
    }

    /// <summary>
    /// After a failed link and a played episode, the probes before the sign-off fail: they run at 81.4 and 111.4 s; at 141.4 s the
    /// sign-off needs 8.7 s with the lead-in, past the hard out at 145 s, and is skipped <c>sink_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_LinkFailsAndProbesFail_SkipsTheSignOffWithSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(PlayoutRig.StartAt + TimeSpan.FromSeconds(145), 10, 60);
        await rig.WriteAsync(order);

        // The probe, the ident, the news unit, the failing link, the episode, then every probe fails.
        rig.Scripted.Script(
            [.. Enumerable.Repeat(ScriptedResult.Played, 5), ScriptedResult.Failed, ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Failed]);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        IReadOnlyList<ScriptedPlay> probes = [.. rig.Scripted.Plays.Skip(7)];
        Assert.Equal(
            [TimeSpan.FromMilliseconds(81400), TimeSpan.FromMilliseconds(111400)],
            probes.Select(p => p.StartedAt - PlayoutRig.StartAt));
        Assert.All(probes, p => Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(p.Path), StringComparison.Ordinal));
        Assert.Equal([(AsRunOutcome.Played, null), (AsRunOutcome.Skipped, AsRunReason.SinkUnavailable)], Outcomes(rig, 5, 6));
    }

    private static List<(AsRunOutcome? Outcome, AsRunReason? Reason)> Outcomes(PlayoutRig rig, params int[] indexes) =>
        [.. indexes.Select(i => rig.Records().Single(r => r.EntryIndex == i)).Select(r => (r.Outcome, r.Reason))];

    private static void AssertEndsByHardOut(PlayoutRig rig, RunningOrder order) =>
        Assert.Equal(0, rig.Scripted.Plays.Count(p => p.EndedAt > order.HardOutAt));
}
