// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// One <see cref="FetchEtiquette"/> per lower-case host of the feed list: every feed host and every enclosure host. A host that
/// serves a feed and enclosures has one provider, so one request gate, one state file and one daily cap.
/// </summary>
internal sealed class FetchEtiquetteRegistry : IDisposable
{
    private readonly Dictionary<string, FetchEtiquette> _providers = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="FetchEtiquetteRegistry"/> class.</summary>
    /// <param name="feeds">The feed list.</param>
    /// <param name="httpFactory">The factory of the named feed client.</param>
    /// <param name="store">The per-host fetch state.</param>
    /// <param name="settings">The feed settings.</param>
    /// <param name="time">The clock of every rule.</param>
    /// <param name="random">The source of the jitter.</param>
    /// <param name="logger">The logger of the providers.</param>
    public FetchEtiquetteRegistry(IOptions<FeedListSettings> feeds, IHttpClientFactory httpFactory, FetchStateStore store, IOptions<FeedSettings> settings, TimeProvider time, Random random, ILogger<FetchEtiquette> logger)
    {
        foreach (FeedDefinition feed in feeds.Value.Feeds)
        {
            foreach (string host in feed.EnclosureHosts.Prepend(feed.Url.Host))
            {
                if (!this._providers.ContainsKey(host))
                {
                    this._providers[host] = new FetchEtiquette(httpFactory, store, settings, time, random, logger);
                }
            }
        }
    }

    /// <summary>Returns the provider of a configured host.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <returns>The provider.</returns>
    public FetchEtiquette For(string host) => this._providers[host];

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (FetchEtiquette provider in this._providers.Values)
        {
            provider.Dispose();
        }
    }
}
