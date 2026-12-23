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

    /// <summary>The window starts at the first attempt and does not slide: an attempt inside it past the limit is refused, the first one at its end is allowed.</summary>
    [Fact]
    public void TryAttempt_FixedWindowFromTheFirstAttempt_RefusesPastTheLimitUntilItEnds()
    {
        // Arrange
        FakeTimeProvider time = new();
        SignInLimiter limiter = new(2, TimeSpan.FromMinutes(10), time);

        // Act
        bool first = limiter.TryAttempt(s_first);
        time.Advance(TimeSpan.FromMinutes(5));
        bool second = limiter.TryAttempt(s_first);
        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        bool third = limiter.TryAttempt(s_first);
        time.Advance(TimeSpan.FromTicks(1));
        bool afterWindow = limiter.TryAttempt(s_first);

        // Assert
        Assert.Equal([true, true, false, true], new[] { first, second, third, afterWindow });
    }

    /// <summary>Each remote address has its own window.</summary>
    [Fact]
    public void TryAttempt_TwoAddresses_CountApart()
    {
        // Arrange
        SignInLimiter limiter = new(1, TimeSpan.FromMinutes(10), new FakeTimeProvider());
        limiter.TryAttempt(s_first);

        // Act
        bool other = limiter.TryAttempt(s_second);
        bool again = limiter.TryAttempt(s_first);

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
        limiter.TryAttempt(s_first);

        // Act
        bool mapped = limiter.TryAttempt(s_first.MapToIPv6());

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
        limiter.TryAttempt(IPAddress.Parse("2001:db8::1"));

        // Act
        bool allowed = limiter.TryAttempt(IPAddress.Parse(other));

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
        limiter.TryAttempt(s_first);
        time.Advance(TimeSpan.FromMinutes(10));

        // Act
        limiter.TryAttempt(s_second);

        // Assert
        Assert.Equal(1, limiter.TrackedAddresses);
    }

    /// <summary>A sign-in with the correct token counts as an attempt: past the limit the correct token is refused too.</summary>
    [Fact]
    public async Task SignIn_CorrectAttempts_CountTowardTheLimitAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using HttpResponseMessage signedIn = await LanPageRig.SignInAsync(host);
            Assert.Equal(HttpStatusCode.SeeOther, signedIn.StatusCode);
        }

        // Act
        using HttpResponseMessage response = await LanPageRig.SignInAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }
}
