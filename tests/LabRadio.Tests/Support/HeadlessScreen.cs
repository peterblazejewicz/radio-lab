// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.VisualTree;
using LabRadio.Display;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Screen = LabRadio.Display.Screen;

namespace LabRadio.Tests.Support;

/// <summary>
/// The screen of the display program in memory, with real layout and pixels. The library allows one such platform in a process, so every
/// test uses this one session: it has a thread of its own and runs one body at a time, each with a new application. The fonts of the
/// machine are never asked; the test font stands for them.
/// </summary>
internal static class HeadlessScreen
{
    private static readonly Uri s_systemFonts = new("fonts:SystemFonts");
    private static readonly HeadlessUnitTestSession s_session = HeadlessUnitTestSession.StartNew(typeof(HeadlessScreen), AvaloniaTestIsolationLevel.PerTest);

    /// <summary>Builds the application of one body; the session finds this method by its name.</summary>
    /// <returns>The builder.</returns>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<DisplayApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .With(new FontManagerOptions { DefaultFamilyName = "LabRadio Test Glyphs" })
        .AfterSetup(_ => UseSystemFonts("avares://LabRadio.Tests/Fixtures/fonts"));

    /// <summary>Takes the fonts of a resource folder for those of the machine, until the end of the body.</summary>
    /// <param name="folder">The folder.</param>
    public static void UseSystemFonts(string folder) =>
        FontManager.Current.AddFontCollection(new EmbeddedFontCollection(s_systemFonts, new Uri(folder)));

    /// <summary>Runs a body on the thread of the session.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="body">The body.</param>
    /// <returns>The result.</returns>
    public static Task<T> RunAsync<T>(Func<T> body) => s_session.Dispatch(body, TestContext.Current.CancellationToken);

    /// <summary>Runs a body with a view of the display program on a screen of a neutral size.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="pixelsPerMillimetre">The scale.</param>
    /// <param name="body">The body.</param>
    /// <param name="logger">The log of the view.</param>
    /// <param name="time">The clock of the view.</param>
    /// <returns>The result.</returns>
    public static Task<T> RunAsync<T>(double pixelsPerMillimetre, Func<DisplayWindow, T> body, ILogger? logger = null, TimeProvider? time = null) =>
        RunAsync(() =>
        {
            using DisplayWindow window = Open(pixelsPerMillimetre, logger, time);
            return body(window);
        });

    /// <summary>Runs a body that waits, on the same thread, which draws and takes touches meanwhile.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="pixelsPerMillimetre">The scale.</param>
    /// <param name="body">The body; it goes on after each wait with <c>ConfigureAwait(true)</c>.</param>
    /// <returns>The result.</returns>
    public static Task<T> RunAsync<T>(double pixelsPerMillimetre, Func<DisplayWindow, Task<T>> body) =>
        s_session.Dispatch(
            async () =>
            {
                using DisplayWindow window = Open(pixelsPerMillimetre);
                return await body(window).ConfigureAwait(true);
            },
            TestContext.Current.CancellationToken);

    private static DisplayWindow Open(double pixelsPerMillimetre, ILogger? logger = null, TimeProvider? time = null) =>
        new(new ScreenView(DisplayApp.JapaneseFace()!.Value, logger ?? NullLogger.Instance, time ?? new FakeTimeProvider()), pixelsPerMillimetre);
}

/// <summary>A control on the screen in memory.</summary>
internal sealed class DisplayWindow : IDisposable
{
    /// <summary>The size of the screen in millimetres: a sheet of ISO B6.</summary>
    private const double Width = 176;
    private const double Height = 125;

    private readonly Window _window;
    private readonly FrameCounter _frames = new();

    /// <summary>Initializes a new instance of the <see cref="DisplayWindow"/> class and draws the control.</summary>
    /// <param name="content">The control.</param>
    /// <param name="pixelsPerMillimetre">The scale.</param>
    public DisplayWindow(Control content, double pixelsPerMillimetre)
    {
        this.Content = content;
        this._window = new Window { Width = Width, Height = Height, Content = new Panel { Children = { content, this._frames } } };
        this._window.SetRenderScaling(pixelsPerMillimetre);
        this._window.Show();
        this.Draw();
    }

    /// <summary>Gets the control.</summary>
    public Control Content { get; }

    /// <summary>Gets the texts on the screen, from top to bottom.</summary>
    public IReadOnlyList<DrawnText> Texts =>
        [.. this._window.GetVisualDescendants().OfType<ReadingText>()
            .Where(text => text.Placed.Count > 0 && text.IsEffectivelyVisible)
            .Select(text => new DrawnText(new Rect(text.TranslatePoint(default, this._window)!.Value, text.Bounds.Size), [.. text.Placed]))
            .OrderBy(text => text.Area.Y)];

    /// <summary>Gets the place of the button on the screen, in millimetres; null without a button.</summary>
    public Rect? Button =>
        this.Content.GetVisualDescendants().OfType<Border>().SingleOrDefault(button => button.IsEffectivelyVisible) is { } button
            ? new Rect(button.TranslatePoint(default, this._window)!.Value, button.Bounds.Size)
            : null;

    /// <summary>Gets the number of frames that were drawn.</summary>
    public int Frames => this._frames.Count;

    /// <summary>Gets or sets what happens while a frame is drawn.</summary>
    public Action? OnFrame
    {
        get => this._frames.OnFrame;
        set => this._frames.OnFrame = value;
    }

    /// <summary>Gives the view a screen and draws what changed.</summary>
    /// <param name="screen">The screen.</param>
    /// <returns>The texts on the screen, from top to bottom.</returns>
    public IReadOnlyList<DrawnText> Show(Screen screen)
    {
        ((ScreenView)this.Content).Show(screen);
        this.Draw();
        return this.Texts;
    }

    /// <summary>Gives the view the state of the button and draws what changed.</summary>
    /// <param name="muted">The mute state; null for no button.</param>
    /// <param name="failedTouch">Whether the message of a failed touch shows.</param>
    /// <returns>The texts on the screen, from top to bottom.</returns>
    public IReadOnlyList<DrawnText> ShowButton(bool? muted, bool failedTouch = false)
    {
        ((ScreenView)this.Content).ShowButton(muted, failedTouch);
        this.Draw();
        return this.Texts;
    }

    /// <summary>Puts a finger on the screen.</summary>
    /// <param name="at">The place in millimetres.</param>
    /// <returns>The finger; disposing it before it is lifted cancels its touch.</returns>
    public IHeadlessTouchPointer Press(Point at) => this._window.TouchBegin(at);

    /// <summary>Moves a finger to a place and lifts it there.</summary>
    /// <param name="finger">The finger.</param>
    /// <param name="at">The place in millimetres.</param>
    public void Lift(IHeadlessTouchPointer finger, Point at)
    {
        this._window.TouchMove(finger, at);
        this._window.TouchEnd(finger, at);
    }

    /// <summary>Touches the middle of the button.</summary>
    public void TouchButton()
    {
        Point middle = this.Button!.Value.Center;
        this.Lift(this.Press(middle), middle);
    }

    /// <summary>Lets the library do its work until it draws nothing more.</summary>
    /// <returns>The picture.</returns>
    public Picture Draw()
    {
        using WriteableBitmap frame = this._window.CaptureRenderedFrame()!;
        using ILockedFramebuffer locked = frame.Lock();
        byte[] pixels = new byte[locked.RowBytes * locked.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(locked.Address, pixels, 0, pixels.Length);
        return new Picture(pixels, locked.RowBytes, this._window.RenderScaling);
    }

    /// <inheritdoc/>
    public void Dispose() => this._window.Close();

    /// <summary>Lies over the whole screen, so that each frame has to draw it again, whatever part of the screen changed.</summary>
    private sealed class FrameCounter : Control, ICustomDrawOperation
    {
        public FrameCounter() => this.IsHitTestVisible = false;

        public int Count { get; private set; }

        public Action? OnFrame { get; set; }

        public override void Render(DrawingContext context) => context.Custom(this);

        public void Render(ImmediateDrawingContext context)
        {
            this.Count++;
            this.OnFrame?.Invoke();
        }

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Dispose()
        {
        }
    }
}

/// <summary>One text on the screen.</summary>
/// <param name="Area">The place of its control on the screen, in millimetres.</param>
/// <param name="Placed">Its pieces, with their places in the control.</param>
internal sealed record DrawnText(Rect Area, IReadOnlyList<PlacedText> Placed)
{
    /// <summary>The allowance for sums of floating-point widths, in millimetres.</summary>
    internal const double Tolerance = 0.001;

    /// <summary>The height of a line of the test font for a font size of 1, from the ascent and descent in the font.</summary>
    private const double LineHeight = 1.448;

    /// <summary>Gets the text without the readings.</summary>
    public string Text => string.Concat(this.Placed.Where(piece => !piece.IsReading).Select(piece => piece.Text));

    /// <summary>Gets the font sizes of the text, or of the readings, in millimetres, computed from the rectangles.</summary>
    /// <param name="readings">Whether the readings are asked for.</param>
    /// <returns>The font sizes.</returns>
    public IEnumerable<double> FontSizes(bool readings) =>
        this.Placed.Where(piece => piece.IsReading == readings).Select(piece => piece.Bounds.Height / LineHeight);

    /// <summary>Asserts that every piece is inside the area of the text.</summary>
    public void AssertInside() => Assert.All(this.Placed, piece => Assert.True(
        piece.Bounds is { Left: >= 0, Top: >= 0 } && piece.Bounds.Right <= this.Area.Width + Tolerance && piece.Bounds.Bottom <= this.Area.Height + Tolerance,
        $"{piece} is not inside {this.Area.Size}."));
}

/// <summary>The pixels of a screen, four bytes each: red, green, blue, alpha.</summary>
/// <param name="Pixels">The bytes, row by row.</param>
/// <param name="RowBytes">The bytes of a row.</param>
/// <param name="Scale">The pixels per millimetre.</param>
internal sealed record Picture(byte[] Pixels, int RowBytes, double Scale)
{
    /// <summary>Computes the contrast between the lightest and the darkest pixel of a part of the screen, as WCAG 2.1 defines it.</summary>
    /// <param name="area">The part in millimetres.</param>
    /// <returns>The contrast ratio.</returns>
    public double ContrastIn(Rect area)
    {
        List<double> luminances = [];
        for (int y = (int)(area.Top * this.Scale); y < (int)(area.Bottom * this.Scale); y++)
        {
            for (int x = (int)(area.Left * this.Scale); x < (int)(area.Right * this.Scale); x++)
            {
                ReadOnlySpan<byte> pixel = this.Pixels.AsSpan((y * this.RowBytes) + (x * 4), 3);
                luminances.Add((0.2126 * Linear(pixel[0])) + (0.7152 * Linear(pixel[1])) + (0.0722 * Linear(pixel[2])));
            }
        }

        return (luminances.Max() + 0.05) / (luminances.Min() + 0.05);
    }

    private static double Linear(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
