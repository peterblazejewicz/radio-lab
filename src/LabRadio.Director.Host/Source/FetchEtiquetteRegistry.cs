// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Shared.Fetch;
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
    /// <param name="time">The clock of every rule.</param>
    /// <param name="random">The source of the jitter.</param>
    /// <param name="logger">The logger of the providers.</param>
    public FetchEtiquetteRegistry(IOptions<FeedListSettings> feeds, IHttpClientFactory httpFactory, FetchStateStore store, IOptions<FeedSettings> settings, TimeProvider time, Random random, ILogger<FetchEtiquette> logger)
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
            this._providers[host] = new FetchEtiquette(httpFactory, store, settings, time, random, logger);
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

    /// <summary>
    /// Downloads one enclosure under the host rules only, on the enclosure client with the radio's User-Agent, no conditional headers
    /// and no decompression; the feed schedule, its validators and its next fetch time are not used. Before the first request, in this
    /// order: a stopped host or a <c>Retry-After</c> or backoff hold that has not ended refuses the download; robots.txt is read when
    /// due; a robots.txt answer that allows no request, or disallows the path, refuses it; the daily cap refuses it; the request waits
    /// for the host's <c>Crawl-delay</c> spacing on the time provider under the caller's token; the caller's mark runs; the request is
    /// sent and counted. A redirect hop to another host goes through that host's provider: its request gate, stop, hold, robots.txt,
    /// cap and spacing. The answer applies to the host that sent it: a 403 or 451 stops it, a <c>Retry-After</c> holds it, any other
    /// failure doubles its backoff, and a 200 resets the backoff. A cancellation that the transport reports came from no token of the
    /// caller and is no answer of the host: the request stays counted, the backoff stays as it was, and it is raised as an
    /// <see cref="OperationCanceledException"/>. The request has no time limit of its own: the caller's token bounds its headers and
    /// body. Every request gate the download took is released when it ends.
    /// </summary>
    /// <param name="url">The enclosure URL, on a configured host.</param>
    /// <param name="sink">Receives the body.</param>
    /// <param name="markRequested">Records the request before it is sent.</param>
    /// <param name="acceptHeaders">Decides on the headers of a 2xx answer whether its body is read.</param>
    /// <param name="hopAllowed">Decides whether a redirect from the first URI to the second is followed.</param>
    /// <param name="redirectLimit">The most redirects followed.</param>
    /// <param name="maxBodyBytes">The most bytes of the body.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>
    /// The exchange; before any enclosure request a refusal of the cap, or a failure of <see cref="FetchEtiquette.HostStoppedFailure"/>,
    /// <see cref="FetchEtiquette.HostHeldFailure"/> or <see cref="FetchEtiquette.RobotsDisallowedFailure"/>.
    /// </returns>
    public async Task<FetchExchange> DownloadEnclosureAsync(
        Uri url,
        Stream sink,
        Func<CancellationToken, Task> markRequested,
        Func<HttpResponseMessage, bool> acceptHeaders,
        Func<Uri, Uri, bool> hopAllowed,
        int redirectLimit,
        int maxBodyBytes,
        CancellationToken cancellationToken)
    {
        Dictionary<string, FetchEtiquette.EnclosureHost> open = new(StringComparer.Ordinal);
        try
        {
            FetchEtiquette provider = this.For(url.Host);
            (FetchEtiquette.EnclosureHost? first, FetchExchange? refusal) = await provider.OpenEnclosureHostAsync(url, this.BackoffStart(url.Host), cancellationToken).ConfigureAwait(false);
            if (first is null)
            {
                return refusal!;
            }

            open[url.Host] = first;
            FetchEtiquette.EnclosureHost last = first;
            Func<CancellationToken, Task>? mark = markRequested;
            FetchExchange exchange = await provider.EnclosureSender(redirectLimit, maxBodyBytes).SendAsync(
                new FetchRequest(url, [], hopAllowed, sink, acceptHeaders),
                BeforeAsync,
                (sent, answered) => open[sent.Host].Turn.SpacedAsync(answered, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (refusal is not null)
            {
                return refusal;
            }

            if (exchange.Failure is nameof(OperationCanceledException) or nameof(TaskCanceledException))
            {
                throw new OperationCanceledException("The enclosure request was cancelled by no token of the caller.");
            }

            if (!exchange.Refused)
            {
                await last.Turn.Provider.EnclosureOutcomeAsync(last, exchange, cancellationToken).ConfigureAwait(false);
            }

            return exchange;

            async Task<bool> BeforeAsync(Uri next, CancellationToken token)
            {
                if (!open.TryGetValue(next.Host, out FetchEtiquette.EnclosureHost? host))
                {
                    (host, refusal) = await this.For(next.Host).OpenEnclosureHostAsync(next, this.BackoffStart(next.Host), token).ConfigureAwait(false);
                    if (host is null)
                    {
                        return false;
                    }

                    open[next.Host] = host;
                }
                else if (host.Rules?.IsAllowed(UserAgent.ProductToken, next.PathAndQuery) == false)
                {
                    refusal = FetchExchange.Fail(FetchEtiquette.RobotsDisallowedFailure);
                    return false;
                }

                last = host;
                bool counted = await host.Turn.CountAsync(mark, token).ConfigureAwait(false);
                mark = null;
                return counted;
            }
        }
        finally
        {
            foreach (FetchEtiquette.EnclosureHost host in open.Values)
            {
                host.Turn.Provider.ReleaseEnclosureHost();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (FetchEtiquette provider in this._providers.Values)
        {
            provider.Dispose();
        }
    }
}
