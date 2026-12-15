// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Director.Host.Configuration;

/// <summary>
/// The writer settings (contracts/configuration.md "writer"). Failures name the key, never the value; the API key is
/// reported as present or missing only (AGENTS.md 7.4).
/// </summary>
internal sealed class WriterSettings
{
    /// <summary>Configuration key of the writer mode.</summary>
    public const string ModeKey = "LabRadio:Writer:Mode";

    /// <summary>Configuration key of the model server root URL.</summary>
    public const string BaseUrlKey = "LabRadio:Writer:BaseUrl";

    /// <summary>Configuration key of the model server API key (secret).</summary>
    public const string ApiKeyKey = "LabRadio:Writer:ApiKey";

    /// <summary>Configuration key of the model file name.</summary>
    public const string ModelFileKey = "LabRadio:Writer:ModelFile";

    /// <summary>Configuration key of the budget of one item, retry included.</summary>
    public const string ItemBudgetKey = "LabRadio:Writer:ItemBudget";

    /// <summary>Configuration key of the timeout of one writer call.</summary>
    public const string CallTimeoutKey = "LabRadio:Writer:CallTimeout";

    /// <summary>Configuration key of the pause before the one retry.</summary>
    public const string RetryDelayKey = "LabRadio:Writer:RetryDelay";

    /// <summary>Configuration key of the output-token cap of one call.</summary>
    public const string MaxOutputTokensKey = "LabRadio:Writer:MaxOutputTokens";

    /// <summary>Configuration key of the longest wait for a healthy model server.</summary>
    public const string HealthWaitKey = "LabRadio:Writer:HealthWait";

    /// <summary>Configuration key of the interval between health polls.</summary>
    public const string HealthPollIntervalKey = "LabRadio:Writer:HealthPollInterval";

    /// <summary>The mode that calls the model server and records each answered call.</summary>
    public const string LiveMode = "live";

    /// <summary>The mode that answers writer calls only from the replay corpus.</summary>
    public const string ReplayMode = "replay";

    private const string ModelFileExtension = ".gguf";
    private const int MinApiKeyLength = 16;
    private const int MaxApiKeyLength = 512;
    private const int MinOutputTokens = 16;
    private const int MaxOutputTokensLimit = 512;

    private static readonly TimeSpan s_minItemBudget = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxItemBudget = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_minCallTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxCallTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_minRetryDelay = TimeSpan.Zero;
    private static readonly TimeSpan s_maxRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_minHealthWait = TimeSpan.Zero;
    private static readonly TimeSpan s_maxHealthWait = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_minHealthPoll = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_maxHealthPoll = TimeSpan.FromSeconds(30);

    /// <summary>Gets the writer mode, <see cref="LiveMode"/> or <see cref="ReplayMode"/>.</summary>
    public string Mode { get; private set; } = null!;

    /// <summary>Gets the model server root URL, with a trailing slash; set only from configuration.</summary>
    public Uri BaseUrl { get; private set; } = null!;

    /// <summary>Gets the model server API key (16 to 512 characters, no white space; secret, never logged).</summary>
    public string ApiKey { get; private set; } = null!;

    /// <summary>Gets the model file name (ends with <c>.gguf</c>, no path separator).</summary>
    public string ModelFile { get; private set; } = null!;

    /// <summary>Gets the budget of one item, retry included (1 to 20 s).</summary>
    public TimeSpan ItemBudget { get; private set; }

    /// <summary>Gets the timeout of one writer call (1 to 20 s; less than <see cref="ItemBudget"/>).</summary>
    public TimeSpan CallTimeout { get; private set; }

    /// <summary>Gets the pause before the one retry (0 to 5 s).</summary>
    public TimeSpan RetryDelay { get; private set; }

    /// <summary>Gets the output-token cap of one call (16 to 512).</summary>
    public int MaxOutputTokens { get; private set; }

    /// <summary>Gets the longest wait for a healthy model server (0 to 10 min).</summary>
    public TimeSpan HealthWait { get; private set; }

    /// <summary>Gets the interval between health polls (0.5 to 30 s; at most <see cref="HealthWait"/> when that is not 0).</summary>
    public TimeSpan HealthPollInterval { get; private set; }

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

        if (Uri.TryCreate(configuration[BaseUrlKey], UriKind.Absolute, out Uri? baseUrl)
            && (baseUrl.Scheme == Uri.UriSchemeHttp || baseUrl.Scheme == Uri.UriSchemeHttps))
        {
            this.BaseUrl = new Uri(baseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        }
        else
        {
            failures.Add($"{BaseUrlKey} is missing or not an absolute http or https URL.");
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

        string? modelFile = configuration[ModelFileKey];
        if (modelFile is not null
            && modelFile.Length > ModelFileExtension.Length
            && modelFile.EndsWith(ModelFileExtension, StringComparison.Ordinal)
            && modelFile.IndexOfAny(['/', '\\']) < 0)
        {
            this.ModelFile = modelFile;
        }
        else
        {
            failures.Add($"{ModelFileKey} is missing or not a file name ending {ModelFileExtension} with no path separator.");
        }

        TimeSpan? itemBudget = DirectorSettings.ReadDuration(configuration, ItemBudgetKey, s_minItemBudget, s_maxItemBudget, failures);
        TimeSpan? callTimeout = DirectorSettings.ReadDuration(configuration, CallTimeoutKey, s_minCallTimeout, s_maxCallTimeout, failures);
        if (itemBudget is { } budget && callTimeout is { } timeout && timeout >= budget)
        {
            failures.Add($"{CallTimeoutKey} must be less than {ItemBudgetKey}.");
        }

        this.RetryDelay = DirectorSettings.ReadDuration(configuration, RetryDelayKey, s_minRetryDelay, s_maxRetryDelay, failures) ?? default;

        if (int.TryParse(configuration[MaxOutputTokensKey], NumberStyles.None, CultureInfo.InvariantCulture, out int tokens)
            && tokens is >= MinOutputTokens and <= MaxOutputTokensLimit)
        {
            this.MaxOutputTokens = tokens;
        }
        else
        {
            failures.Add($"{MaxOutputTokensKey} is missing or not a whole number from {MinOutputTokens} to {MaxOutputTokensLimit}.");
        }

        TimeSpan? healthWait = DirectorSettings.ReadDuration(configuration, HealthWaitKey, s_minHealthWait, s_maxHealthWait, failures);
        TimeSpan? healthPoll = DirectorSettings.ReadDuration(configuration, HealthPollIntervalKey, s_minHealthPoll, s_maxHealthPoll, failures);
        if (healthWait is { } wait && healthPoll is { } poll && wait != TimeSpan.Zero && poll > wait)
        {
            failures.Add($"{HealthPollIntervalKey} must be at most {HealthWaitKey} when that is not 0.");
        }

        this.ItemBudget = itemBudget ?? default;
        this.CallTimeout = callTimeout ?? default;
        this.HealthWait = healthWait ?? default;
        this.HealthPollInterval = healthPoll ?? default;
        return failures;
    }
}
