// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Source;

/// <summary>A parsed feed body: its items and its floor, the larger of the channel's <c>ttl</c> and <c>syn</c> period (0 when neither).</summary>
/// <param name="Items">The items in feed order.</param>
/// <param name="Floor">The feed floor of every next-fetch wait (data-model.md <c>FetchState.feed_floor</c>).</param>
internal sealed record FeedDocument(IReadOnlyList<FeedItem> Items, TimeSpan Floor);

/// <summary>
/// The RSS 1.0 (RDF) reader (FR-001, research.md R13): reads the body whatever its content type, with DTD processing prohibited;
/// collapses white space; skips an item without a title or an id; an unparsable <c>dc:date</c> gives null.
/// </summary>
internal static partial class FeedReader
{
    /// <summary>The default <c>sy:updatePeriod</c> of the syndication module, upper case.</summary>
    private const string DailyPeriod = "DAILY";

    private static readonly XNamespace s_rss = "http://purl.org/rss/1.0/";
    private static readonly XNamespace s_rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_sy = "http://purl.org/rss/1.0/modules/syndication/";

    /// <summary>Reads a feed body.</summary>
    /// <param name="body">The body, decompressed.</param>
    /// <param name="feedId">The feed id stamped on each item.</param>
    /// <param name="sourceName">The source name stamped on each item.</param>
    /// <param name="fetchedAt">The fetch time stamped on each item.</param>
    /// <returns>The document.</returns>
    /// <exception cref="XmlException">The body is not well-formed XML or holds a DTD.</exception>
    public static FeedDocument Read(Stream body, string feedId, string sourceName, DateTimeOffset fetchedAt)
    {
        XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using XmlReader reader = XmlReader.Create(body, settings);
        XDocument document = XDocument.Load(reader);
        XElement root = document.Root ?? throw new XmlException("The feed has no root element.");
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
        return new FeedDocument(items, ttl > syn ? ttl : syn);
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
