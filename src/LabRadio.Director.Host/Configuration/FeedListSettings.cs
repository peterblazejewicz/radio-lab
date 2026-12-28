// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Configuration;
using LabRadio.Shared.Text;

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

    /// <summary>Entry field of the role, <see cref="NewsRole"/>, <see cref="PodcastRole"/> or <see cref="NewsJapaneseRole"/>.</summary>
    public const string RoleField = "Role";

    /// <summary>Entry field of the item age limit; on a dated show the episode age limit; a lasting show takes none.</summary>
    public const string MaxItemAgeField = "MaxItemAge";

    /// <summary>Entry field of the fetch interval of a news feed.</summary>
    public const string IntervalField = "Interval";

    /// <summary>Entry field of the wire drop of a news feed.</summary>
    public const string WireDropField = "WireDrop";

    /// <summary>Entry field of the own credit of a news feed with the wire drop on.</summary>
    public const string OwnCreditField = "OwnCredit";

    /// <summary>Entry field of the enabled flag of the second news feed in list order.</summary>
    public const string EnabledField = "Enabled";

    /// <summary>Entry field of the kind of a show, <see cref="DatedKind"/> or <see cref="LastingKind"/>.</summary>
    public const string KindField = "Kind";

    /// <summary>Entry field of the gain of a show in dB.</summary>
    public const string GainField = "Gain";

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

    /// <summary>The role text of a podcast feed.</summary>
    public const string PodcastRole = "podcast";

    /// <summary>The role text of the feed of Japanese headlines; at most one feed has it, on the host of the first news feed.</summary>
    public const string NewsJapaneseRole = "news_japanese";

    /// <summary>The kind text of a dated show.</summary>
    public const string DatedKind = "dated";

    /// <summary>The kind text of a lasting show.</summary>
    public const string LastingKind = "lasting";

    private const int MaxIdLength = 32;
    private const string DateFormat = "yyyy-MM-dd";
    private const string EnabledReason = "only the second news feed in list order takes it";
    private const string ShowFieldReason = "only a podcast feed takes it";

    /// <summary>The fetch lead must exceed this many request timeouts: robots.txt, a delay and the feed request.</summary>
    private const int FetchLeadRequestTimeouts = 3;

    /// <summary>The only fields of a feed of Japanese headlines.</summary>
    private static readonly string[] s_japaneseFields = [IdField, UrlField, SourceNameField, RoleField, MaxItemAgeField, IntervalField];

    private static readonly TimeSpan s_minItemAge = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_maxItemAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan s_minInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_maxInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan s_minFetchLead = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_maxFetchLead = TimeSpan.FromHours(2);

    /// <summary>Gets the feeds in list order; set only from configuration.</summary>
    public IReadOnlyList<FeedDefinition> Feeds { get; private set; } = [];

    /// <summary>
    /// Gets the id of the show for which an episode record of the as-run log without a feed id counts: the first dated show in list order,
    /// because the builds that wrote such records had one podcast feed, a dated one. Null when the list has no dated show.
    /// </summary>
    public string? UnnamedEpisodeFeedId => this.Feeds.FirstOrDefault(f => f.Kind == ShowKind.Dated)?.Id;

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
        HashSet<Uri> urls = [];
        Dictionary<string, int> requestsOfHost = new(StringComparer.Ordinal);
        List<FeedDefinition> feeds = [];
        int newsFeeds = 0;
        Uri? firstNewsUrl = null;
        (int Index, Uri? Url)? japanese = null;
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
            else if (!EnclosureHostRule.IsOneName(url.Host))
            {
                failures.Add($"{Key(index, UrlField)} has a host that is not in ASCII or ends with a dot.");
            }
            else if (!urls.Add(url))
            {
                failures.Add($"{Key(index, UrlField)} repeats the URL of an earlier feed.");
            }

            string? sourceName = ReadText(configuration, Key(index, SourceNameField), failures);
            FeedDefinition? feed = null;
            switch (configuration[Key(index, RoleField)])
            {
                case NewsRole:
                    feed = ReadNews(configuration, index, takesEnabled: newsFeeds == 1, failures);
                    firstNewsUrl = newsFeeds == 0 ? url : firstNewsUrl;
                    newsFeeds++;
                    break;
                case PodcastRole:
                    feed = ReadPodcast(configuration, index, requestTimeout, today, failures);
                    break;
                case NewsJapaneseRole when japanese is not null:
                    failures.Add($"{Key(index, RoleField)} is {NewsJapaneseRole} on a second feed; only one feed takes it.");
                    break;
                case NewsJapaneseRole:
                    feed = ReadNewsJapanese(configuration, index, failures);
                    japanese = (index, url);
                    break;
                default:
                    failures.Add($"{Key(index, RoleField)} is missing or not {NewsRole}, {PodcastRole} or {NewsJapaneseRole}.");
                    break;
            }

            if (feed is not null && failures.Count == before)
            {
                feeds.Add(feed with { Id = id!, Url = url!, SourceName = sourceName! });

                // robots.txt is one request of the day for the host.
                int requests = requestsOfHost.GetValueOrDefault(url!.Host, 1) + RequestsOfADay(feed);
                requestsOfHost[url.Host] = requests;
                if (requests > FetchEtiquette.DailyRequestCap)
                {
                    failures.Add($"{Key(index, UrlField)}: with this feed its host gets more than {FetchEtiquette.DailyRequestCap} scheduled requests a day, robots.txt included.");
                }
            }
        }

        if (newsFeeds == 0)
        {
            failures.Add($"{FeedsKey} has no feed with {RoleField} {NewsRole}.");
        }

        if (japanese is { Url: { } japaneseUrl } entry && firstNewsUrl is not null && japaneseUrl.Host != firstNewsUrl.Host)
        {
            failures.Add($"{Key(entry.Index, UrlField)} is not on the host of the first feed with {RoleField} {NewsRole}.");
        }

        this.Feeds = feeds;
        return failures;
    }

    /// <summary>
    /// The most scheduled requests of a day for a feed: one for a podcast feed; for a news feed the fetches that fit when the jitter makes
    /// each interval as short as it can.
    /// </summary>
    private static int RequestsOfADay(FeedDefinition feed) =>
        feed.Interval is { } interval ? (int)Math.Ceiling(TimeSpan.FromDays(1) / (interval * (1 - FetchEtiquette.Jitter))) : 1;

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
        RejectSet(configuration, Key(index, KindField), ShowFieldReason, failures);
        RejectSet(configuration, Key(index, GainField), ShowFieldReason, failures);
        TimeSpan? maxItemAge = SettingParser.ReadDuration(configuration, Key(index, MaxItemAgeField), s_minItemAge, s_maxItemAge, failures);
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
            MaxItemAge = maxItemAge,
            Interval = interval,
            WireDrop = wireDrop ?? false,
            OwnCredit = string.IsNullOrWhiteSpace(ownCredit) ? null : ownCredit,
            Enabled = enabled,
        };
    }

    private static FeedDefinition ReadNewsJapanese(IConfiguration configuration, int index, List<string> failures)
    {
        foreach (IConfigurationSection field in configuration.GetSection(EntryKey(index)).GetChildren())
        {
            if (!s_japaneseFields.Contains(field.Key, StringComparer.OrdinalIgnoreCase) && (!string.IsNullOrEmpty(field.Value) || field.GetChildren().Any()))
            {
                failures.Add($"{field.Path} is set, but a feed of Japanese headlines does not take it.");
            }
        }

        return Empty with
        {
            Role = FeedRole.NewsJapanese,
            MaxItemAge = SettingParser.ReadDuration(configuration, Key(index, MaxItemAgeField), s_minItemAge, s_maxItemAge, failures),
            Interval = SettingParser.ReadDuration(configuration, Key(index, IntervalField), s_minInterval, s_maxInterval, failures),
        };
    }

    private static FeedDefinition ReadPodcast(IConfiguration configuration, int index, TimeSpan? requestTimeout, DateOnly today, List<string> failures)
    {
        RejectSet(configuration, Key(index, IntervalField), "the podcast feed is fetched once per programme day and takes no interval", failures);
        RejectSet(configuration, Key(index, EnabledField), EnabledReason, failures);
        ShowKind? kind = null;
        TimeSpan? maxItemAge = null;
        switch (configuration[Key(index, KindField)])
        {
            case DatedKind:
                kind = ShowKind.Dated;
                maxItemAge = SettingParser.ReadDuration(configuration, Key(index, MaxItemAgeField), s_minItemAge, s_maxItemAge, failures);
                break;
            case LastingKind:
                kind = ShowKind.Lasting;
                RejectSet(configuration, Key(index, MaxItemAgeField), "the episodes of a lasting show may be of any age", failures);
                break;
            default:
                failures.Add($"{Key(index, KindField)} is missing or not {DatedKind} or {LastingKind}.");
                break;
        }

        double? gain = PlayoutSettings.ReadGain(configuration, Key(index, GainField), failures);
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
            else if (EnclosureHostRule.IsValid(host.Value))
            {
                enclosureHosts.Add(host.Value);
            }
            else
            {
                failures.Add($"{EnclosureHostKey(index, hostIndex)} is not a bare lower-case host name in ASCII (no scheme, port, path or final dot), nor *. and a domain of at least two labels.");
            }
        }

        string? showTitle = ReadSpokenText(configuration, Key(index, ShowTitleField), failures);
        string? publisher = ReadSpokenText(configuration, Key(index, PublisherField), failures);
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
            Kind = kind,
            Gain = gain,
            MaxItemAge = maxItemAge,
            FetchLead = fetchLead,
            EnclosureHosts = enclosureHosts,
            ShowTitle = showTitle,
            Publisher = publisher,
            Credit = credit,
            PublisherLink = publisherLink,
            TermsCheckedOn = termsCheckedOn,
        };
    }

    /// <summary>Gets the template of the role readers; the caller replaces the id, the URL and the source name once every field of the entry is valid.</summary>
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

    /// <summary>Reads a text that the English voice speaks, so it takes no Japanese character.</summary>
    private static string? ReadSpokenText(IConfiguration configuration, string key, List<string> failures)
    {
        string? text = ReadText(configuration, key, failures);
        if (text is not null && JapaneseCharacters.ContainsAny(text))
        {
            failures.Add($"{key} has a Japanese character; the English voice speaks this text.");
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
}
