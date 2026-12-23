// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the sign-in cookie across a restart of the director host and across a change of the LAN page token.</summary>
public sealed class SignInCookieTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    /// <summary>A second host over the same state root and key ring accepts the cookie that the first one issued.</summary>
    [Fact]
    public async Task Page_CookieAfterARestart_IsAcceptedAsync()
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(Directory.CreateTempSubdirectory("labradio-lanpage-").FullName, StationRig.SpeechPlaceholder);
        using DirectorTestHost before = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), new FakeTimeProvider(s_now));
        string cookie = await LanPageRig.CookieAsync(before);
        await before.StopAsync();
        using DirectorTestHost after = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), new FakeTimeProvider(s_now + TimeSpan.FromDays(1)));

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(after, LanPageRig.PageRoute, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(after.StateRoot, "keys"), "key-*.xml"));
    }

    /// <summary>A page request after more than half the cookie lifetime gets the page and no new cookie: the lifetime does not slide.</summary>
    [Fact]
    public async Task Page_PastHalfTheLifetime_SetsNoNewCookieAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_now);
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        string cookie = await LanPageRig.CookieAsync(host);
        time.Advance(TimeSpan.FromDays(46));

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, LanPageRig.PageRoute, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>A host whose LAN page token changed refuses a cookie issued before and sends the page request to sign-in.</summary>
    [Fact]
    public async Task Page_CookieAfterATokenChange_IsSentToSignInAsync()
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(Directory.CreateTempSubdirectory("labradio-lanpage-").FullName, StationRig.SpeechPlaceholder);
        using DirectorTestHost before = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), new FakeTimeProvider(s_now));
        string cookie = await LanPageRig.CookieAsync(before);
        await before.StopAsync();
        values[LanPageSettings.TokenKey] = "changed-lan-page-token-0123456789-abcdef";
        using DirectorTestHost after = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), new FakeTimeProvider(s_now));

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(after, LanPageRig.PageRoute, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/page/sign-in", LanPageRig.LocationPath(response));
    }
}
