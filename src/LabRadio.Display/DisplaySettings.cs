// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Configuration;

namespace LabRadio.Display;

/// <summary>The settings of the display program, all required. Failures name the key, never the value.</summary>
internal sealed class DisplaySettings
{
    /// <summary>Configuration key of the base URL of the director.</summary>
    public const string DirectorBaseUrlKey = "LabRadio:Display:DirectorBaseUrl";

    /// <summary>Configuration key of the base URL of the audio output agent.</summary>
    public const string AudioOutputUrlKey = "LabRadio:Display:AudioOutputUrl";

    /// <summary>Configuration key of the token of the audio output agent.</summary>
    public const string AudioOutputTokenKey = "LabRadio:Display:AudioOutputToken";

    /// <summary>Configuration key of the kernel driver name of the output's card.</summary>
    public const string OutputKey = "LabRadio:Display:Output";

    /// <summary>Configuration key of the stable link of the touch panel.</summary>
    public const string TouchDeviceKey = "LabRadio:Display:TouchDevice";

    /// <summary>Configuration key of the text size.</summary>
    public const string PixelsPerMillimetreKey = "LabRadio:Display:PixelsPerMillimetre";

    /// <summary>Configuration key of the timeout of a request to the director or to the audio output agent.</summary>
    public const string RequestTimeoutKey = "LabRadio:Display:RequestTimeout";

    private const string TouchLinkFolder = "/dev/input/by-id/";
    private const int MaxOutputLength = 64;
    private const double MinPixelsPerMillimetre = 2;
    private const double MaxPixelsPerMillimetre = 40;
    private static readonly TimeSpan s_minRequestTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxRequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Gets the base URL of the director: a loopback host, no path, query, fragment or user information.</summary>
    public Uri DirectorBaseUrl { get; private set; } = null!;

    /// <summary>Gets the control token of the director (secret).</summary>
    public string ControlToken { get; private set; } = string.Empty;

    /// <summary>Gets the base URL of the audio output agent: a loopback host, no path, query, fragment or user information.</summary>
    public Uri AudioOutputUrl { get; private set; } = null!;

    /// <summary>Gets the token of the audio output agent, which is not the control token (secret).</summary>
    public string AudioOutputToken { get; private set; } = string.Empty;

    /// <summary>Gets the kernel driver name of the output's card.</summary>
    public string Output { get; private set; } = string.Empty;

    /// <summary>Gets the path of the stable link of the touch panel; an event number would change when the panel is plugged in again.</summary>
    public string TouchDevice { get; private set; } = string.Empty;

    /// <summary>Gets the pixels of the output per millimetre of the screen (2 to 40).</summary>
    public double PixelsPerMillimetre { get; private set; }

    /// <summary>Gets the timeout of a request to the director or to the audio output agent (1 to 10 s).</summary>
    public TimeSpan RequestTimeout { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        this.DirectorBaseUrl = ReadLoopbackBaseUrl(configuration, DirectorBaseUrlKey, failures)!;
        this.ControlToken = ControlTokenSetting.Read(configuration, failures) ?? string.Empty;
        this.AudioOutputUrl = ReadLoopbackBaseUrl(configuration, AudioOutputUrlKey, failures)!;
        if (SettingParser.ReadToken(configuration, AudioOutputTokenKey, failures) is { } audioOutputToken)
        {
            this.AudioOutputToken = audioOutputToken;
            if (audioOutputToken == this.ControlToken)
            {
                failures.Add($"{AudioOutputTokenKey} must differ from {ControlTokenSetting.Key}.");
            }
        }

        if (configuration[OutputKey] is { Length: >= 1 and <= MaxOutputLength } output && output.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            this.Output = output;
        }
        else
        {
            failures.Add($"{OutputKey} is missing or not a driver name of 1 to {MaxOutputLength} letters, digits, _ or -.");
        }

        if (configuration[TouchDeviceKey] is { } touch && touch.StartsWith(TouchLinkFolder, StringComparison.Ordinal) && IsFileName(touch[TouchLinkFolder.Length..]))
        {
            this.TouchDevice = touch;
        }
        else
        {
            failures.Add($"{TouchDeviceKey} is missing or not the path of a link directly in the by-id folder of the input devices.");
        }

        if (double.TryParse(configuration[PixelsPerMillimetreKey], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double pixels)
            && pixels is >= MinPixelsPerMillimetre and <= MaxPixelsPerMillimetre)
        {
            this.PixelsPerMillimetre = pixels;
        }
        else
        {
            failures.Add($"{PixelsPerMillimetreKey} is missing or not a decimal number from {MinPixelsPerMillimetre} to {MaxPixelsPerMillimetre}.");
        }

        this.RequestTimeout = SettingParser.ReadDuration(configuration, RequestTimeoutKey, s_minRequestTimeout, s_maxRequestTimeout, failures) ?? default;

        return failures;
    }

    private static Uri? ReadLoopbackBaseUrl(IConfiguration configuration, string key, List<string> failures)
    {
        if (!SettingParser.TryLoopbackBaseUrl(configuration[key], out Uri? url))
        {
            failures.Add($"{key} is missing or not an http or https URL of a loopback host without path, query, fragment or user information.");
        }

        return url;
    }

    private static bool IsFileName(string name) => !string.IsNullOrWhiteSpace(name) && !name.Contains('/') && name is not ("." or "..");
}
