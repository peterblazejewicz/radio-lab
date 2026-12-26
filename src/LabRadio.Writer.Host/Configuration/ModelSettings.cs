// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Configuration;

namespace LabRadio.Writer.Host.Configuration;

/// <summary>The settings of the model call and of the corpus mode. Failures name the key, never the value; the API key is reported as present or missing only.</summary>
internal sealed class ModelSettings
{
    /// <summary>Configuration key of the mode.</summary>
    public const string ModeKey = "LabRadio:Model:Mode";

    /// <summary>Configuration key of the model server root URL.</summary>
    public const string BaseUrlKey = "LabRadio:Model:BaseUrl";

    /// <summary>Configuration key of the model server API key (secret).</summary>
    public const string ApiKeyKey = "LabRadio:Model:ApiKey";

    /// <summary>Configuration key of the model file name.</summary>
    public const string FileKey = "LabRadio:Model:File";

    /// <summary>Configuration key of the output-token cap of one call.</summary>
    public const string MaxOutputTokensKey = "LabRadio:Model:MaxOutputTokens";

    /// <summary>Configuration key of the limit of one call, the wait for an earlier call included.</summary>
    public const string CallTimeoutKey = "LabRadio:Model:CallTimeout";

    /// <summary>Configuration key of the limit of one health request to the model server.</summary>
    public const string ProbeTimeoutKey = "LabRadio:Model:ProbeTimeout";

    /// <summary>The mode that calls the model server and records each answered call.</summary>
    public const string LiveMode = "live";

    /// <summary>The mode that answers only from the replay corpus.</summary>
    public const string ReplayMode = "replay";

    private const string FileExtension = ".gguf";
    private const int MinApiKeyLength = 16;
    private const int MaxApiKeyLength = 512;
    private const int MinOutputTokens = 16;
    private const int MaxOutputTokensLimit = 512;

    private static readonly TimeSpan s_minCallTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxCallTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_minProbeTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_maxProbeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Gets the mode, <see cref="LiveMode"/> or <see cref="ReplayMode"/>.</summary>
    public string Mode { get; private set; } = null!;

    /// <summary>Gets the model server root URL, with a trailing slash.</summary>
    public Uri BaseUrl { get; private set; } = null!;

    /// <summary>Gets the model server API key (16 to 512 characters, no white space; secret, never logged).</summary>
    public string ApiKey { get; private set; } = null!;

    /// <summary>Gets the model file name (ends with <c>.gguf</c>, no path separator).</summary>
    public string File { get; private set; } = null!;

    /// <summary>Gets the output-token cap of one call (16 to 512).</summary>
    public int MaxOutputTokens { get; private set; }

    /// <summary>Gets the limit of one call, the wait for an earlier call included (1 to 20 s).</summary>
    public TimeSpan CallTimeout { get; private set; }

    /// <summary>Gets the limit of one health request to the model server (0.5 to 10 s).</summary>
    public TimeSpan ProbeTimeout { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        string? mode = configuration[ModeKey];
        if (mode is LiveMode or ReplayMode)
        {
            this.Mode = mode;
        }
        else
        {
            failures.Add($"{ModeKey} is missing or not {LiveMode} or {ReplayMode}.");
        }

        if (SettingParser.TryHttpOrHttpsUrl(configuration[BaseUrlKey], out Uri? baseUrl) && SettingParser.HasNoQueryFragmentOrUserInfo(baseUrl))
        {
            this.BaseUrl = SettingParser.BaseUrl(baseUrl);
        }
        else
        {
            failures.Add($"{BaseUrlKey} is missing or not an absolute http or https URL without a query, fragment or user information.");
        }

        string? apiKey = configuration[ApiKeyKey];
        if (string.IsNullOrEmpty(apiKey))
        {
            failures.Add($"{ApiKeyKey} is missing.");
        }
        else if (apiKey.Length is < MinApiKeyLength or > MaxApiKeyLength || apiKey.Any(char.IsWhiteSpace))
        {
            failures.Add($"{ApiKeyKey} is present but not {MinApiKeyLength} to {MaxApiKeyLength} characters without white space.");
        }
        else
        {
            this.ApiKey = apiKey;
        }

        string? file = configuration[FileKey];
        if (WriteResult.IsModelFileName(file)
            && file.Length > FileExtension.Length
            && file.EndsWith(FileExtension, StringComparison.Ordinal))
        {
            this.File = file;
        }
        else
        {
            failures.Add($"{FileKey} is missing or not a file name ending {FileExtension} with no path separator.");
        }

        if (SettingParser.TryWholeNumber(configuration[MaxOutputTokensKey], out int tokens)
            && tokens is >= MinOutputTokens and <= MaxOutputTokensLimit)
        {
            this.MaxOutputTokens = tokens;
        }
        else
        {
            failures.Add($"{MaxOutputTokensKey} is missing or not a whole number from {MinOutputTokens} to {MaxOutputTokensLimit}.");
        }

        this.CallTimeout = SettingParser.ReadDuration(configuration, CallTimeoutKey, s_minCallTimeout, s_maxCallTimeout, failures) ?? default;
        this.ProbeTimeout = SettingParser.ReadDuration(configuration, ProbeTimeoutKey, s_minProbeTimeout, s_maxProbeTimeout, failures) ?? default;
        return failures;
    }
}
