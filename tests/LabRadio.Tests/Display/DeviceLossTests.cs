// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Avalonia.Logging;
using Avalonia.Rendering.Composition;
using LabRadio.Contracts;
using LabRadio.Display;
using LabRadio.Tests.Support;
using DisplayProgram = LabRadio.Display.Program;
using Screen = LabRadio.Display.Screen;

namespace LabRadio.Tests.Display;

/// <summary>
/// Tests for a screen, a touch panel or a picture that is lost while the display program runs: one error line, exit code 69, and no line
/// that says that the entry was drawn. The devices are a folder tree. Between two steps of the fake clock no real time counts.
/// </summary>
public sealed class DeviceLossTests : IDisposable
{
    private const string OutputKey = "LabRadio:Display:Output";
    private const string TouchDeviceKey = "LabRadio:Display:TouchDevice";
    private const string Driver = "sample_drm-1";
    private const string TouchDevice = "/dev/input/by-id/sample-panel";
    private const string TouchLink = "dev/input/by-id/sample-panel";
    private const string ConnectorStatus = "sys/class/drm/card3-Sample-1/status";
    private const string Sentence = "An invented sentence.";
    private const string ErrorText = "Invented error.";
    private const int DeviceExitCode = 69;

    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 7, 3, 12, TimeSpan.Zero);
    private static readonly TimeSpan s_look = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_frameLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_justBefore = TimeSpan.FromMilliseconds(1);

    private readonly string _root = Directory.CreateTempSubdirectory("labradio-display-").FullName;
    private readonly TrackingTimeProvider _time = new(s_start);
    private readonly ListLoggerProvider _log = new();

    /// <summary>Initializes a new instance of the <see cref="DeviceLossTests"/> class with a connected screen and a touch panel.</summary>
    public DeviceLossTests()
    {
        this.AddCard(3);

        // A plain file stands for the link, because creating a link can need a right that the account does not have.
        this.WriteFile(TouchLink, string.Empty);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Directory.Delete(this._root, recursive: true);
        this._time.Dispose();
        this._log.Dispose();
    }

    /// <summary>
    /// A device that goes away ends the program with 69 and one error that names its key, although the drawing never returns. Both devices
    /// at the same moment give one error too.
    /// </summary>
    /// <param name="lost">What goes away.</param>
    /// <param name="key">The key in the error.</param>
    [Theory]
    [InlineData("screen", OutputKey)]
    [InlineData("card", OutputKey)]
    [InlineData("every_card", OutputKey)]
    [InlineData("panel", TouchDeviceKey)]
    [InlineData("both", OutputKey)]
    public async Task Run_DeviceLost_Exits69WithOneErrorAsync(string lost, string key)
    {
        // Arrange
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<int> run = this.RunAsync((_, _, _) =>
        {
            end.Token.WaitHandle.WaitOne();
            return 0;
        });
        await this._time.WaitForTimerAsync(s_look, TestContext.Current.CancellationToken);

        // Act
        this.Lose(lost);
        this._time.Advance(s_look);
        int exitCode = await run.ConfigureAwait(true);
        await end.CancelAsync();

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        this.AssertOneError(key);
    }

    /// <summary>The devices are looked at each second, and as long as both are there nothing ends.</summary>
    [Fact]
    public async Task WaitForLossAsync_DevicesPresent_LooksEachSecondAsync()
    {
        // Arrange
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<string> loss = this.WaitForLossAsync(end.Token);
        for (int i = 0; i < 10; i++)
        {
            this._time.Advance(s_look);
        }

        bool endedWhilePresent = loss.IsCompleted;

        // Act
        this.Lose("panel");
        this._time.Advance(s_look - s_justBefore);
        bool endedBeforeTheLook = loss.IsCompleted;
        this._time.Advance(s_justBefore);
        string failure = await loss.ConfigureAwait(true);

        // Assert
        Assert.False(endedWhilePresent);
        Assert.False(endedBeforeTheLook);
        Assert.StartsWith(TouchDeviceKey + ": ", failure, StringComparison.Ordinal);
    }

    /// <summary>A panel that goes away between the search at the start and the first look is lost too.</summary>
    [Fact]
    public async Task WaitForLossAsync_PanelGoneBeforeTheFirstLook_IsLostAsync()
    {
        // Arrange
        this.Lose("panel");
        Task<string> loss = this.WaitForLossAsync(TestContext.Current.CancellationToken);

        // Act
        this._time.Advance(s_look);
        string failure = await loss.ConfigureAwait(true);

        // Assert
        Assert.StartsWith(TouchDeviceKey + ": ", failure, StringComparison.Ordinal);
    }

    /// <summary>A screen that was plugged in again between two looks has another card, which the running program does not draw on: it is lost.</summary>
    [Fact]
    public async Task WaitForLossAsync_ScreenBackAsAnotherCard_IsLostAsync()
    {
        // Arrange
        Task<string> loss = this.WaitForLossAsync(TestContext.Current.CancellationToken);

        // Act
        this.Lose("card");
        this.AddCard(4);
        this._time.Advance(s_look);
        string failure = await loss.ConfigureAwait(true);

        // Assert
        Assert.StartsWith(OutputKey + ": ", failure, StringComparison.Ordinal);
    }

    /// <summary>A panel that was plugged in again between two looks is lost, with a new event number and also when it got its old one back.</summary>
    /// <param name="number">The event number after that.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(3)]
    public async Task WaitForLossAsync_PanelPluggedInAgain_IsLostAsync(int number)
    {
        // Arrange
        File.Delete(Path.Combine(this._root, TouchLink));
        Assert.SkipUnless(this.TryAddPanel(number: 3, folder: "input17"), "This account cannot create symbolic links.");
        Task<string> loss = this.WaitForLossAsync(TestContext.Current.CancellationToken);
        this._time.Advance(s_look);
        bool endedBefore = loss.IsCompleted;

        // Act
        this.RemovePanel(number: 3);
        this.TryAddPanel(number, folder: "input18");
        this._time.Advance(s_look);
        string failure = await loss.ConfigureAwait(true);

        // Assert
        Assert.False(endedBefore);
        Assert.StartsWith(TouchDeviceKey + ": ", failure, StringComparison.Ordinal);
    }

    /// <summary>A frame that is not drawn within 5 s ends the program with 69 and one error. When it is drawn after all, its entry gets no line.</summary>
    [Fact]
    public async Task Run_FrameNotDrawn_Exits69WithOneErrorAsync()
    {
        // Arrange
        List<string> failures = [];
        List<int> counts = [];

        // Act
        int exitCode = await this.RunOnScreenAsync(window =>
        {
            ScreenView view = (ScreenView)window.Content;
            view.Failed += failures.Add;
            view.Show(Entry(8));
            this._time.Advance(s_frameLimit - s_justBefore);
            counts.Add(failures.Count);
            view.Show(Entry(9));
            this._time.Advance(s_justBefore);
            counts.Add(failures.Count);
            this._time.Advance(s_frameLimit);
            counts.Add(failures.Count);
            window.Draw();
        });

        // Assert
        Assert.Equal([0, 1, 2], counts);
        Assert.Equal(DeviceExitCode, exitCode);
        this.AssertOneError(OutputKey);
    }

    /// <summary>A frame of the button that is not drawn within 5 s ends the program as one of an entry does.</summary>
    [Fact]
    public async Task Run_FrameOfTheButtonNotDrawn_Exits69WithOneErrorAsync()
    {
        // Arrange & Act
        int exitCode = await this.RunOnScreenAsync(window =>
        {
            ((ScreenView)window.Content).ShowButton(muted: true, failedTouch: false);
            this._time.Advance(s_frameLimit);
            window.Draw();
        });

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        this.AssertOneError(OutputKey);
    }

    /// <summary>
    /// An error of the library, which it does not throw but writes to its own log, ends the program with 69 and one error with its type only.
    /// The entry gets no line, although the library reports its frame as drawn before it writes the error.
    /// </summary>
    [Fact]
    public async Task Run_LibraryFailsToDraw_Exits69WithOneErrorAsync()
    {
        // Arrange
        List<bool> reportedAsDrawn = [];

        // Act
        int exitCode = await this.RunOnScreenAsync(window =>
        {
            ScreenView view = (ScreenView)window.Content;
            window.OnFrame = () => throw new InvalidOperationException(ErrorText);
            view.Show(Entry(8));
            Task rendered = ElementComposition.GetElementVisual(view)!.Compositor.RequestCompositionBatchCommitAsync().Rendered;
            view.Failed += _ => reportedAsDrawn.Add(rendered.IsCompleted);
            window.Draw();
            window.Draw();
        });

        // Assert
        Assert.True(reportedAsDrawn[0]);
        Assert.Equal(DeviceExitCode, exitCode);
        this.AssertOneError(OutputKey);
        Assert.Contains(nameof(InvalidOperationException), Assert.Single(this._log.Messages), StringComparison.Ordinal);
    }

    /// <summary>
    /// A screen that stays as it is draws no frame, and that is no failure: the program ends only when its drawing ends. The time is not much
    /// longer than the limit of a frame, because each second reads the device files, and a virus scanner can hold a new file for a moment.
    /// </summary>
    [Fact]
    public async Task Run_ScreenDoesNotChange_GoesOnAsync()
    {
        // Arrange
        int frames = -1;

        // Act
        int exitCode = await this.RunOnScreenAsync(window =>
        {
            window.Show(Entry(8));
            int before = window.Frames;
            this._time.Advance(2 * s_frameLimit);
            window.Show(Entry(8));
            this._time.Advance(2 * s_frameLimit);
            frames = window.Frames - before;
        });

        // Assert: the log first, because its error says why the program has ended.
        Assert.Equal("Entry 8 of 2026-12-15 drawn at 2026-12-15T07:03:12.0000000+00:00.", Assert.Single(this._log.Messages));
        Assert.Equal(0, exitCode);
        Assert.Equal(0, frames);
    }

    /// <summary>A failed frame gives 69 with its error also when the drawing ends with 0 at the same moment.</summary>
    [Fact]
    public async Task Run_DrawingEndsAfterAFailedFrame_Exits69WithOneErrorAsync()
    {
        // Arrange & Act
        int exitCode = await this.RunAsync((_, _, fail) =>
        {
            fail(OutputKey + ": invented reason.");
            return 0;
        });

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        this.AssertOneError(OutputKey);
    }

    /// <summary>An error that the library writes without an exception, with or without values, ends the program too; the line has the level.</summary>
    /// <param name="withValue">Whether the entry has a value.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_LibraryErrorWithoutAnException_Exits69WithOneErrorAsync(bool withValue)
    {
        // Arrange & Act
        int exitCode = await this.RunOnScreenAsync(_ =>
        {
            ParametrizedLogger log = Logger.TryGet(LogEventLevel.Error, LogArea.Visual)!.Value;
            if (withValue)
            {
                log.Log(this, "Invented entry {Value}", ErrorText);
            }
            else
            {
                log.Log(this, "Invented entry");
            }
        });

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        this.AssertOneError(OutputKey);
        Assert.Contains("(Error)", Assert.Single(this._log.Messages), StringComparison.Ordinal);
    }

    /// <summary>A warning of the library, and an error of another part of it, end nothing and write no line.</summary>
    /// <param name="level">The level.</param>
    /// <param name="area">The part of the library.</param>
    [Theory]
    [InlineData(LogEventLevel.Warning, LogArea.Visual)]
    [InlineData(LogEventLevel.Error, LogArea.Binding)]
    public async Task Run_LibraryLogsSomethingElse_GoesOnAsync(LogEventLevel level, string area)
    {
        // Arrange
        ParametrizedLogger? asked = null;

        // Act
        int exitCode = await this.RunOnScreenAsync(_ =>
        {
            asked = Logger.TryGet(level, area);
            asked?.Log(this, "Invented entry {Error}", new InvalidOperationException(ErrorText));
        });

        // Assert
        Assert.Null(asked);
        Assert.Equal(0, exitCode);
        Assert.Empty(this._log.Messages);
    }

    private static Screen Entry(int index) => Screen.Empty with
    {
        Cue = new CueEvent("2026-12-15", index, s_start),
        Entry = new DisplayEntry(EntryKind.Link, Sentence, Japanese: null, English: null, Credit: null),
    };

    /// <summary>Asserts that the only line is an error with the key, and without a device, a text of an entry, the token or the text of the failure.</summary>
    private void AssertOneError(string key)
    {
        string message = Assert.Single(this._log.Messages);
        Assert.StartsWith(key + ": ", message, StringComparison.Ordinal);
        string[] hidden = [Driver, TouchDevice, this._root, "card", Sentence, ErrorText, DisplaySettingsTests.ValidValues()["LabRadio:ControlToken"]!];
        Assert.DoesNotContain(hidden, text => message.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Runs the program on a thread of its own, because it returns only at its end.</summary>
    private Task<int> RunAsync(Func<DisplaySettings, string, Action<string>, int> draw) => Task.Run(() =>
        DisplayProgram.Run(DisplaySettingsTests.Configuration(DisplaySettingsTests.ValidValues()), this._root, this._log.CreateLogger("display"), this._time, draw));

    /// <summary>
    /// Runs the program with the screen in memory; its drawing ends with 0 after the body. The program does not wait for the drawing after a
    /// failure, so this method does: what the body wrote is complete when it returns.
    /// </summary>
    private async Task<int> RunOnScreenAsync(Action<DisplayWindow> body)
    {
        using DirectorClientRig director = new();
        using SpeakerClientRig speaker = new();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaskCompletionSource<Task<int>> drawing = new();
        int exitCode = await this.RunAsync((_, _, fail) =>
        {
            Task<int> drawn = HeadlessScreen.RunAsync(
                pixelsPerMillimetre: 4,
                window =>
                {
                    DisplayProgram.Connect((ScreenView)window.Content, director.Client, speaker.Client, fail);
                    body(window);
                    return 0;
                },
                this._log.CreateLogger("display"),
                this._time);
            drawing.SetResult(drawn);
            drawn.Wait(cancellationToken);
            return drawn.Result;
        }).ConfigureAwait(false);
        await (await drawing.Task.WaitAsync(cancellationToken).ConfigureAwait(false)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return exitCode;
    }

    private Task<string> WaitForLossAsync(CancellationToken cancellationToken)
    {
        DisplaySettings settings = new();
        Assert.Empty(settings.Populate(DisplaySettingsTests.Configuration(DisplaySettingsTests.ValidValues())));
        DisplayDevices devices = new(this._root);
        return devices.WaitForLossAsync(settings, devices.FindCard(Driver)!, this._time, cancellationToken);
    }

    private void Lose(string what)
    {
        if (what is "screen" or "both")
        {
            this.WriteFile(ConnectorStatus, "disconnected\n");
        }

        if (what is "card")
        {
            Directory.Delete(Path.Combine(this._root, "sys/class/drm/card3"), recursive: true);
            Directory.Delete(Path.Combine(this._root, "sys/class/drm/card3-Sample-1"), recursive: true);
        }

        if (what is "every_card")
        {
            Directory.Delete(Path.Combine(this._root, "sys/class/drm"), recursive: true);
        }

        if (what is "panel" or "both")
        {
            File.Delete(Path.Combine(this._root, TouchLink));
        }
    }

    private void AddCard(int number)
    {
        this.WriteFile($"sys/class/drm/card{number}/device/uevent", $"DRIVER={Driver}\n");
        this.WriteFile($"sys/class/drm/card{number}-Sample-1/status", "connected\n");
    }

    /// <summary>Adds a panel as the kernel shows it: the link of the panel to its event device, and the link of that number to the folder of the device.</summary>
    private bool TryAddPanel(int number, string folder)
    {
        this.WriteFile($"dev/input/event{number}", string.Empty);
        string device = Path.Combine(this._root, "sys/devices", folder, $"event{number}");
        Directory.CreateDirectory(device);
        Directory.CreateDirectory(Path.Combine(this._root, "sys/class/input"));
        try
        {
            File.CreateSymbolicLink(Path.Combine(this._root, TouchLink), Path.Combine("..", $"event{number}"));
            Directory.CreateSymbolicLink(Path.Combine(this._root, "sys/class/input", $"event{number}"), device);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void RemovePanel(int number)
    {
        File.Delete(Path.Combine(this._root, TouchLink));
        File.Delete(Path.Combine(this._root, $"dev/input/event{number}"));
        Directory.Delete(Path.Combine(this._root, "sys/class/input", $"event{number}"));
    }

    private void WriteFile(string path, string text)
    {
        string full = Path.Combine(this._root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
