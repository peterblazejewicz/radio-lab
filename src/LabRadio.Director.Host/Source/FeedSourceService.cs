// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The source hosted service: one loop per news feed of the feed list, each fetching its feed through its host's
/// <see cref="FetchEtiquette"/> as soon as the etiquette allows, also at start-up (an empty or stale store is filled by the first
/// allowed fetch), storing the items in <see cref="ItemStore"/>, then waiting for the next fetch time in steps of at most
/// <see cref="MaxWait"/>, so a far next fetch time (a large <c>ttl</c> or <c>syn</c> period) never exceeds the longest timer; a step
/// that ends early gives a not-due attempt with no request. A stopped source ends its loop. An exception of an attempt is logged and the next attempt waits the feed interval; cancellation
/// of the host ends the loop.
/// </summary>
/// <param name="feeds">The feed list.</param>
/// <param name="providers">The etiquette providers by host.</param>
/// <param name="store">The item store.</param>
/// <param name="time">The clock of the waits.</param>
/// <param name="logger">The logger.</param>
internal sealed class FeedSourceService(IOptions<FeedListSettings> feeds, FetchEtiquetteRegistry providers, ItemStore store, TimeProvider time, ILogger<FeedSourceService> logger) : BackgroundService
{
    /// <summary>The longest single wait, 24 h: far below the timer limit of about 49.7 days.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromHours(24);

    /// <inheritdoc/>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(feeds.Value.Feeds.Where(f => f.Role == FeedRole.News).Select(f => this.RunAsync(f, stoppingToken)));

    private async Task RunAsync(FeedDefinition feed, CancellationToken stoppingToken)
    {
        FetchEtiquette etiquette = providers.For(feed.Url.Host);
        while (true)
        {
            DateTimeOffset next;
            try
            {
                FeedFetch fetch = await etiquette.FetchFeedAsync(feed, DateTimeOffset.MaxValue, stoppingToken).ConfigureAwait(false);
                if (fetch.Kind == FeedFetchKind.Stopped)
                {
                    return;
                }

                if (fetch.Document is { } document)
                {
                    await store.MergeAsync(feed.Id, document.Items, stoppingToken).ConfigureAwait(false);
                }

                next = fetch.NextFetchAt;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                next = time.GetUtcNow() + feed.Interval!.Value;
                logger.LogError("Feed source attempt failed ({Failure}); next attempt at {Next}.", ex.GetType().Name, next);
            }

            TimeSpan remaining = next - time.GetUtcNow();
            TimeSpan wait = remaining < MaxWait ? remaining : MaxWait;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, time, stoppingToken).ConfigureAwait(false);
            }
        }
    }
}
