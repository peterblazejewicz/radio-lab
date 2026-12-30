// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using LabRadio.Contracts;

namespace LabRadio.Tests.Support;

/// <summary>Small invented RSS 1.0 and RSS 2.0 bodies with a chosen <c>ttl</c> and <c>syn</c> period, for the etiquette and reader tests, and bodies of chosen news items and episodes.</summary>
internal static class FeedBodies
{
    /// <summary>The <c>item_id</c> of the one item of every body.</summary>
    public const string ItemId = "https://news.example/articles/100";

    /// <summary>A feed with one item.</summary>
    /// <param name="ttlMinutes">The channel <c>ttl</c> in minutes, or null for none.</param>
    /// <param name="synPeriod">The <c>sy:updatePeriod</c>, or null for none.</param>
    /// <param name="synFrequency">The <c>sy:updateFrequency</c>, or null for none.</param>
    /// <returns>The body text.</returns>
    public static string Rdf(int? ttlMinutes = null, string? synPeriod = null, int? synFrequency = null) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
            + "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns=\"http://purl.org/rss/1.0/\""
            + " xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:sy=\"http://purl.org/rss/1.0/modules/syndication/\">"
            + $"<channel rdf:about=\"https://feed.example/rss\"><title>Example</title>{Channel(ttlMinutes, synPeriod, synFrequency)}</channel>"
            + $"<item rdf:about=\"{ItemId}\"><title>Harbour cranes get a new coat of paint</title>"
            + $"<link>{ItemId}</link><description>A short invented lead.</description>"
            + "<dc:date>2026-12-15T05:00:00+00:00</dc:date></item>"
            + "</rdf:RDF>";

    /// <summary>An RSS 2.0 feed with one item.</summary>
    /// <param name="ttlMinutes">The channel <c>ttl</c> in minutes, or null for none.</param>
    /// <param name="synPeriod">The <c>sy:updatePeriod</c>, or null for none.</param>
    /// <param name="synFrequency">The <c>sy:updateFrequency</c>, or null for none.</param>
    /// <returns>The body text.</returns>
    public static string Rss(int? ttlMinutes = null, string? synPeriod = null, int? synFrequency = null) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
            + "<rss version=\"2.0\" xmlns:sy=\"http://purl.org/rss/1.0/modules/syndication/\">"
            + $"<channel><title>Example</title>{Channel(ttlMinutes, synPeriod, synFrequency)}"
            + "<item><title>Harbour cranes get a new coat of paint</title>"
            + $"<link>{ItemId}</link><guid>{ItemId}</guid><description>A short invented lead.</description>"
            + "<pubDate>Tue, 15 Dec 2026 05:00:00 GMT</pubDate></item>"
            + "</channel></rss>";

    /// <summary>An RSS 2.0 news feed with the given items, in the given order: title, link, lead and publication time.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The body text.</returns>
    public static string News(params FeedItem[] items) =>
        new XElement(
            "rss",
            new XAttribute("version", "2.0"),
            new XElement(
                "channel",
                new XElement("title", "Example"),
                items.Select(i => new XElement(
                    "item",
                    new XElement("title", i.Title),
                    new XElement("link", i.Url),
                    new XElement("description", i.Lead),
                    new XElement("pubDate", i.PublishedAt!.Value.ToString("R", CultureInfo.InvariantCulture)))))).ToString();

    /// <summary>
    /// An RSS 2.0 podcast feed with one item per episode, in the given order: id, title, enclosure and, when the record has them, the
    /// publication time, the length and the stated size.
    /// </summary>
    /// <param name="episodes">The episodes.</param>
    /// <returns>The body text.</returns>
    public static string Podcast(params EpisodeRecord[] episodes)
    {
        XNamespace itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";
        return new XElement(
            "rss",
            new XAttribute("version", "2.0"),
            new XElement(
                "channel",
                new XElement("title", "Example"),
                episodes.Select(e => new XElement(
                    "item",
                    new XElement("title", e.Title),
                    new XElement("guid", e.EpisodeId),
                    e.PublishedAt is { } published ? new XElement("pubDate", published.ToString("R", CultureInfo.InvariantCulture)) : null,
                    new XElement("enclosure", new XAttribute("url", e.EnclosureUrl), new XAttribute("type", "audio/mpeg"), e.FeedBytes is { } bytes ? new XAttribute("length", bytes) : null),
                    e.FeedSeconds is { } seconds ? new XElement(itunes + "duration", seconds) : null)))).ToString();
    }

    /// <summary>A valid feed of exactly <paramref name="bytes"/> UTF-8 bytes, padded with an XML comment.</summary>
    /// <param name="bytes">The size; at least the size of <see cref="Rdf"/> plus 7.</param>
    /// <returns>The body bytes.</returns>
    public static byte[] OfSize(int bytes)
    {
        string body = Rdf();
        const string Open = "<!--";
        const string Close = "-->";
        int padding = bytes - Encoding.UTF8.GetByteCount(body) - Open.Length - Close.Length;
        return Encoding.UTF8.GetBytes(body + Open + new string('x', padding) + Close);
    }

    /// <summary>The channel elements of the <c>ttl</c> and the <c>syn</c> period that are given.</summary>
    private static string Channel(int? ttlMinutes, string? synPeriod, int? synFrequency)
    {
        StringBuilder channel = new();
        if (ttlMinutes is { } ttl)
        {
            channel.Append(CultureInfo.InvariantCulture, $"<ttl>{ttl}</ttl>");
        }

        if (synPeriod is not null)
        {
            channel.Append(CultureInfo.InvariantCulture, $"<sy:updatePeriod>{synPeriod}</sy:updatePeriod>");
        }

        if (synFrequency is { } frequency)
        {
            channel.Append(CultureInfo.InvariantCulture, $"<sy:updateFrequency>{frequency}</sy:updateFrequency>");
        }

        return channel.ToString();
    }
}
