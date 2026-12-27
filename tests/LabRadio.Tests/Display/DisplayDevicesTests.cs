// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Display;
using LabRadio.Tests.Support;
using DisplayProgram = LabRadio.Display.Program;

namespace LabRadio.Tests.Display;

/// <summary>Tests for the search for the output and the touch panel, on a folder tree that stands for the device folders of the system.</summary>
public sealed class DisplayDevicesTests : IDisposable
{
    private const string OutputKey = "LabRadio:Display:Output";
    private const string TouchDeviceKey = "LabRadio:Display:TouchDevice";
    private const string Driver = "sample_drm-1";
    private const string TouchDevice = "/dev/input/by-id/sample-panel";
    private const int DeviceExitCode = 69;

    private readonly string _root = Directory.CreateTempSubdirectory("labradio-display-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._root, recursive: true);

    /// <summary>With the output and the touch panel in place the start-up finds both and logs no error.</summary>
    [Fact]
    public void Run_BothDevicesPresent_Exits0()
    {
        // Arrange
        this.AddCard(0, Driver, "connected");
        this.AddTouchPanel();
        using ListLoggerProvider log = new(LogLevel.Error);

        // Act
        int exitCode = this.Run(log);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Empty(log.Messages);
    }

    /// <summary>The drawing gets the settings and the card that was found, and the program ends with its exit code.</summary>
    [Fact]
    public void Run_BothDevicesPresent_DrawsOnTheCardFound()
    {
        // Arrange
        this.AddCard(3, Driver, "connected");
        this.AddTouchPanel();
        using ListLoggerProvider log = new(LogLevel.Error);
        List<(string, string)> drawn = [];

        // Act
        int exitCode = this.Run(log, (settings, card) =>
        {
            drawn.Add((settings.TouchDevice, card));
            return 5;
        });

        // Assert
        Assert.Equal(5, exitCode);
        Assert.Equal([(TouchDevice, Path.Combine(this._root, "dev", "dri", "card3"))], drawn);
        Assert.Empty(log.Messages);
    }

    /// <summary>A screen that refuses its first picture ends the program with 69 and one error that names the keys and the type of the failure only.</summary>
    [Fact]
    public void Run_OutputFailsAtTheStart_Exits69AndNamesTheKeys()
    {
        // Arrange
        this.AddCard(0, Driver, "connected");
        this.AddTouchPanel();
        using ListLoggerProvider log = new(LogLevel.Error);

        // Act
        int exitCode = this.Run(log, (_, _) => throw new InvalidOperationException(TouchDevice));

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        string message = Assert.Single(log.Messages);
        Assert.Contains(OutputKey, message, StringComparison.Ordinal);
        Assert.Contains(TouchDeviceKey, message, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), message, StringComparison.Ordinal);
        Assert.DoesNotContain(TouchDevice, message, StringComparison.Ordinal);
    }

    /// <summary>A machine without any graphics card ends the start-up with 69 and one error that names the key of the output.</summary>
    [Fact]
    public void Run_NoCard_Exits69AndNamesOutputKey()
    {
        // Arrange
        this.AddTouchPanel();
        using ListLoggerProvider log = new(LogLevel.Error);

        // Act
        int exitCode = this.Run(log);

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        string message = Assert.Single(log.Messages);
        Assert.Contains(OutputKey, message, StringComparison.Ordinal);
        Assert.DoesNotContain(Driver, message, StringComparison.Ordinal);
    }

    /// <summary>A card of the driver without a connected screen, or a connected card of another driver only, counts as an absent screen.</summary>
    /// <param name="driver">The driver of the only card.</param>
    /// <param name="status">The state of its connector.</param>
    [Theory]
    [InlineData(Driver, "disconnected")]
    [InlineData(Driver, "unknown")]
    [InlineData("other_drm", "connected")]
    [InlineData(Driver + "0", "connected")]
    public void Run_OutputNotFound_Exits69AndNamesOutputKey(string driver, string status)
    {
        // Arrange
        this.AddCard(0, driver, status);
        this.AddTouchPanel();
        using ListLoggerProvider log = new(LogLevel.Error);

        // Act
        int exitCode = this.Run(log);

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        string message = Assert.Single(log.Messages);
        Assert.Contains(OutputKey, message, StringComparison.Ordinal);
        Assert.DoesNotContain(Driver, message, StringComparison.Ordinal);
    }

    /// <summary>Without the configured touch panel the start-up ends with 69 and one error that names its key; another panel does not count.</summary>
    [Fact]
    public void Run_TouchPanelNotFound_Exits69AndNamesTouchDeviceKey()
    {
        // Arrange
        this.AddCard(0, Driver, "connected");
        this.WriteFile("dev/input/by-id/other-panel", string.Empty);
        using ListLoggerProvider log = new(LogLevel.Error);

        // Act
        int exitCode = this.Run(log);

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        string message = Assert.Single(log.Messages);
        Assert.Contains(TouchDeviceKey, message, StringComparison.Ordinal);
        Assert.DoesNotContain(TouchDevice, message, StringComparison.Ordinal);
    }

    /// <summary>With both devices absent each one has its own error.</summary>
    [Fact]
    public void Run_BothDevicesAbsent_Exits69AndNamesBothKeys()
    {
        // Arrange
        using ListLoggerProvider log = new(LogLevel.Error);

        // Act
        int exitCode = this.Run(log);

        // Assert
        Assert.Equal(DeviceExitCode, exitCode);
        Assert.Collection(
            log.Messages,
            message => Assert.Contains(OutputKey, message, StringComparison.Ordinal),
            message => Assert.Contains(TouchDeviceKey, message, StringComparison.Ordinal));
    }

    /// <summary>The search passes over cards of another driver and cards without a screen, and takes the lowest number, not the first name.</summary>
    [Fact]
    public void FindCard_SeveralCards_ReturnsLowestConnectedCardOfDriver()
    {
        // Arrange
        this.AddCard(0, "other_drm", "connected");
        this.AddCard(1, Driver, "disconnected");
        this.AddCard(2, Driver, "disconnected", "connected");
        this.AddCard(10, Driver, "connected");
        DisplayDevices devices = new(this._root);

        // Act
        string? card = devices.FindCard(Driver);

        // Assert
        Assert.Equal(Path.Combine(this._root, "dev", "dri", "card2"), card);
    }

    /// <summary>A card whose folder has no readable driver, as while it is unplugged, is passed over.</summary>
    [Fact]
    public void FindCard_CardWithoutDriverFile_IsPassedOver()
    {
        // Arrange
        this.WriteFile("sys/class/drm/card0-Sample-1/status", "connected\n");
        Directory.CreateDirectory(Path.Combine(this._root, "sys/class/drm/card0"));
        this.AddCard(1, Driver, "connected");
        DisplayDevices devices = new(this._root);

        // Act
        string? card = devices.FindCard(Driver);

        // Assert
        Assert.Equal(Path.Combine(this._root, "dev", "dri", "card1"), card);
    }

    /// <summary>A link finds its panel while the device that it points at is there, and not after that device is gone.</summary>
    /// <param name="devicePresent">Whether the device is there.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HasTouchPanel_Link_FollowsItsDevice(bool devicePresent)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(this._root, "dev/input/by-id"));
        if (devicePresent)
        {
            this.WriteFile("dev/input/event3", string.Empty);
        }

        Assert.SkipUnless(TryCreateLink(Path.Combine(this._root, "dev/input/by-id/sample-panel"), Path.Combine("..", "event3")), "This account cannot create symbolic links.");
        DisplayDevices devices = new(this._root);

        // Act
        bool found = devices.HasTouchPanel(TouchDevice);

        // Assert
        Assert.Equal(devicePresent, found);
    }

    /// <summary>A link that cannot be followed to a device is an absent panel, not an error of the program.</summary>
    [Fact]
    public void HasTouchPanel_LinkThatCannotBeFollowed_IsAbsent()
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(this._root, "dev/input/by-id"));
        Assert.SkipUnless(TryCreateLink(Path.Combine(this._root, "dev/input/by-id/sample-panel"), "sample-panel"), "This account cannot create symbolic links.");
        DisplayDevices devices = new(this._root);

        // Act
        bool found = devices.HasTouchPanel(TouchDevice);

        // Assert
        Assert.False(found);
    }

    private static bool TryCreateLink(string path, string target)
    {
        try
        {
            File.CreateSymbolicLink(path, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private int Run(ListLoggerProvider log, Func<DisplaySettings, string, int>? draw = null) =>
        DisplayProgram.Run(DisplaySettingsTests.Configuration(DisplaySettingsTests.ValidValues()), this._root, log.CreateLogger("display"), TimeProvider.System, (settings, card, _) => draw?.Invoke(settings, card) ?? 0);

    /// <summary>Adds a card with one connector per state, in the files of the kernel.</summary>
    private void AddCard(int number, string driver, params string[] connectorStates)
    {
        this.WriteFile($"sys/class/drm/card{number}/device/uevent", $"DRIVER={driver}\nMODALIAS=platform:sample\n");
        for (int i = 0; i < connectorStates.Length; i++)
        {
            this.WriteFile($"sys/class/drm/card{number}-Sample-{i + 1}/status", connectorStates[i] + "\n");
        }
    }

    /// <summary>Adds the configured touch panel. A plain file stands for the link, because creating a link can need a right that the account does not have.</summary>
    private void AddTouchPanel() => this.WriteFile("dev/input/by-id/sample-panel", string.Empty);

    private void WriteFile(string path, string text)
    {
        string full = Path.Combine(this._root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
