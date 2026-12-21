// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// One <see cref="FetchEtiquette"/> per lower-case host of the feed list: every feed host and every enclosure host. A host that
/// serves a feed and enclosures has one provider, so one request gate, one state file and one daily cap.
/// </summary>
internal sealed class FetchEtiquetteRegistry : IDisposable
{
    private readonly Dictionary<string, FetchEtiquette> _providers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimeSpan> _backoffStarts = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="FetchEtiquetteRegistry"/> class.</summary>
    /// <param name="feeds">The feed list.</param>
    /// <param name="httpFactory">The factory of the named feed client.</param>
    /// <param name="store">The per-host fetch state.</param>
    /// <param name="settings">The feed settings.</param>
    /// <param name="programme">The programme settings of the podcast feed's schedule.</param>
    /// <param name="clock">The programme clock of the podcast feed's schedule.</param>
    /// <param name="time">The clock of every rule.</param>
    /// <param name="random">The source of the jitter.</param>
    /// <param name="logger">The logger of the providers.</param>
    public FetchEtiquetteRegistry(IOptions<FeedListSettings> feeds, IHttpClientFactory httpFactory, FetchStateStore store, IOptions<FeedSettings> settings, IOptions<ProgrammeSettings> programme, ProgrammeClock clock, TimeProvider time, Random random, ILogger<FetchEtiquette> logger)
    {
        foreach (FeedDefinition feed in feeds.Value.Feeds)
        {
            this._backoffStarts[feed.Url.Host] = feed.Interval ?? FeedDefinition.PodcastInterval;
        }

        foreach (string host in feeds.Value.Feeds.SelectMany(feed => feed.EnclosureHosts))
        {
            this._backoffStarts.TryAdd(host, FetchEtiquette.EnclosureBackoffStart);
        }

        foreach (string host in this._backoffStarts.Keys)
        {
            this._providers[host] = new FetchEtiquette(httpFactory, store, settings, programme, clock, time, random, logger);
        }
    }

    /// <summary>Returns the provider of a configured host.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <returns>The provider.</returns>
    public FetchEtiquette For(string host) => this._providers[host];

    /// <summary>
    /// Returns where the doubled backoff of a configured host starts and resets: the interval of the feed on the host, one programme
    /// day for the podcast feed, or <see cref="FetchEtiquette.EnclosureBackoffStart"/> on a host that serves only enclosures.
    /// </summary>
    /// <param name="host">The host, lower case.</param>
    /// <returns>The backoff start.</returns>
    public TimeSpan BackoffStart(string host) => this._backoffStarts[host];

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (FetchEtiquette provider in this._providers.Values)
        {
            provider.Dispose();
        }
    }
}
