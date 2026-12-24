// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>
/// The indexed feed list <c>LabRadio:Feeds:&lt;n&gt;:*</c>, numbered from 0 with no gap: per-entry rules, per-role rules and
/// the checks across entries. Failures name the key, never the value.
/// </summary>
internal sealed class FeedListSettings
{
    /// <summary>Configuration key of the feed list; an entry is <c>LabRadio:Feeds:&lt;n&gt;</c>.</summary>
    public const string FeedsKey = "LabRadio:Feeds";

    /// <summary>Entry field of the feed id.</summary>
    public const string IdField = "Id";

    /// <summary>Entry field of the feed URL.</summary>
    public const string UrlField = "Url";

    /// <summary>Entry field of the source name.</summary>
    public const string SourceNameField = "SourceName";

    /// <summary>Entry field of the role, <see cref="NewsRole"/> or <see cref="PodcastRole"/>.</summary>
    public const string RoleField = "Role";

    /// <summary>Entry field of the item age limit; on the podcast feed the episode age limit.</summary>
    public const string MaxItemAgeField = "MaxItemAge";

    /// <summary>Entry field of the fetch interval of a news feed.</summary>
    public const string IntervalField = "Interval";

    /// <summary>Entry field of the wire drop of a news feed.</summary>
    public const string WireDropField = "WireDrop";

    /// <summary>Entry field of the own credit of a news feed with the wire drop on.</summary>
    public const string OwnCreditField = "OwnCredit";

    /// <summary>Entry field of the enabled flag of the second news feed in list order.</summary>
    public const string EnabledField = "Enabled";

    /// <summary>Entry field of the fetch lead of the podcast feed.</summary>
    public const string FetchLeadField = "FetchLead";

    /// <summary>Entry section of the enclosure hosts of the podcast feed; a host is <c>EnclosureHosts:&lt;m&gt;</c>.</summary>
    public const string EnclosureHostsField = "EnclosureHosts";

    /// <summary>Entry field of the show title of the podcast feed.</summary>
    public const string ShowTitleField = "ShowTitle";

    /// <summary>Entry field of the publisher of the podcast feed.</summary>
    public const string PublisherField = "Publisher";

    /// <summary>Entry field of the credit line of the podcast feed.</summary>
    public const string CreditField = "Credit";

    /// <summary>Entry field of the publisher link of the podcast feed.</summary>
    public const string PublisherLinkField = "PublisherLink";

    /// <summary>Entry field of the date the publisher's terms were checked.</summary>
    public const string TermsCheckedOnField = "TermsCheckedOn";

    /// <summary>The role text of a news feed.</summary>
    public const string NewsRole = "news";

    /// <summary>The role text of the podcast feed.</summary>
    public const string PodcastRole = "podcast";

    private const int MaxIdLength = 32;
    private const string DateFormat = "yyyy-MM-dd";
    private const string EnabledReason = "only the second news feed in list order takes it";

    /// <summary>The fetch lead must exceed this many request timeouts: robots.txt, a delay and the feed request.</summary>
    private const int FetchLeadRequestTimeouts = 3;

    private static readonly TimeSpan s_minItemAge = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_maxItemAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan s_minInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_maxInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan s_minFetchLead = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_maxFetchLead = TimeSpan.FromHours(2);

    /// <summary>Gets the feeds in list order; set only from configuration.</summary>
    public IReadOnlyList<FeedDefinition> Feeds { get; private set; } = [];

    /// <summary>Returns the configuration key of one field of a list entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="field">The field.</param>
    /// <returns>The key <c>LabRadio:Feeds:&lt;index&gt;:&lt;field&gt;</c>.</returns>
    public static string Key(int index, string field) => $"{EntryKey(index)}:{field}";

    /// <summary>Returns the configuration key of a list entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The key <c>LabRadio:Feeds:&lt;index&gt;</c>.</returns>
    public static string EntryKey(int index) => string.Create(CultureInfo.InvariantCulture, $"{FeedsKey}:{index}");

    /// <summary>Returns the configuration key of one enclosure host of a list entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="host">The host index.</param>
    /// <returns>The key <c>LabRadio:Feeds:&lt;index&gt;:EnclosureHosts:&lt;host&gt;</c>.</returns>
    public static string EnclosureHostKey(int index, int host) => string.Create(CultureInfo.InvariantCulture, $"{Key(index, EnclosureHostsField)}:{host}");

    /// <summary>Reads the feed list from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration; the fetch-lead check also reads the request timeout.</param>
    /// <param name="time">The clock of the terms date check.</param>
    /// <returns>The failure messages; empty when the list is valid.</returns>
    internal List<string> Populate(IConfiguration configuration, TimeProvider time)
    {
        List<string> failures = [];
        SortedSet<int> indices = ReadIndices(configuration, failures);
        if (indices.Count == 0)
        {
            failures.Add($"{EntryKey(0)} is missing; the feed list starts at entry 0.");
            return failures;
        }

        for (int index = 0; index < indices.Max; index++)
        {
            if (!indices.Contains(index))
            {
                failures.Add($"{EntryKey(index)} is missing; the feed list is numbered from 0 with no gap.");
            }
        }

        FeedSettings shared = new();
        TimeSpan? requestTimeout = shared.Populate(configuration).Count == 0 ? shared.RequestTimeout : null;
        DateOnly today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<string> hosts = new(StringComparer.OrdinalIgnoreCase);
        List<FeedDefinition> feeds = [];
        int newsFeeds = 0;
        bool podcastFeed = false;
        foreach (int index in indices)
        {
            int before = failures.Count;
            string? id = configuration[Key(index, IdField)];
            if (!IsFeedId(id))
            {
                failures.Add($"{Key(index, IdField)} is missing or not 1 to {MaxIdLength} of a-z, 0-9 and '-'.");
            }
            else if (!ids.Add(id))
            {
                failures.Add($"{Key(index, IdField)} repeats the id of an earlier feed.");
            }

            if (!SettingParser.TryHttpsUrl(configuration[Key(index, UrlField)], out Uri? url))
            {
                failures.Add($"{Key(index, UrlField)} is missing or not an absolute https URL.");
            }
            else if (!hosts.Add(url.Host))
            {
                failures.Add($"{Key(index, UrlField)} has the host of an earlier feed.");
            }

            string? sourceName = ReadText(configuration, Key(index, SourceNameField), failures);
            TimeSpan? maxItemAge = SettingParser.ReadDuration(configuration, Key(index, MaxItemAgeField), s_minItemAge, s_maxItemAge, failures);
            FeedDefinition? feed = null;
            switch (configuration[Key(index, RoleField)])
            {
                case NewsRole:
                    feed = ReadNews(configuration, index, takesEnabled: newsFeeds == 1, failures);
                    newsFeeds++;
                    break;
                case PodcastRole:
                    if (podcastFeed)
                    {
                        failures.Add($"{Key(index, RoleField)} names a second podcast feed; the list holds at most one.");
                    }

                    feed = ReadPodcast(configuration, index, requestTimeout, today, failures);
                    podcastFeed = true;
                    break;
                default:
                    failures.Add($"{Key(index, RoleField)} is missing or not {NewsRole} or {PodcastRole}.");
                    break;
            }

            if (feed is not null && failures.Count == before)
            {
                feeds.Add(feed with { Id = id!, Url = url!, SourceName = sourceName!, MaxItemAge = maxItemAge!.Value });
            }
        }

        if (newsFeeds == 0)
        {
            failures.Add($"{FeedsKey} has no feed with {RoleField} {NewsRole}.");
        }

        this.Feeds = feeds;
        return failures;
    }

    /// <summary>Reads the entry indices; a child key that is not a whole number in canonical form is a failure.</summary>
    private static SortedSet<int> ReadIndices(IConfiguration configuration, List<string> failures)
    {
        SortedSet<int> indices = [];
        foreach (IConfigurationSection entry in configuration.GetSection(FeedsKey).GetChildren())
        {
            if (SettingParser.TryListIndex(entry.Key, out int index))
            {
                indices.Add(index);
            }
            else
            {
                AddNotAnIndex(FeedsKey, entry.Key, failures);
            }
        }

        return indices;
    }

    private static void AddNotAnIndex(string listKey, string entryKey, List<string> failures) =>
        failures.Add($"{listKey}:{entryKey} is not an entry index (0, 1, 2, ...).");

    private static FeedDefinition ReadNews(IConfiguration configuration, int index, bool takesEnabled, List<string> failures)
    {
        TimeSpan? interval = SettingParser.ReadDuration(configuration, Key(index, IntervalField), s_minInterval, s_maxInterval, failures);
        bool? wireDrop = ReadBool(configuration, Key(index, WireDropField), failures);
        string? ownCredit = configuration[Key(index, OwnCreditField)];
        if (wireDrop == true && string.IsNullOrWhiteSpace(ownCredit))
        {
            failures.Add($"{Key(index, OwnCreditField)} is missing or empty; a feed with {WireDropField} on needs it.");
        }

        bool? enabled = null;
        if (takesEnabled)
        {
            enabled = ReadBool(configuration, Key(index, EnabledField), failures);
        }
        else
        {
            RejectSet(configuration, Key(index, EnabledField), EnabledReason, failures);
        }

        return Empty with
        {
            Role = FeedRole.News,
            Interval = interval,
            WireDrop = wireDrop ?? false,
            OwnCredit = string.IsNullOrWhiteSpace(ownCredit) ? null : ownCredit,
            Enabled = enabled,
        };
    }

    private static FeedDefinition ReadPodcast(IConfiguration configuration, int index, TimeSpan? requestTimeout, DateOnly today, List<string> failures)
    {
        RejectSet(configuration, Key(index, IntervalField), "the podcast feed is fetched once per programme day and takes no interval", failures);
        RejectSet(configuration, Key(index, EnabledField), EnabledReason, failures);
        TimeSpan? fetchLead = SettingParser.ReadDuration(configuration, Key(index, FetchLeadField), s_minFetchLead, s_maxFetchLead, failures);
        if (fetchLead is { } lead && requestTimeout is { } timeout && lead <= timeout * FetchLeadRequestTimeouts)
        {
            failures.Add($"{Key(index, FetchLeadField)} must be greater than {FetchLeadRequestTimeouts} times {FeedSettings.RequestTimeoutKey}.");
        }

        List<string> enclosureHosts = [];
        string hostsKey = Key(index, EnclosureHostsField);
        IConfigurationSection[] hostEntries = [.. configuration.GetSection(hostsKey).GetChildren()];
        if (hostEntries.Length == 0)
        {
            failures.Add($"{hostsKey} is missing; the podcast feed needs at least one enclosure host.");
        }

        foreach (IConfigurationSection host in hostEntries)
        {
            if (!SettingParser.TryListIndex(host.Key, out int hostIndex))
            {
                AddNotAnIndex(hostsKey, host.Key, failures);
            }
            else if (IsBareHost(host.Value))
            {
                enclosureHosts.Add(host.Value);
            }
            else
            {
                failures.Add($"{EnclosureHostKey(index, hostIndex)} is not a bare lower-case host name (no scheme, port or path).");
            }
        }

        string? showTitle = ReadText(configuration, Key(index, ShowTitleField), failures);
        string? publisher = ReadText(configuration, Key(index, PublisherField), failures);
        string? credit = ReadText(configuration, Key(index, CreditField), failures);
        if (!SettingParser.TryHttpsUrl(configuration[Key(index, PublisherLinkField)], out Uri? publisherLink))
        {
            failures.Add($"{Key(index, PublisherLinkField)} is missing or not an absolute https URL.");
        }

        DateOnly? termsCheckedOn = null;
        if (DateOnly.TryParseExact(configuration[Key(index, TermsCheckedOnField)], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            && date <= today)
        {
            termsCheckedOn = date;
        }
        else
        {
            failures.Add($"{Key(index, TermsCheckedOnField)} is missing, not an ISO 8601 date ({DateFormat}), or after today (UTC).");
        }

        return Empty with
        {
            Role = FeedRole.Podcast,
            FetchLead = fetchLead,
            EnclosureHosts = enclosureHosts,
            ShowTitle = showTitle,
            Publisher = publisher,
            Credit = credit,
            PublisherLink = publisherLink,
            TermsCheckedOn = termsCheckedOn,
        };
    }

    /// <summary>Gets the template of the role readers; the caller replaces the common fields once every field of the entry is valid.</summary>
    private static FeedDefinition Empty => new() { Id = string.Empty, Url = null!, SourceName = string.Empty, Role = FeedRole.News, MaxItemAge = default };

    private static void RejectSet(IConfiguration configuration, string key, string reason, List<string> failures)
    {
        if (!string.IsNullOrEmpty(configuration[key]))
        {
            failures.Add($"{key} is set, but {reason}.");
        }
    }

    private static string? ReadText(IConfiguration configuration, string key, List<string> failures)
    {
        string? text = configuration[key];
        if (string.IsNullOrWhiteSpace(text))
        {
            failures.Add($"{key} is missing or empty.");
            return null;
        }

        return text;
    }

    private static bool? ReadBool(IConfiguration configuration, string key, List<string> failures)
    {
        if (bool.TryParse(configuration[key], out bool value))
        {
            return value;
        }

        failures.Add($"{key} is missing or not a boolean.");
        return null;
    }

    private static bool IsFeedId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? text) =>
        text is { Length: > 0 and <= MaxIdLength } && text.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    private static bool IsBareHost([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? text) =>
        !string.IsNullOrEmpty(text)
        && Uri.CheckHostName(text) is UriHostNameType.Dns
        && string.Equals(text, text.ToLowerInvariant(), StringComparison.Ordinal);
}
