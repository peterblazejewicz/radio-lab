// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// A parsed feed body: its items, its floor, the larger of the channel's <c>ttl</c> and <c>syn</c> period (0 when neither), and the
/// enclosures of its RSS 2.0 items.
/// </summary>
/// <param name="Items">The items in feed order.</param>
/// <param name="Floor">The feed floor of every next-fetch wait.</param>
/// <param name="Enclosures">The first enclosure of each item that has one with a URL, keyed by <c>item_id</c>; empty for RSS 1.0.</param>
internal sealed record FeedDocument(IReadOnlyList<FeedItem> Items, TimeSpan Floor, IReadOnlyDictionary<string, FeedEnclosure> Enclosures);

/// <summary>The first <c>enclosure</c> of an RSS 2.0 item, as the feed gives it, with the item's <c>itunes:duration</c>.</summary>
/// <param name="Url">The <c>url</c> attribute, trimmed; not checked.</param>
/// <param name="Type">The <c>type</c> attribute, trimmed, or null.</param>
/// <param name="Length">The <c>length</c> attribute in bytes, or null when missing, 0 or not a whole number.</param>
/// <param name="FeedSeconds">The <c>itunes:duration</c> in seconds, or null when missing or unreadable.</param>
internal sealed record FeedEnclosure(string Url, string? Type, long? Length, int? FeedSeconds);

/// <summary>
/// The feed reader of RSS 1.0 (RDF) and RSS 2.0, chosen by the root element, never by the content type; DTD processing is prohibited.
/// Both collapse white space in titles and leads and skip an item without a title or an id; an unparsable date gives null.
/// </summary>
internal static partial class FeedReader
{
    /// <summary>The check logged when an RSS 2.0 item has no title.</summary>
    private const string NoTitleCheck = "no_title";

    /// <summary>The check logged when an RSS 2.0 item has neither a <c>guid</c> nor an absolute http(s) link.</summary>
    private const string NoIdCheck = "no_id";

    /// <summary>The default <c>sy:updatePeriod</c> of the syndication module, upper case.</summary>
    private const string DailyPeriod = "DAILY";

    /// <summary>The most parts of an <c>itunes:duration</c>: hours, minutes and seconds.</summary>
    private const int MaxDurationParts = 3;

    /// <summary>The largest minutes or seconds part of an <c>itunes:duration</c> after its first part.</summary>
    private const int MaxMinuteOrSecond = 59;

    /// <summary>The longest <c>itunes:duration</c> that is read, 24 h in seconds; a longer one is unreadable.</summary>
    private const int MaxDurationSeconds = 24 * 60 * 60;

    private const int SecondsPerMinute = 60;

    private static readonly XNamespace s_rss = "http://purl.org/rss/1.0/";
    private static readonly XNamespace s_rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_sy = "http://purl.org/rss/1.0/modules/syndication/";
    private static readonly XNamespace s_itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";

    /// <summary>Reads a feed body.</summary>
    /// <param name="body">The body, decompressed.</param>
    /// <param name="feedId">The feed id stamped on each item.</param>
    /// <param name="sourceName">The source name stamped on each item.</param>
    /// <param name="fetchedAt">The fetch time stamped on each item.</param>
    /// <param name="logger">The logger of the skipped RSS 2.0 items.</param>
    /// <returns>The document.</returns>
    /// <exception cref="XmlException">The body is not well-formed XML or holds a DTD.</exception>
    public static FeedDocument Read(Stream body, string feedId, string sourceName, DateTimeOffset fetchedAt, ILogger logger)
    {
        XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using XmlReader reader = XmlReader.Create(body, settings);
        XDocument document = XDocument.Load(reader);
        XElement root = document.Root ?? throw new XmlException("The feed has no root element.");
        if (root.Name == "rss")
        {
            return ReadRss(root, feedId, sourceName, fetchedAt, logger);
        }

        List<FeedItem> items = [];
        foreach (XElement item in root.Elements(s_rss + "item"))
        {
            string title = Collapse(item.Element(s_rss + "title")?.Value);
            string? link = item.Element(s_rss + "link")?.Value.Trim();
            string? about = item.Attribute(s_rdf + "about")?.Value;
            string? id = ItemIds.Canonical(about, link);
            if (title.Length == 0 || id is null)
            {
                continue;
            }

            items.Add(new FeedItem(
                id,
                feedId,
                sourceName,
                title,
                Collapse(item.Element(s_rss + "description")?.Value),
                Date(item.Element(s_dc + "date")?.Value),
                fetchedAt,
                string.IsNullOrEmpty(link) ? about!.Trim() : link));
        }

        XElement? channel = root.Element(s_rss + "channel");
        TimeSpan ttl = Ttl(channel);
        TimeSpan syn = SynPeriod(channel);
        return new FeedDocument(items, ttl > syn ? ttl : syn, ReadOnlyDictionary<string, FeedEnclosure>.Empty);
    }

    /// <summary>Logs the items that a read skipped: one line for each failed check with the number of its items.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="feedId">The feed id.</param>
    /// <param name="failedChecks">The failed check of each skipped item.</param>
    public static void LogSkipped(ILogger logger, string feedId, IEnumerable<string> failedChecks)
    {
        foreach (IGrouping<string, string> check in failedChecks.GroupBy(c => c))
        {
            logger.LogWarning("Items of feed {FeedId} skipped: {Check}, number {Number}.", feedId, check.Key, check.Count());
        }
    }

    /// <summary>
    /// The RSS 2.0 branch: items of <c>rss/channel</c> with the id of <see cref="ItemIds.Rss"/>; the skipped items are logged by check
    /// with their number and no item text. Markup in a description is kept as text. An item with no <c>link</c> takes its <c>guid</c> as
    /// its link, which may not be a URL; a relative link is kept as it is.
    /// </summary>
    private static FeedDocument ReadRss(XElement root, string feedId, string sourceName, DateTimeOffset fetchedAt, ILogger logger)
    {
        XElement? channel = root.Element("channel");
        List<FeedItem> items = [];
        Dictionary<string, FeedEnclosure> enclosures = new(StringComparer.Ordinal);
        List<string> failedChecks = [];
        foreach (XElement item in channel?.Elements("item") ?? [])
        {
            string title = Collapse(item.Element("title")?.Value);
            string? link = item.Element("link")?.Value.Trim();
            string? guidValue = item.Element("guid")?.Value.Trim();
            string? id = ItemIds.Rss(guidValue, link);
            string? failedCheck = title.Length == 0 ? NoTitleCheck : id is null ? NoIdCheck : null;
            if (failedCheck is not null)
            {
                failedChecks.Add(failedCheck);
                continue;
            }

            items.Add(new FeedItem(
                id!,
                feedId,
                sourceName,
                title,
                Collapse(item.Element("description")?.Value),
                Date(item.Element("pubDate")?.Value),
                fetchedAt,
                string.IsNullOrEmpty(link) ? guidValue! : link));
            XElement? enclosure = item.Element("enclosure");
            string? url = enclosure?.Attribute("url")?.Value.Trim();
            if (!string.IsNullOrEmpty(url))
            {
                enclosures.TryAdd(id!, new FeedEnclosure(
                    url,
                    enclosure!.Attribute("type")?.Value.Trim(),
                    long.TryParse(enclosure.Attribute("length")?.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long length) && length > 0 ? length : null,
                    Duration(item.Element(s_itunes + "duration")?.Value)));
            }
        }

        LogSkipped(logger, feedId, failedChecks);
        TimeSpan ttl = Ttl(channel);
        TimeSpan syn = SynPeriod(channel);
        return new FeedDocument(items, ttl > syn ? ttl : syn, enclosures);
    }

    /// <summary>
    /// An <c>itunes:duration</c> of digits as <c>ss</c>, <c>mm:ss</c> or <c>hh:mm:ss</c>, every part after the first at most 59; null when
    /// missing, zero, longer than 24 h or of another form.
    /// </summary>
    private static int? Duration(string? text)
    {
        string[] parts = text?.Trim().Split(':') ?? [];
        if (parts.Length is 0 or > MaxDurationParts)
        {
            return null;
        }

        long seconds = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || (i > 0 && value > MaxMinuteOrSecond))
            {
                return null;
            }

            seconds = (seconds * SecondsPerMinute) + value;
        }

        return seconds is > 0 and <= MaxDurationSeconds ? (int)seconds : null;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhiteSpace();

    private static string Collapse(string? text) => text is null ? string.Empty : WhiteSpace().Replace(text, " ").Trim();

    private static DateTimeOffset? Date(string? text) =>
        DateTimeOffset.TryParse(text?.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
            ? date.ToUniversalTime()
            : null;

    /// <summary>The RSS 2.0 <c>ttl</c> of the channel in minutes, read in any namespace; 0 when absent or not a whole number.</summary>
    private static TimeSpan Ttl(XElement? channel)
    {
        string? text = channel?.Elements().FirstOrDefault(e => e.Name.LocalName == "ttl")?.Value.Trim();
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ? TimeSpan.FromMinutes(minutes) : TimeSpan.Zero;
    }

    /// <summary>
    /// The <c>syn</c> period: <c>sy:updatePeriod</c> (default daily) divided by <c>sy:updateFrequency</c> (default 1); 0 when the
    /// channel has neither, or the period is unknown. Monthly counts 30 days and yearly 365.
    /// </summary>
    private static TimeSpan SynPeriod(XElement? channel)
    {
        string? periodText = channel?.Element(s_sy + "updatePeriod")?.Value.Trim();
        string? frequencyText = channel?.Element(s_sy + "updateFrequency")?.Value.Trim();
        if (periodText is null && frequencyText is null)
        {
            return TimeSpan.Zero;
        }

        TimeSpan? period = (periodText?.ToUpperInvariant() ?? DailyPeriod) switch
        {
            "HOURLY" => TimeSpan.FromHours(1),
            DailyPeriod => TimeSpan.FromDays(1),
            "WEEKLY" => TimeSpan.FromDays(7),
            "MONTHLY" => TimeSpan.FromDays(30),
            "YEARLY" => TimeSpan.FromDays(365),
            _ => null,
        };
        if (period is null)
        {
            return TimeSpan.Zero;
        }

        int frequency = int.TryParse(frequencyText, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : 1;
        return period.Value / frequency;
    }
}
