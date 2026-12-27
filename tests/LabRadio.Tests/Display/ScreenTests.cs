// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using LabRadio.Contracts;
using LabRadio.Display;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Display;

/// <summary>Tests for what is on the screen in each condition, and for when the lost connection shows.</summary>
public sealed class ScreenTests
{
    private const string LostText = "No connection to the radio";
    private const string NextStartText = "Next programme: 2026-12-16 07:00 UTC";
    private const string IdleState = """{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":false,"next_start_at":"2026-12-16T07:00:00+00:00"}""";
    private static readonly DateTimeOffset s_nextStart = new(2026, 12, 16, 7, 0, 0, TimeSpan.Zero);
    private static readonly CueEvent s_cue = new("2026-12-15", 8, new DateTimeOffset(2026, 12, 15, 7, 3, 12, TimeSpan.Zero));

    /// <summary>Before the first answer the screen is empty.</summary>
    [Fact]
    public void Of_NoStateYet_IsEmpty()
    {
        // Arrange & Act
        Screen screen = Screen.Of(state: null, lost: false, failedTouch: false);

        // Assert
        Assert.Null(screen.Heading);
        Assert.Null(screen.Line);
        Assert.Null(screen.Cue);
        Assert.Null(screen.Entry);
    }

    /// <summary>On air the screen holds the entry with its cue, and no other text.</summary>
    [Fact]
    public void Of_OnAir_HoldsEntryAndCue()
    {
        // Arrange
        DisplayEntry entry = Pair("いぬ");

        // Act
        Screen screen = Screen.Of(OnAir(entry), lost: false, failedTouch: false);

        // Assert
        Assert.Null(screen.Heading);
        Assert.Null(screen.Line);
        Assert.Equal(s_cue, screen.Cue);
        Assert.Same(entry, screen.Entry);
    }

    /// <summary>The idle screen names the station and the next start, to the minute in UTC.</summary>
    /// <param name="nextStart">The next start in the reply.</param>
    [Theory]
    [InlineData("2026-12-16T07:00:00+00:00")]
    [InlineData("2026-12-16T07:00:59+00:00")]
    [InlineData("2026-12-16T16:00:00+09:00")]
    public void Of_Idle_NamesStationAndNextStart(string nextStart)
    {
        // Arrange
        DisplayState state = Idle(DateTimeOffset.Parse(nextStart, CultureInfo.InvariantCulture));

        // Act
        Screen screen = Screen.Of(state, lost: false, failedTouch: false);

        // Assert
        Assert.Equal("Lab Radio", screen.Heading);
        Assert.Equal(NextStartText, screen.Line);
        Assert.Null(screen.Cue);
        Assert.Null(screen.Entry);
    }

    /// <summary>The lost connection wins over every state, and nothing else is on the screen.</summary>
    /// <param name="phase">The phase of the last state; null when there was no answer yet.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("on_air")]
    [InlineData("idle")]
    public void Of_ConnectionLost_HoldsOnlyTheLostConnection(string? phase)
    {
        // Arrange
        DisplayState? state = phase switch
        {
            null => null,
            "on_air" => OnAir(Pair("いぬ")),
            _ => Idle(new DateTimeOffset(2026, 12, 16, 7, 0, 0, TimeSpan.Zero)),
        };

        // Act
        Screen screen = Screen.Of(state, lost: true, failedTouch: false);

        // Assert
        Assert.Null(screen.Heading);
        Assert.Equal(LostText, screen.Line);
        Assert.Null(screen.Cue);
        Assert.Null(screen.Entry);
    }

    /// <summary>The button shows when a mute is possible or mute is on, and names the change from the reported state.</summary>
    /// <param name="onAir">Whether an entry is on air.</param>
    /// <param name="muted">The reported mute state.</param>
    /// <param name="canMute">Whether a mute is possible.</param>
    /// <param name="button">The text on the button; null without one.</param>
    [Theory]
    [InlineData(true, false, true, "Mute")]
    [InlineData(true, true, true, "Unmute")]
    [InlineData(true, true, false, "Unmute")]
    [InlineData(true, false, false, null)]
    [InlineData(false, false, true, "Mute")]
    [InlineData(false, true, true, "Unmute")]
    [InlineData(false, true, false, "Unmute")]
    [InlineData(false, false, false, null)]
    public void Of_MuteState_HoldsButton(bool onAir, bool muted, bool canMute, string? button)
    {
        // Arrange
        DisplayState state = (onAir ? OnAir(Pair("いぬ")) : Idle(s_nextStart)) with { Muted = muted, CanMute = canMute };

        // Act
        Screen screen = Screen.Of(state, lost: false, failedTouch: false);

        // Assert
        Assert.Equal(button, screen.Button);
        Assert.Equal(button is null ? null : muted, screen.Muted);
        Assert.Null(screen.Message);
    }

    /// <summary>After a failed touch the message is on the screen beside everything else.</summary>
    /// <param name="onAir">Whether an entry is on air.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_FailedTouch_AddsMessage(bool onAir)
    {
        // Arrange
        DisplayState state = (onAir ? OnAir(Pair("いぬ")) : Idle(s_nextStart)) with { CanMute = true };

        // Act
        Screen screen = Screen.Of(state, lost: false, failedTouch: true);

        // Assert
        Assert.Equal("That did not work", screen.Message);
        Assert.Equal(Screen.Of(state, lost: false, failedTouch: false), screen with { Message = null });
    }

    /// <summary>The lost connection wins over the button and the message, also while mute is on.</summary>
    [Fact]
    public void Of_ConnectionLostWhileMuted_HoldsNoButtonAndNoMessage()
    {
        // Arrange
        DisplayState state = OnAir(Pair("いぬ")) with { Muted = true };

        // Act
        Screen screen = Screen.Of(state, lost: true, failedTouch: true);

        // Assert
        Assert.Equal(LostText, screen.Line);
        Assert.Null(screen.Entry);
        Assert.Null(screen.Button);
        Assert.Null(screen.Message);
    }

    /// <summary>The lost connection shows when the timeout has passed since the last answer, not before, whatever comes in place of an answer.</summary>
    /// <param name="status">The status of each reply, or null for a refused connection.</param>
    /// <param name="body">The body of each reply.</param>
    [Theory]
    [InlineData(null, "")]
    [InlineData(401, "")]
    [InlineData(403, "")]
    [InlineData(429, "")]
    [InlineData(500, IdleState)]
    [InlineData(200, "not a state")]
    public async Task Run_NoAnswerForTheTimeout_ShowsLostConnectionAsync(int? status, string body)
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(IdleState) };
        await rig.StartAndSettleAsync();
        await rig.StepAsync();
        rig.Answer = status is { } code ? DirectorClientRig.Reply(body, (HttpStatusCode)code) : DirectorClientRig.RefuseAsync;

        // Act
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(6000));
        string?[] beforeTimeout = [.. rig.Screens.Select(s => s.Line)];
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(6250));

        // Assert
        Assert.Equal([NextStartText], beforeTimeout);
        Assert.Equal([NextStartText, LostText], rig.Screens.Select(s => s.Line));
    }

    /// <summary>Two screens of equal content are equal, although each reply brings its own list of parts.</summary>
    [Fact]
    public void Equals_EqualParts_IsTrue()
    {
        // Arrange
        Screen first = Screen.Of(OnAir(Pair("いぬ")), lost: false, failedTouch: false);
        Screen second = Screen.Of(OnAir(Pair("いぬ")), lost: false, failedTouch: false);

        // Act
        bool equal = first == second;

        // Assert
        Assert.True(equal);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    /// <summary>A difference in any part of the content makes two screens different.</summary>
    [Fact]
    public void Equals_OtherContent_IsFalse()
    {
        // Arrange
        DisplayEntry entry = Pair("いぬ");
        Screen screen = Screen.Of(OnAir(entry), lost: false, failedTouch: false);
        DisplayState[] others =
        [
            OnAir(Pair("けん")),
            OnAir(Pair(null)),
            OnAir(entry with { Japanese = [.. entry.Japanese!.Reverse()] }),
            OnAir(entry with { Japanese = [entry.Japanese![0]] }),
            OnAir(entry with { Japanese = null }),
            OnAir(entry with { Kind = EntryKind.PairEnglish }),
            OnAir(entry with { Text = "Invented text" }),
            OnAir(entry with { English = "Invented English" }),
            OnAir(entry with { Credit = null }),
            OnAir(entry) with { Cue = s_cue with { EntryIndex = 9 } },
            Idle(new DateTimeOffset(2026, 12, 16, 7, 0, 0, TimeSpan.Zero)),
        ];

        // Act
        bool[] equal = [.. others.Select(state => Screen.Of(state, lost: false, failedTouch: false) == screen)];

        // Assert
        Assert.All(equal, Assert.False);
    }

    /// <summary>Two idle screens with different next starts are different.</summary>
    [Fact]
    public void Equals_OtherNextStart_IsFalse()
    {
        // Arrange
        Screen first = Screen.Of(Idle(new DateTimeOffset(2026, 12, 16, 7, 0, 0, TimeSpan.Zero)), lost: false, failedTouch: false);
        Screen second = Screen.Of(Idle(new DateTimeOffset(2026, 12, 17, 7, 0, 0, TimeSpan.Zero)), lost: false, failedTouch: false);

        // Act
        bool equal = first == second;

        // Assert
        Assert.False(equal);
    }

    /// <summary>A change of the button or the message alone makes two screens different.</summary>
    [Fact]
    public void Equals_OtherButtonOrMessage_IsFalse()
    {
        // Arrange
        DisplayState state = Idle(s_nextStart) with { CanMute = true };
        Screen screen = Screen.Of(state, lost: false, failedTouch: false);
        Screen[] others =
        [
            Screen.Of(state with { Muted = true }, lost: false, failedTouch: false),
            Screen.Of(state with { CanMute = false }, lost: false, failedTouch: false),
            Screen.Of(state, lost: false, failedTouch: true),
        ];

        // Act
        bool[] equal = [.. others.Select(other => other == screen)];

        // Assert
        Assert.All(equal, Assert.False);
    }

    private static DisplayEntry Pair(string? reading) =>
        new(EntryKind.PairJapanese, Text: null, [new ReadingPart("犬", reading), new ReadingPart("がいる。")], English: null, "Invented credit");

    private static DisplayState OnAir(DisplayEntry entry) => new(DisplayPhase.OnAir, s_cue, entry, Muted: false, CanMute: true, NextStartAt: null);

    private static DisplayState Idle(DateTimeOffset nextStart) => new(DisplayPhase.Idle, Cue: null, Entry: null, Muted: false, CanMute: false, nextStart);
}
