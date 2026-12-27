// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Display;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Display;

/// <summary>Tests for a text that is long: it gets smaller down to the least size, and only then it loses its end. The texts are invented.</summary>
public sealed class LongTextTests
{
    private const double PixelsPerMillimetre = 4;
    private const double LeastTextSize = 5;
    private const double Tolerance = DrawnText.Tolerance;
    private const string Ellipsis = "…";
    private const string Credit = "Invented Source";
    private static readonly ReadingPart[] s_sentence = [new("大学生", "だいがくせい"), new("が"), new("図書館", "としょかん"), new("へ"), new("行", "い"), new("きました。")];

    /// <summary>The longest text that the speech settings permit is whole in the reply of the director and loses its end on the screen.</summary>
    [Fact]
    public async Task Show_LongestPermittedNews_IsWholeInTheReplyAndCutOnTheScreenAsync()
    {
        // Arrange
        string news = News(2000);
        RunningOrder order = DisplayStateTests.Order(
            PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
            PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5) with { DisplayText = news, Credit = Credit },
            PlayoutRig.Entry(2, 2, EntryKind.SignOff, 3, 0));
        using DisplayStateTests.Air air = await DisplayStateTests.Air.StartAsync(order, 1);

        // Act
        DisplayState reply = JsonSerializer.Deserialize<DisplayState>(await DisplayStateTests.ReadAsync(air.Host), RecordJson.Options)!;
        IReadOnlyList<DrawnText> drawn = await ShowAsync(reply.Entry!);

        // Assert
        Assert.Equal(news, reply.Entry!.Text);
        Assert.Equal([Credit], drawn.Skip(1).Select(text => text.Text));
        AssertCut(news, drawn[0]);
        Assert.InRange(drawn[0].Text.Length, 600, 2000);
    }

    /// <summary>A text of 600 characters is whole on the screen, smaller than a short one.</summary>
    [Fact]
    public async Task Show_NewsOfSixHundredCharacters_IsWholeAsync()
    {
        // Arrange
        string news = News(600);

        // Act
        IReadOnlyList<DrawnText> drawn = await ShowAsync(Entry(news));
        IReadOnlyList<DrawnText> few = await ShowAsync(Entry(News(60)));

        // Assert
        Assert.Equal([news, Credit], drawn.Select(text => text.Text));
        drawn[0].AssertInside();
        Assert.InRange(SizeOf(drawn[0]), LeastTextSize - Tolerance, SizeOf(few[0]) - 1);
    }

    /// <summary>A text gets smaller in steps of a tenth, and only as its length asks for it.</summary>
    [Fact]
    public async Task Show_LongerAndLongerText_GetsSmallerInStepsAsync()
    {
        // Arrange
        string[] texts = [.. Enumerable.Range(1, 14).Select(i => News(i * 50))];
        double[] steps = [12, 10.8, 9.72, 8.748, 7.8732, 7.08588, 6.377292, 5.7395628, 5.16560652, LeastTextSize];

        // Act
        List<double> sizes = [];
        foreach (string text in texts)
        {
            sizes.Add(SizeOf((await ShowAsync(Entry(text)))[0]));
        }

        // Assert
        Assert.Equal(sizes.OrderDescending(), sizes);
        Assert.Equal(steps[0], sizes[0], Tolerance);
        Assert.InRange(sizes.Distinct().Count(), 5, steps.Length);
        Assert.All(sizes, size => Assert.Contains(steps, step => Math.Abs(step - size) < Tolerance));
    }

    /// <summary>A Japanese sentence that is too long is cut before or after a part with a reading, never inside it, wherever the end of the screen falls.</summary>
    [Fact]
    public async Task Show_LongJapaneseSentence_IsNotCutInsideAPartWithAReadingAsync()
    {
        // Arrange
        ReadingPart[][] sentences = [.. Enumerable.Range(1, 40).Select(lead =>
            (ReadingPart[])[.. Enumerable.Repeat<ReadingPart[]>([new ReadingPart(new string('i', lead)), .. s_sentence, new ReadingPart("図書館大学", "と")], 40).SelectMany(parts => parts)])];

        // Act
        List<DrawnText> drawn = [];
        foreach (ReadingPart[] parts in sentences)
        {
            drawn.Add((await ShowAsync(new DisplayEntry(EntryKind.PairJapanese, Text: null, parts, "An invented sentence.", Credit)))[0]);
        }

        // Assert
        Assert.All(drawn.Zip(sentences), pair =>
        {
            (DrawnText text, ReadingPart[] parts) = pair;
            AssertCut(ReadingPart.TextOf(parts), text);
            Assert.All(text.Placed.Where(piece => piece.IsReading), reading =>
                Assert.Equal(parts[reading.Part], new ReadingPart(Assert.Single(text.Placed, piece => !piece.IsReading && piece.Part == reading.Part).Text, reading.Text)));
            Assert.All(text.Placed.SkipLast(1).Where(piece => !piece.IsReading && parts[piece.Part].Reading is not null), piece =>
                Assert.Contains(text.Placed, other => other.IsReading && other.Part == piece.Part));
        });
        Assert.Contains(drawn.Zip(sentences), pair => pair.Second[pair.First.Placed[^2].Part].Reading is not null);
    }

    /// <summary>A line break in a text, which a language model can write, stands for a space.</summary>
    [Fact]
    public async Task Show_TextWithALineBreak_DrawsASpaceAsync()
    {
        // Arrange
        DisplayEntry entry = Entry("One line.\nAnother line.");

        // Act
        IReadOnlyList<DrawnText> drawn = await ShowAsync(entry);

        // Assert
        Assert.Equal("One line. Another line.", drawn[0].Text);
    }

    /// <summary>A part with a reading that is longer than a line leaves only the ellipsis; it is not cut inside.</summary>
    [Fact]
    public async Task Show_PartWithAReadingLongerThanALine_LeavesTheEllipsisAsync()
    {
        // Arrange
        DisplayEntry entry = new(EntryKind.PairJapanese, Text: null, [new ReadingPart(new string('図', 40), "と")], English: null, Credit);

        // Act
        IReadOnlyList<DrawnText> drawn = await ShowAsync(entry);

        // Assert
        Assert.Equal([Ellipsis, Credit], drawn.Select(text => text.Text));
    }

    /// <summary>A long text of words ends after a whole word, wherever the end of the screen falls.</summary>
    [Fact]
    public async Task Show_LongNews_IsCutAfterAWholeWordAsync()
    {
        // Arrange
        string[] texts = [.. Enumerable.Range(1, 20).Select(lead => new string('i', lead) + " " + News(2000))];

        // Act
        List<DrawnText> drawn = [];
        foreach (string text in texts)
        {
            drawn.Add((await ShowAsync(Entry(text)))[0]);
        }

        // Assert
        Assert.All(drawn.Zip(texts), pair =>
        {
            AssertCut(pair.Second, pair.First);
            Assert.Equal(' ', pair.Second[pair.First.Text.Length - 1]);
        });
    }

    /// <summary>The English and the credit of a pair, too long, are cut in their own areas and leave the Japanese whole.</summary>
    [Fact]
    public async Task Show_LongEnglishAndCredit_AreCutInTheirOwnAreasAsync()
    {
        // Arrange
        DisplayEntry entry = new(EntryKind.PairEnglish, Text: null, s_sentence, News(2000), News(1000));

        // Act
        IReadOnlyList<DrawnText> drawn = await ShowAsync(entry);

        // Assert
        Assert.Equal(3, drawn.Count);
        Assert.Equal("大学生が図書館へ行きました。", drawn[0].Text);
        drawn[0].AssertInside();
        AssertCut(News(2000), drawn[1]);
        AssertCut(News(1000), drawn[2]);
        Assert.InRange(drawn[2].Area.Height, 15, 22);
        Assert.True(drawn[0].Area.Bottom <= drawn[1].Area.Top && drawn[1].Area.Bottom <= drawn[2].Area.Top);
    }

    /// <summary>A word that is longer than a line has no place to break, so it is cut inside the line, never inside a character of two code units.</summary>
    /// <param name="start">The start of the word.</param>
    /// <param name="character">The character that the word repeats.</param>
    [Theory]
    [InlineData("n", "n")]
    [InlineData("n", "\U0001D45B")]
    [InlineData("nn", "\U0001D45B")]
    public async Task Show_WordLongerThanALine_IsCutInsideTheLineAsync(string start, string character)
    {
        // Arrange
        string text = "Listen to " + start + string.Concat(Enumerable.Repeat(character, 300)) + " today.";

        // Act
        IReadOnlyList<DrawnText> drawn = await ShowAsync(Entry(text));

        // Assert
        AssertCut(text, drawn[0]);
        Assert.StartsWith("Listen to " + start + character + character, drawn[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Rune.ReplacementChar, drawn[0].Text.EnumerateRunes());
    }

    /// <summary>In an area that is lower than a line of the largest size, a word of one line gets smaller too.</summary>
    [Fact]
    public async Task Measure_AreaLowerThanALine_MakesTheTextSmallerAsync()
    {
        // Arrange
        const double Height = 10;

        // Act
        DrawnText drawn = await HeadlessScreen.RunAsync(() =>
        {
            ReadingText text = new(DisplayApp.JapaneseFace()!.Value, largestSize: 12) { Parts = [new ReadingPart("Hello")], Height = Height };
            using DisplayWindow window = new(text, PixelsPerMillimetre);
            return Assert.Single(window.Texts);
        });

        // Assert
        Assert.Equal("Hello", drawn.Text);
        Assert.InRange(drawn.Placed[0].Bounds.Height, LeastTextSize, Height);
    }

    private static Task<IReadOnlyList<DrawnText>> ShowAsync(DisplayEntry entry) => HeadlessScreen.RunAsync(
        PixelsPerMillimetre,
        window => window.Show(Screen.Empty with { Cue = new CueEvent("2026-12-15", 1, PlayoutRig.StartAt), Entry = entry }));

    private static DisplayEntry Entry(string text) => new(EntryKind.NewsItem, text, Japanese: null, English: null, Credit);

    /// <summary>A text of exactly this many characters, in words of common lengths.</summary>
    private static string News(int length) =>
        string.Concat(Enumerable.Repeat("The harbour office said on Tuesday that the ferry adds a late run in the winter. ", (length / 80) + 1))[..(length - 1)].TrimEnd().PadRight(length - 1, 'n') + ".";

    /// <summary>The text is at the least size, inside its area, and ends with the ellipsis after a beginning of the whole text.</summary>
    private static void AssertCut(string whole, DrawnText text)
    {
        text.AssertInside();
        Assert.Equal(LeastTextSize, SizeOf(text), Tolerance);
        Assert.Equal((Ellipsis, -1), (text.Placed[^1].Text, text.Placed[^1].Part));
        Assert.StartsWith(text.Text[..^1], whole, StringComparison.Ordinal);
        Assert.False(char.IsWhiteSpace(text.Text[^2]));
    }

    private static double SizeOf(DrawnText text) => text.FontSizes(readings: false).Max();
}
