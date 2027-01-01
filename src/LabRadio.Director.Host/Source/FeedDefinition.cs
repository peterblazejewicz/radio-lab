// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Source;

/// <summary>The role of a configured feed.</summary>
internal enum FeedRole
{
    /// <summary>A feed of news items that the writer restates.</summary>
    News,

    /// <summary>A feed of podcast episodes: a dated show is fetched before each block with news, a lasting one once a day.</summary>
    Podcast,

    /// <summary>A feed of Japanese news headlines, whose items go after the English items of the first news feed.</summary>
    NewsJapanese,
}

/// <summary>Whether the episodes of a show lose their value with time.</summary>
internal enum ShowKind
{
    /// <summary>A show whose episodes are for their day, with an age limit.</summary>
    Dated,

    /// <summary>A show whose episodes may be of any age.</summary>
    Lasting,
}

/// <summary>
/// One entry of the configured feed list. The fields of the other role are null (or false for the wire drop), so a news
/// feed has no podcast fields and a podcast feed has no interval, wire drop, own credit or enabled flag. A feed of Japanese headlines
/// has an age limit and an interval only.
/// </summary>
internal sealed record FeedDefinition
{
    /// <summary>
    /// The interval of a podcast feed for the fetch floors and the doubled backoff: one day. A podcast feed
    /// has no configured interval.
    /// </summary>
    public static readonly TimeSpan PodcastInterval = TimeSpan.FromHours(24);

    /// <summary>The failed check of an enclosure URL that is not an absolute <c>https</c> URL.</summary>
    private const string NotHttpsCheck = "not_https";

    /// <summary>The failed check of an enclosure URL that carries user info.</summary>
    private const string HasUserInfoCheck = "has_user_info";

    /// <summary>The failed check of an enclosure URL that names a port other than the default.</summary>
    private const string PortNotDefaultCheck = "port_not_default";

    /// <summary>The failed check of an enclosure URL whose host is not one of the feed's enclosure hosts.</summary>
    private const string HostNotConfiguredCheck = "host_not_configured";

    /// <summary>Gets the feed id, also the folder name under <c>source/</c>.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the absolute <c>https</c> feed URL, unique among the feeds; several feeds may share its host, which is then one host for the fetch etiquette.</summary>
    public required Uri Url { get; init; }

    /// <summary>Gets the source name of the attribution and of the gate's forbidden name.</summary>
    public required string SourceName { get; init; }

    /// <summary>Gets the role of the feed.</summary>
    public required FeedRole Role { get; init; }

    /// <summary>Gets the age above which an item is not selected; for a dated show the episode age limit; null on a lasting show.</summary>
    public required TimeSpan? MaxItemAge { get; init; }

    /// <summary>Gets the fetch interval of a news feed; null on the podcast feed.</summary>
    public TimeSpan? Interval { get; init; }

    /// <summary>Gets a value indicating whether a news feed drops wire copy.</summary>
    public bool WireDrop { get; init; }

    /// <summary>Gets the feed's own credit in a bracketed lead credit; set when <see cref="WireDrop"/> is true.</summary>
    public string? OwnCredit { get; init; }

    /// <summary>Gets whether the runtime fallback news feed may be selected; null on every other feed.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Gets the kind of a show; null on a news feed.</summary>
    public ShowKind? Kind { get; init; }

    /// <summary>Gets the gain of a show in dB (−40 to 0), on top of the gain of podcast episodes; null on a news feed.</summary>
    public double? Gain { get; init; }

    /// <summary>Gets the time between a fetch of the podcast feed and the start of the preparation that it is for; null on a news feed.</summary>
    public TimeSpan? FetchLead { get; init; }

    /// <summary>Gets the hosts an enclosure may be fetched from, each in a form of <see cref="EnclosureHostRule"/>; empty on a news feed.</summary>
    public IReadOnlyList<string> EnclosureHosts { get; init; } = [];

    /// <summary>Gets the show title of the podcast feed; null on a news feed.</summary>
    public string? ShowTitle { get; init; }

    /// <summary>Gets the publisher of the podcast feed; null on a news feed.</summary>
    public string? Publisher { get; init; }

    /// <summary>Gets the credit line of the podcast feed; null on a news feed.</summary>
    public string? Credit { get; init; }

    /// <summary>Gets the absolute <c>https</c> publisher link of the podcast feed; null on a news feed.</summary>
    public Uri? PublisherLink { get; init; }

    /// <summary>Gets the date the publisher's terms were last checked, not after today (UTC); null on a news feed.</summary>
    public DateOnly? TermsCheckedOn { get; init; }

    /// <summary>
    /// Checks whether an enclosure URL may be requested: <c>https</c>, no user info, the default port, and a host that one of the
    /// enclosure hosts covers.
    /// </summary>
    /// <param name="url">The absolute URL; null for a text that is not one.</param>
    /// <returns>The name of the first failed check; null when the URL may be requested.</returns>
    public string? FailedEnclosureCheck(Uri? url) =>
        url is null || url.Scheme != Uri.UriSchemeHttps ? NotHttpsCheck
        : url.UserInfo.Length > 0 ? HasUserInfoCheck
        : !url.IsDefaultPort ? PortNotDefaultCheck
        : this.EnclosureHosts.Any(rule => EnclosureHostRule.Matches(rule, url)) ? null
        : HostNotConfiguredCheck;
}
