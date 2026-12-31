// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using LabRadio.Contracts;
using LabRadio.Display;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using DisplayProgram = LabRadio.Display.Program;

namespace LabRadio.Tests.Display;

/// <summary>
/// Tests for the picture of each screen, computed from the places of the drawn texts at two scales, for the frames and the log line of an
/// entry, for the touches of the button, and for the font of the machine. The sentences are invented.
/// </summary>
public sealed class ScreenViewTests
{
    /// <summary>The two scales, in pixels per millimetre.</summary>
    private const double Coarse = 4;
    private const double Fine = 7.5;

    private const double LeastReadingSize = 4;
    private const double LeastTextSize = 5;
    private const double LeastContrast = 4.5;
    private const double LeastButtonSize = 15;

    /// <summary>The font size of a sentence that is short enough.</summary>
    private const double LargestSize = 12;

    private const double Tolerance = DrawnText.Tolerance;

    private const string English = "Today the student went to the library.";
    private const string Credit = "Invented credit line; readings added";
    private const string Message = "That did not work";
    private const string Muted = "Muted";
    private const string FirstState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":1,"started_at":"2026-12-15T07:00:00+00:00"},"entry":{"kind":"news_item","text":"First invented text.","japanese":null,"english":null,"credit":null},"next_start_local":null}""";
    private const string SecondState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":2,"started_at":"2026-12-15T07:01:00+00:00"},"entry":{"kind":"news_item","text":"Second invented text.","japanese":null,"english":null,"credit":null},"muted":true,"can_mute":true,"next_start_local":null}""";

    /// <summary>The intervals of the two clients, and the time after which an answer counts as missing.</summary>
    private static readonly TimeSpan s_directorInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan s_speakerInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan s_messageTime = TimeSpan.FromSeconds(5);
    private static readonly ReadingPart[] s_sentence =
        [new("今日", "きょう"), new("は"), new("大学生", "だいがくせい"), new("が「"), new("図書館", "としょかん"), new("」へ"), new("行", "い"), new("きました。")];

    /// <summary>A sentence whose reading is wider than its part.</summary>
    private static readonly ReadingPart[] s_wideReading = [new("この"), new("館", "やかたやかた"), new("です。")];

    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 7, 3, 12, TimeSpan.Zero);

    /// <summary>Gets the kinds of screen with their texts from top to bottom.</summary>
    public static TheoryData<string, string[]> Screens => new()
    {
        { "empty", [] },
        { "pair", ["今日は大学生が「図書館」へ行きました。", Credit] },
        { "pair_with_english", ["今日は大学生が「図書館」へ行きました。", English, Credit] },
        { "news", ["The ferry adds a late run.", "Invented Source"] },
        { "phrase", ["Next, a sentence."] },
        { "idle", ["Lab Radio", "Next programme: 2026-12-16 07:00"] },
        { "paused", ["Lab Radio", "The broadcast is paused"] },
        { "nothing_planned", ["Lab Radio"] },
        { "lost", ["No connection to the radio"] },
        { "pair_with_mute", ["今日は大学生が「図書館」へ行きました。", Credit, "Mute"] },
        { "idle_with_unmute", ["Lab Radio", "Next programme: 2026-12-16 07:00", Muted, "Unmute"] },
        { "lost_with_unmute", ["No connection to the radio", Muted, "Unmute"] },
    };

    /// <summary>
    /// Each screen holds its texts whole, each one inside its own area, and no area leaves the screen or covers another: they stand one under
    /// the other, only the mark of the mute stands at the left of the button.
    /// </summary>
    /// <param name="screen">The screen.</param>
    /// <param name="texts">Its texts.</param>
    [Theory]
    [MemberData(nameof(Screens))]
    public async Task Show_EachScreen_DrawsItsTextsWholeAsync(string screen, string[] texts)
    {
        // Arrange & Act
        IReadOnlyList<DrawnText> drawn = await HeadlessScreen.RunAsync(Coarse, window => Show(window, screen));

        // Assert
        Assert.Equal(texts, drawn.Select(text => text.Text));
        Assert.All(drawn, text => text.AssertInside());
        Assert.All(drawn, text => Assert.True(new Rect(0, 0, 176, 125).Contains(text.Area), $"{text.Area}"));
        Assert.All(drawn.Zip(drawn.Skip(1)), pair => Assert.True(
            pair.First.Text == Muted ? pair.First.Area.Right <= pair.Second.Area.Left : pair.First.Area.Bottom <= pair.Second.Area.Top,
            $"{pair.First.Area} {pair.Second.Area}"));
    }

    /// <summary>After another screen nothing of the one before is left, the button included.</summary>
    [Fact]
    public async Task Show_ScreenAfterScreen_LeavesNothingOfTheFirstAsync()
    {
        // Arrange
        string[] order = ["pair_with_english", "news", "phrase", "idle_with_unmute", "idle", "pair_with_mute", "pair", "lost_with_unmute", "lost", "empty"];

        // Act
        List<(string[] Texts, bool HasButton)> drawn = await HeadlessScreen.RunAsync(
            Coarse,
            window => order.Select(name => (Show(window, name).Select(text => text.Text).ToArray(), window.Button is not null)).ToList());

        // Assert
        Assert.Equal(order.Select(name => Screens.Single(row => row.Data.Item1 == name).Data.Item2), drawn.Select(screen => screen.Texts));
        Assert.Equal([false, false, false, true, false, true, false, true, false, false], drawn.Select(screen => screen.HasButton));
    }

    /// <summary>
    /// The button names the change from the reported mute state, and while the speaker is muted the mark stands beside it. The message of a
    /// failed touch takes the place of the mark, and it shows without a button too. The entry stays as it is all the time.
    /// </summary>
    [Fact]
    public async Task ShowButton_StateAfterState_ShowsButtonMarkAndMessageAsync()
    {
        // Arrange
        (bool? Muted, bool FailedTouch)[] states = [(false, false), (false, true), (false, false), (true, false), (true, true), (true, false), (null, true), (null, false)];

        // Act
        (IReadOnlyList<DrawnText> entry, List<(IReadOnlyList<DrawnText> Texts, bool HasButton)> drawn) = await HeadlessScreen.RunAsync(
            Coarse,
            window => (window.Show(ScreenOf("pair")), states.Select(state => (window.ShowButton(state.Muted, state.FailedTouch), window.Button is not null)).ToList()));

        // Assert
        string[][] expected = [["Mute"], [Message, "Mute"], ["Mute"], [Muted, "Unmute"], [Message, "Unmute"], [Muted, "Unmute"], [Message], []];
        Assert.Equal(expected, drawn.Select(state => state.Texts.Skip(entry.Count).Select(text => text.Text)));
        Assert.Equal([true, true, true, true, true, true, false, false], drawn.Select(state => state.HasButton));
        Assert.All(drawn, state => Assert.Equal(entry.Select(text => (text.Text, text.Area)), state.Texts.Take(entry.Count).Select(text => (text.Text, text.Area))));
    }

    /// <summary>Each reading stands above its own part, with the same middle, also when it is the wider one, and a part without a reading has none.</summary>
    /// <param name="scale">The scale.</param>
    /// <param name="wide">Whether a reading is wider than its part.</param>
    /// <param name="expected">The readings.</param>
    [Theory]
    [InlineData(Coarse, false, "きょう だいがくせい としょかん い")]
    [InlineData(Fine, false, "きょう だいがくせい としょかん い")]
    [InlineData(Coarse, true, "やかたやかた")]
    public async Task Show_PairWithReadings_CentresEachReadingAboveItsPartAsync(double scale, bool wide, string expected)
    {
        // Arrange
        ReadingPart[] parts = wide ? s_wideReading : s_sentence;
        Screen screen = Entry(Pair(parts));

        // Act
        IReadOnlyList<DrawnText> drawn = await HeadlessScreen.RunAsync(scale, window => window.Show(screen));

        // Assert
        PlacedText[] readings = [.. drawn[0].Placed.Where(piece => piece.IsReading)];
        Assert.Equal(expected.Split(' '), readings.Select(piece => piece.Text));
        Assert.All(readings, reading =>
        {
            PlacedText below = Assert.Single(drawn[0].Placed, piece => !piece.IsReading && piece.Part == reading.Part);
            Assert.Equal(parts[reading.Part], new ReadingPart(below.Text, reading.Text));
            Assert.Equal(below.Bounds.Center.X, reading.Bounds.Center.X, Tolerance);
            Assert.Equal(below.Bounds.Top, reading.Bounds.Bottom, Tolerance);
        });
        Assert.All(drawn[0].Placed.Zip(drawn[0].Placed.Skip(1)), pair => Assert.False(Overlap(pair.First.Bounds, pair.Second.Bounds), $"{pair}"));
    }

    /// <summary>
    /// An entry stands at the top left, and its Japanese keeps place and size when the English is added; the lines of the display's own stand
    /// in the middle.
    /// </summary>
    [Fact]
    public async Task Show_EntryAndOwnLines_HaveTheirPlacesAsync()
    {
        // Arrange
        const double Pixel = 1 / Coarse;
        string[] screens = ["idle", "pair", "pair_with_english", "lost"];

        // Act
        IReadOnlyList<DrawnText>[] drawn = await HeadlessScreen.RunAsync(Coarse, window => screens.Select(name => window.Show(ScreenOf(name))).ToArray());

        // Assert
        Assert.All(drawn[0].Concat(drawn[3]), text => Assert.Equal(176 / 2, text.Area.Center.X, Pixel));
        Assert.Equal(drawn[0][0].Area.Bottom + 2, drawn[0][1].Area.Top, Pixel);
        Assert.All(drawn[1].Concat(drawn[2]), text => Assert.Equal(4, text.Area.Left, Pixel));
        Assert.Equal(4, drawn[1][0].Area.Top, Pixel);
        Assert.Equal(drawn[1][0].Area, drawn[2][0].Area);
        Assert.Equal(drawn[1][0].Placed, drawn[2][0].Placed);
        Assert.Equal((4 + 99) / 2.0, drawn[3][0].Area.Center.Y, Pixel);
        Assert.Equal([12, 8, 5], drawn[2].Select(text => Math.Round(text.FontSizes(readings: false).First(), 2)));
        Assert.All(drawn[2][0].FontSizes(readings: true), size => Assert.Equal(6, size, 0.01));
    }

    /// <summary>A sentence that fits its largest size only without the English is drawn from the start as it is with it.</summary>
    [Fact]
    public async Task Show_EnglishAfterALongSentence_MovesNothingAsync()
    {
        // Arrange
        DisplayEntry pair = Pair([.. s_sentence, .. s_sentence]);

        // Act
        IReadOnlyList<DrawnText>[] drawn = await HeadlessScreen.RunAsync(Coarse, window => new[] { window.Show(Entry(pair)), window.Show(Entry(pair with { English = English })) });

        // Assert
        Assert.Equal(drawn[0][0].Placed, drawn[1][0].Placed);
    }

    /// <summary>The readings are at least 4 mm high.</summary>
    /// <param name="scale">The scale.</param>
    [Theory]
    [InlineData(Coarse)]
    [InlineData(Fine)]
    public async Task Show_LongPair_KeepsReadingsAtTheirLeastSizeAsync(double scale)
    {
        // Arrange
        Screen[] screens = [ScreenOf("pair"), LongPair()];

        // Act
        List<double> sizes = await HeadlessScreen.RunAsync(scale, window => screens.SelectMany(window.Show).SelectMany(text => text.FontSizes(readings: true)).ToList());

        // Assert
        Assert.NotEmpty(sizes);
        Assert.All(sizes, size => Assert.InRange(size, LeastReadingSize - Tolerance, double.MaxValue));
    }

    /// <summary>Every other text of every screen is at least 5 mm high.</summary>
    /// <param name="scale">The scale.</param>
    [Theory]
    [InlineData(Coarse)]
    [InlineData(Fine)]
    public async Task Show_AnyScreen_KeepsOtherTextAtItsLeastSizeAsync(double scale)
    {
        // Arrange
        string[] screens = [.. Screens.Select(row => row.Data.Item1)];

        // Act
        List<double> sizes = await HeadlessScreen.RunAsync(scale, window => screens.SelectMany(name => Show(window, name)).Concat(window.Show(LongPair())).SelectMany(text => text.FontSizes(readings: false)).ToList());

        // Assert
        Assert.NotEmpty(sizes);
        Assert.All(sizes, size => Assert.InRange(size, LeastTextSize - Tolerance, double.MaxValue));
    }

    /// <summary>Every text, a reading too, has the least contrast with what is behind it, in the pixels of the screen.</summary>
    /// <param name="scale">The scale.</param>
    [Theory]
    [InlineData(Coarse)]
    [InlineData(Fine)]
    public async Task Show_AnyScreen_HasTheLeastContrastAsync(double scale)
    {
        // Arrange
        string[] screens = ["pair_with_english", "news", "idle", "lost"];

        // Act
        List<double> contrasts = await HeadlessScreen.RunAsync(scale, window => screens.SelectMany(name =>
        {
            IReadOnlyList<DrawnText> texts = window.Show(ScreenOf(name));
            Picture picture = window.Draw();
            return texts.SelectMany(text => text.Placed.Select(piece => picture.ContrastIn(piece.Bounds.Translate(text.Area.Position))));
        }).ToList());

        // Assert
        Assert.NotEmpty(contrasts);
        Assert.All(contrasts, contrast => Assert.InRange(contrast, LeastContrast, 21));
    }

    /// <summary>
    /// The kanji have their Japanese forms. The test font holds the Chinese forms too and draws those for text that is not marked as
    /// Japanese.
    /// </summary>
    /// <param name="scale">The scale.</param>
    [Theory]
    [InlineData(Coarse)]
    [InlineData(Fine)]
    public async Task Show_KanjiWithTwoForms_DrawsTheJapaneseFormAsync(double scale)
    {
        // Arrange
        Screen screen = Entry(new DisplayEntry(EntryKind.PairJapanese, Text: null, [new ReadingPart("直骨")], English: null, Credit: null));

        // Act
        (byte[] drawn, byte[] japanese, byte[] chinese) = await HeadlessScreen.RunAsync(() =>
        {
            using DisplayWindow window = new(new ScreenView(DisplayApp.JapaneseFace()!.Value, new ListLoggerProvider().CreateLogger("display"), TimeProvider.System), scale);
            DrawnText text = Assert.Single(window.Show(screen));
            byte[] Reference(string culture)
            {
                using DisplayWindow reference = new(new Sample(text, culture), scale);
                return reference.Draw().Pixels;
            }

            return (window.Draw().Pixels, Reference("ja-JP"), Reference("zh-CN"));
        });

        // Assert
        Assert.True(japanese.AsSpan().SequenceEqual(drawn), "The picture is not that of the Japanese forms.");
        Assert.False(chinese.AsSpan().SequenceEqual(drawn), "The picture is that of the Chinese forms.");
    }

    /// <summary>A line never ends inside a part with a reading, wherever the end of the line falls, and no line starts with a closing mark.</summary>
    [Fact]
    public async Task Show_SentenceOfSeveralLines_KeepsPartsWithReadingsWholeAsync()
    {
        // Arrange
        ReadingPart[][] sentences = [.. Enumerable.Range(0, 20).Select(lead => (ReadingPart[])[new ReadingPart(new string('あ', lead + 1)), .. s_sentence, .. s_sentence])];

        // Act
        List<DrawnText> drawn = await HeadlessScreen.RunAsync(Coarse, window => sentences.Select(parts => window.Show(Entry(Pair(parts)))[0]).ToList());

        // Assert
        Assert.All(drawn.Zip(sentences), pair =>
        {
            (DrawnText text, ReadingPart[] parts) = pair;
            Assert.Equal(ReadingPart.TextOf(parts), text.Text);
            text.AssertInside();
            Assert.InRange(Lines(text).Count, 2, 10);
            Assert.Equal(
                parts.Where(part => part.Reading is not null).Select(part => part.Text),
                text.Placed.Where(piece => !piece.IsReading && parts[piece.Part].Reading is not null).Select(piece => piece.Text));
            Assert.All(Lines(text), line => Assert.DoesNotContain(line[0], "。」"));
        });
    }

    /// <summary>An equal screen, although it has a list of its own, and an equal state of the button draw no frame; another one does.</summary>
    [Fact]
    public async Task Show_EqualScreen_DrawsNoFrameAsync()
    {
        // Arrange
        Screen first = Entry(Pair([.. s_sentence]));
        Screen equal = Entry(Pair([.. s_sentence]));

        // Act
        (int before, int afterEqual, int afterOther) = await HeadlessScreen.RunAsync(Coarse, window =>
        {
            window.Show(first);
            window.ShowButton(muted: true, failedTouch: true);
            int shown = window.Frames;
            window.Show(equal);
            window.ShowButton(muted: true, failedTouch: true);
            int again = window.Frames;
            window.Show(ScreenOf("news"));
            return (shown, again, window.Frames);
        });

        // Assert
        Assert.Equal(before, afterEqual);
        Assert.InRange(afterOther, afterEqual + 1, int.MaxValue);
    }

    /// <summary>
    /// Each entry has one log line with its programme, its index and the time at which its frame was drawn, not the time at which it was
    /// asked for. A change inside the entry, of the button or of the message, a screen without an entry and the return to the same entry add no line.
    /// </summary>
    [Fact]
    public async Task Show_Entries_LogsEachOnceWhenItIsDrawnAsync()
    {
        // Arrange
        using ListLoggerProvider log = new();
        using TrackingTimeProvider time = new(s_start);
        Screen next = ScreenOf("news") with { Cue = new CueEvent("2026-12-15", 9, s_start) };
        Screen nextDay = ScreenOf("news") with { Cue = new CueEvent("2026-12-16", 9, s_start) };

        // Act
        string[] beforeTheFrame = await HeadlessScreen.RunAsync(
            Coarse,
            window =>
            {
                window.OnFrame = () => time.Advance(TimeSpan.FromMilliseconds(30));
                ((ScreenView)window.Content).Show(ScreenOf("pair"));
                string[] lines = [.. log.Messages];
                window.Draw();
                window.OnFrame = null;
                time.Advance(TimeSpan.FromSeconds(5));
                foreach (Screen screen in new[] { ScreenOf("pair_with_english"), ScreenOf("lost"), ScreenOf("pair"), next, nextDay })
                {
                    window.Show(screen);
                    window.ShowButton(muted: true, failedTouch: true);
                    window.ShowButton(muted: false);
                }

                return lines;
            },
            log.CreateLogger("display"),
            time);

        // Assert
        Assert.Empty(beforeTheFrame);
        Assert.Equal(
            [
                "Entry 8 of 2026-12-15 drawn at 2026-12-15T07:03:12.0300000+00:00.",
                "Entry 9 of 2026-12-15 drawn at 2026-12-15T07:03:17.0300000+00:00.",
                "Entry 9 of 2026-12-16 drawn at 2026-12-15T07:03:17.0300000+00:00.",
            ],
            log.Messages);
    }

    /// <summary>The button is at least 15 mm high and wide with either text, which is inside it, and is the same size with both.</summary>
    /// <param name="scale">The scale.</param>
    [Theory]
    [InlineData(Coarse)]
    [InlineData(Fine)]
    public async Task Show_Button_HasItsLeastSizeAsync(double scale)
    {
        // Arrange
        string[] screens = ["pair_with_mute", "idle_with_unmute"];

        // Act
        (Rect Button, DrawnText Label)[] drawn = await HeadlessScreen.RunAsync(scale, window => screens.Select(screen =>
        {
            DrawnText label = Show(window, screen)[^1];
            return (window.Button!.Value, label);
        }).ToArray());

        // Assert
        Assert.Equal(["Mute", "Unmute"], drawn.Select(screen => screen.Label.Text));
        Assert.All(drawn, screen =>
        {
            Assert.InRange(screen.Button.Width, LeastButtonSize, double.MaxValue);
            Assert.InRange(screen.Button.Height, LeastButtonSize, double.MaxValue);
            Assert.True(screen.Button.Contains(screen.Label.Area), $"{screen}");
        });
        Assert.Equal(drawn[0].Button, drawn[1].Button);
    }

    /// <summary>The message, or the mark of the mute, and the button share the bottom row, the button at the right, and leave every other text where it is without them.</summary>
    /// <param name="screen">The screen without them.</param>
    /// <param name="muted">The mute state.</param>
    /// <param name="failedTouch">Whether the message shows.</param>
    /// <param name="left">The text at the left.</param>
    [Theory]
    [InlineData("pair_with_english", false, true, Message)]
    [InlineData("idle", true, true, Message)]
    [InlineData("pair_with_english", true, false, Muted)]
    [InlineData("lost", true, false, Muted)]
    public async Task ShowButton_TextAndButton_StandInTheBottomRowAsync(string screen, bool muted, bool failedTouch, string left)
    {
        // Arrange & Act
        (IReadOnlyList<DrawnText> before, IReadOnlyList<DrawnText> after, Rect button) = await HeadlessScreen.RunAsync(
            Coarse,
            window => (window.Show(ScreenOf(screen)), window.ShowButton(muted, failedTouch), window.Button!.Value));

        // Assert
        Assert.Equal(before.Select(text => (text.Text, text.Area)), after.SkipLast(2).Select(text => (text.Text, text.Area)));
        DrawnText message = Assert.Single(after, text => text.Text == left);
        message.AssertInside();
        Assert.All(message.FontSizes(readings: false), size => Assert.InRange(size, LeastTextSize - Tolerance, double.MaxValue));
        Assert.Equal(4, message.Area.Left);
        Assert.InRange(message.Area.Right, 4, button.Left);
        Assert.Equal(button.Center.Y, message.Area.Center.Y, 1 / Coarse);
        Assert.InRange(message.Area.Top, after[^3].Area.Bottom, 125);
        Assert.InRange(button.Top, after[^3].Area.Bottom, 125);
        Assert.Equal(new Point(176 - 4, 125 - 4), button.BottomRight);
    }

    /// <summary>The text of the button, its edge and the text at its left have the least contrast with what is behind them, in the pixels of the screen.</summary>
    /// <param name="scale">The scale.</param>
    /// <param name="muted">The mute state.</param>
    /// <param name="failedTouch">Whether the message shows.</param>
    /// <param name="parts">The words and the edges.</param>
    [Theory]
    [InlineData(Coarse, false, true, new[] { "That ", "did ", "not ", "work", "Mute", "left edge", "top edge" })]
    [InlineData(Fine, false, true, new[] { "That ", "did ", "not ", "work", "Mute", "left edge", "top edge" })]
    [InlineData(Coarse, true, false, new[] { "Muted", "Unmute", "left edge", "top edge" })]
    [InlineData(Fine, true, false, new[] { "Muted", "Unmute", "left edge", "top edge" })]
    public async Task ShowButton_TextAndButton_HaveTheLeastContrastAsync(double scale, bool muted, bool failedTouch, string[] parts)
    {
        // Arrange & Act
        (string Part, double Contrast)[] contrasts = await HeadlessScreen.RunAsync(scale, window =>
        {
            window.Show(ScreenOf("idle"));
            DrawnText[] texts = [.. window.ShowButton(muted, failedTouch).TakeLast(2)];
            Picture picture = window.Draw();
            Rect button = window.Button!.Value;
            return texts.SelectMany(text => text.Placed.Select(piece => (piece.Text, picture.ContrastIn(piece.Bounds.Translate(text.Area.Position)))))
                .Append(("left edge", picture.ContrastIn(new Rect(button.Left - 1, button.Center.Y, 2, 1))))
                .Append(("top edge", picture.ContrastIn(new Rect(button.Center.X, button.Top - 1, 1, 2))))
                .ToArray();
        });

        // Assert
        Assert.Equal(parts, contrasts.Select(part => part.Part));
        Assert.All(contrasts, part => Assert.InRange(part.Contrast, LeastContrast, 21));
    }

    /// <summary>
    /// A touch counts once, when the finger is lifted, and only when it was put down and lifted on the button. It asks for the change that the
    /// button names. The places are given from the middle of the button, in halves of its size.
    /// </summary>
    /// <param name="muted">Whether mute is on; null for a screen without a button.</param>
    /// <param name="fromX">The place where the finger is put down, from left to right.</param>
    /// <param name="fromY">The same, from top to bottom.</param>
    /// <param name="toX">The place where it is lifted, from left to right.</param>
    /// <param name="toY">The same, from top to bottom.</param>
    /// <param name="expected">What the touch asks for: true for mute; null for nothing.</param>
    [Theory]
    [InlineData(false, 0, 0, 0, 0, true)]
    [InlineData(true, 0, 0, 0, 0, false)]
    [InlineData(false, -0.9, -0.9, 0.9, 0.9, true)]
    [InlineData(false, -1.05, 0, -1.05, 0, null)]
    [InlineData(false, 1.05, 0, 1.05, 0, null)]
    [InlineData(false, 0, -1.05, 0, -1.05, null)]
    [InlineData(false, 0, 1.05, 0, 1.05, null)]
    [InlineData(false, -1.05, 0, 0, 0, null)]
    [InlineData(false, 0, 0, 0, -1.05, null)]
    [InlineData(false, -1.05, 0, 1.05, 0, null)]
    [InlineData(null, 0, 0, 0, 0, null)]
    public async Task Touch_FromPlaceToPlace_CountsOnlyOnTheButtonAsync(bool? muted, double fromX, double fromY, double toX, double toY, bool? expected)
    {
        // Arrange
        List<bool> touches = [];

        // Act
        int whilePressed = await HeadlessScreen.RunAsync(Coarse, window =>
        {
            ((ScreenView)window.Content).Touched += touches.Add;
            window.ShowButton(muted: false);
            Rect button = window.Button!.Value;
            Point Place(double x, double y) => button.Center + new Point(x * button.Width / 2, y * button.Height / 2);
            window.ShowButton(muted);
            using IHeadlessTouchPointer finger = window.Press(Place(fromX, fromY));
            int count = touches.Count;
            window.Lift(finger, Place(toX, toY));
            return count;
        });

        // Assert
        Assert.Equal(0, whilePressed);
        Assert.Equal(expected is { } mute ? [mute] : [], touches);
    }

    /// <summary>The button names the other change before the finger is lifted: the touch asks for what the button said when it was touched.</summary>
    [Fact]
    public async Task Touch_ButtonChangesBeforeTheLift_AsksForWhatItSaidAsync()
    {
        // Arrange
        List<bool> touches = [];

        // Act
        await HeadlessScreen.RunAsync(Coarse, window =>
        {
            ((ScreenView)window.Content).Touched += touches.Add;
            window.ShowButton(muted: false);
            Point middle = window.Button!.Value.Center;
            IHeadlessTouchPointer finger = window.Press(middle);
            window.ShowButton(muted: true);
            window.Lift(finger, middle);
            return 0;
        });

        // Assert
        Assert.Equal([true], touches);
    }

    /// <summary>A hand that rests beside the button does not stop a touch of the button.</summary>
    [Fact]
    public async Task Touch_HandRestsBesideTheButton_CountsAsync()
    {
        // Arrange
        List<bool> touches = [];

        // Act
        await HeadlessScreen.RunAsync(Coarse, window =>
        {
            ((ScreenView)window.Content).Touched += touches.Add;
            window.ShowButton(muted: false);
            window.Press(new Point(20, 20));
            Point middle = window.Button!.Value.Center;
            window.Lift(window.Press(middle), middle);
            return 0;
        });

        // Assert
        Assert.Equal([true], touches);
    }

    /// <summary>Two fingers on the button at the same time are one touch, whichever is lifted first; a touch that the panel gives up is none.</summary>
    /// <param name="firstUp">Whether the finger that came first is lifted first.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Touch_TwoFingers_CountOnceAsync(bool firstUp)
    {
        // Arrange
        List<bool> touches = [];

        // Act
        int afterCancel = await HeadlessScreen.RunAsync(Coarse, window =>
        {
            ((ScreenView)window.Content).Touched += touches.Add;
            window.ShowButton(muted: false);
            Point middle = window.Button!.Value.Center;
            window.Press(middle).Dispose();
            int count = touches.Count;
            IHeadlessTouchPointer first = window.Press(middle);
            IHeadlessTouchPointer second = window.Press(middle + new Point(5, 0));
            foreach (IHeadlessTouchPointer finger in firstUp ? new[] { first, second } : [second, first])
            {
                window.Lift(finger, middle);
            }

            return count;
        });

        // Assert
        Assert.Equal(0, afterCancel);
        Assert.Equal([true], touches);
    }

    /// <summary>In the program each touch goes to the audio output agent and none to the director, and the button then names the other change.</summary>
    [Fact]
    public async Task Connect_TouchesOfTheButton_GoToTheAudioOutputAgentAsync()
    {
        // Arrange
        using DirectorClientRig director = new() { Answer = DirectorClientRig.Reply(FirstState) };
        using SpeakerClientRig speaker = new();
        await speaker.StartAgentAsync();

        // Act
        string[][] texts = await HeadlessScreen.RunAsync(Coarse, async window =>
        {
            List<string[]> drawn = [await ConnectAsync(window, director, speaker).ConfigureAwait(true)];
            for (int touches = 0; touches < 2; touches++)
            {
                window.TouchButton();
                await speaker.Time.WaitForTimerAsync(s_speakerInterval).ConfigureAwait(true);
                drawn.Add(TextsOf(window));
            }

            return drawn.ToArray();
        });

        // Assert
        Assert.Equal([["First invented text.", "Mute"], ["First invented text.", Muted, "Unmute"], ["First invented text.", "Mute"]], texts);
        Assert.Equal(["mute", "unmute"], speaker.Calls.Select(call => call.Name).Where(name => name.EndsWith("mute", StringComparison.Ordinal)));
        Assert.All(director.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>In the program an error of a touch, whatever it is, shows the message in the place of the mark, and the display goes on.</summary>
    [Fact]
    public async Task Connect_TouchFails_ShowsTheMessageAsync()
    {
        // Arrange
        using DirectorClientRig director = new() { Answer = DirectorClientRig.Reply(FirstState) };
        using SpeakerClientRig speaker = new() { Script = call => call.Name == "unmute" ? _ => throw new InvalidOperationException("Invented error.") : null };
        speaker.Sink.Muted = true;
        await speaker.StartAgentAsync();

        // Act
        (string[] before, string[] after) = await HeadlessScreen.RunAsync(Coarse, async window =>
        {
            string[] muted = await ConnectAsync(window, director, speaker).ConfigureAwait(true);
            window.TouchButton();
            await speaker.Time.WaitForTimerAsync(s_messageTime).ConfigureAwait(true);
            return (muted, TextsOf(window));
        });

        // Assert
        Assert.Equal(["First invented text.", Muted, "Unmute"], before);
        Assert.Equal(["First invented text.", Message, "Unmute"], after);
    }

    /// <summary>The audio output agent is lost: the button goes, the entry on air stays, and the next entry shows as before.</summary>
    [Fact]
    public async Task Connect_AudioOutputAgentLost_KeepsTheEntryOnAirAsync()
    {
        // Arrange
        using DirectorClientRig director = new() { Answer = DirectorClientRig.Reply(FirstState) };
        using SpeakerClientRig speaker = new();
        await speaker.StartAgentAsync();

        // Act
        string[][] texts = await HeadlessScreen.RunAsync(Coarse, async window =>
        {
            string[] connected = await ConnectAsync(window, director, speaker).ConfigureAwait(true);
            speaker.StopAgent();
            speaker.Time.Advance(s_speakerInterval);
            await speaker.Time.WaitForTimerAsync(s_speakerInterval).ConfigureAwait(true);
            string[] lost = TextsOf(window);
            director.Answer = DirectorClientRig.Reply(SecondState);
            director.Time.Advance(s_directorInterval);
            await director.Time.WaitForTimerAsync(s_directorInterval).ConfigureAwait(true);
            return new[] { connected, lost, TextsOf(window) };
        });

        // Assert
        Assert.Equal([["First invented text.", "Mute"], ["First invented text."], ["Second invented text."]], texts);
    }

    /// <summary>The director is lost: the entry goes, the button stays, and a touch of it works as before.</summary>
    [Fact]
    public async Task Connect_DirectorLost_KeepsTheButtonAsync()
    {
        // Arrange
        using DirectorClientRig director = new() { Answer = DirectorClientRig.Reply(FirstState) };
        using SpeakerClientRig speaker = new();
        await speaker.StartAgentAsync();

        // Act
        string[][] texts = await HeadlessScreen.RunAsync(Coarse, async window =>
        {
            string[] connected = await ConnectAsync(window, director, speaker).ConfigureAwait(true);

            // The limit of the first request, which had its answer; the next such timer is that of the request without one.
            await director.Time.WaitForTimerAsync(s_requestTimeout).ConfigureAwait(true);
            director.Answer = DirectorClientRig.HangAsync;
            director.Time.Advance(s_directorInterval);
            await director.Time.WaitForTimerAsync(s_requestTimeout).ConfigureAwait(true);
            director.Time.Advance(s_requestTimeout);

            // The next request leaves at once after one that took so long.
            await director.Time.WaitForTimerAsync(s_requestTimeout).ConfigureAwait(true);
            string[] lost = TextsOf(window);
            window.TouchButton();
            await speaker.Time.WaitForTimerAsync(s_speakerInterval).ConfigureAwait(true);
            return new[] { connected, lost, TextsOf(window) };
        });

        // Assert
        Assert.Equal([["First invented text.", "Mute"], ["No connection to the radio", "Mute"], ["No connection to the radio", Muted, "Unmute"]], texts);
    }

    /// <summary>An unexpected error of the client of the director leaves the loop of the application, which ends the program.</summary>
    [Fact]
    public async Task Connect_DirectorClientFailsUnexpectedly_LeavesTheLoopAsync()
    {
        // Arrange
        using DirectorClientRig director = new() { Answer = _ => Task.FromException<HttpResponseMessage>(new InvalidOperationException("Invented error.")) };
        using SpeakerClientRig speaker = new();

        // Act
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => HeadlessScreen.RunAsync(Coarse, window =>
        {
            DisplayProgram.Connect((ScreenView)window.Content, director.Client, speaker.Client, _ => { });
            window.Draw();
            return true;
        }));

        // Assert
        Assert.Equal("Invented error.", error.Message);
        Assert.Single(director.Requests);
    }

    /// <summary>A machine whose fonts have no Japanese ends the start-up with 78 and one line, without a view.</summary>
    [Fact]
    public async Task CreateView_NoFontWithJapanese_EndsWith78Async()
    {
        // Arrange
        using ListLoggerProvider log = new(LogLevel.Error);
        List<int> ends = [];

        // Act
        ScreenView? view = await HeadlessScreen.RunAsync(() =>
        {
            HeadlessScreen.UseSystemFonts("avares://Avalonia.Fonts.Inter/Assets/Inter");
            return DisplayProgram.CreateView(ends.Add, log.CreateLogger("display"), TimeProvider.System);
        });

        // Assert
        Assert.Null(view);
        Assert.Equal([78], ends);
        Assert.Contains("Japanese", Assert.Single(log.Messages), StringComparison.Ordinal);
    }

    /// <summary>With a Japanese font the start-up gives the view and goes on.</summary>
    [Fact]
    public async Task CreateView_FontWithJapanese_GivesTheViewAsync()
    {
        // Arrange
        using ListLoggerProvider log = new();
        List<int> ends = [];

        // Act
        ScreenView? view = await HeadlessScreen.RunAsync(() => DisplayProgram.CreateView(ends.Add, log.CreateLogger("display"), TimeProvider.System));

        // Assert
        Assert.NotNull(view);
        Assert.Empty(ends);
        Assert.Empty(log.Messages);
    }

    /// <summary>The log writes one line for each entry, with the time in UTC.</summary>
    [Fact]
    public void ConfigureLog_Console_WritesSingleLinesInUtc()
    {
        // Arrange
        using ServiceProvider services = new ServiceCollection().AddLogging(DisplayProgram.ConfigureLog).BuildServiceProvider();

        // Act
        SimpleConsoleFormatterOptions options = services.GetRequiredService<IOptionsMonitor<SimpleConsoleFormatterOptions>>().CurrentValue;

        // Assert
        Assert.IsType<ConsoleLoggerProvider>(Assert.Single(services.GetServices<ILoggerProvider>()));
        Assert.Equal("simple", services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value.FormatterName);
        Assert.True(options.SingleLine);
        Assert.True(options.UseUtcTimestamp);
        Assert.Equal("2026-12-15T07:03:12.034Z ", s_start.AddMilliseconds(34).ToString(options.TimestampFormat, CultureInfo.InvariantCulture));
    }

    private static Screen ScreenOf(string name) => name switch
    {
        "empty" => Screen.Empty,
        "pair" => Entry(Pair(s_sentence)),
        "pair_with_english" => Entry(Pair(s_sentence) with { English = English }),
        "news" => Entry(new DisplayEntry(EntryKind.NewsItem, "The ferry adds a late run.", Japanese: null, English: null, "Invented Source")),
        "phrase" => Entry(new DisplayEntry(EntryKind.Link, "Next, a sentence.", Japanese: null, English: null, Credit: null)),
        "idle" => Screen.Empty with { Heading = "Lab Radio", Line = "Next programme: 2026-12-16 07:00" },
        "paused" => Screen.Empty with { Heading = "Lab Radio", Line = "The broadcast is paused" },
        "nothing_planned" => Screen.Empty with { Heading = "Lab Radio" },
        "lost" => Screen.Empty with { Line = "No connection to the radio" },
        "pair_with_mute" => ScreenOf("pair"),
        "idle_with_unmute" => ScreenOf("idle"),
        "lost_with_unmute" => ScreenOf("lost"),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    /// <summary>Shows a screen with the button that its name tells, or without one.</summary>
    private static IReadOnlyList<DrawnText> Show(DisplayWindow window, string name)
    {
        window.ShowButton(name.EndsWith("_with_mute", StringComparison.Ordinal) ? false : name.EndsWith("_with_unmute", StringComparison.Ordinal) ? true : null);
        return window.Show(ScreenOf(name));
    }

    /// <summary>Starts the clients as the program does and waits for the first answer to each; gives the texts on the screen.</summary>
    private static async Task<string[]> ConnectAsync(DisplayWindow window, DirectorClientRig director, SpeakerClientRig speaker)
    {
        DisplayProgram.Connect((ScreenView)window.Content, director.Client, speaker.Client, _ => { });
        await director.Time.WaitForTimerAsync(s_directorInterval).ConfigureAwait(true);
        await speaker.Time.WaitForTimerAsync(s_speakerInterval).ConfigureAwait(true);
        return TextsOf(window);
    }

    /// <summary>Draws what the clients gave to the view and reads the texts.</summary>
    private static string[] TextsOf(DisplayWindow window)
    {
        window.Draw();
        return [.. window.Texts.Select(text => text.Text)];
    }

    private static Screen Entry(DisplayEntry entry) => Screen.Empty with { Cue = new CueEvent("2026-12-15", 8, s_start), Entry = entry };

    private static DisplayEntry Pair(IReadOnlyList<ReadingPart> parts) => new(EntryKind.PairJapanese, Text: null, parts, English: null, Credit);

    /// <summary>A pair whose texts do not fit at any size.</summary>
    private static Screen LongPair() =>
        Entry(Pair([.. Enumerable.Repeat(s_sentence, 20).SelectMany(parts => parts)]) with { English = string.Join(' ', Enumerable.Repeat(English, 40)) });

    private static List<string> Lines(DrawnText text) =>
        [.. text.Placed.Where(piece => !piece.IsReading).GroupBy(piece => piece.Bounds.Top).Select(line => string.Concat(line.Select(piece => piece.Text)))];

    /// <summary>Whether two rectangles share more than an edge.</summary>
    private static bool Overlap(Rect first, Rect second) => first.Intersect(second) is { Width: > Tolerance, Height: > Tolerance };

    /// <summary>Draws the pieces of a text at their places, in the colour of the display, in the forms of a language.</summary>
    private sealed class Sample(DrawnText text, string culture) : Control
    {
        public override void Render(DrawingContext context)
        {
            foreach (PlacedText piece in text.Placed)
            {
                FormattedText sample = new(piece.Text, CultureInfo.GetCultureInfo(culture), FlowDirection.LeftToRight, DisplayApp.JapaneseFace()!.Value, LargestSize, DisplayApp.Ink);
                context.DrawText(sample, text.Area.Position + piece.Bounds.Position);
            }
        }
    }
}
