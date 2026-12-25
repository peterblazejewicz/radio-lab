// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The settings of the director host. Failures name the key, never the value.</summary>
internal sealed class DirectorSettings
{
    /// <summary>Configuration key of the speech host base URL.</summary>
    public const string SpeechBaseUrlKey = "LabRadio:Speech:BaseUrl";

    /// <summary>Configuration key of the transport timeout of one speech call.</summary>
    public const string CallTimeoutKey = "LabRadio:Speech:CallTimeout";

    /// <summary>Configuration key of the budget of a whole speech call, retry included.</summary>
    public const string CallBudgetKey = "LabRadio:Speech:CallBudget";

    /// <summary>Configuration key of the timeout of one audio download.</summary>
    public const string DownloadTimeoutKey = "LabRadio:Speech:DownloadTimeout";

    /// <summary>Configuration key of the longest audio a <c>speak</c> reply may report.</summary>
    public const string SegmentLimitKey = "LabRadio:Speech:SegmentLimit";

    /// <summary>Configuration key of the silent lead-in before the ident.</summary>
    public const string LeadInKey = "LabRadio:Playback:LeadIn";

    /// <summary>Configuration key of the time a play may take beyond the lead-in and the audio.</summary>
    public const string MarginKey = "LabRadio:Playback:Margin";

    /// <summary>Configuration key of the output device name of the configured player (for the PipeWire player, the sink <c>node.name</c>).</summary>
    public const string SinkKey = "LabRadio:Playback:Sink";

    /// <summary>Configuration key of the time one sink-mute command of the default audio sink may take.</summary>
    public const string SinkControlTimeoutKey = "LabRadio:Playback:SinkControlTimeout";

    /// <summary>Configuration key of the optional list of further addresses the director listens on, besides loopback.</summary>
    public const string BindAddressesKey = "LabRadio:Director:BindAddresses";

    private const int MaxSinkLength = 256;

    private static readonly TimeSpan s_maxBudget = TimeSpan.FromSeconds(300);
    private static readonly TimeSpan s_maxDownloadTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_minSegmentLimit = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSegmentLimit = TimeSpan.FromSeconds(600);
    private static readonly TimeSpan s_minLeadIn = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan s_maxLeadIn = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_minMargin = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxMargin = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_minSinkControlTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSinkControlTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Gets the speech host base URL, with a trailing slash; set only from configuration.</summary>
    public Uri SpeechBaseUrl { get; private set; } = null!;

    /// <summary>Gets the transport timeout of one speech call; less than <see cref="CallBudget"/>.</summary>
    public TimeSpan CallTimeout { get; private set; }

    /// <summary>Gets the budget of a whole speech call, retry included (at most 300 s).</summary>
    public TimeSpan CallBudget { get; private set; }

    /// <summary>Gets the timeout of one audio download (at most 60 s; less than <see cref="CallBudget"/>).</summary>
    public TimeSpan DownloadTimeout { get; private set; }

    /// <summary>Gets the longest audio a <c>speak</c> reply may report (1 to 600 s); a longer reply is a failed <c>speak</c>.</summary>
    public TimeSpan SegmentLimit { get; private set; }

    /// <summary>Whether audio of this length may be a segment: more than 0 s and at most <see cref="SegmentLimit"/>.</summary>
    /// <param name="seconds">The audio length.</param>
    /// <returns>True when the length is in range.</returns>
    public bool AllowsSegment(double seconds) => seconds > 0 && seconds <= this.SegmentLimit.TotalSeconds;

    /// <summary>Gets the silent lead-in (0.1 to 3 s; the readiness probe plays it alone, so it is never empty).</summary>
    public TimeSpan LeadIn { get; private set; }

    /// <summary>Gets the time a play may take beyond the lead-in and the audio (1 to 30 s): player start-up and sink latency.</summary>
    public TimeSpan Margin { get; private set; }

    /// <summary>Gets the output device name of the configured player; for the PipeWire player, the sink node name.</summary>
    public string Sink { get; private set; } = null!;

    /// <summary>Gets the time one sink-mute command may take (1 to 30 s); a command still running then is killed and fails.</summary>
    public TimeSpan SinkControlTimeout { get; private set; }

    /// <summary>Gets the further addresses the director listens on, besides loopback; empty when the list is unset.</summary>
    public IReadOnlyList<IPAddress> BindAddresses { get; private set; } = [];

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        if (Uri.TryCreate(configuration[SpeechBaseUrlKey], UriKind.Absolute, out Uri? baseUrl)
            && baseUrl.Scheme == Uri.UriSchemeHttp
            && SettingParser.HasNoPath(baseUrl)
            && SettingParser.HasNoQueryFragmentOrUserInfo(baseUrl))
        {
            this.SpeechBaseUrl = SettingParser.BaseUrl(baseUrl);
        }
        else
        {
            failures.Add($"{SpeechBaseUrlKey} is missing or not an http URL without a path, query, fragment or user information.");
        }

        bool callTimeoutValid = SettingParser.TryDuration(configuration[CallTimeoutKey], out TimeSpan callTimeout) && callTimeout > TimeSpan.Zero;
        bool budgetValid = SettingParser.TryDuration(configuration[CallBudgetKey], out TimeSpan budget) && budget > TimeSpan.Zero && budget <= s_maxBudget;
        bool downloadValid = SettingParser.TryDuration(configuration[DownloadTimeoutKey], out TimeSpan download) && download > TimeSpan.Zero && download <= s_maxDownloadTimeout;

        if (!callTimeoutValid)
        {
            failures.Add($"{CallTimeoutKey} is missing or not a duration ({SettingParser.DurationForm}) above 0.");
        }

        if (!budgetValid)
        {
            failures.Add($"{CallBudgetKey} is missing or not a duration ({SettingParser.DurationForm}) above 0 and at most {s_maxBudget.TotalSeconds:0} s.");
        }

        if (!downloadValid)
        {
            failures.Add($"{DownloadTimeoutKey} is missing or not a duration ({SettingParser.DurationForm}) above 0 and at most {s_maxDownloadTimeout.TotalSeconds:0} s.");
        }

        if (callTimeoutValid && budgetValid && callTimeout >= budget)
        {
            failures.Add($"{CallTimeoutKey} must be less than {CallBudgetKey}.");
        }

        if (downloadValid && budgetValid && download >= budget)
        {
            failures.Add($"{DownloadTimeoutKey} must be less than {CallBudgetKey}.");
        }

        this.LeadIn = SettingParser.ReadDuration(configuration, LeadInKey, s_minLeadIn, s_maxLeadIn, failures) ?? default;
        this.Margin = SettingParser.ReadDuration(configuration, MarginKey, s_minMargin, s_maxMargin, failures) ?? default;
        this.SinkControlTimeout = SettingParser.ReadDuration(configuration, SinkControlTimeoutKey, s_minSinkControlTimeout, s_maxSinkControlTimeout, failures) ?? default;

        if (IsNodeName(configuration[SinkKey]))
        {
            this.Sink = configuration[SinkKey]!;
        }
        else
        {
            failures.Add($"{SinkKey} is missing or not a node name (1 to {MaxSinkLength} letters, digits, '.', '_', '-' or ':', not starting with '-').");
        }

        this.SegmentLimit = SettingParser.ReadDuration(configuration, SegmentLimitKey, s_minSegmentLimit, s_maxSegmentLimit, failures) ?? default;
        this.CallTimeout = callTimeout;
        this.CallBudget = budget;
        this.DownloadTimeout = download;
        this.BindAddresses = BindAddressList.Read(configuration, BindAddressesKey, failures);
        return failures;
    }

    private static bool IsNodeName(string? text) =>
        text is { Length: > 0 and <= MaxSinkLength }
        && text[0] != '-'
        && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':');
}
