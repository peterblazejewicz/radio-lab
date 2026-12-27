// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting.Unicode;
using LabRadio.Contracts;

namespace LabRadio.Display;

/// <summary>
/// Draws a text with the readings above their parts. One unit is one millimetre. The text wraps where a line may end, never inside a part
/// with a reading. It gets smaller in steps until it fits; at the least size it loses its end and gets an ellipsis, which never falls
/// inside a part with a reading either.
/// </summary>
/// <param name="face">The font.</param>
/// <param name="largestSize">The font size of a text that is short enough, at least the least size.</param>
internal sealed class ReadingText(Typeface face, double largestSize) : Control
{
    /// <summary>The least font size of a text that is not a reading.</summary>
    internal const double LeastSize = 5;

    private const double LeastReadingSize = 4;

    /// <summary>The font size of a reading as a part of that of its text.</summary>
    private const double ReadingRatio = 0.5;
    private const double Step = 0.9;
    private const string Ellipsis = "…";

    /// <summary>A character of every Japanese font; it gives the height of a line.</summary>
    private const string Sample = "あ";

    private readonly List<(FormattedText Text, Point At)> _drawn = [];
    private readonly List<PlacedText> _placed = [];

    /// <summary>Gets or sets the text in parts. Equal parts change nothing, so that they draw no frame.</summary>
    public IReadOnlyList<ReadingPart> Parts
    {
        get;
        set
        {
            if (!field.SequenceEqual(value))
            {
                field = value;
                this.InvalidateMeasure();
            }
        }
    } = [];

    /// <summary>Gets the pieces as they are drawn, with their places in the control.</summary>
    public IReadOnlyList<PlacedText> Placed => this._placed;

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        foreach ((FormattedText text, Point at) in this._drawn)
        {
            context.DrawText(text, at);
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        this._drawn.Clear();
        this._placed.Clear();
        List<List<Piece>> units = Units(this.Parts);
        if (units.Count == 0)
        {
            return default;
        }

        double size = largestSize;
        List<List<Cell>>? lines;
        while ((lines = this.Wrap(units, size, availableSize)) is null)
        {
            size = Math.Max(size * Step, LeastSize);
        }

        return this.Place(lines, size);
    }

    /// <summary>
    /// Cuts a text into the units that stay on one line: from one place where a line may end to the next. A place inside a part with a
    /// reading does not count. A unit has a piece for each part that it touches.
    /// </summary>
    private static List<List<Piece>> Units(IReadOnlyList<ReadingPart> parts)
    {
        HashSet<int> ends = [];
        LineBreakEnumerator breaks = new(ReadingPart.TextOf(parts));
        while (breaks.MoveNext(out LineBreak lineBreak))
        {
            ends.Add(lineBreak.PositionWrap);
        }

        List<List<Piece>> units = [];
        List<Piece> unit = [];
        int start = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            (string text, string? reading) = parts[i];
            int from = 0;
            for (int to = 1; to <= text.Length; to++)
            {
                bool lineMayEnd = ends.Contains(start + to) && (reading is null || to == text.Length);
                if (lineMayEnd || to == text.Length)
                {
                    unit.Add(new Piece(text[from..to], i, reading));
                    from = to;
                }

                if (lineMayEnd)
                {
                    units.Add(unit);
                    unit = [];
                }
            }

            start += text.Length;
        }

        return units;
    }

    private static double ReadingSize(double size) => Math.Max(size * ReadingRatio, LeastReadingSize);

    /// <summary>The width of a line without the white space at its end.</summary>
    private static double WidthOf(List<Cell> line) => line.Count == 0 ? 0 : line.SkipLast(1).Sum(cell => cell.Advance) + line[^1].Width;

    private FormattedText Format(string text, double size) => new(text, DisplayApp.Japanese, FlowDirection.LeftToRight, face, size, DisplayApp.Ink);

    private Cell Format(Piece piece, double size) =>
        new(piece, this.Format(piece.Text, size), piece.Reading is null ? null : this.Format(piece.Reading, ReadingSize(size)));

    /// <summary>The height of the readings of a line, zero for a text without any, and that of its text.</summary>
    private (double Readings, double Text) LineHeights(double size) =>
        (this.Parts.Any(part => part.Reading is not null) ? this.Format(Sample, ReadingSize(size)).Height : 0, this.Format(Sample, size).Height);

    /// <summary>Puts the units on lines. A text that does not fit gives null, or at the least size the lines that fit, with the ellipsis.</summary>
    private List<List<Cell>>? Wrap(List<List<Piece>> units, double size, Size available)
    {
        (double readings, double text) = this.LineHeights(size);
        double lineHeight = readings + text;
        List<List<Cell>> lines = [[]];
        bool fits = lineHeight <= available.Height;
        foreach (List<Piece> unit in units)
        {
            List<Cell> cells = [.. unit.Select(piece => this.Format(piece, size))];
            if (lines[^1].Count > 0 && WidthOf([.. lines[^1], .. cells]) > available.Width)
            {
                if ((lines.Count + 1) * lineHeight > available.Height)
                {
                    fits = false;
                    break;
                }

                lines.Add([]);
            }

            lines[^1].AddRange(cells);
            if (WidthOf(cells) > available.Width)
            {
                fits = false;
                break;
            }
        }

        if (!fits && size > LeastSize)
        {
            return null;
        }

        if (!fits)
        {
            this.Cut(lines[^1], size, available.Width);
        }

        return lines;
    }

    /// <summary>
    /// Takes pieces from the end of a line until the ellipsis fits behind the others. Only the last piece of the line, a word that is longer
    /// than a line, is cut inside.
    /// </summary>
    private void Cut(List<Cell> line, double size, double width)
    {
        Cell ellipsis = this.Format(new Piece(Ellipsis, PlacedText.NoPart, Reading: null), size);
        double room = width - ellipsis.Width;
        while (line.Count > 0 && WidthOf(line) > room)
        {
            Cell last = line[^1];
            line.RemoveAt(line.Count - 1);
            string text = last.Piece.Text;
            int length = Math.Min(text.Length - 1, (int)(text.Length * room / last.Width));
            if (line.Count == 0 && last.Piece.Reading is null && length > 0)
            {
                line.Add(this.Format(last.Piece with { Text = text[..(char.IsLowSurrogate(text[length]) ? length - 1 : length)] }, size));
            }
        }

        if (line.Count > 0)
        {
            Piece end = line[^1].Piece;
            line[^1] = this.Format(end with { Text = end.Text.TrimEnd() }, size);
        }

        line.Add(ellipsis);
    }

    /// <summary>Gives each piece of the lines its place, a text and its reading in the middle over each other, and returns the size of all.</summary>
    private Size Place(List<List<Cell>> lines, double size)
    {
        (double readings, double text) = this.LineHeights(size);
        double y = 0;
        foreach (List<Cell> line in lines)
        {
            double x = 0;
            foreach (Cell cell in line)
            {
                this.Add(cell.Text, cell.Piece, isReading: false, new Point(x + ((cell.Advance - cell.Text.WidthIncludingTrailingWhitespace) / 2), y + readings));
                if (cell.Reading is { } reading)
                {
                    this.Add(reading, cell.Piece with { Text = cell.Piece.Reading! }, isReading: true, new Point(x + ((cell.Advance - reading.Width) / 2), y));
                }

                x += cell.Advance;
            }

            y += readings + text;
        }

        return new Size(lines.Max(WidthOf), y);
    }

    private void Add(FormattedText text, Piece piece, bool isReading, Point at)
    {
        this._drawn.Add((text, at));
        this._placed.Add(new PlacedText(piece.Text, piece.Part, isReading, new Rect(at, new Size(text.Width, text.Height))));
    }

    /// <summary>A part or a piece of a part without a reading.</summary>
    private sealed record Piece(string Text, int Part, string? Reading);

    /// <summary>A piece in its size, as wide as the wider one of text and reading.</summary>
    private sealed record Cell(Piece Piece, FormattedText Text, FormattedText? Reading)
    {
        public double Width { get; } = Math.Max(Text.Width, Reading?.Width ?? 0);

        /// <summary>Gets the width with the white space at the end, where the next piece starts.</summary>
        public double Advance { get; } = Math.Max(Text.WidthIncludingTrailingWhitespace, Reading?.Width ?? 0);
    }
}

/// <summary>A piece of a text as it is drawn.</summary>
/// <param name="Text">The characters.</param>
/// <param name="Part">The index of the part that it belongs to, or <see cref="NoPart"/> for the ellipsis.</param>
/// <param name="IsReading">Whether it is the reading of the part.</param>
/// <param name="Bounds">Its place in the control.</param>
internal sealed record PlacedText(string Text, int Part, bool IsReading, Rect Bounds)
{
    /// <summary>The part of the ellipsis.</summary>
    public const int NoPart = -1;
}
