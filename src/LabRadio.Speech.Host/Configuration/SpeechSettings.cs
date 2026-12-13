// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Microsoft.Extensions.Options;

namespace LabRadio.Speech.Host.Configuration;

/// <summary>The settings of the speech host (contracts/configuration.md "Speech host"). Failures name the key, never the value.</summary>
internal sealed class SpeechSettings
{
    public const string PublicBaseUrlKey = "LabRadio:PublicBaseUrl";
    public const string ModelDirKey = "LabRadio:Assets:ModelDir";
    public const string EspeakDataDirKey = "LabRadio:Assets:EspeakDataDir";
    public const string SidKey = "LabRadio:Synthesis:Sid";
    public const string SpeedKey = "LabRadio:Synthesis:Speed";
    public const string NumThreadsKey = "LabRadio:Synthesis:NumThreads";
    public const string HardLimitKey = "LabRadio:Synthesis:HardLimit";
    public const string MaxCharactersKey = "LabRadio:Synthesis:MaxCharacters";

    /// <summary>Gets the base URL written into the agent card.</summary>
    public Uri PublicBaseUrl { get; private set; } = null!;

    /// <summary>Gets the folder with the model asset files.</summary>
    public string ModelDir { get; private set; } = string.Empty;

    /// <summary>Gets the <c>espeak-ng-data</c> folder.</summary>
    public string EspeakDataDir { get; private set; } = string.Empty;

    /// <summary>Gets the voice id, 0-10; sherpa-onnx replaces an out-of-range id silently (research.md R5).</summary>
    public int Sid { get; private set; }

    /// <summary>Gets the speed, 0.5-2.0.</summary>
    public double Speed { get; private set; }

    /// <summary>Gets the number of inference threads, 1-16.</summary>
    public int NumThreads { get; private set; }

    /// <summary>Gets the longest time one native synthesis call may take before the host exits, 5-300 s.</summary>
    public TimeSpan HardLimit { get; private set; }

    /// <summary>Gets the character cap of one request, 50-2000.</summary>
    public int MaxCharacters { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        if (Uri.TryCreate(configuration[PublicBaseUrlKey], UriKind.Absolute, out Uri? url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        {
            this.PublicBaseUrl = url;
        }
        else
        {
            failures.Add($"{PublicBaseUrlKey} is missing or not an http or https URL.");
        }

        this.ModelDir = Folder(configuration, ModelDirKey, failures);
        this.EspeakDataDir = Folder(configuration, EspeakDataDirKey, failures);

        if (int.TryParse(configuration[SidKey], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int sid) && sid is >= 0 and <= 10)
        {
            this.Sid = sid;
        }
        else
        {
            failures.Add($"{SidKey} is missing or not a voice id from 0 to 10.");
        }

        if (double.TryParse(configuration[SpeedKey], NumberStyles.Float, CultureInfo.InvariantCulture, out double speed) && speed is >= 0.5 and <= 2.0)
        {
            this.Speed = speed;
        }
        else
        {
            failures.Add($"{SpeedKey} is missing or not a speed from 0.5 to 2.0.");
        }

        if (int.TryParse(configuration[NumThreadsKey], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int threads) && threads is >= 1 and <= 16)
        {
            this.NumThreads = threads;
        }
        else
        {
            failures.Add($"{NumThreadsKey} is missing or not a thread count from 1 to 16.");
        }

        if (TimeSpan.TryParse(configuration[HardLimitKey], CultureInfo.InvariantCulture, out TimeSpan limit) && limit >= TimeSpan.FromSeconds(5) && limit <= TimeSpan.FromSeconds(300))
        {
            this.HardLimit = limit;
        }
        else
        {
            failures.Add($"{HardLimitKey} is missing or not a duration (hh:mm:ss) from 5 s to 300 s.");
        }

        if (int.TryParse(configuration[MaxCharactersKey], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int max) && max is >= 50 and <= 2000)
        {
            this.MaxCharacters = max;
        }
        else
        {
            failures.Add($"{MaxCharactersKey} is missing or not a character cap from 50 to 2000.");
        }

        return failures;
    }

    private static string Folder(IConfiguration configuration, string key, List<string> failures)
    {
        string? path = configuration[key];
        if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path))
        {
            return path;
        }

        failures.Add($"{key} is missing or not an existing absolute folder.");
        return string.Empty;
    }
}

/// <summary>Registers and validates <see cref="SpeechSettings"/>.</summary>
internal static class SpeechSettingsExtensions
{
    /// <summary>Binds <see cref="SpeechSettings"/> and validates it on start; the failure names the keys only.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddSpeechSettings(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<SpeechSettings>()
            .Configure<IConfiguration>((settings, configuration) => settings.Populate(configuration))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<SpeechSettings>, Validator>();
        return builder;
    }

    private sealed class Validator(IConfiguration configuration) : IValidateOptions<SpeechSettings>
    {
        public ValidateOptionsResult Validate(string? name, SpeechSettings options)
        {
            List<string> failures = new SpeechSettings().Populate(configuration);
            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
