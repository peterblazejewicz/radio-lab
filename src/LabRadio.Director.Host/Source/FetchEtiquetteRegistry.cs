// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Fetch;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// One <see cref="FetchEtiquette"/> per lower-case host, made when the host is first asked for. The feeds and the enclosures of a host
/// share its provider, so one request gate, one state file and one daily cap.
/// </summary>
/// <param name="feeds">The feed list.</param>
/// <param name="httpFactory">The factory of the named feed client.</param>
/// <param name="store">The per-host fetch state.</param>
/// <param name="settings">The feed settings.</param>
/// <param name="time">The clock of every rule.</param>
/// <param name="random">The source of the jitter.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the feed reads.</param>
/// <param name="logger">The logger of the providers.</param>
internal sealed class FetchEtiquetteRegistry(IOptions<FeedListSettings> feeds, IHttpClientFactory httpFactory, FetchStateStore store, IOptions<FeedSettings> settings, TimeProvider time, Random random, NewsroomStatus newsroom, ILogger<FetchEtiquette> logger) : IDisposable
{
    /// <summary>The providers by host; guarded by its own lock.</summary>
    private readonly Dictionary<string, FetchEtiquette> _providers = new(StringComparer.Ordinal);

    /// <summary>Returns the provider of a host: always the same one, made at the first call.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <returns>The provider.</returns>
    public FetchEtiquette For(string host)
    {
        lock (this._providers)
        {
            if (!this._providers.TryGetValue(host, out FetchEtiquette? provider))
            {
                TimeSpan? shortestInterval = feeds.Value.Feeds.Where(f => f.Url.Host == host).Min(f => (TimeSpan?)(f.Interval ?? FeedDefinition.PodcastInterval));
                provider = new FetchEtiquette(httpFactory, store, settings, time, random, newsroom, logger, shortestInterval);
                this._providers[host] = provider;
            }

            return provider;
        }
    }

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
    /// <see cref="OperationCanceledException"/>. The time limit covers the whole download, its waits, robots.txt reads and redirects
    /// included. A request that is open when it ends is a failed request of its host, which doubles the host's backoff; a limit that ends
    /// while no request for the enclosure is open holds no host. A cancellation of the caller's token is raised and holds no host. Every
    /// request gate the download took is released when it ends.
    /// </summary>
    /// <param name="url">The enclosure URL, on a configured host.</param>
    /// <param name="sink">Receives the body.</param>
    /// <param name="markRequested">Records the request before it is sent.</param>
    /// <param name="acceptHeaders">Decides on the headers of a 2xx answer whether its body is read.</param>
    /// <param name="hopAllowed">Decides whether a redirect from the first URI to the second is followed.</param>
    /// <param name="redirectLimit">The most redirects followed.</param>
    /// <param name="maxBodyBytes">The most bytes of the body.</param>
    /// <param name="timeLimit">The most time the whole download may take.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>
    /// The exchange; before any enclosure request a refusal of the cap, or a failure of <see cref="FetchEtiquette.HostStoppedFailure"/>,
    /// <see cref="FetchEtiquette.HostHeldFailure"/> or <see cref="RobotsPolicy.DisallowedFailure"/>; at the time limit a failure of
    /// <see cref="FetchEtiquette.TimeLimitFailure"/>.
    /// </returns>
    public async Task<FetchExchange> DownloadEnclosureAsync(
        Uri url,
        Stream sink,
        Func<CancellationToken, Task> markRequested,
        Func<HttpResponseMessage, bool> acceptHeaders,
        Func<Uri, Uri, bool> hopAllowed,
        int redirectLimit,
        int maxBodyBytes,
        TimeSpan timeLimit,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(timeLimit, time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        Dictionary<string, FetchEtiquette.EnclosureHost> open = new(StringComparer.Ordinal);

        // The host of the last request that was sent; null while the next request is not sent yet.
        FetchEtiquette.EnclosureHost? asked = null;
        try
        {
            FetchEtiquette provider = this.For(url.Host);
            (FetchEtiquette.EnclosureHost? first, FetchExchange? refusal) = await provider.OpenEnclosureHostAsync(url, bounded.Token).ConfigureAwait(false);
            if (first is null)
            {
                return refusal!;
            }

            open[url.Host] = first;
            Func<CancellationToken, Task>? mark = markRequested;
            FetchExchange exchange = await provider.EnclosureSender(redirectLimit, maxBodyBytes).SendAsync(
                new FetchRequest(url, [], hopAllowed, sink, acceptHeaders),
                BeforeAsync,
                (sent, answered) => open[sent.Host].Turn.SpacedAsync(answered, cancellationToken),
                bounded.Token).ConfigureAwait(false);
            if (refusal is not null)
            {
                return refusal;
            }

            if (exchange.FailureKind == FetchFailureKind.Timeout)
            {
                throw new OperationCanceledException("The enclosure request was cancelled by no token of the caller.");
            }

            if (!exchange.Refused)
            {
                await asked!.Turn.Provider.EnclosureOutcomeAsync(asked, exchange, cancellationToken).ConfigureAwait(false);
            }

            return exchange;

            async Task<bool> BeforeAsync(Uri next, CancellationToken token)
            {
                asked = null;
                if (!open.TryGetValue(next.Host, out FetchEtiquette.EnclosureHost? host))
                {
                    (host, refusal) = await this.For(next.Host).OpenEnclosureHostAsync(next, token).ConfigureAwait(false);
                    if (host is null)
                    {
                        return false;
                    }

                    open[next.Host] = host;
                }
                else if (host.Rules?.IsAllowed(UserAgent.ProductToken, next.PathAndQuery) == false)
                {
                    refusal = FetchExchange.Fail(RobotsPolicy.DisallowedFailure);
                    return false;
                }

                bool counted = await host.Turn.CountAsync(mark, token).ConfigureAwait(false);
                mark = null;
                asked = counted ? host : null;
                return counted;
            }
        }
        catch (Exception ex) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested && ex is OperationCanceledException or HttpRequestException or IOException)
        {
            FetchExchange cut = FetchExchange.Fail(FetchEtiquette.TimeLimitFailure, FetchFailureKind.Timeout);
            if (asked is not null)
            {
                await asked.Turn.Provider.EnclosureOutcomeAsync(asked, cut, cancellationToken).ConfigureAwait(false);
            }

            return cut;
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
