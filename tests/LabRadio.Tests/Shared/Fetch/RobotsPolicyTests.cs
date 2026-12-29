// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using LabRadio.Shared.Fetch;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Shared.Fetch;

/// <summary>The robots.txt decision on a fake clock: the reply classes, the server-error pause, the stored rules and the <c>Retry-After</c> hold.</summary>
public sealed class RobotsPolicyTests
{
    private const string Rules = "User-agent: *\nDisallow: /private\n";
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_pause = TimeSpan.FromHours(12);

    /// <summary>
    /// A 200 with a body, an empty 204 and a 404 are good reads: the stored read is replaced, the failure time is cleared and the new
    /// read is in use (an empty body and a 404 restrict nothing).
    /// </summary>
    /// <param name="status">The reply status.</param>
    /// <param name="body">The reply body, or null for none.</param>
    /// <param name="expectedStatus">The status of the good read.</param>
    /// <param name="expectedBody">The body of the good read.</param>
    [Theory]
    [InlineData(200, Rules, RobotsStatus.Rules, Rules)]
    [InlineData(204, "", RobotsStatus.Rules, "")]
    [InlineData(404, null, RobotsStatus.Unavailable, null)]
    public void Decide_GoodRead_ReplacesTheStoredReadAndClearsTheFailureTime(int status, string? body, RobotsStatus expectedStatus, string? expectedBody)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        RobotsCache stored = new(s_start - TimeSpan.FromDays(2), RobotsStatus.Rules, "User-agent: *\nDisallow: /\n");
        DateTimeOffset failedAt = s_start - TimeSpan.FromHours(1);

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(status, body), stored, failedAt, time.GetUtcNow());

        // Assert
        RobotsCache expected = new(s_start, expectedStatus, expectedBody);
        Assert.Equal(expectedStatus == RobotsStatus.Rules ? RobotsReply.Rules : RobotsReply.Unavailable, decision.Reply);
        Assert.Equal(expected, decision.GoodRead);
        Assert.Equal(expected, decision.InUse);
        Assert.Null(decision.FailedAt);
        Assert.False(decision.Review);
        Assert.Null(decision.HoldUntil);
    }

    /// <summary>A 403 or 451 stops the source: no rules in use, the stored read and the failure time unchanged.</summary>
    /// <param name="status">The reply status.</param>
    [Theory]
    [InlineData(403)]
    [InlineData(451)]
    public void Decide_ForbiddenOrUnavailableForLegalReasons_StopsTheSource(int status)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        RobotsCache stored = new(s_start - TimeSpan.FromDays(2), RobotsStatus.Rules, Rules);

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(status, null), stored, null, time.GetUtcNow());

        // Assert
        Assert.Equal(RobotsReply.Stopped, decision.Reply);
        Assert.Null(decision.InUse);
        Assert.Equal(stored, decision.GoodRead);
        Assert.Null(decision.FailedAt);
    }

    /// <summary>
    /// On a host that serves only audio a 403 is a good read that restricts nothing: it replaces the stored read and ends the failure
    /// period.
    /// </summary>
    [Fact]
    public void Decide_ForbiddenOnAnAudioOnlyHost_CountsAsNoRestrictions()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        RobotsCache stored = new(s_start - TimeSpan.FromDays(2), RobotsStatus.Rules, "User-agent: *\nDisallow: /\n");
        DateTimeOffset failedAt = s_start - TimeSpan.FromHours(1);

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(403, null), stored, failedAt, time.GetUtcNow(), audioOnly: true);

        // Assert
        RobotsCache expected = new(s_start, RobotsStatus.Unavailable, null);
        Assert.Equal(RobotsReply.Unavailable, decision.Reply);
        Assert.Equal(expected, decision.GoodRead);
        Assert.Equal(expected, decision.InUse);
        Assert.Null(decision.FailedAt);
    }

    /// <summary>A 403 stops a host that serves more than audio, and a 451 stops every host, one that serves only audio included.</summary>
    /// <param name="status">The reply status.</param>
    /// <param name="audioOnly">Whether the host serves only audio.</param>
    [Theory]
    [InlineData(403, false)]
    [InlineData(451, false)]
    [InlineData(451, true)]
    public void Decide_RefusalThatNoAudioRuleLifts_StopsTheSource(int status, bool audioOnly)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(status, null), null, null, time.GetUtcNow(), audioOnly);

        // Assert
        Assert.Equal(RobotsReply.Stopped, decision.Reply);
        Assert.Null(decision.InUse);
        Assert.Null(decision.GoodRead);
    }

    /// <summary>The first 429 or 503 after a good read starts the pause: the failure time is now and no request but robots.txt is allowed.</summary>
    /// <param name="status">The reply status.</param>
    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public void Decide_FirstServerError_StartsThePauseWithNoRequest(int status)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        RobotsCache stored = new(s_start - TimeSpan.FromDays(2), RobotsStatus.Rules, Rules);

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(status, null), stored, null, time.GetUtcNow());

        // Assert
        Assert.Equal(RobotsReply.ServerError, decision.Reply);
        Assert.Equal(s_start, decision.FailedAt);
        Assert.Equal(stored, decision.GoodRead);
        Assert.Null(decision.InUse);
        Assert.False(decision.Review);
    }

    /// <summary>
    /// A 1xx, a redirect over the limit or off the host, a body over the cap, a timeout and a transport error are unreachable: no
    /// rules in use, the stored read unused and unchanged, and the failure time neither set nor cleared.
    /// </summary>
    /// <param name="status">The reply status, 0 when the exchange failed.</param>
    /// <param name="failure">The sender failure, or null when a reply arrived.</param>
    [Theory]
    [InlineData(100, null)]
    [InlineData(0, "redirect_limit")]
    [InlineData(0, "redirect_refused")]
    [InlineData(0, "body_too_large")]
    [InlineData(0, "TaskCanceledException")]
    [InlineData(0, "HttpRequestException")]
    public void Decide_Unreachable_UsesNoRulesAndKeepsTheFailureTime(int status, string? failure)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        RobotsCache stored = new(s_start - TimeSpan.FromDays(2), RobotsStatus.Rules, Rules);
        DateTimeOffset failedAt = s_start - TimeSpan.FromHours(13);
        FetchExchange reply = failure is null ? Reply(status, null) : FetchExchange.Fail(failure);

        // Act
        RobotsDecision withFailure = RobotsPolicy.Decide(reply, stored, failedAt, time.GetUtcNow());
        RobotsDecision withoutFailure = RobotsPolicy.Decide(reply, stored, null, time.GetUtcNow());

        // Assert
        Assert.Equal(RobotsReply.Unreachable, withFailure.Reply);
        Assert.Null(withFailure.InUse);
        Assert.Equal(stored, withFailure.GoodRead);
        Assert.Equal(failedAt, withFailure.FailedAt);
        Assert.Null(withoutFailure.InUse);
        Assert.Null(withoutFailure.FailedAt);
    }

    /// <summary>
    /// A server error 1 s before the end of the 12 h pause allows no request and keeps the first failure time; at the end of the
    /// pause the stored rules are in use with a review.
    /// </summary>
    /// <param name="sinceFailure">The time since the first failed read, in seconds.</param>
    /// <param name="expectedStored">True when the stored rules are in use.</param>
    [Theory]
    [InlineData((12 * 3600) - 1, false)]
    [InlineData(12 * 3600, true)]
    public void Decide_ServerErrorDuringThePause_SendsNoRequestUntilItEnds(int sinceFailure, bool expectedStored)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        RobotsCache stored = new(s_start - TimeSpan.FromDays(1), RobotsStatus.Rules, Rules);
        time.Advance(TimeSpan.FromSeconds(sinceFailure));

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(503, null), stored, s_start, time.GetUtcNow());

        // Assert
        Assert.Equal(RobotsReply.ServerError, decision.Reply);
        Assert.Equal(s_start, decision.FailedAt);
        Assert.Equal(stored, decision.GoodRead);
        Assert.Equal(expectedStored ? stored : null, decision.InUse);
        Assert.Equal(expectedStored, decision.Review);
    }

    /// <summary>
    /// After the pause a stored read of 30 days, a 404 included, is in use with a review; one 1 s older is not, and no stored read
    /// allows no request.
    /// </summary>
    /// <param name="age">The age of the stored read, in seconds, or -1 for no stored read.</param>
    /// <param name="status">The status of the stored read.</param>
    /// <param name="expectedStored">True when the stored read is in use.</param>
    [Theory]
    [InlineData(30 * 86400, RobotsStatus.Rules, true)]
    [InlineData(30 * 86400, RobotsStatus.Unavailable, true)]
    [InlineData((30 * 86400) + 1, RobotsStatus.Rules, false)]
    [InlineData(-1, RobotsStatus.Rules, false)]
    public void Decide_ServerErrorAfterThePause_UsesAStoredReadOfAtMostThirtyDays(int age, RobotsStatus status, bool expectedStored)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        time.Advance(TimeSpan.FromDays(31));
        DateTimeOffset now = time.GetUtcNow();
        RobotsCache? stored = age < 0 ? null : new(now - TimeSpan.FromSeconds(age), status, status == RobotsStatus.Rules ? Rules : null);
        DateTimeOffset failedAt = now - s_pause;

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(Reply(429, null), stored, failedAt, now);

        // Assert
        Assert.Equal(expectedStored ? stored : null, decision.InUse);
        Assert.Equal(expectedStored, decision.Review);
        Assert.Equal(stored, decision.GoodRead);
        Assert.Equal(failedAt, decision.FailedAt);
    }

    /// <summary>
    /// A <c>Retry-After</c> on any reply holds every request to its end, capped at 24 h: on a 429 at the start of the pause the
    /// capped end is after the 12 h; on a good read it holds too.
    /// </summary>
    /// <param name="status">The reply status.</param>
    /// <param name="retryAfter">The <c>Retry-After</c> wait, in seconds.</param>
    /// <param name="expectedHold">The expected hold after now, in seconds.</param>
    [Theory]
    [InlineData(429, 48 * 3600, 24 * 3600)]
    [InlineData(503, 13 * 3600, 13 * 3600)]
    [InlineData(200, 3600, 3600)]
    public void Decide_RetryAfter_HoldsEveryRequestToItsCappedEnd(int status, int retryAfter, int expectedHold)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        FetchExchange reply = Reply(status, status == 200 ? Rules : null) with { RetryAfter = TimeSpan.FromSeconds(retryAfter) };

        // Act
        RobotsDecision decision = RobotsPolicy.Decide(reply, null, null, time.GetUtcNow());

        // Assert
        Assert.Equal(s_start + TimeSpan.FromSeconds(expectedHold), decision.HoldUntil);
    }

    /// <summary>The policy values: a 12 h pause after a server error, a 30-day age limit of the stored read and a 24 h crawl-delay cap.</summary>
    [Fact]
    public void Constants_PolicyValues_AreTwelveHoursThirtyDaysAndADay()
    {
        // Arrange
        TimeSpan[] expected = [TimeSpan.FromHours(12), TimeSpan.FromDays(30), TimeSpan.FromHours(24)];

        // Act
        TimeSpan[] values = [RobotsPolicy.ServerErrorPause, RobotsPolicy.GoodReadAgeLimit, RobotsPolicy.CrawlDelayCap];

        // Assert
        Assert.Equal(expected, values);
    }

    private static FetchExchange Reply(int status, string? body) =>
        new((HttpStatusCode)status, body is null ? null : Encoding.UTF8.GetBytes(body), null, null, null);
}
