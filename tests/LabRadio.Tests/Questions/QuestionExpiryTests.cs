// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for the lifetime of a question on a fake clock: an answer in time ends its session, no answer ends it with the default at the
/// next sweep, and an answer at the end of the lifetime or later is refused, whether or not a sweep has run.
/// </summary>
public sealed class QuestionExpiryTests
{
    private const string Accepted = "accepted";
    private const string Answered = "answered";
    private const string Expired = "expired";
    private const string Yes = "yes";

    private static readonly Answer s_default = new("not_sure", Expired: true);
    private static readonly TimeSpan s_tick = TimeSpan.FromTicks(1);

    /// <summary>The responses that reached the sessions, in the order of their arrival.</summary>
    private readonly ConcurrentQueue<Answer> _responses = new();

    /// <summary>Holds each session between its response and its output.</summary>
    private readonly WorkflowHold _hold = new();

    /// <summary>An answer in time, also after a sweep that ended an older question, is accepted and ends the session with its choice.</summary>
    /// <param name="choice">The choice.</param>
    [Theory]
    [InlineData("yes")]
    [InlineData("no")]
    [InlineData("not_sure")]
    public async Task Answer_BeforeTheExpiry_EndsTheSessionWithTheAnswerAsync(string choice)
    {
        // Arrange
        this._hold.Release();
        using QuestionRig rig = await this.StartAsync();
        string older = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(15));
        string id = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        await rig.EndedAsync(older);

        // Act
        string reply = await rig.AnswerAsync(id, choice);

        // Assert
        Assert.Equal(Accepted, reply);
        Assert.Equal(Answered, await rig.EndedAsync(id));
        Assert.Equal([s_default, new Answer(choice, Expired: false)], this._responses);
    }

    /// <summary>
    /// A question that nobody answers ends with its default, marked expired, at the first sweep at or after its expiry. The sweeps are due
    /// 20 s and 40 s after the start, and the lifetime is 10 s.
    /// </summary>
    /// <param name="askedAfter">The seconds from the start to the question.</param>
    /// <param name="sweepAfter">The seconds from the expiry to the sweep that ends the question, at most one interval.</param>
    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(15, 15)]
    public async Task Sweep_NoAnswer_EndsTheSessionWithTheDefaultAsync(int askedAfter, int sweepAfter)
    {
        // Arrange
        this._hold.Release();
        using QuestionRig rig = await this.StartAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(askedAfter));
        string id = await rig.AskAsync();
        rig.Time.Advance(QuestionRig.Lifetime);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(sweepAfter));
        string end = await rig.EndedAsync(id);

        // Assert
        Assert.Equal(Expired, end);
        Assert.Equal([s_default], this._responses);
    }

    /// <summary>
    /// An answer to a question that a sweep has ended is refused, also when it is the default. The session still waits before its output
    /// then, so a second response would end it as failed.
    /// </summary>
    /// <param name="choice">The choice.</param>
    [Theory]
    [InlineData("yes")]
    [InlineData("no")]
    [InlineData("not_sure")]
    public async Task Answer_AfterTheExpiry_IsRefusedAndSendsNoSecondResponseAsync(string choice)
    {
        // Arrange
        using QuestionRig rig = await this.StartAsync();
        string id = await rig.AskAsync();
        rig.Time.Advance(QuestionRig.SweepInterval);
        await this._hold.Reached.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        string reply = await rig.AnswerAsync(id, choice);
        this._hold.Release();

        // Assert
        Assert.Equal(Expired, reply);
        Assert.Equal(Expired, await rig.EndedAsync(id));
        Assert.Equal([s_default], this._responses);
    }

    /// <summary>An answer one tick before the end of the lifetime is in time.</summary>
    [Fact]
    public async Task Answer_JustBeforeTheExpiry_IsAcceptedAsync()
    {
        // Arrange
        this._hold.Release();
        using QuestionRig rig = await this.StartAsync();
        string id = await rig.AskAsync();
        rig.Time.Advance(QuestionRig.Lifetime - s_tick);

        // Act
        string reply = await rig.AnswerAsync(id, Yes);

        // Assert
        Assert.Equal(Accepted, reply);
        Assert.Equal(Answered, await rig.EndedAsync(id));
    }

    /// <summary>An answer at exactly the end of the lifetime is too late, and the question ends with its default at the next sweep.</summary>
    [Fact]
    public async Task Answer_ExactlyAtTheExpiry_IsRefusedAsync()
    {
        // Arrange
        this._hold.Release();
        using QuestionRig rig = await this.StartAsync();
        string id = await rig.AskAsync();
        rig.Time.Advance(QuestionRig.Lifetime);

        // Act
        string reply = await rig.AnswerAsync(id, Yes);
        rig.Time.Advance(QuestionRig.SweepInterval - QuestionRig.Lifetime);

        // Assert
        Assert.Equal(Expired, reply);
        Assert.Equal(Expired, await rig.EndedAsync(id));
        Assert.Equal([s_default], this._responses);
    }

    /// <summary>An answer after the end of the lifetime is too late while no sweep has run, and the question ends with its default at the next one.</summary>
    [Fact]
    public async Task Answer_AfterTheExpiryBeforeTheSweep_IsRefusedAsync()
    {
        // Arrange
        this._hold.Release();
        using QuestionRig rig = await this.StartAsync();
        string id = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(15));

        // Act
        string reply = await rig.AnswerAsync(id, Yes);
        rig.Time.Advance(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal(Expired, reply);
        Assert.Equal(Expired, await rig.EndedAsync(id));
        Assert.Equal([s_default], this._responses);
    }

    /// <summary>
    /// A step of the wall clock does not move the expiry: after a step of one hour forward an answer just before it is accepted, and after
    /// a step back to one hour behind an answer at it and one after it are refused, and the next sweep ends both questions.
    /// </summary>
    [Fact]
    public async Task Answer_WallClockStepped_KeepsTheExpiryAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        string before = await rig.AskAsync();
        string at = await rig.AskAsync();
        string after = await rig.AskAsync();

        // Act
        rig.Time.StepWallClock(TimeSpan.FromHours(1));
        rig.Time.Advance(QuestionRig.Lifetime - s_tick);
        string beforeReply = await rig.AnswerAsync(before, Yes);
        rig.Time.StepWallClock(TimeSpan.FromHours(-2));
        rig.Time.Advance(s_tick);
        string atReply = await rig.AnswerAsync(at, Yes);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        string afterReply = await rig.AnswerAsync(after, Yes);
        rig.Time.Advance(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal(Accepted, beforeReply);
        Assert.Equal(Expired, atReply);
        Assert.Equal(Expired, afterReply);
        Assert.Equal(Answered, await rig.EndedAsync(before));
        Assert.Equal(Expired, await rig.EndedAsync(at));
        Assert.Equal(Expired, await rig.EndedAsync(after));
    }

    /// <summary>Starts a rig whose sessions record their response and then wait for the hold.</summary>
    private Task<QuestionRig> StartAsync() => QuestionRig.StartAsync(() => QuestionTestWorkflows.WaitsBeforeOutput(this._hold, this._responses));
}
