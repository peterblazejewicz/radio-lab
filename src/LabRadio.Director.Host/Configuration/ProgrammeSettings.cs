// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>
/// The programme and clock settings, with the cross-checks against
/// the writer, speech and feed settings and the budget-sum invariant. Failures name the key, never the value.
/// </summary>
internal sealed class ProgrammeSettings
{
    /// <summary>Configuration key of the IANA time zone of the on-air hours and the timetable.</summary>
    public const string TimeZoneKey = "LabRadio:Programme:TimeZone";

    /// <summary>Configuration key of the local start of the on-air hours.</summary>
    public const string OnAirStartKey = "LabRadio:Programme:OnAirStart";

    /// <summary>Configuration key of the local end of the on-air hours (the hard out).</summary>
    public const string OnAirEndKey = "LabRadio:Programme:OnAirEnd";

    /// <summary>Configuration key of the time between the start of a preparation and the planned start of its block.</summary>
    public const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";

    /// <summary>Configuration key of the budget of the news executor.</summary>
    public const string NewsBudgetKey = "LabRadio:Programme:NewsBudget";

    /// <summary>Configuration key of the budget of the loader of the last good bulletin.</summary>
    public const string LastGoodBudgetKey = "LabRadio:Programme:LastGoodBudget";

    /// <summary>Configuration key of the budget of the running-order executor.</summary>
    public const string RunningOrderBudgetKey = "LabRadio:Programme:RunningOrderBudget";

    /// <summary>Configuration key of the budget of the pairs executor.</summary>
    public const string PairsBudgetKey = "LabRadio:Programme:PairsBudget";

    /// <summary>Configuration key of the budget of the podcast executor; one enclosure download ends at a third of it.</summary>
    public const string PodcastBudgetKey = "LabRadio:Programme:PodcastBudget";

    /// <summary>Configuration key of the pause between the Japanese clip of a pair and its English sentence.</summary>
    public const string PairPauseKey = "LabRadio:Programme:PairPause";

    /// <summary>Configuration key of the shortest programme that may start.</summary>
    public const string MinimumLengthKey = "LabRadio:Programme:MinimumLength";

    /// <summary>Configuration key of the gap after each entry.</summary>
    public const string EntryGapKey = "LabRadio:Programme:EntryGap";

    /// <summary>Configuration key of the longest wait for a synchronised clock at start-up.</summary>
    public const string SyncWaitKey = "LabRadio:Clock:SyncWait";

    /// <summary>Configuration key of the interval between clock-sync probes.</summary>
    public const string SyncPollIntervalKey = "LabRadio:Clock:SyncPollInterval";

    /// <summary>Configuration key of the start of the one programme that a day had before the timetable. A start with it is refused.</summary>
    private const string SlotTimeKey = "LabRadio:Programme:SlotTime";

    private static readonly TimeSpan s_minPreparationLead = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_maxPreparationLead = TimeSpan.FromHours(2);
    private static readonly TimeSpan s_minNewsBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_maxNewsBudget = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_minLastGoodBudget = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxLastGoodBudget = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_minRunningOrderBudget = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_maxRunningOrderBudget = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_minPairsBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_maxPairsBudget = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_minPodcastBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_maxPodcastBudget = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_minPairPause = TimeSpan.Zero;
    private static readonly TimeSpan s_maxPairPause = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_minMinimumLength = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_maxMinimumLength = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_minEntryGap = TimeSpan.Zero;
    private static readonly TimeSpan s_maxEntryGap = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_minSyncWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSyncWait = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_minSyncPollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSyncPollInterval = TimeSpan.FromMinutes(1);

    /// <summary>Gets the time zone of the on-air hours and the timetable (an IANA id); set only from configuration.</summary>
    public TimeZoneInfo TimeZone { get; private set; } = null!;

    /// <summary>Gets the local start of the on-air hours.</summary>
    public TimeOnly OnAirStart { get; private set; }

    /// <summary>Gets the local end of the on-air hours, later than <see cref="OnAirStart"/> on the same local day.</summary>
    public TimeOnly OnAirEnd { get; private set; }

    /// <summary>
    /// Gets the preparation lead (1 min to 2 h; greater than <see cref="NewsBudget"/> + <see cref="LastGoodBudget"/> + the larger of
    /// <see cref="PairsBudget"/> and <see cref="PodcastBudget"/> + <see cref="RunningOrderBudget"/>, because the last good bulletin is
    /// loaded after the news step and the pairs and podcast branches run side by side).
    /// </summary>
    public TimeSpan PreparationLead { get; private set; }

    /// <summary>Gets the news budget (30 s to 1 h).</summary>
    public TimeSpan NewsBudget { get; private set; }

    /// <summary>Gets the last-good-bulletin budget (1 s to 1 min).</summary>
    public TimeSpan LastGoodBudget { get; private set; }

    /// <summary>Gets the running-order budget (10 s to 30 min).</summary>
    public TimeSpan RunningOrderBudget { get; private set; }

    /// <summary>Gets the pairs budget (30 s to 30 min; greater than the speech call budget).</summary>
    public TimeSpan PairsBudget { get; private set; }

    /// <summary>Gets the podcast budget (30 s to 30 min; greater than the feed request timeout).</summary>
    public TimeSpan PodcastBudget { get; private set; }

    /// <summary>Gets the pause between the Japanese clip of a pair and its English sentence (0 to 10 s).</summary>
    public TimeSpan PairPause { get; private set; }

    /// <summary>Gets the shortest programme that may start (10 s to 30 min; at most half of <see cref="PreparationLead"/>).</summary>
    public TimeSpan MinimumLength { get; private set; }

    /// <summary>Gets the gap after each entry (0 to 5 s).</summary>
    public TimeSpan EntryGap { get; private set; }

    /// <summary>The gap between two entries: the pair pause from a Japanese sentence to its English one, else the entry gap.</summary>
    /// <param name="entry">The kind of the entry.</param>
    /// <param name="next">The kind of the entry after it.</param>
    /// <returns>The gap.</returns>
    public TimeSpan GapBetween(EntryKind entry, EntryKind next) =>
        entry == EntryKind.PairJapanese && next == EntryKind.PairEnglish ? this.PairPause : this.EntryGap;

    /// <summary>Gets the longest wait for a synchronised clock (1 s to 30 min).</summary>
    public TimeSpan SyncWait { get; private set; }

    /// <summary>Gets the interval between clock-sync probes (1 s to 1 min; less than <see cref="SyncWait"/>).</summary>
    public TimeSpan SyncPollInterval { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration; the cross-checks also read writer and speech keys.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        // A Windows id resolves on Windows and, through ICU, elsewhere too; only an IANA id is valid.
        if (TimeZoneInfo.TryFindSystemTimeZoneById(configuration[TimeZoneKey] ?? string.Empty, out TimeZoneInfo? zone) && zone.HasIanaId)
        {
            this.TimeZone = zone;
        }
        else
        {
            failures.Add($"{TimeZoneKey} is missing or not an IANA time zone id.");
        }

        TimeOnly? start = SettingParser.ReadLocalTime(configuration, OnAirStartKey, failures);
        TimeOnly? end = SettingParser.ReadLocalTime(configuration, OnAirEndKey, failures);
        TimeSpan? lead = SettingParser.ReadDuration(configuration, PreparationLeadKey, s_minPreparationLead, s_maxPreparationLead, failures);
        TimeSpan? news = SettingParser.ReadDuration(configuration, NewsBudgetKey, s_minNewsBudget, s_maxNewsBudget, failures);
        TimeSpan? lastGood = SettingParser.ReadDuration(configuration, LastGoodBudgetKey, s_minLastGoodBudget, s_maxLastGoodBudget, failures);
        TimeSpan? pairs = SettingParser.ReadDuration(configuration, PairsBudgetKey, s_minPairsBudget, s_maxPairsBudget, failures);
        TimeSpan? podcast = SettingParser.ReadDuration(configuration, PodcastBudgetKey, s_minPodcastBudget, s_maxPodcastBudget, failures);
        TimeSpan? runningOrder = SettingParser.ReadDuration(configuration, RunningOrderBudgetKey, s_minRunningOrderBudget, s_maxRunningOrderBudget, failures);
        TimeSpan? minimum = SettingParser.ReadDuration(configuration, MinimumLengthKey, s_minMinimumLength, s_maxMinimumLength, failures);
        TimeSpan? syncWait = SettingParser.ReadDuration(configuration, SyncWaitKey, s_minSyncWait, s_maxSyncWait, failures);
        TimeSpan? syncPoll = SettingParser.ReadDuration(configuration, SyncPollIntervalKey, s_minSyncPollInterval, s_maxSyncPollInterval, failures);
        this.EntryGap = SettingParser.ReadDuration(configuration, EntryGapKey, s_minEntryGap, s_maxEntryGap, failures) ?? default;
        this.PairPause = SettingParser.ReadDuration(configuration, PairPauseKey, s_minPairPause, s_maxPairPause, failures) ?? default;

        if (start is { } s && end is { } e && e <= s)
        {
            failures.Add($"{OnAirEndKey} must be later than {OnAirStartKey} on the same local day.");
        }

        if (configuration[SlotTimeKey] is not null)
        {
            failures.Add($"{SlotTimeKey} must not be set: {TimetableSettings.TimetableKey} gives the start of each block.");
        }

        if (lead is { } l && news is { } n && lastGood is { } g && pairs is { } pb && podcast is { } pc && runningOrder is { } r && l <= n + g + (pb > pc ? pb : pc) + r)
        {
            failures.Add($"{PreparationLeadKey} must be greater than {NewsBudgetKey} + {LastGoodBudgetKey} + the larger of {PairsBudgetKey} and {PodcastBudgetKey} + {RunningOrderBudgetKey}.");
        }

        // A block may be as short as half of the lead; with a longer minimum length its preparation would always come too late.
        if (minimum is { } shortest && lead is { } whole && shortest > whole / 2)
        {
            failures.Add($"{MinimumLengthKey} must be at most half of {PreparationLeadKey}.");
        }

        // The cross-checks read the other settings only when they are valid; their own validators report them otherwise.
        WriterClientSettings writer = new();
        if (news is { } n2 && writer.Populate(configuration).Count == 0 && (writer.HealthWait >= n2 || writer.ItemBudget >= n2))
        {
            failures.Add($"{NewsBudgetKey} must be greater than {WriterClientSettings.HealthWaitKey} and {WriterClientSettings.ItemBudgetKey}.");
        }

        DirectorSettings director = new();
        bool directorValid = director.Populate(configuration).Count == 0;
        if (runningOrder is { } r2 && directorValid && director.CallBudget >= r2)
        {
            failures.Add($"{RunningOrderBudgetKey} must be greater than {DirectorSettings.CallBudgetKey}.");
        }

        if (pairs is { } pb2 && directorValid && director.CallBudget >= pb2)
        {
            failures.Add($"{PairsBudgetKey} must be greater than {DirectorSettings.CallBudgetKey}.");
        }

        FeedSettings feed = new();
        if (podcast is { } pc2 && feed.Populate(configuration).Count == 0 && feed.RequestTimeout >= pc2)
        {
            failures.Add($"{PodcastBudgetKey} must be greater than {FeedSettings.RequestTimeoutKey}.");
        }

        if (syncWait is { } w && syncPoll is { } p && p >= w)
        {
            failures.Add($"{SyncPollIntervalKey} must be less than {SyncWaitKey}.");
        }

        this.OnAirStart = start ?? default;
        this.OnAirEnd = end ?? default;
        this.PreparationLead = lead ?? default;
        this.NewsBudget = news ?? default;
        this.LastGoodBudget = lastGood ?? default;
        this.RunningOrderBudget = runningOrder ?? default;
        this.PairsBudget = pairs ?? default;
        this.PodcastBudget = podcast ?? default;
        this.MinimumLength = minimum ?? default;
        this.SyncWait = syncWait ?? default;
        this.SyncPollInterval = syncPoll ?? default;
        return failures;
    }
}
