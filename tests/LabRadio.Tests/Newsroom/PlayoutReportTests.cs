// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Tests.Workflow;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// What the build of the running order, the air of a programme and the as-run log report of their personas. A test that names the way of a
/// persona gives every state that it went through.
/// </summary>
public sealed class PlayoutReportTests
{
    private const string Waits = "waiting - 0";
    private const string ProgrammeId = "2026-12-15";
    private const string FirstBlock = "2026-12-15T0700";
    private const string SecondBlock = "2026-12-15T0900";
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(1);
    private static readonly DateTimeOffset s_dayEnd = PlayoutRig.StartAt + TimeSpan.FromHours(15);
    private static readonly DateTimeOffset s_second = PlayoutRig.StartAt + TimeSpan.FromHours(2);
    private static readonly TimeSpan s_probeInterval = TimeSpan.FromSeconds(30);

    private static SegmentResult News { get; } = new(
        SegmentKind.News,
        SegmentStatus.Ready,
        null,
        [
            new SegmentEntry(EntryKind.DateLine, new string('a', 64), 2, "Here is the news.", null, []),
            new SegmentEntry(EntryKind.Attribution, new string('b', 64), 1, "From an example paper. " + Marker, null, []),
            new SegmentEntry(EntryKind.NewsItem, new string('c', 64), 7, "The hall opens. " + Marker, "Example Paper", ["https://feed.example/a"]),
            new SegmentEntry(EntryKind.NewsItem, new string('d', 64), 6, "The dock opens. " + Marker, "Example Paper", ["https://feed.example/b"]),
        ]);

    private static SegmentResult NoNews { get; } = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    private static SegmentResult NoPairs { get; } = new(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, []);

    private static SegmentResult NoPodcast { get; } = new(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []);

    /// <summary>
    /// The build of a running order counts the ident, the links and the sign-off once the order is written. The date line and the attribution
    /// came with the news, so they are not counted.
    /// </summary>
    /// <param name="news">Whether the news has entries.</param>
    /// <param name="pairs">Whether there are pairs.</param>
    /// <param name="podcast">Whether there is an episode.</param>
    /// <param name="continuity">The way of the persona that builds.</param>
    [Theory]
    [InlineData(true, false, false, "waiting - 0, working 06:45 0, working 06:45 2, done 06:45 2")]
    [InlineData(false, true, false, "waiting - 0, working 06:45 0, working 06:45 3, done 06:45 3")]
    [InlineData(false, false, true, "waiting - 0, working 06:45 0, working 06:45 3, done 06:45 3")]
    [InlineData(true, true, true, "waiting - 0, working 06:45 0, working 06:45 4, done 06:45 4")]
    public async Task Continuity_RunningOrderIsWritten_CountsIdentLinksAndSignOffAsync(bool news, bool pairs, bool podcast, string continuity)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(
            news ? News : NoNews,
            pairs ? RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, 2) : NoPairs,
            podcast ? RunningOrderExecutorTests.Podcast() : NoPodcast);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        Assert.Equal(continuity, changes.Way(PersonaId.Continuity));
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A link or a sign-off without a recording is left out and not counted: that is the failure of the voice, not of the build.</summary>
    /// <param name="recordings">The number of lines that get a recording before the one that gets none.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Continuity_LineHasNoRecording_CountsTheOthersAndOnlyVoiceFailsAsync(int recordings)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, recordings), SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed)]);

        // Act
        await rig.RunningOrderAsync(News, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, 2), RunningOrderExecutorTests.Podcast());

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal("waiting - 0, working 06:45 0, working 06:45 3, done 06:45 3", changes.Way(PersonaId.Continuity));
        Assert.Equal([PersonaId.Voice], changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A build without content is done with nothing, and one without an ident counts only its other lines: here the sign-off.</summary>
    /// <param name="hasNews">Whether there is content.</param>
    /// <param name="speechReady">Whether the speech host was ready; a ready one gives no recording of the ident.</param>
    /// <param name="continuity">The way of the persona that builds the running order.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData(false, true, "waiting - 0, working 06:45 0, done 06:45 0")]
    [InlineData(true, false, "waiting - 0, working 06:45 0, done 06:45 0")]
    [InlineData(true, true, "waiting - 0, working 06:45 0, working 06:45 1, done 06:45 1", PersonaId.Voice)]
    public async Task Continuity_NoContentOrNoIdent_CountsTheOtherLinesAsync(bool hasNews, bool speechReady, string continuity, params PersonaId[] failed)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(hasNews ? News : NoNews, NoPairs, NoPodcast, new FakeWorkflowContext(ProgrammeRig.Window(speechReady)));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(hasNews ? ProgrammeOutcome.Written(ProgrammeId) : ProgrammeOutcome.Skipped(ProgrammeId, AsRunReason.ContentOmitted), outcome);
        Assert.Equal(continuity, changes.Way(PersonaId.Continuity));
        Assert.Equal(failed, changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A build that a fault, its time limit or a cancel of the run ends has failed and counts nothing, also when all of its lines have a
    /// recording. The time limit and the cancel also cut the transfer of the ident, which is the failure of the voice.
    /// </summary>
    /// <param name="fault">What ends the build.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData("the order cannot be written", PersonaId.Continuity)]
    [InlineData("no programme window", PersonaId.Continuity)]
    [InlineData("time limit", PersonaId.Continuity, PersonaId.Voice)]
    [InlineData("cancel", PersonaId.Continuity, PersonaId.Voice)]
    public async Task Continuity_BuildIsCut_FailsWithoutACountAsync(string fault, params PersonaId[] failed)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values[ProgrammeSettings.RunningOrderBudgetKey] = "00:00:10";
            values[DirectorSettings.CallBudgetKey] = "00:00:08";
            values[DirectorSettings.DownloadTimeoutKey] = "00:00:07";
        });
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bool cut = fault is "time limit" or "cancel";
        if (cut)
        {
            rig.Speech.ScriptAudio(AudioBehaviour.Stall, AudioBehaviour.Stall);
        }
        else if (fault == "the order cannot be written")
        {
            Directory.CreateDirectory(rig.OrderPath);
        }

        // Act
        Task<ProgrammeOutcome> build = rig.RunningOrderAsync(
            News,
            NoPairs,
            NoPodcast,
            fault == "no programme window" ? new FakeWorkflowContext() : null,
            cancel.Token);
        if (cut)
        {
            await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);
            if (fault == "cancel")
            {
                await cancel.CancelAsync();
            }
            else
            {
                // One transfer is shorter than the build may be, so the limit comes in its retry.
                rig.Time.Advance(TimeSpan.FromSeconds(7));
                await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);
                rig.Time.Advance(TimeSpan.FromSeconds(3));
            }
        }

        await Task.WhenAny(build);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(fault == "cancel", build.IsCanceled);
        Assert.Equal("waiting - 0, working 06:45 0, failed 06:45 0", changes.Way(PersonaId.Continuity));
        Assert.Equal(failed, changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A summary of the segments that cannot be written costs the programme nothing, and it is no failure of the build.</summary>
    [Fact]
    public async Task Continuity_SummaryCannotBeWritten_IsDoneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Directory.CreateDirectory(new StateRootPaths(rig.Host.StateRoot).Segments(ProgrammeId));

        // Act
        await rig.RunningOrderAsync(News, NoPairs, NoPodcast);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("Segment summary not written (", StringComparison.Ordinal));
        Assert.Equal("done 06:45 2", changes.Of(PersonaId.Continuity)[^1]);
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A preparation without content ends with one record and no programme: the build and the record are done, and playout waits.</summary>
    [Fact]
    public async Task Preparation_NoContent_RecordsOnceAndPlayoutWaitsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal("waiting - 0, working 06:45 0, done 06:45 0", changes.Way(PersonaId.Continuity));
        Assert.Equal("waiting - 0, working 06:45 0, working 06:45 1, done 06:45 1", changes.Way(PersonaId.AsRunRecord));
        Assert.Equal(Waits, changes.Way(PersonaId.Playout));
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>Each record is a piece of its own: that of a start, of an end and of a whole programme.</summary>
    [Fact]
    public async Task AsRun_EachRecord_IsOnePieceAndCountsOneAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(ProgrammeRig.Now);
        RunningOrder order = Marked(PlayoutRig.Order(s_hardOut));

        // Act
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await rig.Log.RecordProgrammeSkipAsync("2026-12-16", s_hardOut, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            "waiting - 0, working 06:45 0, working 06:45 1, done 06:45 1, working 06:45 1, working 06:45 2, done 06:45 2, working 06:45 2, working 06:45 3, done 06:45 3",
            rig.Newsroom.Way(PersonaId.AsRunRecord));
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertNoFetchedText();
    }

    /// <summary>A programme that has a record gets no record of the whole programme: the persona gets back what it had before.</summary>
    [Fact]
    public async Task AsRun_ProgrammeHasARecord_CountsNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(ProgrammeRig.Now);
        RunningOrder order = Marked(PlayoutRig.Order(s_hardOut));
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        bool written = await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, order.StartAt, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(written);
        Assert.Equal("done 06:45 1", rig.Newsroom.Of(PersonaId.AsRunRecord)[^1]);
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertNoFetchedText();
    }

    /// <summary>
    /// A record that cannot be written, or whose log cannot be read before it, is a failure without a count. It stays one after a record that
    /// is written.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="locked">Whether the log is there and nobody else can open it; else a folder has its name.</param>
    [Theory]
    [InlineData("started", false)]
    [InlineData("ended", false)]
    [InlineData("programme", false)]
    [InlineData("programme", true)]
    public async Task AsRun_RecordCannotBeWritten_FailsAsync(string record, bool locked)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(ProgrammeRig.Now);
        RunningOrder order = Marked(PlayoutRig.Order(s_hardOut));
        FileStream? held = null;
        if (locked)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.AsRun)!);
            held = new FileStream(rig.Paths.AsRun, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        }
        else
        {
            Directory.CreateDirectory(rig.Paths.AsRun);
        }

        // Act
        Exception? fault = await Record.ExceptionAsync(WriteAsync);
        if (held is not null)
        {
            await held.DisposeAsync();
        }
        else
        {
            Directory.Delete(rig.Paths.AsRun);
        }

        await WriteAsync().ConfigureAwait(true);

        // Assert
        Assert.NotNull(fault);
        Assert.Equal("waiting - 0, working 06:45 0, failed 06:45 0, working 06:45 0, working 06:45 1, failed 06:45 1", rig.Newsroom.Way(PersonaId.AsRunRecord));
        Assert.Equal([PersonaId.AsRunRecord], rig.Newsroom.Failed);
        rig.Newsroom.AssertNoFetchedText();

        Task WriteAsync() => record switch
        {
            "started" => rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken),
            "ended" => rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken),
            _ => rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, order.StartAt, AsRunReason.HardOut, TestContext.Current.CancellationToken),
        };
    }

    /// <summary>
    /// A programme is one piece from its start time, not from the moment at which playout begins to wait for it, and it has ended after its last
    /// entry. Each entry played counts, in a run that is started by hand too. The block has one minute, so the sign-off follows at once.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    [Theory]
    [InlineData("2026-12-15T0700")]
    [InlineData("2026-12-15.1")]
    public async Task Playout_EveryEntryPlays_CountsEachFromTheStartTimeAsync(string programmeId)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(ProgrammeRig.Now);
        await rig.WriteAsync(Marked(PlayoutRig.Order(PlayoutRig.StartAt.AddMinutes(1))) with { ProgrammeId = programmeId });
        if (programmeId == "2026-12-15.1")
        {
            await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(programmeId));
        }

        // Act
        await rig.AirAsync(programmeId);
        string playout = rig.Newsroom.Way(PersonaId.Playout);

        // Assert
        Assert.Equal(
            "waiting - 0, working 07:00 0, working 07:00 1, working 07:00 2, working 07:00 3, working 07:00 4, working 07:00 5, working 07:00 6, working 07:00 7, done 07:00 7",
            playout);
        Assert.Equal("done 07:00 14", rig.Newsroom.Of(PersonaId.AsRunRecord)[^1]);
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// An entry that does not play is a failure of playout alone; the programme goes on, and only the entries that played count. The entries
    /// that cannot play without the failed one did not play either.
    /// </summary>
    /// <param name="pairs">Whether the content is two pairs with a link; else three news items.</param>
    /// <param name="plays">The calls of the player, the probe of the sink first: <c>x</c> fails.</param>
    /// <param name="played">The number of entries that play.</param>
    /// <param name="records">The number of records.</param>
    [Theory]
    [InlineData(false, ".x", 7, 18)]
    [InlineData(false, "....x", 4, 13)]
    [InlineData(false, ".....x", 6, 15)]
    [InlineData(false, ".......x", 6, 14)]
    [InlineData(true, "..x", 6, 15)]
    [InlineData(true, "...x", 3, 12)]
    public async Task Playout_EntryDoesNotPlay_OnlyPlayoutFailsAsync(bool pairs, string plays, int played, int records)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(Marked(pairs ? PlayoutRig.TwoPairs(s_hardOut) : PlayoutRig.Order(s_hardOut)));
        Script(rig, plays);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal($"failed 07:00 {played}", rig.Newsroom.Of(PersonaId.Playout)[^1]);
        Assert.Equal((WorkState.Done, records), Last(rig, PersonaId.AsRunRecord));
        Assert.Equal([PersonaId.Playout], rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// An entry that is left out because it would end after the hard out is no failure, whether it is one item, the podcast unit or the whole
    /// programme. That holds too when a sink that did not answer at first took the time.
    /// </summary>
    /// <param name="podcast">Whether the content is an item and an episode of 10 min; else three news items.</param>
    /// <param name="hardOut">The time from the start to the hard out, in seconds.</param>
    /// <param name="plays">The calls of the player, the probe of the sink first: <c>x</c> fails.</param>
    /// <param name="played">The number of entries that play.</param>
    /// <param name="records">The number of records.</param>
    [Theory]
    [InlineData(false, 53, "", 6, 13)]
    [InlineData(true, 600, "", 5, 13)]
    [InlineData(false, 10, "", 0, 1)]
    [InlineData(false, 83, "x", 6, 13)]
    public async Task Playout_EntriesWouldEndAfterTheHardOut_NoPersonaFailsAsync(bool podcast, int hardOut, string plays, int played, int records)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        DateTimeOffset hardOutAt = PlayoutRig.StartAt + TimeSpan.FromSeconds(hardOut);
        await rig.WriteAsync(Marked(podcast ? PlayoutRig.NewsAndPodcast(hardOutAt, 10, 600) : PlayoutRig.Order(hardOutAt)));
        Script(rig, plays);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(AsRunReason.HardOut, Assert.Single(rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped).Select(r => r.Reason).Distinct()));
        Assert.Equal($"done 07:00 {played}", rig.Newsroom.Of(PersonaId.Playout)[^1]);
        Assert.Equal((WorkState.Done, records), Last(rig, PersonaId.AsRunRecord));
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// A sink that does not answer until the hard out, from the start or after some entries, is a failure of playout; one that answers a later
    /// probe in time is none.
    /// </summary>
    /// <param name="plays">The calls of the player, the probe of the sink first: <c>x</c> fails.</param>
    /// <param name="playout">The last state of playout.</param>
    /// <param name="records">The number of records.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData("xxxxxxxx", "failed 07:00 0", 1, PersonaId.Playout)]
    [InlineData(".....xxxxxxxx", "failed 07:00 4", 12, PersonaId.Playout)]
    [InlineData("xx", "done 07:00 7", 15)]
    public async Task Playout_SinkDoesNotAnswer_FailsOnlyWhenEntriesAreLostAsync(string plays, string playout, int records, params PersonaId[] failed)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(Marked(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromMinutes(3))));
        Script(rig, plays);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(playout, rig.Newsroom.Of(PersonaId.Playout)[^1]);
        Assert.Equal((WorkState.Done, records), Last(rig, PersonaId.AsRunRecord));
        Assert.Equal(failed, rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// The ident did not play in an earlier session, whatever the cause: it plays now, and everything after it, so nothing fails.
    /// </summary>
    /// <param name="outcome">The outcome of the ident in the earlier session.</param>
    /// <param name="reason">The reason of it.</param>
    [Theory]
    [InlineData(AsRunOutcome.Skipped, AsRunReason.HardOut)]
    [InlineData(AsRunOutcome.Failed, AsRunReason.PlayerFailed)]
    [InlineData(AsRunOutcome.Skipped, AsRunReason.SinkUnavailable)]
    [InlineData(AsRunOutcome.Interrupted, null)]
    public async Task Playout_IdentDidNotPlayBefore_AirsItAndTheRestAsync(AsRunOutcome outcome, AsRunReason? reason)
    {
        // Arrange
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Marked(PlayoutRig.Order(s_hardOut));
        await earlier.WriteAsync(order);
        await earlier.Log.RecordEntryAsync(order, order.Entries[0], outcome, reason, TestContext.Current.CancellationToken);
        using PlayoutRig rig = earlier.Restart(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(Enumerable.Repeat<AsRunOutcome?>(AsRunOutcome.Played, 7), rig.Records().Skip(1).Select(r => r.Outcome));
        Assert.Equal("done 07:05 7", rig.Newsroom.Of(PersonaId.Playout)[^1]);
        Assert.Equal("done 07:59 16", rig.Newsroom.Of(PersonaId.AsRunRecord)[^1]);
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// A running order that cannot be read is a failure of playout at once; then the block goes on air for its fill, of which there is none here.
    /// One whose programme has a record of an earlier session gets no record, so it is no failure.
    /// </summary>
    /// <param name="hasRecord">Whether the programme has a record.</param>
    /// <param name="playout">The way of playout.</param>
    /// <param name="record">The way of the persona that records.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData(false, "waiting - 0, failed 07:05 0, working 07:05 0, failed 07:05 0", "waiting - 0, working 07:05 0, working 07:05 1, done 07:05 1", PersonaId.Playout)]
    [InlineData(true, "waiting - 0, working 07:05 0, done 07:05 0", "waiting - 0, working 07:05 0, waiting - 0")]
    public async Task Playout_RunningOrderIsUnreadable_FailsAtOnceAsync(bool hasRecord, string playout, string record, params PersonaId[] failed)
    {
        // Arrange
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        await earlier.WriteUnreadableOrderAsync();
        if (hasRecord)
        {
            await earlier.RecordPlayedAsync(PlayoutRig.Order(s_hardOut), 1);
        }

        using PlayoutRig rig = earlier.Restart(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(playout, rig.Newsroom.Way(PersonaId.Playout));
        Assert.Equal(record, rig.Newsroom.Way(PersonaId.AsRunRecord));
        Assert.Equal(failed, rig.Newsroom.Failed);
        rig.Newsroom.AssertBlock(PlayoutRig.ProgrammeId);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// A <c>started</c> record that cannot be written keeps the entry off the air: both the record and playout have failed, playout with the
    /// time at which the programme began, a minute of probes before. The second try, which comes at once, fails in the same way.
    /// </summary>
    [Fact]
    public async Task Playout_StartedRecordCannotBeWritten_PlayoutAndRecordFailAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(Marked(PlayoutRig.Order(s_hardOut)));
        Directory.CreateDirectory(rig.Paths.AsRun);
        Script(rig, "xx");

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_probeInterval);
        await rig.Time.AdvanceTimerAsync(s_probeInterval);
        await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("waiting - 0, working 07:00 0, failed 07:00 0, working 07:01 0, failed 07:01 0", rig.Newsroom.Way(PersonaId.Playout));
        Assert.Equal("waiting - 0, working 07:01 0, failed 07:01 0, working 07:01 0, failed 07:01 0", rig.Newsroom.Way(PersonaId.AsRunRecord));
        Assert.Equal([PersonaId.Playout, PersonaId.AsRunRecord], rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>A fault before the programme can begin, here a running order that nobody else can open, is a failure of playout too.</summary>
    [Fact]
    public async Task Playout_FaultBeforeTheStart_FailsAtOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        await rig.WriteAsync(Marked(PlayoutRig.Order(s_hardOut)));
        using FileStream locked = new(rig.Paths.RunningOrder(PlayoutRig.ProgrammeId), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("waiting - 0, failed 07:05 0", rig.Newsroom.Way(PersonaId.Playout));
        Assert.Equal(["", PlayoutRig.ProgrammeId], rig.Newsroom.BlocksOf(PersonaId.Playout));
        Assert.Equal(Waits, rig.Newsroom.Way(PersonaId.AsRunRecord));
        Assert.Equal([PersonaId.Playout], rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// A programme whose time had passed at a restart is no work of playout. The records that end it are written now, so they count.
    /// </summary>
    /// <param name="cut">Whether a crash cut the programme in its date line; else nothing of it had begun.</param>
    /// <param name="records">The number of records that the restart writes.</param>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 7)]
    public async Task Playout_TimeHadPassedAtARestart_WaitsWhileTheRecordsCountAsync(bool cut, int records)
    {
        // Arrange
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Marked(PlayoutRig.Order(s_hardOut));
        await earlier.WriteAsync(order);
        if (cut)
        {
            await earlier.RecordPlayedAsync(order, 1);
            await earlier.Log.RecordStartedAsync(order, order.Entries[1], TestContext.Current.CancellationToken);
        }

        using PlayoutRig rig = earlier.Restart(s_hardOut + TimeSpan.FromMinutes(1), values => PlayoutRig.SetBlocks(values, onAirEnd: "08:00", "07:00"));

        // Act
        await rig.RunUntilIdleAsync(PlayoutRig.StartAt + TimeSpan.FromDays(1));

        // Assert
        Assert.Equal(Waits, rig.Newsroom.Way(PersonaId.Playout));
        Assert.Equal($"done 08:01 {records}", rig.Newsroom.Of(PersonaId.AsRunRecord)[^1]);
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// A programme that a crash cut in an item goes on after the restart: playout works from then on and counts what plays now. The cut item
    /// belongs to the time before, so it is no failure; its record is written now.
    /// </summary>
    [Fact]
    public async Task Playout_CutProgrammeGoesOn_CountsWhatPlaysNowAsync()
    {
        // Arrange
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Marked(PlayoutRig.Order(s_hardOut));
        await earlier.WriteAsync(order);
        await earlier.RecordPlayedAsync(order, 4);
        await earlier.Log.RecordStartedAsync(order, order.Entries[4], TestContext.Current.CancellationToken);
        using PlayoutRig rig = earlier.Restart(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal("waiting - 0, working 07:01 0, working 07:01 1, working 07:01 2, done 07:01 2", rig.Newsroom.Way(PersonaId.Playout));
        Assert.Equal((WorkState.Done, 7), Last(rig, PersonaId.AsRunRecord));
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// The start of a block on air makes playout and the as-run record count anew, for that block; the wait before it changes nothing. The
    /// second block begins a minute early, because nothing is left to play in the first one.
    /// </summary>
    [Fact]
    public async Task Playout_NextBlockStarts_CountsAnewForItAsync()
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(PlayoutRig.StartAt.AddMinutes(-1));
        await rig.WriteAsync(IdentAndItem(FirstBlock, PlayoutRig.StartAt, s_second));
        await rig.WriteAsync(IdentAndItem(SecondBlock, s_second, s_dayEnd));

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(
            "waiting - 0, working 07:00 0, working 07:00 1, working 07:00 2, done 07:00 2, waiting - 0, working 08:59 0, working 08:59 1, working 08:59 2, done 08:59 2",
            rig.Newsroom.Way(PersonaId.Playout));
        Assert.Equal(["", FirstBlock, "", SecondBlock], rig.Newsroom.BlocksOf(PersonaId.Playout));

        // The silence at the end of the first block is recorded for that block once the second one sounds.
        Assert.Equal(["", FirstBlock, "", SecondBlock, FirstBlock, SecondBlock], rig.Newsroom.BlocksOf(PersonaId.AsRunRecord));
        Assert.Equal((WorkState.Done, 5), Last(rig, PersonaId.AsRunRecord));
        Assert.Empty(rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>While the first block of the next day waits for its start, playout and the as-run record show what they did for the last one of this day.</summary>
    [Fact]
    public async Task Playout_NextDayWaitsForItsStart_KeepsTheCountUntilThenAsync()
    {
        // Arrange
        const string NextDay = "2026-12-16T0700";
        using PlayoutRig rig = TwoBlocks(s_second);
        await rig.WriteAsync(IdentAndItem(SecondBlock, s_second, s_dayEnd));
        await rig.WriteAsync(IdentAndItem(NextDay, PlayoutRig.StartAt.AddDays(1), s_second.AddDays(1)));
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.AdvanceUntilIdleAsync(PlayoutRig.StartAt.AddDays(1));
        PersonaState[] before = [.. rig.Newsroom.Kept[^1].Where(s => s.Id is PersonaId.Playout or PersonaId.AsRunRecord)];
        rig.Time.Advance(PlayoutRig.StartAt.AddDays(1) - rig.Time.GetUtcNow());
        await rig.AdvanceUntilIdleAsync(s_second.AddDays(1).AddMinutes(-1));

        // Assert
        Assert.Equal([(WorkState.Done, 2, SecondBlock), (WorkState.Done, 4, SecondBlock)], before.Select(s => (s.State, s.Count, s.Block)));
        Assert.EndsWith(", done 09:00 2, waiting - 0, working 07:00 0, working 07:00 1, working 07:00 2", rig.Newsroom.Way(PersonaId.Playout), StringComparison.Ordinal);
        Assert.Equal(["", SecondBlock, "", NextDay], rig.Newsroom.BlocksOf(PersonaId.Playout));

        // The silence at the end of the day is recorded for its last block once the next day sounds.
        Assert.Equal(["", SecondBlock, "", NextDay, SecondBlock, NextDay], rig.Newsroom.BlocksOf(PersonaId.AsRunRecord));
        Assert.Equal((WorkState.Done, 5), Last(rig, PersonaId.AsRunRecord));
        Assert.Empty(rig.Newsroom.Failed);
    }

    /// <summary>A block that goes on after a pause is the same block: playout and the as-run record count on.</summary>
    [Fact]
    public async Task Playout_BlockGoesOnAfterAPause_CountsOnAsync()
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(PlayoutRig.StartAt);
        await rig.WriteAsync(IdentAndItem(FirstBlock, PlayoutRig.StartAt, s_second));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(s_second);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_second.AddMinutes(-1));

        // Assert
        Assert.Equal(
            "waiting - 0, working 07:00 0, working 07:00 1, done 07:00 1, working 07:05 1, working 07:05 2",
            rig.Newsroom.Way(PersonaId.Playout));

        // Two records for each of the two entries, and one for the silence of the pause.
        Assert.Equal(["", FirstBlock], rig.Newsroom.BlocksOf(PersonaId.AsRunRecord));
        Assert.Equal((WorkState.Done, 5), Last(rig, PersonaId.AsRunRecord));
        Assert.Empty(rig.Newsroom.Failed);
    }

    /// <summary>
    /// A piece of fill on air is the work of two personas for the block on air: one chooses it and counts one piece, also with a link in it; the
    /// other one supplies its recordings and counts the pairs or the episode. The look into the file of an episode is a piece of its own.
    /// </summary>
    /// <param name="pairs">How many pairs are stored, with their English sentences; none for one episode.</param>
    /// <param name="recordings">The way of the persona that supplies.</param>
    [Theory]
    [InlineData(2, "waiting - 0, working 07:00 0, working 07:00 2, done 07:00 2")]
    [InlineData(0, "waiting - 0, working 07:00 0, done 07:00 0, working 07:00 0, working 07:00 1, done 07:00 1")]
    public async Task Fill_PieceForTheBlockOnAir_CountsForContinuityAndRecordingsAsync(int pairs, string recordings)
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(PlayoutRig.StartAt);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [.. Enumerable.Range(1, pairs).Select(i => (9000000L + i, i))]);
        await SeedEpisodesAsync(rig, pairs > 0 ? 0 : 1);

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.NotNull(fill);
        Assert.Equal("waiting - 0, working 07:00 0, working 07:00 1, done 07:00 1", rig.Newsroom.Way(PersonaId.Continuity));
        Assert.Equal(recordings, rig.Newsroom.Way(PersonaId.Recordings));
        Assert.Equal(["", FirstBlock], rig.Newsroom.BlocksOf(PersonaId.Continuity));
        Assert.Equal(["", FirstBlock], rig.Newsroom.BlocksOf(PersonaId.Recordings));
        rig.Newsroom.AssertOthersWaited(PersonaId.Continuity, PersonaId.Recordings);
    }

    /// <summary>A gap that nothing fills is the work of no persona, so a state does not change with each look.</summary>
    [Fact]
    public async Task Fill_NothingFits_NoPersonaWorksAsync()
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(PlayoutRig.StartAt);

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Null(fill);
        rig.Newsroom.AssertOthersWaited();
    }

    /// <summary>A damaged file of an episode is a failure of the recordings, also when the next episode fills the gap.</summary>
    [Fact]
    public async Task Fill_EpisodeFileIsDamaged_OnlyRecordingsFailAsync()
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(PlayoutRig.StartAt);
        EpisodeRecord[] episodes = await SeedEpisodesAsync(rig, 2);
        await File.WriteAllBytesAsync(rig.Paths.EpisodeFile(episodes[0].Sha256!), [1, 2, 3], TestContext.Current.CancellationToken);

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Equal([EpisodeStoreSeed.EpisodeId(2)], fill!.Entries[^1].RefIds);
        Assert.Equal(
            "waiting - 0, working 07:00 0, failed 07:00 0, working 07:00 0, failed 07:00 0, working 07:00 0, working 07:00 1, failed 07:00 1",
            rig.Newsroom.Way(PersonaId.Recordings));
        Assert.Equal("done 07:00 1", rig.Newsroom.Of(PersonaId.Continuity)[^1]);
        Assert.Equal([PersonaId.Recordings], rig.Newsroom.Failed);
    }

    /// <summary>
    /// A piece that cannot be added to the fill order is a failure of the persona that builds the programme, for the block on air; the
    /// recordings were there, and playout has nothing to play. The next block gets the piece.
    /// </summary>
    [Fact]
    public async Task Fill_FillOrderCannotBeWritten_OnlyContinuityFailsAsync()
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(s_second.AddMinutes(-1.5));
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(IdentAndItem(FirstBlock, PlayoutRig.StartAt, s_second));
        Directory.CreateDirectory(rig.Paths.FillOrder(FirstBlock));

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.StartsWith("waiting - 0, working 08:58 0, failed 08:58 0", rig.Newsroom.Way(PersonaId.Continuity), StringComparison.Ordinal);
        Assert.Equal(["", FirstBlock, SecondBlock], rig.Newsroom.BlocksOf(PersonaId.Continuity));
        Assert.Equal(["", SecondBlock], rig.Newsroom.BlocksOf(PersonaId.Recordings));
        Assert.Equal([PersonaId.Continuity], rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Continuity, PersonaId.Recordings, PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// Fill that cannot even be chosen, here because nobody else can open the fill order of another block, is the same failure at once, and the
    /// block stays on air.
    /// </summary>
    [Fact]
    public async Task Fill_ChoiceFails_ContinuityFailsAtOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = TwoBlocks(s_second.AddMinutes(-1.5));
        await rig.WriteAsync(IdentAndItem(FirstBlock, PlayoutRig.StartAt, s_second));
        using FileStream locked = new(rig.Paths.FillOrder("2026-12-16T0700"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_second.AddMinutes(-1));

        // Assert
        Assert.Equal("waiting - 0, failed 08:58 0", rig.Newsroom.Way(PersonaId.Continuity));
        Assert.Equal(["", FirstBlock], rig.Newsroom.BlocksOf(PersonaId.Continuity));
        Assert.Equal([PersonaId.Continuity], rig.Newsroom.Failed);
        Assert.StartsWith("working 08:58", rig.Newsroom.Of(PersonaId.Playout)[^1], StringComparison.Ordinal);
    }

    /// <summary>A stop of the host during an entry cuts the piece, so it has failed; a stop before the start time finds no piece.</summary>
    /// <param name="onAir">Whether the ident is on air; else playout waits for the start time.</param>
    /// <param name="playout">The way of playout.</param>
    [Theory]
    [InlineData(true, "waiting - 0, working 07:00 0, failed 07:00 0")]
    [InlineData(false, Waits)]
    public async Task Playout_HostStops_FailsOnlyOnAirAsync(bool onAir, string playout)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(onAir ? PlayoutRig.StartAt : ProgrammeRig.Now);
        await rig.WriteAsync(Marked(PlayoutRig.Order(s_hardOut)));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.FalseOnStop);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await (onAir
            ? rig.Scripted.WaitForBlockedAsync(TestContext.Current.CancellationToken)
            : rig.Time.WaitForTimerAsync(PlayoutRig.StartAt - ProgrammeRig.Now, TestContext.Current.CancellationToken)).ConfigureAwait(true);

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(playout, rig.Newsroom.Way(PersonaId.Playout));
        Assert.DoesNotContain(PersonaId.AsRunRecord, rig.Newsroom.Failed);
        rig.Newsroom.AssertOthersWaited(PersonaId.Playout, PersonaId.AsRunRecord);
    }

    /// <summary>
    /// A whole director whose programme does not play: without an audio sink only playout fails, and without time before the hard out no persona
    /// does. The work of the preparation stays done in both cases.
    /// </summary>
    /// <param name="noSink">Whether the sink does not answer; else the programme begins 2 s before its hard out.</param>
    /// <param name="playout">The way of playout.</param>
    /// <param name="record">The last state of the persona that records.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData(true, "waiting - 0, working 07:00 0, failed 07:00 0", "done 22:00 1", PersonaId.Playout)]
    [InlineData(false, "waiting - 0, working 21:59 0, done 21:59 0", "done 21:59 1")]
    public async Task Programme_NothingPlays_OnlyAMissingSinkIsAFailureAsync(bool noSink, string playout, string record, params PersonaId[] failed)
    {
        // Arrange: a probe interval that no other timer of the director has.
        TimeSpan probeInterval = TimeSpan.FromSeconds(33);
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder =>
        {
            builder.Configuration[PlayoutSettings.ProbeIntervalKey] = probeInterval.ToString();
            builder.Configuration[ProgrammeSettings.OnAirEndKey] = "22:00";
        });
        TrackingTimeProvider time = rig.Programme.Time;
        TimeSpan lead = PlayoutRig.StartAt - ProgrammeRig.Now;
        await rig.PrepareAsync();

        BlockPlayer player = rig.Programme.Services.GetRequiredService<BlockPlayer>();
        await Eventually.HoldsAsync(() => player.Current is { HasStarted: false });

        // Act
        if (noSink)
        {
            ((FakeAudioPlayer)rig.Programme.Services.GetRequiredService<IProcessRunner>()).ExitWith(1);
            time.Advance(lead);
            await time.WaitForTimerAsync(probeInterval, TestContext.Current.CancellationToken);
            time.StepWallClock(TimeSpan.FromHours(15));
            time.Advance(probeInterval);
        }
        else
        {
            time.StepWallClock(TimeSpan.FromHours(15) - TimeSpan.FromSeconds(2));
            time.Advance(lead);
        }

        await Eventually.HoldsAsync(() => player.Current is null);

        // Assert
        Assert.Equal(playout, rig.Changes.Way(PersonaId.Playout));
        Assert.Equal(record, rig.Changes.Of(PersonaId.AsRunRecord)[^1]);
        Assert.Equal("done 06:45 4", rig.Changes.Of(PersonaId.Continuity)[^1]);
        Assert.Equal(failed, rig.Changes.Failed);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>A rig with two blocks, 07:00 to 09:00 and 09:00 to 22:00, whose show is a lasting one.</summary>
    private static PlayoutRig TwoBlocks(DateTimeOffset now) => PlayoutRig.Create(now, values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "09:00"));

    private static RunningOrder IdentAndItem(string id, DateTimeOffset start, DateTimeOffset end) =>
        Marked(new RunningOrder(id, start, end, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5)]));

    /// <summary>One piece of fill for the first block, whose ident has played, in an hour.</summary>
    private static Task<RunningOrder?> FillAsync(PlayoutRig rig) => rig.Filler.FillAsync(
        new FillGap(rig.Timetable.BlocksOf(new DateOnly(2026, 12, 15))[0], TimeSpan.FromHours(1), LeadInDue: false, IsLate: false, HasIdentPlayed: true),
        ident: null,
        TestContext.Current.CancellationToken);

    /// <summary>Stores episodes of the lasting show of about a minute, numbered from 1; each aired on an earlier day, the first one longest ago.</summary>
    private static async Task<EpisodeRecord[]> SeedEpisodesAsync(PlayoutRig rig, int count)
    {
        EpisodeRecord[] episodes = [.. Enumerable.Range(1, count).Select(n => EpisodeStoreSeed.Episode(rig.StateRoot, n, new Uri("https://media.example/" + Marker), PlayoutRig.StartAt.AddDays(-5), storedFrames: 2500, tag: "episode " + n))];
        await EpisodeStoreSeed.WriteAsync(rig.StateRoot, episodes).ConfigureAwait(false);
        for (int n = 1; n <= count; n++)
        {
            await EpisodeStoreSeed.AsRunShowAsync(rig.StateRoot, "2026-12-13T0700", PlayoutRig.StartAt.AddDays(-2).AddMinutes(n), EpisodeStoreSeed.FeedId, EpisodeStoreSeed.EpisodeId(n), index: n).ConfigureAwait(false);
        }

        return episodes;
    }

    private static (WorkState State, int Count) Last(PlayoutRig rig, PersonaId persona)
    {
        PersonaState state = rig.Newsroom.Kept[^1].Single(s => s.Id == persona);
        return (state.State, state.Count);
    }

    /// <summary>The same running order with the marker in every text.</summary>
    private static RunningOrder Marked(RunningOrder order) =>
        order with { Entries = [.. order.Entries.Select(e => e with { DisplayText = e.DisplayText + " " + Marker })] };

    /// <summary>Queues the results of the player: <c>x</c> fails, every other sign plays.</summary>
    private static void Script(PlayoutRig rig, string plays) =>
        rig.Scripted.Script([.. plays.Select(play => play == 'x' ? ScriptedResult.Failed : ScriptedResult.Played)]);
}
