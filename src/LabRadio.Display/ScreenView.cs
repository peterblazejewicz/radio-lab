// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using LabRadio.Contracts;
using Microsoft.Extensions.Logging;

namespace LabRadio.Display;

/// <summary>
/// The picture of a screen: a large text, a second one under it, the credit, and a free row at the bottom. One unit is one millimetre. An
/// entry stands at the top left, and a Japanese sentence keeps its place and size when the English is added; the lines of the display's own stand in the
/// middle. Use it on the UI thread.
/// </summary>
internal sealed class ScreenView : Grid
{
    private const double Edge = 4;
    private const double Gap = 2;
    private const double BottomRowHeight = 20;

    /// <summary>Room for three lines of the least size; a longer credit must not take the room of the text.</summary>
    private const double CreditHeight = 22;

    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly ReadingText _main;
    private readonly ReadingText _second;
    private readonly ReadingText _credit;
    private readonly RowDefinition _secondRow = new();

    /// <summary>The entries that were drawn, or are being drawn, since the start of the program.</summary>
    private readonly HashSet<(string ProgrammeId, int EntryIndex)> _drawnEntries = [];

    /// <summary>Initializes a new instance of the <see cref="ScreenView"/> class; it is empty.</summary>
    /// <param name="face">The font of every text.</param>
    /// <param name="logger">The log.</param>
    /// <param name="time">The clock of the log line of an entry.</param>
    public ScreenView(Typeface face, ILogger logger, TimeProvider time)
    {
        this._logger = logger;
        this._time = time;
        this._main = new ReadingText(face, largestSize: 12);
        this._second = new ReadingText(face, largestSize: 8) { Margin = new Thickness(0, Gap, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        this._credit = new ReadingText(face, ReadingText.LeastSize) { Margin = new Thickness(0, Gap, 0, 0), MaxHeight = CreditHeight, HorizontalAlignment = HorizontalAlignment.Left };
        this.Margin = new Thickness(Edge);
        this.RowDefinitions =
        [
            new RowDefinition(2, GridUnitType.Star),
            this._secondRow,
            new RowDefinition(GridLength.Auto),
            new RowDefinition(BottomRowHeight, GridUnitType.Pixel),
        ];
        SetRow(this._second, 1);
        SetRow(this._credit, 2);
        this.Children.AddRange([this._main, this._second, this._credit]);
    }

    /// <summary>Shows a screen. What is equal to the screen before stays untouched. The first frame with an entry writes its log line.</summary>
    /// <param name="screen">The screen.</param>
    public void Show(Screen screen)
    {
        bool isEntry = screen.Entry is not null;
        string? second = isEntry ? screen.Entry!.English : screen.Heading is null ? null : screen.Line;
        this._main.Parts = screen.Entry?.Japanese ?? Plain(isEntry ? screen.Entry!.Text : screen.Heading ?? screen.Line);
        this._second.Parts = Plain(second);
        this._credit.Parts = Plain(screen.Entry?.Credit);

        // The first text gets the whole height when no second one is there or can follow, as the English can follow the Japanese.
        this._secondRow.Height = second is null && screen.Entry?.Japanese is null ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        this._main.HorizontalAlignment = this._second.HorizontalAlignment = isEntry ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        this._main.VerticalAlignment = isEntry ? VerticalAlignment.Top : second is null ? VerticalAlignment.Center : VerticalAlignment.Bottom;

        if (screen.Cue is { } cue && this._drawnEntries.Add((cue.ProgrammeId, cue.EntryIndex)))
        {
            // The batch holds the changes above; it is rendered when their frame was handed to the screen. The time is read right then.
            _ = ElementComposition.GetElementVisual(this)!.Compositor.RequestCompositionBatchCommitAsync().Rendered.ContinueWith(
                _ => this.LogDrawn(cue, this._time.GetUtcNow()),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void LogDrawn(CueEvent cue, DateTimeOffset drawnAt)
    {
        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Entry {EntryIndex} of {ProgrammeId} drawn at {DrawnAt:O}.", cue.EntryIndex, cue.ProgrammeId, drawnAt);
        }
    }

    private static ReadingPart[] Plain(string? text) => string.IsNullOrEmpty(text) ? [] : [new ReadingPart(text.ReplaceLineEndings(" "))];
}
