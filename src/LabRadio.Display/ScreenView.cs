// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using LabRadio.Contracts;
using Microsoft.Extensions.Logging;

namespace LabRadio.Display;

/// <summary>
/// The picture of a screen: a large text, a second one under it, the credit, and a row with the button at the bottom, which does not depend on
/// the screen. One unit is one millimetre. An entry stands at the top left, and a Japanese sentence keeps its place and size when the English is added; the
/// lines of the display's own stand in the middle. Use it on the UI thread.
/// </summary>
internal sealed class ScreenView : Grid
{
    private const double Edge = 4;
    private const double Gap = 2;
    private const double BottomRowHeight = 20;

    /// <summary>One more than a finger needs, because rounding to whole pixels can take a part of a millimetre off.</summary>
    private const double ButtonHeight = 16;

    /// <summary>Wide enough for the longer one of its two texts, so that the button keeps its size.</summary>
    private const double ButtonWidth = 40;

    /// <summary>Room for three lines of the least size; a longer credit must not take the room of the text.</summary>
    private const double CreditHeight = 22;

    private const string MuteText = "Mute";
    private const string UnmuteText = "Unmute";
    private const string MutedText = "Muted";
    private const string FailedTouchText = "That did not work";

    private static readonly TimeSpan s_frameLimit = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly ReadingText _main;
    private readonly ReadingText _second;
    private readonly ReadingText _credit;

    /// <summary>The text at the left of the button: the message of a failed touch, else the mark of the mute.</summary>
    private readonly ReadingText _beside;
    private readonly ReadingText _buttonText;
    private readonly Border _button;
    private readonly RowDefinition _secondRow = new();

    /// <summary>The last entry that was drawn or is being drawn; null before the first one. A return to it after a lost connection is not a new entry.</summary>
    private (string ProgrammeId, int EntryIndex)? _lastEntry;

    /// <summary>Whether a frame failed; from then on none counts as drawn.</summary>
    private volatile bool _failed;

    /// <summary>The mute state that the button changes; null without a button.</summary>
    private bool? _muted;

    /// <summary>The finger on the button with the change that the button named when it was put down; null without one.</summary>
    private (IPointer Finger, bool Mute)? _press;

    /// <summary>Initializes a new instance of the <see cref="ScreenView"/> class; it is empty.</summary>
    /// <param name="face">The font of every text.</param>
    /// <param name="logger">The log.</param>
    /// <param name="time">The clock of the log line of an entry and of the limit of a frame.</param>
    public ScreenView(Typeface face, ILogger logger, TimeProvider time)
    {
        this._logger = logger;
        this._time = time;
        this._main = new ReadingText(face, largestSize: 12);
        this._second = new ReadingText(face, largestSize: 8) { Margin = new Thickness(0, Gap, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        this._credit = new ReadingText(face, ReadingText.LeastSize) { Margin = new Thickness(0, Gap, 0, 0), MaxHeight = CreditHeight, HorizontalAlignment = HorizontalAlignment.Left };

        // The rest of the row keeps the button away from the text above it.
        const double Top = BottomRowHeight - ButtonHeight;
        this._beside = new ReadingText(face, largestSize: 8)
        {
            Margin = new Thickness(0, Top, ButtonWidth + Gap, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        this._buttonText = new ReadingText(face, largestSize: 8) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        this._button = new Border
        {
            Width = ButtonWidth,
            Height = ButtonHeight,
            Margin = new Thickness(0, Top, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            BorderThickness = new Thickness(0.5),
            CornerRadius = new CornerRadius(2),
            BorderBrush = DisplayApp.Ink,

            // Without a background only the edge and the letters would take a touch.
            Background = DisplayApp.Background,
            Child = this._buttonText,
            IsVisible = false,
        };
        this._button.PointerPressed += this.OnPressed;
        this._button.PointerReleased += this.OnReleased;
        this._button.PointerCaptureLost += this.OnCaptureLost;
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
        SetRow(this._beside, 3);
        SetRow(this._button, 3);
        this.Children.AddRange([this._main, this._second, this._credit, this._beside, this._button]);
    }

    /// <summary>Occurs on the UI thread when the button was touched, with the change that it names: true for mute, false for unmute.</summary>
    public event Action<bool>? Touched;

    /// <summary>Occurs on any thread when a frame was not drawn, with the error for the log. It can occur again for the next frame.</summary>
    public event Action<string>? Failed;

    /// <summary>
    /// Shows a screen. What is equal to the screen before stays untouched. The first frame with an entry writes its log line. A frame that
    /// is not drawn in time is a failure.
    /// </summary>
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

        CueEvent? newEntry = screen.Cue is { } cue && this._lastEntry != (cue.ProgrammeId, cue.EntryIndex) ? cue : null;
        if (newEntry is not null)
        {
            this._lastEntry = (newEntry.ProgrammeId, newEntry.EntryIndex);
        }

        this.WatchFrame(newEntry);
    }

    /// <summary>Shows the button, whatever the screen is, and beside it the mark of the mute or, in its place, the message of a failed touch.</summary>
    /// <param name="muted">The reported mute state, which the button changes; null for no button.</param>
    /// <param name="failedTouch">Whether the message shows.</param>
    public void ShowButton(bool? muted, bool failedTouch)
    {
        this._muted = muted;
        this._button.IsVisible = muted is not null;
        this._buttonText.Parts = Plain(muted switch { null => null, true => UnmuteText, false => MuteText });
        this._beside.Parts = Plain(failedTouch ? FailedTouchText : muted == true ? MutedText : null);
        this.WatchFrame(newEntry: null);
    }

    /// <summary>Takes an error of the library while it drew.</summary>
    /// <param name="reason">The type of the error.</param>
    public void FailDrawing(string reason) => this.Fail($"the drawing failed ({reason})");

    /// <summary>Waits for the frame with the changes so far: it writes the log line of a new entry, and it is a failure when it is not drawn in time.</summary>
    private void WatchFrame(CueEvent? newEntry)
    {
        // The batch holds the changes; it is rendered when their frame was handed to the screen, or when there was nothing to draw. The
        // time is read right then.
        Compositor compositor = ElementComposition.GetElementVisual(this)!.Compositor;
        _ = compositor.RequestCompositionBatchCommitAsync().Rendered.WaitAsync(s_frameLimit, this._time).ContinueWith(
            frame =>
            {
                DateTimeOffset drawnAt = this._time.GetUtcNow();
                if (frame.Exception is not null)
                {
                    this.Fail($"a frame was not drawn within {s_frameLimit.TotalSeconds} s");
                }
                else if (newEntry is not null)
                {
                    Dispatcher.UIThread.Post(() => this.LogDrawnAfterNextBatch(compositor, newEntry, drawnAt));
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>Of several fingers on the button the first one counts; one that rests elsewhere on the screen does not matter.</summary>
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (this._press is null && this._muted is { } muted)
        {
            this._press = (e.Pointer, !muted);
        }
    }

    /// <summary>
    /// A touch counts when the finger is lifted, so that one put down by mistake can still slide off the button. The library gives the whole
    /// touch to the control where it began, so a swipe that comes from beside the button never counts.
    /// </summary>
    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (this._press is { } press && press.Finger == e.Pointer)
        {
            this._press = null;
            if (this._muted is not null && new Rect(this._button.Bounds.Size).Contains(e.GetPosition(this._button)))
            {
                this.Touched?.Invoke(press.Mute);
            }
        }
    }

    /// <summary>The panel gave the touch up; the next one counts again.</summary>
    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (this._press?.Finger == e.Pointer)
        {
            this._press = null;
        }
    }

    private void Fail(string reason)
    {
        this._failed = true;
        this.Failed?.Invoke($"{DisplaySettings.OutputKey}: {reason}.");
    }

    /// <summary>
    /// Writes the log line of an entry, unless its frame failed. The library calls a frame rendered before it reports the error of that
    /// frame; it takes a later batch only after both.
    /// </summary>
    private void LogDrawnAfterNextBatch(Compositor compositor, CueEvent cue, DateTimeOffset drawnAt) =>
        compositor.RequestCommitAsync().ContinueWith(
            _ =>
            {
                if (!this._failed && this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation("Entry {EntryIndex} of {ProgrammeId} drawn at {DrawnAt:O}.", cue.EntryIndex, cue.ProgrammeId, drawnAt);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private static ReadingPart[] Plain(string? text) => string.IsNullOrEmpty(text) ? [] : [new ReadingPart(text.ReplaceLineEndings(" "))];
}
