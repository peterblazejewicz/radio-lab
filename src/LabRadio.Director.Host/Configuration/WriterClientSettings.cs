// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>
/// The settings of the director's calls to the writer host and to the translator, which has the same limits. Failures name the key, never the value; a key that is a setting of the
/// writer host itself is refused.
/// </summary>
internal sealed class WriterClientSettings
{
    /// <summary>Configuration key of the writer host's base URL.</summary>
    public const string BaseUrlKey = "LabRadio:Writer:BaseUrl";

    /// <summary>Configuration key of the base URL of the writer host that only translates.</summary>
    public const string TranslatorBaseUrlKey = "LabRadio:Translator:BaseUrl";

    /// <summary>Configuration key of the budget of one item, retry included.</summary>
    public const string ItemBudgetKey = "LabRadio:Writer:ItemBudget";

    /// <summary>Configuration key of the timeout of one call to the writer host.</summary>
    public const string CallTimeoutKey = "LabRadio:Writer:CallTimeout";

    /// <summary>Configuration key of the pause before the one retry.</summary>
    public const string RetryDelayKey = "LabRadio:Writer:RetryDelay";

    /// <summary>Configuration key of the longest wait for a ready writer.</summary>
    public const string HealthWaitKey = "LabRadio:Writer:HealthWait";

    /// <summary>Configuration key of the interval between health polls.</summary>
    public const string HealthPollIntervalKey = "LabRadio:Writer:HealthPollInterval";

    /// <summary>The keys that the director had while it called the model server itself.</summary>
    private static readonly string[] s_writerHostKeys =
        ["LabRadio:Writer:Mode", "LabRadio:Writer:ApiKey", "LabRadio:Writer:ModelFile", "LabRadio:Writer:MaxOutputTokens"];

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

    /// <summary>Gets the writer host's base URL, with a trailing slash; set only from configuration.</summary>
    public Uri BaseUrl { get; private set; } = null!;

    /// <summary>Gets the base URL of the writer host that only translates, with a trailing slash; null without the feed of Japanese headlines.</summary>
    public Uri? TranslatorBaseUrl { get; private set; }

    /// <summary>Gets the budget of one item, retry included (1 to 20 s).</summary>
    public TimeSpan ItemBudget { get; private set; }

    /// <summary>Gets the timeout of one call to the writer host (1 to 20 s; less than <see cref="ItemBudget"/>).</summary>
    public TimeSpan CallTimeout { get; private set; }

    /// <summary>Gets the pause before the one retry (0 to 5 s).</summary>
    public TimeSpan RetryDelay { get; private set; }

    /// <summary>Gets the longest wait for a ready writer (0 to 10 min).</summary>
    public TimeSpan HealthWait { get; private set; }

    /// <summary>Gets the interval between health polls (0.5 to 30 s; at most <see cref="HealthWait"/> when that is not 0).</summary>
    public TimeSpan HealthPollInterval { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing, invalid or not of this host.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures =
            [.. s_writerHostKeys.Where(key => configuration[key] is not null).Select(key => $"{key} is set, but it is a setting of the writer host; remove it here.")];

        this.BaseUrl = ReadBaseUrl(configuration[BaseUrlKey], BaseUrlKey, failures)!;

        // Only the feed of Japanese headlines needs the translator.
        string? translator = configuration[TranslatorBaseUrlKey];
        if (configuration.GetSection(FeedListSettings.FeedsKey).GetChildren().Any(f => f[FeedListSettings.RoleField] == FeedListSettings.NewsJapaneseRole))
        {
            this.TranslatorBaseUrl = ReadBaseUrl(translator, TranslatorBaseUrlKey, failures);
        }
        else if (!string.IsNullOrEmpty(translator))
        {
            failures.Add($"{TranslatorBaseUrlKey} is set, but no feed has {FeedListSettings.RoleField} {FeedListSettings.NewsJapaneseRole}; remove it.");
        }

        TimeSpan? itemBudget = SettingParser.ReadDuration(configuration, ItemBudgetKey, s_minItemBudget, s_maxItemBudget, failures);
        TimeSpan? callTimeout = SettingParser.ReadDuration(configuration, CallTimeoutKey, s_minCallTimeout, s_maxCallTimeout, failures);
        if (itemBudget is { } budget && callTimeout is { } timeout && timeout >= budget)
        {
            failures.Add($"{CallTimeoutKey} must be less than {ItemBudgetKey}.");
        }

        this.RetryDelay = SettingParser.ReadDuration(configuration, RetryDelayKey, s_minRetryDelay, s_maxRetryDelay, failures) ?? default;

        TimeSpan? healthWait = SettingParser.ReadDuration(configuration, HealthWaitKey, s_minHealthWait, s_maxHealthWait, failures);
        TimeSpan? healthPoll = SettingParser.ReadDuration(configuration, HealthPollIntervalKey, s_minHealthPoll, s_maxHealthPoll, failures);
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

    private static Uri? ReadBaseUrl(string? value, string key, List<string> failures)
    {
        if (SettingParser.TryHttpOrHttpsUrl(value, out Uri? baseUrl) && SettingParser.HasNoPath(baseUrl) && SettingParser.HasNoQueryFragmentOrUserInfo(baseUrl))
        {
            return SettingParser.BaseUrl(baseUrl);
        }

        failures.Add($"{key} is missing or not an absolute http or https URL without a path, query, fragment or user information.");
        return null;
    }
}
