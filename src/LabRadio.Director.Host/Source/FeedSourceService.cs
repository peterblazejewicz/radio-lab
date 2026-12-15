// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The source hosted service (FR-001, FR-046; research.md R13): fetches the feed through <see cref="FetchEtiquette"/> as soon as the
/// etiquette allows, also at start-up (an empty or stale store is filled by the first allowed fetch), stores the items in
/// <see cref="ItemStore"/>, then waits for the next fetch time in steps of at most <see cref="MaxWait"/>, so a far next fetch time (a
/// large <c>ttl</c> or <c>syn</c> period) never exceeds the longest timer; a step that ends early gives a not-due attempt with no request.
/// A stopped source ends the loop. An exception of an attempt is logged and the next attempt waits the feed interval; cancellation
/// of the host ends the loop.
/// </summary>
/// <param name="etiquette">The etiquette provider of the feed host.</param>
/// <param name="store">The item store.</param>
/// <param name="time">The clock of the waits.</param>
/// <param name="logger">The logger.</param>
internal sealed class FeedSourceService(FetchEtiquette etiquette, ItemStore store, TimeProvider time, ILogger<FeedSourceService> logger) : BackgroundService
{
    /// <summary>The longest single wait, 24 h: far below the timer limit of about 49.7 days.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromHours(24);

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            DateTimeOffset next;
            try
            {
                FeedFetch fetch = await etiquette.FetchFeedAsync(stoppingToken).ConfigureAwait(false);
                if (fetch.Kind == FeedFetchKind.Stopped)
                {
                    return;
                }

                if (fetch.Document is { } document)
                {
                    await store.MergeAsync(MainichiFeed.FeedId, document.Items, stoppingToken).ConfigureAwait(false);
                }

                next = fetch.NextFetchAt;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                next = time.GetUtcNow() + MainichiFeed.FetchInterval;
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
