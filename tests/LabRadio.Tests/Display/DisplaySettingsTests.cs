// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Display;
using LabRadio.Tests.Support;
using DisplayProgram = LabRadio.Display.Program;

namespace LabRadio.Tests.Display;

/// <summary>Tests for the settings of the display program: a missing or invalid value ends the start-up and names the key.</summary>
public sealed class DisplaySettingsTests
{
    private const string DirectorBaseUrlKey = "LabRadio:Display:DirectorBaseUrl";
    private const string ControlTokenKey = "LabRadio:ControlToken";
    private const string AudioOutputUrlKey = "LabRadio:Display:AudioOutputUrl";
    private const string AudioOutputTokenKey = "LabRadio:Display:AudioOutputToken";
    private const string OutputKey = "LabRadio:Display:Output";
    private const string TouchDeviceKey = "LabRadio:Display:TouchDevice";
    private const string PixelsPerMillimetreKey = "LabRadio:Display:PixelsPerMillimetre";
    private const string RequestTimeoutKey = "LabRadio:Display:RequestTimeout";
    private const int ConfigExitCode = 78;
    private const string ControlToken = "placeholder-control-token-of-the-tests";

    private const string SixteenCharacters = "0123456789abcdef";
    private const string LongestDriver = SixteenCharacters + SixteenCharacters + SixteenCharacters + SixteenCharacters;
    private const string ShortestToken = SixteenCharacters + SixteenCharacters;

    /// <summary>Each required key missing ends the start-up with exit 78, in one line that names it.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(DirectorBaseUrlKey)]
    [InlineData(ControlTokenKey)]
    [InlineData(AudioOutputUrlKey)]
    [InlineData(AudioOutputTokenKey)]
    [InlineData(OutputKey)]
    [InlineData(TouchDeviceKey)]
    [InlineData(PixelsPerMillimetreKey)]
    [InlineData(RequestTimeoutKey)]
    public void Run_RequiredKeyMissing_Exits78AndNamesKey(string key)
    {
        // Arrange
        Dictionary<string, string?> values = ValidValues();
        values.Remove(key);
        using ListLoggerProvider log = new();

        // Act
        int exitCode = DisplayProgram.Run(Configuration(values), "no-device-tree", log.CreateLogger("display"), TimeProvider.System, NoDrawing);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(log.Messages), StringComparison.Ordinal);
    }

    /// <summary>Each setting with an invalid value ends the start-up with exit 78, in one line that names the key and not the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(DirectorBaseUrlKey, "http://director.example:1234")]
    [InlineData(ControlTokenKey, "placeholder-of-thirty-one-chars")]
    [InlineData(AudioOutputUrlKey, "http://speaker.example:4321")]
    [InlineData(AudioOutputTokenKey, "placeholder-of-thirty-one-chars")]
    [InlineData(AudioOutputTokenKey, ControlToken)]
    [InlineData(OutputKey, "sample drm")]
    [InlineData(TouchDeviceKey, "/dev/input/event3")]
    [InlineData(PixelsPerMillimetreKey, "1.99")]
    [InlineData(RequestTimeoutKey, "00:00:00.999")]
    public void Run_InvalidValue_Exits78AndNamesKeyWithoutValue(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = ValidValues();
        values[key] = value;
        using ListLoggerProvider log = new();

        // Act
        int exitCode = DisplayProgram.Run(Configuration(values), "no-device-tree", log.CreateLogger("display"), TimeProvider.System, NoDrawing);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string message = Assert.Single(log.Messages);
        Assert.Contains(key, message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, message, StringComparison.Ordinal);
    }

    /// <summary>The other end of each range and the other wrong forms are refused too, with the key and without the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(DirectorBaseUrlKey, "http://localhost:1234/radio")]
    [InlineData(AudioOutputUrlKey, "http://localhost:4321/mcp")]
    [InlineData(AudioOutputUrlKey, "localhost:4321")]
    [InlineData(OutputKey, LongestDriver + "0")]
    [InlineData(OutputKey, "../sample")]
    [InlineData(OutputKey, "sample\n")]
    [InlineData(TouchDeviceKey, "sample-panel")]
    [InlineData(TouchDeviceKey, "/dev/input/by-id/")]
    [InlineData(TouchDeviceKey, "/dev/input/by-id/ ")]
    [InlineData(TouchDeviceKey, "/dev/input/by-id/..")]
    [InlineData(TouchDeviceKey, "/dev/input/by-id/../event3")]
    [InlineData(PixelsPerMillimetreKey, "40.01")]
    [InlineData(PixelsPerMillimetreKey, "5,5")]
    [InlineData(PixelsPerMillimetreKey, "NaN")]
    [InlineData(RequestTimeoutKey, "00:00:10.001")]
    [InlineData(RequestTimeoutKey, "6")]
    public void Populate_OtherInvalidValue_NamesKeyWithoutValue(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = ValidValues();
        values[key] = value;

        // Act
        List<string> failures = new DisplaySettings().Populate(Configuration(values));

        // Assert
        string failure = Assert.Single(failures);
        Assert.StartsWith(key + " ", failure, StringComparison.Ordinal);
        Assert.DoesNotContain(value, failure, StringComparison.Ordinal);
    }

    /// <summary>Both ends of each range are valid.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value at an end of the range.</param>
    [Theory]
    [InlineData(ControlTokenKey, ShortestToken)]
    [InlineData(AudioOutputTokenKey, ShortestToken)]
    [InlineData(OutputKey, "a")]
    [InlineData(OutputKey, LongestDriver)]
    [InlineData(PixelsPerMillimetreKey, "2")]
    [InlineData(PixelsPerMillimetreKey, "40")]
    [InlineData(RequestTimeoutKey, "00:00:01")]
    [InlineData(RequestTimeoutKey, "00:00:10")]
    public void Populate_EndOfRange_IsAccepted(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = ValidValues();
        values[key] = value;

        // Act
        List<string> failures = new DisplaySettings().Populate(Configuration(values));

        // Assert
        Assert.Empty(failures);
    }

    /// <summary>Each valid value is read into its setting.</summary>
    [Fact]
    public void Populate_ValidValues_ReadsEachSetting()
    {
        // Arrange
        DisplaySettings settings = new();

        // Act
        List<string> failures = settings.Populate(Configuration(ValidValues()));

        // Assert
        Assert.Empty(failures);
        Assert.Equal(new Uri("http://localhost:1234/"), settings.DirectorBaseUrl);
        Assert.Equal(ControlToken, settings.ControlToken);
        Assert.Equal(new Uri("http://localhost:4321/"), settings.AudioOutputUrl);
        Assert.Equal("placeholder-speaker-token-of-the-tests", settings.AudioOutputToken);
        Assert.Equal("sample_drm-1", settings.Output);
        Assert.Equal("/dev/input/by-id/sample-panel", settings.TouchDevice);
        Assert.Equal(5.5, settings.PixelsPerMillimetre);
        Assert.Equal(TimeSpan.FromSeconds(6), settings.RequestTimeout);
    }

    /// <summary>A valid value for each of the eight keys.</summary>
    /// <returns>The values by key.</returns>
    internal static Dictionary<string, string?> ValidValues() => new()
    {
        [DirectorBaseUrlKey] = "http://localhost:1234",
        [ControlTokenKey] = ControlToken,
        [AudioOutputUrlKey] = "http://localhost:4321",
        [AudioOutputTokenKey] = "placeholder-speaker-token-of-the-tests",
        [OutputKey] = "sample_drm-1",
        [TouchDeviceKey] = "/dev/input/by-id/sample-panel",
        [PixelsPerMillimetreKey] = "5.5",
        [RequestTimeoutKey] = "00:00:06",
    };

    /// <summary>A configuration with the given values only.</summary>
    /// <param name="values">The values by key.</param>
    /// <returns>The configuration.</returns>
    internal static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    /// <summary>Stands for the drawing, which a failed start-up must not reach.</summary>
    private static int NoDrawing(DisplaySettings settings, string card, Action<string> fail) => throw new InvalidOperationException("The start-up went on.");
}
