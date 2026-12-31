// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text.Json.Nodes;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// Tests for the states of the personas. Most of them read one persona as its state, its start time and its count, for example
/// <c>working 05:00 3</c>; the clock starts at 05:00 and moves only when a test says so.
/// </summary>
public sealed class NewsroomStatusTests : IDisposable
{
    private const string Waiting = "waiting - 0";

    private const string FirstBlock = "2026-12-29T0700";

    private const string SecondBlock = "2026-12-29T0900";

    private const string FaultLine = "Newsroom status: one report is lost (TimeoutException).";

    private static readonly DateTimeOffset s_start = new(2026, 12, 29, 5, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_start);

    private readonly ListLoggerProvider _logs = new();

    private readonly LoggerFactory _loggers;

    private readonly NewsroomStatus _status;

    /// <summary>Initializes a new instance of the <see cref="NewsroomStatusTests"/> class.</summary>
    public NewsroomStatusTests()
    {
        this._loggers = new LoggerFactory([this._logs]);
        this._status = this.Create(this._time);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        this._logs.Dispose();
    }

    /// <summary>Before any work, as after each start of the director, every persona waits; they stand in the order of their numbers.</summary>
    [Fact]
    public void States_NoWorkYet_EveryPersonaWaits()
    {
        // Arrange & Act
        ImmutableArray<PersonaState> states = Present(this._status);

        // Assert
        Assert.Equal(Enumerable.Range(1, 16), states.Select(s => (int)s.Id));
        Assert.Equal("Tape machines and messengers", states[0].Name);
        Assert.Equal("News Talks Editor", states[14].Name);
        Assert.Equal("Programme Planner", states[15].Name);
        Assert.All(states, s => Assert.Equal(Waiting, Text(s)));
    }

    /// <summary>A piece makes its own persona work from the time of its start, and no other one.</summary>
    [Fact]
    public void Begin_PersonaWaits_OnlyThisPersonaWorksFromNow()
    {
        // Arrange
        this.Pass(5);

        // Act
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.NewsWriting);

        // Assert
        Assert.Equal("working 05:05 0", this.Of(PersonaId.NewsWriting));
        Assert.Equal(15, Present(this._status).Count(s => Text(s) == Waiting));
    }

    /// <summary>The count grows while the piece goes on, and the start time stays.</summary>
    [Fact]
    public void Add_PieceIsOpen_CountGrowsAndTheWorkGoesOn()
    {
        // Arrange
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.Playout);
        work.Add(1);
        this.Pass(5);

        // Act
        work.Add(2);

        // Assert
        Assert.Equal("working 05:00 3", this.Of(PersonaId.Playout));
    }

    /// <summary>A piece that ends well makes the persona done, also when it passes nothing on; start time and count stay.</summary>
    /// <param name="count">What the piece adds.</param>
    /// <param name="expected">The persona after it.</param>
    [Theory]
    [InlineData(4, "done 05:00 4")]
    [InlineData(0, "done 05:00 0")]
    public void Done_OnlyPiece_PersonaIsDone(int count, string expected)
    {
        // Arrange
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.ItemFilter);
        work.Add(count);
        this.Pass(5);

        // Act
        work.Done();

        // Assert
        Assert.Equal(expected, this.Of(PersonaId.ItemFilter));
    }

    /// <summary>An exception leaves a piece without a word on its end, and that is a failure; what it added stays.</summary>
    [Fact]
    public void Dispose_ExceptionLeftThePiece_PersonaIsFailed()
    {
        // Arrange
        void Work()
        {
            using PersonaWork work = this._status.NoBlock.Begin(PersonaId.Continuity);
            work.Add(2);
            this.Pass(5);
            throw new OperationCanceledException();
        }

        // Act
        Assert.Throws<OperationCanceledException>(Work);

        // Assert
        Assert.Equal("failed 05:00 2", this.Of(PersonaId.Continuity));
    }

    /// <summary>The first word on the end of a piece counts: the disposal that always follows, and any later call, change nothing.</summary>
    /// <param name="undone">Whether the piece is undone; else it is done.</param>
    /// <param name="expected">The persona after it.</param>
    [Theory]
    [InlineData(false, "done 05:00 1")]
    [InlineData(true, Waiting)]
    public void Dispose_EndIsSaid_ChangesNothing(bool undone, string expected)
    {
        // Arrange
        PersonaWork work = this._status.NoBlock.Begin(PersonaId.Voice);
        work.Add(1);
        if (undone)
        {
            work.Undo();
        }
        else
        {
            work.Done();
        }

        ImmutableArray<PersonaState> ended = Present(this._status);

        // Act
        work.Dispose();
        work.Add(1);
        work.Fault();
        work.Undo();
        work.Done();

        // Assert
        Assert.Equal(expected, this.Of(PersonaId.Voice));
        Assert.True(ended == Present(this._status));
    }

    /// <summary>With several pieces at the same time the persona works from the start of the first to the end of the last.</summary>
    [Fact]
    public void Done_AnotherPieceIsOpen_PersonaWorksUntilTheLastEnd()
    {
        // Arrange
        using PersonaWork first = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        this.Pass(5);
        using PersonaWork second = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        string bothOpen = this.Of(PersonaId.FeedIntake);

        // Act
        first.Add(10);
        first.Done();
        string oneOpen = this.Of(PersonaId.FeedIntake);
        second.Add(3);
        second.Done();

        // Assert
        Assert.Equal("working 05:00 0", bothOpen);
        Assert.Equal("working 05:00 10", oneOpen);
        Assert.Equal("done 05:00 13", this.Of(PersonaId.FeedIntake));
    }

    /// <summary>A piece after a pause is new work with its own start time; the count goes on from the one before.</summary>
    [Fact]
    public void Begin_PersonaIsDone_WorksFromNowAndKeepsTheCount()
    {
        // Arrange
        this.Piece(PersonaId.AsRunRecord, count: 1);
        this.Pass(5);

        // Act
        using PersonaWork next = this._status.NoBlock.Begin(PersonaId.AsRunRecord);
        string open = this.Of(PersonaId.AsRunRecord);
        next.Add(1);
        next.Done();

        // Assert
        Assert.Equal("working 05:05 1", open);
        Assert.Equal("done 05:05 2", this.Of(PersonaId.AsRunRecord));
    }

    /// <summary>A failed piece shows after the work, also when a later piece succeeds.</summary>
    [Fact]
    public void Done_EarlierPieceFailed_PersonaIsFailed()
    {
        // Arrange
        this._status.NoBlock.Begin(PersonaId.Recordings).Dispose();
        this.Pass(5);

        // Act
        using PersonaWork later = this._status.NoBlock.Begin(PersonaId.Recordings);
        string open = this.Of(PersonaId.Recordings);
        later.Add(1);
        later.Done();

        // Assert
        Assert.Equal("working 05:05 0", open);
        Assert.Equal("failed 05:05 1", this.Of(PersonaId.Recordings));
    }

    /// <summary>A failed piece shows after the work, also when a piece that ran at the same time ends after it and succeeds.</summary>
    [Fact]
    public void Done_PieceAtTheSameTimeFailed_PersonaIsFailed()
    {
        // Arrange
        PersonaWork failing = this._status.NoBlock.Begin(PersonaId.Translation);
        using PersonaWork other = this._status.NoBlock.Begin(PersonaId.Translation);

        // Act
        failing.Dispose();
        string open = this.Of(PersonaId.Translation);
        other.Add(1);
        other.Done();

        // Assert
        Assert.Equal("working 05:00 0", open);
        Assert.Equal("failed 05:00 1", this.Of(PersonaId.Translation));
    }

    /// <summary>A fault does not end the piece: the persona works and counts on, and is failed at the end that is said to be good.</summary>
    [Fact]
    public void Fault_PieceIsOpen_PersonaWorksOnAndIsFailedAtTheEnd()
    {
        // Arrange
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.Playout);
        work.Add(1);

        // Act
        work.Fault();
        string afterFault = this.Of(PersonaId.Playout);
        work.Add(1);
        work.Done();

        // Assert
        Assert.Equal("working 05:00 1", afterFault);
        Assert.Equal("failed 05:00 2", this.Of(PersonaId.Playout));
    }

    /// <summary>A piece that could not start gives a failed persona with the time at which it should have started.</summary>
    [Fact]
    public void Fail_PersonaWaits_PersonaIsFailedFromNow()
    {
        // Arrange
        this.Pass(5);

        // Act
        this._status.NoBlock.Fail(PersonaId.Voice);

        // Assert
        Assert.Equal("failed 05:05 0", this.Of(PersonaId.Voice));
    }

    /// <summary>While another piece is open, one that could not start shows only after the work.</summary>
    [Fact]
    public void Fail_AnotherPieceIsOpen_PersonaIsFailedAtTheEnd()
    {
        // Arrange
        using PersonaWork open = this._status.NoBlock.Begin(PersonaId.Voice);
        this.Pass(5);

        // Act
        this._status.NoBlock.Fail(PersonaId.Voice);
        string afterFail = this.Of(PersonaId.Voice);
        open.Done();

        // Assert
        Assert.Equal("working 05:00 0", afterFail);
        Assert.Equal("failed 05:00 0", this.Of(PersonaId.Voice));
    }

    /// <summary>An undone piece gives the state, the start time and the count of before, whatever it added or reported.</summary>
    /// <param name="before">What the persona did before: nothing, a good piece or a failed one.</param>
    /// <param name="expected">The persona before the piece and after its undo.</param>
    [Theory]
    [InlineData("nothing", Waiting)]
    [InlineData("done", "done 05:00 2")]
    [InlineData("failed", "failed 05:00 0")]
    public void Undo_NoOtherPieceMeanwhile_GivesBackWhatWasBefore(string before, string expected)
    {
        // Arrange
        if (before == "done")
        {
            this.Piece(PersonaId.Pronunciation, count: 2);
        }
        else if (before == "failed")
        {
            this._status.NoBlock.Fail(PersonaId.Pronunciation);
        }

        string former = this.Of(PersonaId.Pronunciation);
        this.Pass(5);
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.Pronunciation);
        work.Add(1);
        work.Fault();

        // Act
        work.Undo();

        // Assert
        Assert.Equal(expected, former);
        Assert.Equal(expected, this.Of(PersonaId.Pronunciation));
        this.Piece(PersonaId.Pronunciation, count: 0);
        Assert.Equal(before == "failed" ? "failed" : "done", this.Of(PersonaId.Pronunciation).Split(' ')[0]);
    }

    /// <summary>When another piece began meanwhile, the undo takes only its own piece away: the work goes on from its first start.</summary>
    [Fact]
    public void Undo_AnotherPieceBeganMeanwhile_TakesOnlyThePieceAway()
    {
        // Arrange
        PersonaWork undone = this._status.NoBlock.Begin(PersonaId.Pronunciation);
        undone.Add(1);
        this.Pass(5);
        using PersonaWork other = this._status.NoBlock.Begin(PersonaId.Pronunciation);
        other.Add(4);

        // Act
        undone.Undo();
        string open = this.Of(PersonaId.Pronunciation);
        other.Done();

        // Assert
        Assert.Equal("working 05:00 4", open);
        Assert.Equal("done 05:00 4", this.Of(PersonaId.Pronunciation));
    }

    /// <summary>When another piece ended meanwhile, its end stays: its result, its count, and the start of the work that it was a part of.</summary>
    /// <param name="fails">Whether the other piece fails.</param>
    /// <param name="expected">The persona after the undo.</param>
    [Theory]
    [InlineData(false, "done 05:00 4")]
    [InlineData(true, "failed 05:00 4")]
    public void Undo_AnotherPieceEndedMeanwhile_KeepsItsEnd(bool fails, string expected)
    {
        // Arrange
        PersonaWork other = this._status.NoBlock.Begin(PersonaId.Pronunciation);
        this.Pass(5);
        PersonaWork undone = this._status.NoBlock.Begin(PersonaId.Pronunciation);
        other.Add(4);
        if (!fails)
        {
            other.Done();
        }

        other.Dispose();

        // Act
        undone.Undo();

        // Assert
        Assert.Equal(expected, this.Of(PersonaId.Pronunciation));
    }

    /// <summary>When all pieces of one stretch of work are undone, in either order, nothing of it stays.</summary>
    /// <param name="firstOneFirst">Whether the piece that began first is undone first.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undo_AllPiecesOfTheWork_GivesBackWhatWasBefore(bool firstOneFirst)
    {
        // Arrange
        this.Piece(PersonaId.Pronunciation, count: 2);
        this.Pass(5);
        PersonaWork first = this._status.NoBlock.Begin(PersonaId.Pronunciation);
        this.Pass(5);
        PersonaWork second = this._status.NoBlock.Begin(PersonaId.Pronunciation);

        // Act
        (firstOneFirst ? first : second).Undo();
        string oneOpen = this.Of(PersonaId.Pronunciation);
        (firstOneFirst ? second : first).Undo();

        // Assert
        Assert.Equal("working 05:05 2", oneOpen);
        Assert.Equal("done 05:00 2", this.Of(PersonaId.Pronunciation));
    }

    /// <summary>A tentative piece that an exception or a return leaves without a word is undone, not failed.</summary>
    [Fact]
    public void Dispose_TentativePieceWithoutAWord_GivesBackWhatWasBefore()
    {
        // Arrange
        this.Piece(PersonaId.Pronunciation, count: 2);
        this.Pass(5);
        PersonaWork work = this._status.NoBlock.BeginTentative(PersonaId.Pronunciation);
        string open = this.Of(PersonaId.Pronunciation);

        // Act
        work.Dispose();

        // Assert
        Assert.Equal("working 05:05 2", open);
        Assert.Equal("done 05:00 2", this.Of(PersonaId.Pronunciation));
    }

    /// <summary>A tentative piece whose end is said counts as any other: it is done, or failed after a fault.</summary>
    /// <param name="faulty">Whether the piece reports a fault.</param>
    /// <param name="expected">The persona after it.</param>
    [Theory]
    [InlineData(false, "done 05:00 1")]
    [InlineData(true, "failed 05:00 1")]
    public void Done_TentativePiece_Counts(bool faulty, string expected)
    {
        // Arrange
        using PersonaWork work = this._status.NoBlock.BeginTentative(PersonaId.Pronunciation);
        work.Add(1);
        if (faulty)
        {
            work.Fault();
        }

        // Act
        work.Done();

        // Assert
        Assert.Equal(expected, this.Of(PersonaId.Pronunciation));
    }

    /// <summary>The reset makes a persona without open work wait again, without a count, a start time or an earlier failure.</summary>
    [Fact]
    public void Reset_NoPieceIsOpen_PersonasWaitAndFailuresAreForgotten()
    {
        // Arrange
        this.Piece(PersonaId.Bulletin, count: 5);
        this._status.NoBlock.Fail(PersonaId.Voice);

        // Act
        this._status.ResetForPreparation();
        string[] reset = [this.Of(PersonaId.Bulletin), this.Of(PersonaId.Voice)];
        this.Pass(5);
        this.Piece(PersonaId.Voice, count: 1);

        // Assert
        Assert.Equal([Waiting, Waiting], reset);
        Assert.Equal("done 05:05 1", this.Of(PersonaId.Voice));
    }

    /// <summary>A piece that is open at the reset goes on from its start, but what it has added and will add is not in the new count.</summary>
    [Fact]
    public void Reset_PieceIsOpen_WorkGoesOnWithANewCount()
    {
        // Arrange
        using PersonaWork across = this._status.NoBlock.Begin(PersonaId.Recordings);
        across.Add(3);
        this.Pass(5);

        // Act
        this._status.ResetForPreparation();
        string reset = this.Of(PersonaId.Recordings);
        across.Add(4);
        string added = this.Of(PersonaId.Recordings);
        this.Piece(PersonaId.Recordings, count: 1);
        string other = this.Of(PersonaId.Recordings);
        across.Done();

        // Assert
        Assert.Equal("working 05:00 0", reset);
        Assert.Equal("working 05:00 0", added);
        Assert.Equal("working 05:00 1", other);
        Assert.Equal("done 05:00 1", this.Of(PersonaId.Recordings));
    }

    /// <summary>The end of a piece that was open at the reset counts for the state; an undo only takes the piece away.</summary>
    /// <param name="end">How the piece ends.</param>
    /// <param name="expected">The persona after it.</param>
    [Theory]
    [InlineData("done", "done 05:00 0")]
    [InlineData("failed", "failed 05:00 0")]
    [InlineData("undo", Waiting)]
    public void Reset_PieceIsOpen_ItsEndCountsForTheState(string end, string expected)
    {
        // Arrange
        this.Piece(PersonaId.Recordings, count: 2);
        PersonaWork across = this._status.NoBlock.Begin(PersonaId.Recordings);
        across.Add(3);
        this._status.ResetForPreparation();

        // Act
        if (end == "done")
        {
            across.Done();
        }
        else if (end == "undo")
        {
            across.Undo();
        }

        across.Dispose();

        // Assert
        Assert.Equal(expected, this.Of(PersonaId.Recordings));
    }

    /// <summary>The reset forgets the failures of before it, also a fault of a piece that is still open, but not a fault that comes after it.</summary>
    /// <param name="faultAfter">Whether the open piece reports a fault after the reset too.</param>
    /// <param name="expected">The persona after its work.</param>
    [Theory]
    [InlineData(false, "done 05:00 0")]
    [InlineData(true, "failed 05:00 0")]
    public void Reset_PieceIsOpen_ForgetsTheFaultsOfBefore(bool faultAfter, string expected)
    {
        // Arrange
        using PersonaWork across = this._status.NoBlock.Begin(PersonaId.Recordings);
        this._status.NoBlock.Fail(PersonaId.Recordings);
        across.Fault();
        this._status.ResetForPreparation();

        // Act
        if (faultAfter)
        {
            across.Fault();
        }

        across.Done();

        // Assert
        Assert.Equal(expected, this.Of(PersonaId.Recordings));
    }

    /// <summary>The persona that reads the feeds keeps its state and count at the reset; its next piece begins a new count.</summary>
    [Fact]
    public void Reset_FeedIntake_IsResetByItsNextPiece()
    {
        // Arrange
        this.Piece(PersonaId.FeedIntake, count: 42);
        this._status.NoBlock.Fail(PersonaId.FeedIntake);

        // Act
        this._status.ResetForPreparation();
        string kept = this.Of(PersonaId.FeedIntake);
        this.Pass(5);
        using PersonaWork next = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        string begun = this.Of(PersonaId.FeedIntake);
        next.Add(7);
        next.Done();
        string ended = this.Of(PersonaId.FeedIntake);
        this.Piece(PersonaId.FeedIntake, count: 1);

        // Assert
        Assert.Equal("failed 05:00 42", kept);
        Assert.Equal("working 05:05 0", begun);
        Assert.Equal("done 05:05 7", ended);
        Assert.Equal("done 05:05 8", this.Of(PersonaId.FeedIntake));
    }

    /// <summary>An undone piece also takes back the reset that it made: the old state shows again, and the piece after it makes the reset.</summary>
    [Fact]
    public void Undo_FirstPieceOfFeedIntakeAfterTheReset_GivesBackTheOldStateAndTheReset()
    {
        // Arrange
        this.Piece(PersonaId.FeedIntake, count: 42);
        this._status.ResetForPreparation();
        this.Pass(5);
        PersonaWork undone = this._status.NoBlock.Begin(PersonaId.FeedIntake);

        // Act
        undone.Undo();
        string former = this.Of(PersonaId.FeedIntake);
        this.Piece(PersonaId.FeedIntake, count: 7);

        // Assert
        Assert.Equal("done 05:00 42", former);
        Assert.Equal("done 05:05 7", this.Of(PersonaId.FeedIntake));
    }

    /// <summary>
    /// A read that is open at the reset counts on until the next one begins. That one makes the reset: from then on the old read adds
    /// nothing, its faults of before are forgotten, and its end counts for the state.
    /// </summary>
    /// <param name="faultAfter">Whether the old read reports a fault after the next one began.</param>
    /// <param name="expected">The persona after both reads.</param>
    [Theory]
    [InlineData(false, "done 05:00 7")]
    [InlineData(true, "failed 05:00 7")]
    public void Reset_FeedIntakeReads_TheNextPieceMakesTheReset(bool faultAfter, string expected)
    {
        // Arrange
        using PersonaWork old = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        old.Add(40);
        old.Fault();

        // Act
        this._status.ResetForPreparation();
        old.Add(2);
        string kept = this.Of(PersonaId.FeedIntake);
        this.Pass(5);
        using PersonaWork next = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        old.Add(1);
        string begun = this.Of(PersonaId.FeedIntake);
        if (faultAfter)
        {
            old.Fault();
        }

        next.Add(7);
        next.Done();
        old.Done();

        // Assert
        Assert.Equal("working 05:00 42", kept);
        Assert.Equal("working 05:00 0", begun);
        Assert.Equal(expected, this.Of(PersonaId.FeedIntake));
    }

    /// <summary>When the read that made the reset is undone, an older open read has its count and its faults again.</summary>
    /// <param name="faultMeanwhile">Whether the old read reports its fault while the other one is open; else before.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undo_OlderReadIsOpen_GivesBackItsCountAndItsFaults(bool faultMeanwhile)
    {
        // Arrange
        using PersonaWork old = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        old.Add(40);
        if (!faultMeanwhile)
        {
            old.Fault();
        }

        this._status.ResetForPreparation();
        PersonaWork undone = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        old.Add(2);
        if (faultMeanwhile)
        {
            old.Fault();
        }

        // Act
        undone.Undo();
        string open = this.Of(PersonaId.FeedIntake);
        old.Done();

        // Assert
        Assert.Equal("working 05:00 42", open);
        Assert.Equal("failed 05:00 42", this.Of(PersonaId.FeedIntake));
    }

    /// <summary>When an older read ended after the reset was made, the reset stays, also when the read that made it is undone.</summary>
    [Fact]
    public void Undo_OlderReadEndedAfterTheReset_KeepsTheReset()
    {
        // Arrange
        PersonaWork old = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        old.Add(40);
        this._status.ResetForPreparation();
        PersonaWork undone = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        old.Done();

        // Act
        undone.Undo();

        // Assert
        Assert.Equal("done 05:00 0", this.Of(PersonaId.FeedIntake));
    }

    /// <summary>A second reset while a read is open keeps what that read has counted, and the read after it begins a new count again.</summary>
    [Fact]
    public void Reset_FeedIntakeTwice_EachResetWaitsForItsNextPiece()
    {
        // Arrange
        this.Piece(PersonaId.FeedIntake, count: 42);
        this._status.ResetForPreparation();
        PersonaWork second = this._status.NoBlock.Begin(PersonaId.FeedIntake);
        second.Add(7);

        // Act
        this._status.ResetForPreparation();
        second.Done();
        string kept = this.Of(PersonaId.FeedIntake);
        this.Piece(PersonaId.FeedIntake, count: 1);

        // Assert
        Assert.Equal("done 05:00 7", kept);
        Assert.Equal("done 05:00 1", this.Of(PersonaId.FeedIntake));
    }

    /// <summary>
    /// A persona names the block of its work, also when the work has ended, and none before its first work and for work that belongs to no block.
    /// </summary>
    [Fact]
    public void Block_PieceAfterPiece_IsThatOfThePresentOrTheLastOne()
    {
        // Arrange
        string before = this.BlockOf(PersonaId.Recordings);

        // Act
        PersonaWork work = this._status.For(FirstBlock).Begin(PersonaId.Recordings);
        string open = this.BlockOf(PersonaId.Recordings);
        work.Done();
        string ended = this.BlockOf(PersonaId.Recordings);
        this._status.For(SecondBlock).Fail(PersonaId.Recordings);
        string failed = this.BlockOf(PersonaId.Recordings);
        this.Piece(PersonaId.Recordings, count: 1);

        // Assert
        Assert.Equal(["", FirstBlock, FirstBlock, SecondBlock, ""], [before, open, ended, failed, this.BlockOf(PersonaId.Recordings)]);
    }

    /// <summary>
    /// Of two pieces of work at once the persona names the block of the one that began last, also after that one has ended, while the earlier
    /// one goes on, and when both have ended. The next piece names its own block.
    /// </summary>
    /// <param name="laterEndsFirst">Whether the later piece ends before the earlier one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Block_TwoPiecesAtOnce_IsThatOfTheOneThatBeganLast(bool laterEndsFirst)
    {
        // Arrange
        PersonaWork earlier = this._status.For(FirstBlock).Begin(PersonaId.Voice);
        PersonaWork later = this._status.For(SecondBlock).BeginTentative(PersonaId.Voice);

        // Act
        string both = this.BlockOf(PersonaId.Voice);
        (laterEndsFirst ? later : earlier).Done();
        (string State, string Block) one = (this.Of(PersonaId.Voice), this.BlockOf(PersonaId.Voice));
        (laterEndsFirst ? earlier : later).Done();
        (string State, string Block) none = (this.Of(PersonaId.Voice), this.BlockOf(PersonaId.Voice));
        using PersonaWork next = this._status.For(FirstBlock).Begin(PersonaId.Voice);

        // Assert
        Assert.Equal(SecondBlock, both);
        Assert.Equal(("working 05:00 0", SecondBlock), one);
        Assert.Equal(("done 05:00 0", SecondBlock), none);
        Assert.Equal(FirstBlock, this.BlockOf(PersonaId.Voice));
    }

    /// <summary>
    /// The end of the first piece of three changes nothing for the block of the last one, which has ended before, and the second one does not
    /// take it either.
    /// </summary>
    [Fact]
    public void Block_LastOfThreePiecesEndsFirst_StaysWhenTheOthersEnd()
    {
        // Arrange
        PersonaWork first = this._status.For(FirstBlock).Begin(PersonaId.Voice);
        PersonaWork second = this._status.For(SecondBlock).Begin(PersonaId.Voice);
        PersonaWork third = this._status.For(FirstBlock).Begin(PersonaId.Voice);

        // Act
        third.Done();
        first.Done();
        string oneOpen = this.BlockOf(PersonaId.Voice);
        second.Done();

        // Assert
        Assert.Equal((FirstBlock, FirstBlock), (oneOpen, this.BlockOf(PersonaId.Voice)));
    }

    /// <summary>An undone piece gives back the block of before too: that of the ended work, or that of an earlier piece that goes on.</summary>
    /// <param name="earlierIsOpen">Whether the earlier piece goes on.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undo_PieceOfAnotherBlock_GivesBackTheBlockOfBefore(bool earlierIsOpen)
    {
        // Arrange
        using PersonaWork earlier = this._status.For(FirstBlock).Begin(PersonaId.Pronunciation);
        if (!earlierIsOpen)
        {
            earlier.Done();
        }

        PersonaWork undone = this._status.For(SecondBlock).BeginTentative(PersonaId.Pronunciation);
        string open = this.BlockOf(PersonaId.Pronunciation);

        // Act
        undone.Dispose();

        // Assert
        Assert.Equal(SecondBlock, open);
        Assert.Equal(FirstBlock, this.BlockOf(PersonaId.Pronunciation));
    }

    /// <summary>Another block alone is a change too: a client gets it, also when the state, the start time and the count are the same.</summary>
    [Fact]
    public void Subscribe_OnlyTheBlockIsAnother_GivesTheChange()
    {
        // Arrange
        this._status.For(FirstBlock).Fail(PersonaId.Voice);
        NewsroomChanges changes = new(this._status);

        // Act
        this._status.For(SecondBlock).Fail(PersonaId.Voice);

        // Assert
        Assert.Equal([("failed 05:00 0", FirstBlock), ("failed 05:00 0", SecondBlock)], changes.Kept.Select(states => (Text(states[8]), states[8].Block)));
    }

    /// <summary>
    /// The start of a preparation, that of a block on air and that of a broadcast day each make their own personas wait again, without a block.
    /// The one that reads the feeds keeps its state at each of them.
    /// </summary>
    /// <param name="start">What starts.</param>
    /// <param name="expected">The numbers of the personas that wait after it.</param>
    [Theory]
    [InlineData("preparation", 2, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14, 15)]
    [InlineData("block", 10, 11)]
    [InlineData("day", 16)]
    public void Reset_EveryPersonaHasWorked_MakesOnlyItsOwnPersonasWait(string start, params int[] expected)
    {
        // Arrange
        foreach (PersonaId persona in Enum.GetValues<PersonaId>())
        {
            this._status.For(FirstBlock).Fail(persona);
        }

        // Act
        this.Reset(start);

        // Assert
        ILookup<(string State, string Block), int> personas = Present(this._status).ToLookup(s => (Text(s), s.Block), s => (int)s.Id);
        Assert.Equal(expected, personas[(Waiting, "")]);
        Assert.Equal(Enumerable.Range(1, 16).Except(expected), personas[("failed 05:00 0", FirstBlock)]);
    }

    /// <summary>
    /// A persona at work for a block keeps its block, its count and its failures at a reset, those of its ended pieces too, and also when a
    /// piece without a block is open beside it. When it has ended its work, the next reset makes it wait.
    /// </summary>
    /// <param name="start">What starts.</param>
    /// <param name="persona">A persona that is reset then.</param>
    /// <param name="besideNoBlock">Whether a piece that belongs to no block is open too.</param>
    [Theory]
    [InlineData("preparation", PersonaId.Recordings, false)]
    [InlineData("preparation", PersonaId.Recordings, true)]
    [InlineData("block", PersonaId.AsRunRecord, false)]
    [InlineData("day", PersonaId.Timetable, false)]
    public void Reset_PersonaWorksForABlock_KeepsItsWork(string start, PersonaId persona, bool besideNoBlock)
    {
        // Arrange
        this._status.For(FirstBlock).Fail(persona);
        using PersonaWork? stock = besideNoBlock ? this._status.NoBlock.Begin(persona) : null;
        stock?.Add(4);
        PersonaWork work = this._status.For(FirstBlock).Begin(persona);
        work.Add(2);

        // Act
        this.Reset(start);
        (string State, string Block) kept = (this.Of(persona), this.BlockOf(persona));
        work.Add(1);
        work.Done();
        stock?.Done();
        (string State, string Block) ended = (this.Of(persona), this.BlockOf(persona));
        this.Reset(start);

        // Assert
        int count = besideNoBlock ? 6 : 2;
        Assert.Equal(($"working 05:00 {count}", FirstBlock), kept);
        Assert.Equal(($"failed 05:00 {count + 1}", FirstBlock), ended);
        Assert.Equal((Waiting, ""), (this.Of(persona), this.BlockOf(persona)));
    }

    /// <summary>Work for no block that is open at the reset goes on with a new count, and the block of the work before it is forgotten.</summary>
    [Fact]
    public void Reset_OnlyWorkForNoBlockIsOpen_CountsAnewAndForgetsTheBlock()
    {
        // Arrange
        PersonaWork stock = this._status.NoBlock.Begin(PersonaId.Recordings);
        using (PersonaWork work = this._status.For(FirstBlock).Begin(PersonaId.Recordings))
        {
            work.Add(3);
            work.Done();
        }

        string before = this.BlockOf(PersonaId.Recordings);

        // Act
        this._status.ResetForPreparation();

        // Assert
        Assert.Equal(FirstBlock, before);
        Assert.Equal(("working 05:00 0", ""), (this.Of(PersonaId.Recordings), this.BlockOf(PersonaId.Recordings)));
        stock.Done();
        Assert.Equal(("done 05:00 0", ""), (this.Of(PersonaId.Recordings), this.BlockOf(PersonaId.Recordings)));
    }

    /// <summary>A call after which every persona has the same state, start time and count as before leaves the states as they are.</summary>
    [Fact]
    public void States_CallWithoutAnEffect_AreTheSameOnes()
    {
        // Arrange
        this._status.ResetForPreparation();
        using PersonaWork open = this._status.NoBlock.Begin(PersonaId.Recordings);
        ImmutableArray<PersonaState> before = Present(this._status);
        this.Pass(5);

        // Act
        open.Add(0);
        open.Fault();
        PersonaWork undone = this._status.NoBlock.Begin(PersonaId.Recordings);
        undone.Undo();
        PersonaWork done = this._status.NoBlock.Begin(PersonaId.Recordings);
        done.Done();
        this._status.NoBlock.Fail(PersonaId.Recordings);
        this._status.ResetForPreparation();

        // Assert
        Assert.True(before == Present(this._status));
        this.Piece(PersonaId.Recordings, count: 1);
        Assert.False(before == Present(this._status));
    }

    /// <summary>
    /// A fault inside the status reaches no caller: the piece is lost, each call on it does nothing, and one line names the type of the fault
    /// and nothing else. The next piece counts again.
    /// </summary>
    [Fact]
    public void Begin_FaultInTheStatus_IsLoggedOnceByItsTypeAndLosesOnlyThePiece()
    {
        // Arrange
        FailingClock clock = new() { Fails = true };
        NewsroomStatus status = this.Create(clock);

        // Act
        using (PersonaWork lost = status.NoBlock.Begin(PersonaId.Playout))
        {
            clock.Fails = false;
            lost.Add(1);
            lost.Fault();
            lost.Done();
        }

        string afterFault = Text(Present(status)[9]);
        string[] lines = [.. this._logs.Messages];
        using PersonaWork next = status.NoBlock.Begin(PersonaId.Playout);

        // Assert
        Assert.Equal(Waiting, afterFault);
        Assert.Equal([FaultLine], lines);
        Assert.Equal("working 12:00 0", Text(Present(status)[9]));
    }

    /// <summary>A log provider that fails at the line of the fault does not reach the caller either.</summary>
    [Fact]
    public void Fail_FaultInTheStatusAndInTheLog_DoesNotReachTheCaller()
    {
        // Arrange
        using ThrowingLoggerProvider throwing = new("Newsroom status");
        this._loggers.AddProvider(throwing);
        NewsroomStatus status = this.Create(new FailingClock { Fails = true });

        // Act
        Exception? reached = Record.Exception(() => status.NoBlock.Fail(PersonaId.Voice));

        // Assert
        Assert.Null(reached);
        Assert.Equal([FaultLine], this._logs.Messages);
        Assert.Equal(Waiting, Text(Present(status)[8]));
    }

    /// <summary>A log that is slow holds back only the caller whose report was lost: another one still gets through while the line is written.</summary>
    [Fact]
    public void Fail_FaultInTheStatus_LogsWithoutHoldingUpOtherCallers()
    {
        // Arrange
        FailingClock clock = new() { Fails = true };
        NewsroomStatus? status = null;
        string? meanwhile = null;
        using LoggerFactory loggers = new([new CallbackLoggerProvider(() =>
        {
            clock.Fails = false;
            Task other = Task.Run(() => status!.NoBlock.Fail(PersonaId.Bulletin), TestContext.Current.CancellationToken);
            other.Wait(TestContext.Current.CancellationToken);
            meanwhile = Text(Present(status!)[3]);
        })]);
        status = new NewsroomStatus(PersonaCards.Load(), clock, loggers.CreateLogger<NewsroomStatus>());

        // Act
        status.NoBlock.Fail(PersonaId.Voice);

        // Assert
        Assert.Equal("failed 12:00 0", meanwhile);
    }

    /// <summary>
    /// Many callers at the same time: no report is lost, and a persona is never seen in a state that its open pieces rule out. Each caller
    /// checks this from inside its own open piece, so the order in which the callers run does not matter.
    /// </summary>
    [Fact]
    public void States_ManyCallersAtTheSameTime_LoseNoReportAndAgreeWithTheOpenPieces()
    {
        // Arrange
        const int Calls = 4000;

        // Act
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = TestContext.Current.CancellationToken }, i =>
        {
            using PersonaWork counted = this._status.NoBlock.Begin(PersonaId.FeedIntake);
            using PersonaWork undone = this._status.NoBlock.Begin(PersonaId.Pronunciation);
            int before = Present(this._status)[0].Count;
            counted.Add(2);
            undone.Add(1);
            ImmutableArray<PersonaState> open = Present(this._status);
            Assert.Equal(WorkState.Working, open[0].State);
            Assert.Equal(WorkState.Working, open[6].State);
            Assert.InRange(open[0].Count, before + 2, Calls * 2);
            Assert.All(open, s => Assert.Equal(s.State == WorkState.Waiting, s.StartedAt is null));
            if (i == Calls / 2)
            {
                this._status.NoBlock.Fail(PersonaId.Voice);
            }

            this.Piece(PersonaId.Voice, count: 1);
            counted.Done();
            undone.Undo();
        });

        // Assert
        Assert.Equal("done 05:00 8000", this.Of(PersonaId.FeedIntake));
        Assert.Equal(Waiting, this.Of(PersonaId.Pronunciation));
        Assert.Equal("failed 05:00 4000", this.Of(PersonaId.Voice));
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>
    /// A subscription starts with the states of the moment and then gives each change by itself, in the order in which they were made: the
    /// states of all personas after it.
    /// </summary>
    [Fact]
    public void Subscribe_PersonasHaveWorked_GivesThePresentStatesAndThenEachChange()
    {
        // Arrange
        this.Piece(PersonaId.Voice, count: 1);
        this.Pass(5);

        // Act
        NewsroomChanges changes = new(this._status);
        this.Piece(PersonaId.Voice, count: 2);
        this._status.NoBlock.Fail(PersonaId.Playout);
        this._status.ResetForPreparation();

        // Assert
        Assert.Equal(
            [
                "done 05:00 1, waiting - 0",
                "working 05:05 1, waiting - 0",
                "working 05:05 3, waiting - 0",
                "done 05:05 3, waiting - 0",
                "done 05:05 3, failed 05:05 0",
                "waiting - 0, failed 05:05 0",
            ],
            changes.Kept.Select(states => $"{Text(states[8])}, {Text(states[9])}"));
    }

    /// <summary>A report that changes nothing gives no change, so a client is not sent the same states twice.</summary>
    [Fact]
    public void Subscribe_ReportsWithoutAnEffect_GivesOnlyThePresentStates()
    {
        // Arrange
        using PersonaWork open = this._status.NoBlock.Begin(PersonaId.Recordings);

        // Act
        NewsroomChanges changes = new(this._status);
        open.Add(0);
        open.Fault();
        this._status.ResetForPreparation();

        // Assert
        Assert.Equal(["working 05:00 0"], changes.Kept.Select(states => Text(states[7])));
    }

    /// <summary>
    /// With many callers at the same time two clients get the same changes in the same order, and one that joins among them starts at one
    /// point of that order: it misses no later change and gets none twice.
    /// </summary>
    [Fact]
    public void Subscribe_ManyCallersAtTheSameTime_EveryClientGetsTheSameOrder()
    {
        // Arrange
        const int Rounds = 10;
        const int Calls = 200;
        NewsroomChanges first = new(this._status);
        NewsroomChanges second = new(this._status);
        NewsroomChanges? late = null;

        // Act
        for (int round = 0; round < Rounds; round++)
        {
            bool joins = round == Rounds / 2;
            Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = TestContext.Current.CancellationToken }, i =>
            {
                this.Piece((PersonaId)((i % 16) + 1), count: 1);
                if (joins && i == Calls / 2)
                {
                    late = new NewsroomChanges(this._status);
                }
            });

            // A round makes fewer changes than may wait for a reader.
            _ = (first.Kept, second.Kept, late?.Kept);
        }

        // Assert
        IReadOnlyList<ImmutableArray<PersonaState>> all = first.Kept;
        IReadOnlyList<ImmutableArray<PersonaState>> joined = late!.Kept;
        Assert.Equal(Rounds * Calls, all[^1].Sum(s => s.Count));
        Assert.True(all.SequenceEqual(second.Kept));
        Assert.True(all.TakeLast(joined.Count).SequenceEqual(joined));
        Assert.True(all[^1] == Present(this._status));
    }

    /// <summary>A piece that could not start is one change for a client: the persona fails, and does not work before it.</summary>
    [Fact]
    public void Subscribe_PersonaFailsAtOnce_GivesOneChange()
    {
        // Arrange
        NewsroomChanges changes = new(this._status);

        // Act
        this._status.NoBlock.Fail(PersonaId.Voice);

        // Assert
        Assert.Equal([Waiting, "failed 05:00 0"], changes.Kept.Select(states => Text(states[8])));
    }

    /// <summary>
    /// 1,024 states may wait for a subscriber. With one more it has fallen behind, and from then on it gets no other one, so what it reads has no
    /// gap; another subscriber gets them all.
    /// </summary>
    [Fact]
    public void Subscribe_OneMoreThan1024StatesWait_FallsBehindAndGetsNoLaterOne()
    {
        // Arrange
        NewsroomChanges other = new(this._status);
        using NewsroomSubscription slow = this._status.Subscribe();
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.Voice);
        for (int count = 1; count <= 1022; count++)
        {
            work.Add(1);
        }

        // Act
        bool atTheLimit = slow.FellBehind.IsCancellationRequested;
        int othersAtTheLimit = other.Kept.Count;
        work.Add(1);
        bool overTheLimit = slow.FellBehind.IsCancellationRequested;
        int othersOverTheLimit = other.Kept.Count;
        List<ImmutableArray<PersonaState>> read = [];
        while (read.Count <= 1024 && slow.Changes.TryRead(out ImmutableArray<PersonaState> states))
        {
            read.Add(states);
            work.Add(1);
        }

        // Assert
        Assert.Equal((false, true), (atTheLimit, overTheLimit));
        Assert.Equal([Waiting, .. Enumerable.Range(0, 1023).Select(count => $"working 05:00 {count}")], read.Select(states => Text(states[8])));
        Assert.Equal((1024, 1025, 1025 + 1024), (othersAtTheLimit, othersOverTheLimit, other.Kept.Count));
    }

    /// <summary>
    /// The report with which a client falls behind does not wait for what is done with that client: here that would wait for the return of the
    /// report, for ever.
    /// </summary>
    [Fact]
    public async Task Report_ClientFallsBehind_DoesNotWaitForItsEndAsync()
    {
        // Arrange
        TaskCompletionSource returned = new();
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using NewsroomSubscription slow = this._status.Subscribe();
        using CancellationTokenRegistration end = slow.FellBehind.Register(() =>
        {
            returned.Task.Wait(cancellationToken);
            ended.SetResult();
        });

        // Act
        using PersonaWork work = this._status.NoBlock.Begin(PersonaId.Voice);
        for (int count = 0; count < 1024; count++)
        {
            work.Add(1);
        }

        returned.SetResult();
        await ended.Task.WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(1024, Present(this._status)[8].Count);
    }

    /// <summary>A subscriber that has left is not counted any more and gets no change; the other one goes on.</summary>
    [Fact]
    public void Subscribe_SubscriberLeaves_GetsNoMoreChanges()
    {
        // Arrange
        NewsroomChanges stays = new(this._status);
        NewsroomChanges leaves = new(this._status);
        int before = this._status.OpenStreams;

        // Act
        leaves.Leave();
        leaves.Leave();
        this._status.NoBlock.Fail(PersonaId.Voice);

        // Assert
        Assert.Equal((2, 1), (before, this._status.OpenStreams));
        Assert.Single(leaves.Kept);
        Assert.Equal(2, stays.Kept.Count);
    }

    /// <summary>A client gets the states that the one status of the director has at that moment: all four states, the times in UTC.</summary>
    [Fact]
    public async Task Stream_PersonasHaveWorked_StartsWithThePresentStatesAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(new FakeTimeProvider(s_start));
        NewsroomStatus status = host.Services.GetRequiredService<NewsroomStatus>();
        status.ResetForPreparation();
        using PersonaWork working = status.For(FirstBlock).Begin(PersonaId.ItemFilter);
        working.Add(3);
        using PersonaWork done = status.NoBlock.Begin(PersonaId.NewsWriting);
        done.Done();
        status.For("2026-12-29.2").Fail(PersonaId.Bulletin);

        // Act
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host);
        await stream.NextAsync();
        JsonNode states = await stream.NextAsync();

        // Assert
        JsonNode expected = JsonNode.Parse("""
            [
              {"id":"item_filter","name":"Copytaster","state":"working","started_at":"2026-12-29T05:00:00+00:00","count":3,"block":"2026-12-29T0700"},
              {"id":"news_writing","name":"Sub-Editor","state":"done","started_at":"2026-12-29T05:00:00+00:00","count":0,"block":""},
              {"id":"bulletin","name":"Chief Sub-Editor","state":"failed","started_at":"2026-12-29T05:00:00+00:00","count":0,"block":"2026-12-29.2"},
              {"id":"story_choice","name":"Duty Editor","state":"waiting","started_at":null,"count":0,"block":""}
            ]
            """)!;
        JsonNode actual = new JsonArray([.. states["snapshot"]!["personas"]!.AsArray().Skip(1).Take(4).Select(p => p!.DeepClone())]);
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());
    }

    private NewsroomStatus Create(TimeProvider time) => new(PersonaCards.Load(), time, this._loggers.CreateLogger<NewsroomStatus>());

    private string Of(PersonaId persona) => Text(Present(this._status).Single(s => s.Id == persona));

    private string BlockOf(PersonaId persona) => Present(this._status).Single(s => s.Id == persona).Block;

    /// <summary>Makes the reset of one start: that of a preparation, of a block on air or of a broadcast day.</summary>
    private void Reset(string start)
    {
        Action reset = start switch
        {
            "preparation" => this._status.ResetForPreparation,
            "block" => this._status.ResetForBlock,
            _ => this._status.ResetForDay,
        };
        reset();
    }

    private void Pass(int minutes) => this._time.Advance(TimeSpan.FromMinutes(minutes));

    /// <summary>One whole piece that ends well.</summary>
    private void Piece(PersonaId persona, int count)
    {
        using PersonaWork work = this._status.NoBlock.Begin(persona);
        work.Add(count);
        work.Done();
    }

    /// <summary>A log provider that calls back at each line, on the thread that writes it.</summary>
    private sealed class CallbackLoggerProvider(Action callback) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => callback();
    }
}
