// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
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
/// entry, and for the font of the machine. The sentences are invented.
/// </summary>
public sealed class ScreenViewTests
{
    /// <summary>The two scales, in pixels per millimetre.</summary>
    private const double Coarse = 4;
    private const double Fine = 7.5;

    private const double LeastReadingSize = 4;
    private const double LeastTextSize = 5;
    private const double LeastContrast = 4.5;

    /// <summary>The font size of a sentence that is short enough.</summary>
    private const double LargestSize = 12;

    private const double Tolerance = DrawnText.Tolerance;

    private const string English = "Today the student went to the library.";
    private const string Credit = "Invented credit line; readings added";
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
        { "idle", ["Lab Radio", "Next programme: 2026-12-16 07:00 UTC"] },
        { "lost", ["No connection to the radio"] },
    };

    /// <summary>Each screen holds its texts whole, each one inside its own area, and no area leaves the screen or covers another.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="texts">Its texts.</param>
    [Theory]
    [MemberData(nameof(Screens))]
    public async Task Show_EachScreen_DrawsItsTextsWholeAsync(string screen, string[] texts)
    {
        // Arrange
        Screen shown = ScreenOf(screen);

        // Act
        IReadOnlyList<DrawnText> drawn = await HeadlessScreen.RunAsync(Coarse, window => window.Show(shown));

        // Assert
        Assert.Equal(texts, drawn.Select(text => text.Text));
        Assert.All(drawn, text => text.AssertInside());
        Assert.All(drawn, text => Assert.True(new Rect(0, 0, 176, 125).Contains(text.Area), $"{text.Area}"));
        Assert.All(drawn.Zip(drawn.Skip(1)), pair => Assert.True(pair.First.Area.Bottom <= pair.Second.Area.Top, $"{pair.First.Area} {pair.Second.Area}"));
    }

    /// <summary>After another screen nothing of the one before is left.</summary>
    [Fact]
    public async Task Show_ScreenAfterScreen_LeavesNothingOfTheFirstAsync()
    {
        // Arrange
        string[] order = ["pair_with_english", "news", "phrase", "idle", "pair", "lost", "empty"];

        // Act
        List<string[]> drawn = await HeadlessScreen.RunAsync(Coarse, window => order.Select(name => window.Show(ScreenOf(name)).Select(text => text.Text).ToArray()).ToList());

        // Assert
        Assert.Equal(order.Select(name => Screens.Single(row => row.Data.Item1 == name).Data.Item2), drawn);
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
        Screen[] screens = [.. Screens.Select(row => ScreenOf(row.Data.Item1)), LongPair()];

        // Act
        List<double> sizes = await HeadlessScreen.RunAsync(scale, window => screens.SelectMany(window.Show).SelectMany(text => text.FontSizes(readings: false)).ToList());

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

    /// <summary>An equal screen, although it has a list of its own, draws no frame; another one does.</summary>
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
            int shown = window.Frames;
            window.Show(equal);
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
    /// asked for. A change inside the entry, a screen without an entry and the return to the same entry add no line.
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
        "idle" => Screen.Empty with { Heading = "Lab Radio", Line = "Next programme: 2026-12-16 07:00 UTC" },
        "lost" => Screen.Empty with { Line = "No connection to the radio" },
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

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
