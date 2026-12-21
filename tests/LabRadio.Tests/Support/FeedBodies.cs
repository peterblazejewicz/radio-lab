// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;

namespace LabRadio.Tests.Support;

/// <summary>Small invented RSS 1.0 and RSS 2.0 bodies with a chosen <c>ttl</c> and <c>syn</c> period, for the etiquette and reader tests.</summary>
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
