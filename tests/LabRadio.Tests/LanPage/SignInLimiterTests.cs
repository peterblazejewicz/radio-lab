// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.LanPage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the sign-in limiter: a fixed window per remote address on the monotonic clock.</summary>
public sealed class SignInLimiterTests
{
    private static readonly IPAddress s_first = IPAddress.Parse("192.0.2.10");
    private static readonly IPAddress s_second = IPAddress.Parse("192.0.2.20");

    /// <summary>
    /// The window starts at the first failed attempt and does not slide: past the limit the correct token is refused inside it and
    /// accepted at its end.
    /// </summary>
    [Fact]
    public void TryAttempt_FixedWindowFromTheFirstFailure_RefusesPastTheLimitUntilItEnds()
    {
        // Arrange
        FakeTimeProvider time = new();
        SignInLimiter limiter = new(2, TimeSpan.FromMinutes(10), time);
        limiter.TryAttempt(s_first, correct: true);
        time.Advance(TimeSpan.FromMinutes(5));

        // Act
        bool first = limiter.TryAttempt(s_first, correct: false);
        time.Advance(TimeSpan.FromMinutes(5));
        bool second = limiter.TryAttempt(s_first, correct: false);
        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        bool insideWindow = limiter.TryAttempt(s_first, correct: true);
        time.Advance(TimeSpan.FromTicks(1));
        bool afterWindow = limiter.TryAttempt(s_first, correct: true);

        // Assert
        Assert.Equal([true, true, false, true], new[] { first, second, insideWindow, afterWindow });
    }

    /// <summary>Correct attempts, more than the limit in one window, are never refused and open no window.</summary>
    [Fact]
    public void TryAttempt_CorrectAttemptsOnly_AreNeverRefused()
    {
        // Arrange
        SignInLimiter limiter = new(2, TimeSpan.FromMinutes(10), new FakeTimeProvider());

        // Act
        bool[] allowed = [.. Enumerable.Range(0, 5).Select(_ => limiter.TryAttempt(s_first, correct: true))];

        // Assert
        Assert.Equal([true, true, true, true, true], allowed);
        Assert.Equal(0, limiter.TrackedAddresses);
    }

    /// <summary>A correct attempt between failed ones neither counts nor resets the window.</summary>
    [Fact]
    public void TryAttempt_CorrectAttemptBetweenFailures_DoesNotResetTheWindow()
    {
        // Arrange
        SignInLimiter limiter = new(2, TimeSpan.FromMinutes(10), new FakeTimeProvider());

        // Act
        bool first = limiter.TryAttempt(s_first, correct: false);
        bool correct = limiter.TryAttempt(s_first, correct: true);
        bool second = limiter.TryAttempt(s_first, correct: false);
        bool pastLimit = limiter.TryAttempt(s_first, correct: true);

        // Assert
        Assert.Equal([true, true, true, false], new[] { first, correct, second, pastLimit });
    }

    /// <summary>Each remote address has its own window.</summary>
    [Fact]
    public void TryAttempt_TwoAddresses_CountApart()
    {
        // Arrange
        SignInLimiter limiter = new(1, TimeSpan.FromMinutes(10), new FakeTimeProvider());
        limiter.TryAttempt(s_first, correct: false);

        // Act
        bool other = limiter.TryAttempt(s_second, correct: false);
        bool again = limiter.TryAttempt(s_first, correct: false);

        // Assert
        Assert.True(other);
        Assert.False(again);
    }

    /// <summary>An IPv4-mapped IPv6 address counts as its IPv4 form.</summary>
    [Fact]
    public void TryAttempt_Ipv4MappedAddress_CountsAsItsIpv4Form()
    {
        // Arrange
        SignInLimiter limiter = new(1, TimeSpan.FromMinutes(10), new FakeTimeProvider());
        limiter.TryAttempt(s_first, correct: false);

        // Act
        bool mapped = limiter.TryAttempt(s_first.MapToIPv6(), correct: false);

        // Assert
        Assert.False(mapped);
    }

    /// <summary>IPv6 addresses count by their /64 prefix: two in one /64 share one window, two in different /64s do not.</summary>
    /// <param name="other">The second address.</param>
    /// <param name="shared">Whether it shares the window of the first.</param>
    [Theory]
    [InlineData("2001:db8::2", true)]
    [InlineData("2001:db8::ffff:ffff:ffff:ffff", true)]
    [InlineData("2001:db8:0:1::1", false)]
    public void TryAttempt_Ipv6Address_CountsByItsSlash64Prefix(string other, bool shared)
    {
        // Arrange
        SignInLimiter limiter = new(1, TimeSpan.FromMinutes(10), new FakeTimeProvider());
        limiter.TryAttempt(IPAddress.Parse("2001:db8::1"), correct: false);

        // Act
        bool allowed = limiter.TryAttempt(IPAddress.Parse(other), correct: false);

        // Assert
        Assert.Equal(!shared, allowed);
    }

    /// <summary>An entry whose window has ended is dropped at the next attempt of any address.</summary>
    [Fact]
    public void TryAttempt_EndedWindow_IsDroppedAtTheNextAttempt()
    {
        // Arrange
        FakeTimeProvider time = new();
        SignInLimiter limiter = new(5, TimeSpan.FromMinutes(10), time);
        limiter.TryAttempt(s_first, correct: false);
        time.Advance(TimeSpan.FromMinutes(10));

        // Act
        limiter.TryAttempt(s_second, correct: false);

        // Assert
        Assert.Equal(1, limiter.TrackedAddresses);
    }

    /// <summary>A sign-in with the correct token does not count: more correct sign-ins than the limit are all accepted.</summary>
    [Fact]
    public async Task SignIn_CorrectAttempts_DoNotCountTowardTheLimitAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        List<HttpStatusCode> statuses = [];

        // Act
        for (int attempt = 0; attempt < 7; attempt++)
        {
            using HttpResponseMessage response = await LanPageRig.SignInAsync(host);
            statuses.Add(response.StatusCode);
        }

        // Assert
        Assert.Equal(Enumerable.Repeat(HttpStatusCode.SeeOther, 7), statuses);
    }
}
