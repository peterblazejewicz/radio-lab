// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;

namespace LabRadio.Shared.Fetch;

/// <summary>The class of a robots.txt reply.</summary>
public enum RobotsReply
{
    /// <summary>A 2xx: its body gives the rules; an empty body restricts nothing.</summary>
    Rules,

    /// <summary>A 4xx other than 403, 429 and 451, or a 403 of a host that serves only audio: no robots.txt, nothing restricted.</summary>
    Unavailable,

    /// <summary>A 451, or a 403 of a host that serves more than audio: the source stops.</summary>
    Stopped,

    /// <summary>A 429 or 5xx: the server-error pause, then the stored read.</summary>
    ServerError,

    /// <summary>A timeout, a transport error, a refused or over-limit redirect, a body over the cap, or any other status.</summary>
    Unreachable,
}

/// <summary>The outcome of one robots.txt read for a host.</summary>
/// <param name="Reply">The class of the reply.</param>
/// <param name="GoodRead">The last good read to keep: the new read after a good one, else the stored one.</param>
/// <param name="FailedAt">The time of the first server error since the last good read to keep, or null.</param>
/// <param name="InUse">The read whose rules apply to the next requests, or null when no request but robots.txt is allowed.</param>
/// <param name="HoldUntil">The end of the capped <c>Retry-After</c> wait, before which no request is sent, robots.txt included; or null.</param>
public sealed record RobotsDecision(RobotsReply Reply, RobotsCache? GoodRead, DateTimeOffset? FailedAt, RobotsCache? InUse, DateTimeOffset? HoldUntil)
{
    /// <summary>Gets a value indicating whether the stored read is in use after a server error, so each fetch asks for a review of the source.</summary>
    public bool Review => this.Reply == RobotsReply.ServerError && this.InUse is not null;
}

/// <summary>
/// The robots.txt decision shared by every fetcher: a good read replaces the stored read and ends the failure period; after a
/// server error no request but robots.txt is sent for 12 h from the first one, then the stored read applies while it is at most
/// 30 days old; an unreachable read applies no rules and leaves the failure period as it was.
/// </summary>
public static class RobotsPolicy
{
    /// <summary>The path of robots.txt on a host.</summary>
    public const string RobotsPath = "/robots.txt";

    /// <summary>The failure of a request that is not sent because robots.txt disallows its path or allows no request now.</summary>
    public const string DisallowedFailure = "robots_disallowed";

    /// <summary>The log warning of a <c>Crawl-delay</c> that is ignored.</summary>
    public const string InvalidCrawlDelayWarning = "robots.txt gives a Crawl-delay that is not a non-negative number of seconds; it is ignored.";

    /// <summary>The pause after the first server error on robots.txt, 12 h (policy value).</summary>
    public static readonly TimeSpan ServerErrorPause = TimeSpan.FromHours(12);

    /// <summary>The greatest age of a stored read that applies after the pause, 30 days (policy value).</summary>
    public static readonly TimeSpan GoodReadAgeLimit = TimeSpan.FromDays(30);

    /// <summary>The highest <c>Crawl-delay</c> obeyed, 24 h (policy value).</summary>
    public static readonly TimeSpan CrawlDelayCap = TimeSpan.FromHours(24);

    /// <summary>The wait between requests under rules: their <c>Crawl-delay</c>, at most <see cref="CrawlDelayCap"/> and at least the floor.</summary>
    /// <param name="rules">The rules in use, or null when none restrict.</param>
    /// <param name="floor">The lowest wait, also when the rules give none.</param>
    /// <returns>The wait.</returns>
    public static TimeSpan CrawlDelay(RobotsTxt? rules, TimeSpan floor)
    {
        TimeSpan delay = rules?.CrawlDelay(UserAgent.ProductToken) ?? floor;
        delay = delay < CrawlDelayCap ? delay : CrawlDelayCap;
        return delay > floor ? delay : floor;
    }

    /// <summary>Decides on one robots.txt reply; a request that the hook refused is no reply and is handled by the caller first.</summary>
    /// <param name="reply">The exchange of the robots.txt request.</param>
    /// <param name="goodRead">The stored last good read, or null.</param>
    /// <param name="failedAt">The stored time of the first server error since that read, or null.</param>
    /// <param name="now">The time of the reply.</param>
    /// <param name="audioOnly">Whether the host serves only the audio of a feed, where a 403 counts as no restrictions; else a 403 stops the source.</param>
    /// <returns>The decision.</returns>
    public static RobotsDecision Decide(FetchExchange reply, RobotsCache? goodRead, DateTimeOffset? failedAt, DateTimeOffset now, bool audioOnly = false)
    {
        DateTimeOffset? holdUntil = reply.RetryAfter is { } wait ? now + RetryAfter.Capped(wait) : null;
        switch (Classify(reply, audioOnly))
        {
            case RobotsReply.Rules:
            {
                RobotsCache read = new(now, RobotsStatus.Rules, Encoding.UTF8.GetString(reply.Body ?? []));
                return new RobotsDecision(RobotsReply.Rules, read, null, read, holdUntil);
            }

            case RobotsReply.Unavailable:
            {
                RobotsCache read = new(now, RobotsStatus.Unavailable, null);
                return new RobotsDecision(RobotsReply.Unavailable, read, null, read, holdUntil);
            }

            case RobotsReply.ServerError:
            {
                DateTimeOffset first = failedAt ?? now;
                bool stored = now >= first + ServerErrorPause && goodRead is not null && now - goodRead.FetchedAt <= GoodReadAgeLimit;
                return new RobotsDecision(RobotsReply.ServerError, goodRead, first, stored ? goodRead : null, holdUntil);
            }

            case RobotsReply.Stopped:
                return new RobotsDecision(RobotsReply.Stopped, goodRead, failedAt, null, holdUntil);
            default:
                return new RobotsDecision(RobotsReply.Unreachable, goodRead, failedAt, null, holdUntil);
        }
    }

    private static RobotsReply Classify(FetchExchange reply, bool audioOnly) => reply.Failure is not null ? RobotsReply.Unreachable : reply.Status switch
    {
        HttpStatusCode.Forbidden when audioOnly => RobotsReply.Unavailable,
        _ when StopReasons.Of(reply.Status) is not null => RobotsReply.Stopped,
        HttpStatusCode.TooManyRequests => RobotsReply.ServerError,
        _ => (int)reply.Status switch
        {
            >= 200 and < 300 => RobotsReply.Rules,
            >= 400 and < 500 => RobotsReply.Unavailable,
            >= 500 and < 600 => RobotsReply.ServerError,
            _ => RobotsReply.Unreachable,
        },
    };
}
