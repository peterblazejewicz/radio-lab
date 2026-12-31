// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Restart cases of playout: the as-run records of an earlier
/// session decide what plays after a restart. The standard running order, one minute after its start, with a late hard out.
/// </summary>
public sealed class PlayoutRestartTests
{
    private static readonly DateTimeOffset s_restartAt = PlayoutRig.StartAt + TimeSpan.FromMinutes(1);
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>After a restart following 5 ended entries, 0 of those 5 play again; the remaining entries play.</summary>
    [Fact]
    public async Task AirAsync_RestartAfterFiveEndedEntries_PlaysNoneOfThemAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1, 2, 3, 4);

        // Act
        await rig.AirAsync();

        // Assert
        IEnumerable<string> played = rig.Scripted.Plays.Select(p => p.Path);
        Assert.Equal(0, order.Entries.Take(5).Count(e => played.Contains(rig.AudioOf(e))));
        Assert.Equal([rig.AudioOf(order.Entries[5]), rig.AudioOf(order.Entries[6])], played.Skip(1));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>A failed entry (the attribution) gives the rest of its unit <c>skipped</c>, <c>unit_incomplete</c>.</summary>
    [Fact]
    public async Task AirAsync_EntryFails_SkipsRestOfItsUnitWithUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[2].Outcome, records[2].Reason));
        Assert.Equal((3, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (records[3].EntryIndex, records[3].Outcome, records[3].Reason));
        Assert.DoesNotContain(rig.AudioOf(order.Entries[3]), rig.Scripted.Plays.Select(p => p.Path));
    }

    /// <summary>
    /// A restart inside a unit, in the gap after its date line: no entry was cut, so the unit goes on with its attribution and the date
    /// line does not play again.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestartInsideUnit_GoesOnWithItsOpenEntriesAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(order.Entries.Skip(2).Select(rig.AudioOf), rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>A unit with no record (the restart came in the gap before it) plays from its start under the fit check.</summary>
    [Fact]
    public async Task AirAsync_RestartBeforeUnitRecorded_PlaysUnitFromItsStartAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1, 2, 3);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(order.Entries.Skip(4).Select(rig.AudioOf), rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(7, rig.Records().Count);
    }

    /// <summary>A broken first news unit (date line failed, rest <c>unit_incomplete</c>) skips every later news unit after a restart.</summary>
    [Fact]
    public async Task AirAsync_BrokenFirstNewsUnit_SkipsEveryLaterNewsUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 1);
        await RecordAsync(rig, order, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete, 2, 3);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal([4, 5, 6], rig.Records().Skip(4).Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records().Skip(4), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A restart after a podcast unit whose link failed and whose episode played: the unit counts as played, not
    /// <c>unit_incomplete</c>, so the sign-off plays after the probe and no ended entry plays again.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestartAfterFailedLinkAndPlayedEpisode_PlaysTheSignOffWithoutUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 1);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 2);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[3])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([0, 1, 2, 3], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.Equal((AsRunOutcome.Played, null), (rig.Records()[3].Outcome, rig.Records()[3].Reason));
        Assert.DoesNotContain(rig.Records(), r => r.Reason == AsRunReason.UnitIncomplete);
    }

    /// <summary>
    /// An episode behind a link that played is the only content left: it counts as content that may still play, so it airs after the
    /// first probe, and the sign-off after it.
    /// </summary>
    [Fact]
    public async Task AirAsync_LastContentBehindAPlayedLink_AirsAfterTheFirstProbeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.Paths.EpisodeFile(order.Entries[2].AudioKey), rig.AudioOf(order.Entries[3])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// The fit check of a unit whose link played counts the entries that are still to play: the episode fits before the hard out and
    /// airs, although the link and the episode together no longer fit.
    /// </summary>
    [Fact]
    public async Task AirAsync_OpenEntriesFitButNotTheWholeUnit_AirsTheOpenEntriesAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_restartAt + TimeSpan.FromSeconds(60), linkSeconds: 40, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(rig.Paths.EpisodeFile(order.Entries[2].AudioKey), rig.Scripted.Plays[1].Path);
        Assert.Equal(AsRunOutcome.Played, rig.Records().Single(r => r.EntryIndex == 2).Outcome);
        Assert.DoesNotContain(rig.Scripted.Plays, p => p.EndedAt > order.HardOutAt);
    }

    /// <summary>
    /// A podcast unit whose link ended <c>interrupted</c> and whose episode played counts as played, as one with a failed link does, so
    /// the sign-off airs.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestartAfterInterruptedLinkAndPlayedEpisode_PlaysTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Interrupted, null, 1);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 2);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[3])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal((AsRunOutcome.Played, null), (rig.Records()[3].Outcome, rig.Records()[3].Reason));
    }

    /// <summary>
    /// A link that did not play, as the player failed it or it was cut and could no longer play, with its episode still open: the link
    /// does not break the unit, so the episode airs, and the sign-off after it.
    /// </summary>
    /// <param name="outcome">The outcome of the link.</param>
    /// <param name="reason">The reason of the link.</param>
    [Theory]
    [InlineData(AsRunOutcome.Failed, AsRunReason.PlayerFailed)]
    [InlineData(AsRunOutcome.Interrupted, null)]
    public async Task AirAsync_RestartAfterALinkThatDidNotPlay_AirsTheEpisodeAndTheSignOffAsync(AsRunOutcome outcome, AsRunReason? reason)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, outcome, reason, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.Paths.EpisodeFile(order.Entries[2].AudioKey), rig.AudioOf(order.Entries[3])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal(
            [(2, AsRunOutcome.Played, null), (3, AsRunOutcome.Played, null)],
            rig.Records().Skip(2).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A first item, the last entry of the first news unit, that the player failed before the restart: the two entries that played before
    /// it do not make the unit played, so every later news unit and the sign-off are skipped <c>unit_incomplete</c> and nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_PlayerFailedTheFirstNewsItem_SkipsEveryLaterNewsUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1, 2);
        await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 3);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal([4, 5, 6], rig.Records().Skip(4).Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records().Skip(4), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// An attribution that two crashes cut plays again, from its start, and its unit goes on; the date line, which played before it, does
    /// not play again.
    /// </summary>
    [Fact]
    public async Task AirAsync_AttributionCutTwice_PlaysItAgainWithoutTheDateLineAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1);
        await RecordStartedAsync(rig, order, 2, 2);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(order.Entries.Skip(2).Select(rig.AudioOf), rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A cut ident that can no longer play: with 20 s to the hard out no content unit fits after it, and with 90 s the sink stays lost
    /// until none fits. The ident ends <c>interrupted</c>, every other entry is skipped with the reason of the programme, and no
    /// programme-level record is written.
    /// </summary>
    /// <param name="secondsLeft">The seconds from the restart to the hard out.</param>
    /// <param name="probes">The number of probes, all failed, before nothing fits.</param>
    /// <param name="expected">The reason of every entry but the ident.</param>
    [Theory]
    [InlineData(20, 0, AsRunReason.HardOut)]
    [InlineData(90, 2, AsRunReason.SinkUnavailable)]
    public async Task AirAsync_CutIdentThatCanNoLongerPlay_EndsTheProgrammeEntryByEntryAsync(int secondsLeft, int probes, AsRunReason expected)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_restartAt + TimeSpan.FromSeconds(secondsLeft));
        await rig.WriteAsync(order);
        await RecordStartedAsync(rig, order, 0);
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Failed, probes)]);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(probes, rig.Scripted.Plays.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.Equal((AsRunOutcome.Interrupted, null), (rig.Records()[0].Outcome, rig.Records()[0].Reason));
        Assert.All(rig.Records().Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, expected), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A cut link whose episode no longer fits ends <c>interrupted</c>, the episode is skipped <c>hard_out</c>, and the sign-off, which
    /// fits, airs after the news that played before the crash.
    /// </summary>
    [Fact]
    public async Task AirAsync_CutLinkWhoseEpisodeNoLongerFits_EndsItInterruptedAndAirsTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_restartAt + TimeSpan.FromSeconds(30), itemSeconds: 10, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1, 2, 3);
        await RecordStartedAsync(rig, order, 4);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[6])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal(
            [(4, AsRunOutcome.Interrupted, null), (5, AsRunOutcome.Skipped, AsRunReason.HardOut), (6, AsRunOutcome.Played, null)],
            rig.Records().Skip(4).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A restart in the pause of the only pair, whose English sentence no longer fits: no content unit played whole and no content was
    /// cut, so the sign-off is skipped too, <c>hard_out</c>, although it fits, and nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestOfTheOnlyContentUnitNoLongerFits_SkipsTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = OnePair(s_restartAt + TimeSpan.FromSeconds(20));
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(
            [(2, AsRunOutcome.Skipped, AsRunReason.HardOut), (3, AsRunOutcome.Skipped, AsRunReason.HardOut)],
            rig.Records().Skip(2).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A cut Japanese sentence whose unit holds a further pair that no longer fits, with no other content: the sign-off, which fits, airs
    /// although no content unit played whole.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestOfTheUnitOfACutSentenceNoLongerFits_AirsTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PairAndLongClip(s_restartAt + TimeSpan.FromSeconds(20));
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordStartedAsync(rig, order, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[4])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal(
            [
                (1, AsRunOutcome.Interrupted, null),
                (2, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                (3, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (4, AsRunOutcome.Played, null),
            ],
            rig.Records().Skip(1).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A Japanese sentence that the player failed just before a crash, so the rest of its unit has no record yet: at the next start that
    /// rest is skipped <c>unit_incomplete</c>, the later pair too, and the sign-off with it; nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_PlayerFailedAnEntryBeforeTheRestart_SkipsTheRestOfItsUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PairAndLongClip(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal([2, 3, 4], rig.Records().Skip(2).Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records().Skip(2), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A Japanese sentence that a stop or a crash cut and that already has its <c>ended</c> record, while its English one has none: at the
    /// next start only the English sentence is skipped <c>unit_incomplete</c>, and the rest of the unit and the sign-off air.
    /// </summary>
    /// <param name="outcome">The outcome of the Japanese sentence.</param>
    /// <param name="reason">The reason of the Japanese sentence.</param>
    [Theory]
    [InlineData(AsRunOutcome.Failed, AsRunReason.Shutdown)]
    [InlineData(AsRunOutcome.Interrupted, null)]
    public async Task AirAsync_RestartAfterARecordedCutSentence_SkipsOnlyItsEnglishOneAsync(AsRunOutcome outcome, AsRunReason? reason)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PairAndLongClip(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, outcome, reason, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[3]), rig.AudioOf(order.Entries[4])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal(
            [(2, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (3, AsRunOutcome.Played, null), (4, AsRunOutcome.Played, null)],
            rig.Records().Skip(2).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A phrase that an earlier start ended <c>interrupted</c> before a crash stopped its writes, so later entries have no record: the
    /// phrase does not play again, and nothing plays without it. After the ident every later entry is skipped <c>ident_unavailable</c>;
    /// after the date line the rest of the first news unit and all that depends on it are skipped <c>unit_incomplete</c>.
    /// </summary>
    /// <param name="interrupted">The index of the phrase; the entries before it played.</param>
    /// <param name="reason">The reason of the skipped entries.</param>
    /// <param name="skipped">The indexes of the skipped entries.</param>
    [Theory]
    [InlineData(0, AsRunReason.IdentUnavailable, 1, 2, 3, 4, 5, 6)]
    [InlineData(1, AsRunReason.UnitIncomplete, 2, 3, 4, 5, 6)]
    public async Task AirAsync_RestartAfterARecordedInterruptedPhrase_PlaysNothingAsync(int interrupted, AsRunReason reason, params int[] skipped)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, [.. Enumerable.Range(0, interrupted)]);
        await RecordAsync(rig, order, AsRunOutcome.Interrupted, null, interrupted);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(skipped, rig.Records().Skip(interrupted + 1).Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records().Skip(interrupted + 1), r => Assert.Equal((AsRunOutcome.Skipped, reason), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A running order found after its hard out with a unit that did not end whole: after a cut Japanese sentence its English one is
    /// skipped <c>unit_incomplete</c>, and so is every sentence after one that the player failed.
    /// </summary>
    /// <param name="cut">Whether a crash cut the Japanese sentence; else the player failed it.</param>
    /// <param name="outcome">The outcome of the Japanese sentence.</param>
    [Theory]
    [InlineData(true, AsRunOutcome.Interrupted)]
    [InlineData(false, AsRunOutcome.Failed)]
    public async Task AirAsync_FoundAfterTheHardOutWithoutTheJapaneseSentence_SkipsTheEnglishUnitIncompleteAsync(bool cut, AsRunOutcome outcome)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_hardOut + TimeSpan.FromMinutes(1));
        RunningOrder order = OnePair(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        if (cut)
        {
            await RecordStartedAsync(rig, order, 1);
        }
        else
        {
            await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 1);
        }

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(outcome, rig.Records()[1].Outcome);
        Assert.Equal(
            [(2, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (3, AsRunOutcome.Skipped, AsRunReason.HardOut)],
            rig.Records().Skip(2).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A podcast unit whose cut link could no longer play and whose episode was skipped <c>hard_out</c>: the link does not decide the
    /// reason of the unit, so the sign-off takes the reason of the episode.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestartAfterInterruptedLinkAndSkippedEpisode_SkipsTheSignOffWithTheEpisodesReasonAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Interrupted, null, 1);
        await RecordAsync(rig, order, AsRunOutcome.Skipped, AsRunReason.HardOut, 2);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal((3, AsRunOutcome.Skipped, AsRunReason.HardOut), (rig.Records()[3].EntryIndex, rig.Records()[3].Outcome, rig.Records()[3].Reason));
    }

    /// <summary>
    /// A running order found after its hard out: the cut entry, a phrase or content, ends <c>interrupted</c>, and every entry without a
    /// record is skipped <c>hard_out</c>, also in the unit of the cut one; after a cut ident it is <c>ident_unavailable</c>.
    /// </summary>
    /// <param name="played">The entries recorded played, from the first one on.</param>
    /// <param name="cut">Whether the entry after them has only its <c>started</c> record.</param>
    /// <param name="expected">The reasons of the entries that have no record.</param>
    [Theory]
    [InlineData(5, false, AsRunReason.HardOut, AsRunReason.HardOut)]
    [InlineData(4, true, AsRunReason.HardOut, AsRunReason.HardOut)]
    [InlineData(3, true, AsRunReason.HardOut, AsRunReason.HardOut, AsRunReason.HardOut)]
    [InlineData(1, true, AsRunReason.HardOut, AsRunReason.HardOut, AsRunReason.HardOut, AsRunReason.HardOut, AsRunReason.HardOut)]
    [InlineData(0, true, AsRunReason.IdentUnavailable, AsRunReason.IdentUnavailable, AsRunReason.IdentUnavailable, AsRunReason.IdentUnavailable, AsRunReason.IdentUnavailable, AsRunReason.IdentUnavailable)]
    public async Task AirAsync_FoundAfterTheHardOut_SkipsByWhatTheUnitHasRecordedAsync(int played, bool cut, params AsRunReason[] expected)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_hardOut + TimeSpan.FromMinutes(1));
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_hardOut, itemSeconds: 10, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, [.. Enumerable.Range(0, played)]);
        if (cut)
        {
            await RecordStartedAsync(rig, order, played);
        }

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(expected, rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped).Select(r => r.Reason!.Value));
        Assert.Equal(Enumerable.Range(played, cut ? 1 : 0), rig.Records().Where(r => r.Outcome == AsRunOutcome.Interrupted).Select(r => r.EntryIndex ?? -1));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A running order found after its hard out with a record of the first news entry and none of the ident: the ident is skipped
    /// <c>hard_out</c>, and the entries after it <c>ident_unavailable</c>, because the log does not show that the ident played.
    /// </summary>
    [Fact]
    public async Task AirAsync_FoundAfterTheHardOutWithoutTheIdentRecord_SkipsTheIdentHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_hardOut + TimeSpan.FromMinutes(1));
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_hardOut, itemSeconds: 10, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (2, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (3, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (4, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (5, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (6, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
            ],
            rig.Records().Skip(1).Select(r => (r.EntryIndex ?? -1, r.Outcome, r.Reason)));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A restart in the middle of a block, with the next block still to come: the block of now goes on with what has not ended, a cut
    /// phrase from its start and cut content not at all, nothing that has aired airs again, and the next block follows at its time.
    /// </summary>
    /// <param name="cut">The entry that the crash cut; those before it have played.</param>
    /// <param name="open">The entries that play after the restart.</param>
    [Theory]
    [InlineData(1, 1, 2, 3, 4, 5, 6)]
    [InlineData(3, 4, 5, 6)]
    public async Task ExecuteAsync_RestartInsideABlock_GoesOnThenAirsTheNextOneAsync(int cut, params int[] open)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt, values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00"));
        RunningOrder order = PlayoutRig.Order(second);
        await rig.WriteAsync(order);
        await rig.WriteAsync(PlayoutRig.TwoPairs(s_hardOut, "2026-12-15T0800") with { StartAt = second });
        await RecordAsync(rig, order, AsRunOutcome.Played, null, [.. Enumerable.Range(0, cut)]);
        await RecordStartedAsync(rig, order, cut);

        // Act
        await rig.RunUntilIdleAsync(s_hardOut);

        // Assert
        Assert.Equal(open.Select(i => rig.AudioOf(order.Entries[i])), rig.Scripted.Plays.Skip(1).Take(open.Length).Select(p => p.Path));
        Assert.Equal(second, rig.Scripted.Plays[open.Length + 1].StartedAt);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.Equal(cut == 3 ? [3] : [], rig.Records().Where(r => r.Outcome != AsRunOutcome.Played).Select(r => r.EntryIndex ?? -1));
        Assert.Equal(7, rig.Records("2026-12-15T0800").Count(r => r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>
    /// A host that was off during two whole blocks: the first one had begun, so each of its open entries gets a <c>hard_out</c>; the second
    /// one had no running order and gets one <c>missed_slot</c>. Each record is written once, although playout and the preparations both
    /// look at the passed blocks, and nothing plays.
    /// </summary>
    [Fact]
    public async Task StartAsync_HostWasOffDuringTwoBlocks_GivesEachItsRecordsOnceAsync()
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        RunningOrder order = PlayoutRig.Order(second);
        using TrackingTimeProvider time = new(PlayoutRig.StartAt.AddMinutes(210));
        FakeAudioPlayer runner = new();

        // Act
        using DirectorTestHost host = await StationRig.StartAsync(
            time,
            async root =>
            {
                await StateSeed.RunningOrderAsync(root, order).ConfigureAwait(false);
                await StationRig.RecordsAsync(root, StationRig.Played(order, 0, PlayoutRig.StartAt), StationRig.Played(order, 1, PlayoutRig.StartAt)).ConfigureAwait(false);
            },
            runner,
            values =>
            {
                DirectorTestHost.MakePodcastShowLasting(values);
                PlayoutRig.SetBlocks(values, "10:00", "07:00", "08:00");
            },
            b => b.Services.AddPreparationScheduler());

        // Playout waits for the end of the first block of the next day, and the preparations for the time of the first one.
        await time.WaitForTimerAsync(TimeSpan.FromHours(21.5), TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(TimeSpan.FromHours(20.25), TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<AsRunEntry> records = JsonLines.Read<AsRunEntry>(new StateRootPaths(host.StateRoot).AsRun, NullLogger.Instance);
        Assert.Equal(
            [
                .. Enumerable.Range(2, 5).Select(i => ("2026-12-15T0700", (int?)i, AsRunReason.HardOut, PlayoutRig.StartAt)),
                ("2026-12-15T0800", null, AsRunReason.MissedSlot, second),
            ],
            records.Skip(2).Select(r => (r.ProgrammeId, r.EntryIndex, r.Reason!.Value, r.ScheduledAt)).OrderBy(r => r.ProgrammeId, StringComparer.Ordinal).ThenBy(r => r.EntryIndex));
        Assert.Empty(runner.Starts);
    }

    /// <summary>The ident, one pair (Japanese 2 s, the 3 s pair pause, English 20 s), and the sign-off.</summary>
    private static RunningOrder OnePair(DateTimeOffset hardOutAt) =>
        new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            hardOutAt,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(2, 1, EntryKind.PairEnglish, 20, 0.5),
                PlayoutRig.Entry(3, 2, EntryKind.SignOff, 3, 0),
            ]);

    /// <summary>The ident, one unit of a pair (2 s each) and a further Japanese clip of 20 s, and the sign-off.</summary>
    private static RunningOrder PairAndLongClip(DateTimeOffset hardOutAt) =>
        new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            hardOutAt,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(2, 1, EntryKind.PairEnglish, 2, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.PairJapanese, 20, 0.5),
                PlayoutRig.Entry(4, 2, EntryKind.SignOff, 3, 0),
            ]);

    private static async Task RecordStartedAsync(PlayoutRig rig, RunningOrder order, params int[] indexes)
    {
        foreach (int index in indexes)
        {
            await rig.Log.RecordStartedAsync(order, order.Entries[index], TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    private static async Task RecordAsync(PlayoutRig rig, RunningOrder order, AsRunOutcome outcome, AsRunReason? reason, params int[] indexes)
    {
        foreach (int index in indexes)
        {
            await rig.Log.RecordEntryAsync(order, order.Entries[index], outcome, reason, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }
}
