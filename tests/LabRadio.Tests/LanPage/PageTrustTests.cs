// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the refusals of the page: only the sign-in cookie opens it, and the cookie opens no control route.</summary>
public sealed class PageTrustTests
{
    private const string PageRoute = "/page";

    /// <summary>
    /// The page with no cookie, a forged cookie or the control token only gets 302 to the sign-in page and holds no programme text.
    /// </summary>
    /// <param name="credential">The credential the request carries.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("forged_cookie")]
    [InlineData("control_token")]
    public async Task Page_WithoutAValidCookie_RedirectsToSignInAsync(string credential)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        string? cookie = null;
        string? controlCredential = null;
        if (credential == "forged_cookie")
        {
            string real = await LanPageRig.CookieAsync(host);
            int middle = real.IndexOf('=', StringComparison.Ordinal) + ((real.Length - real.IndexOf('=', StringComparison.Ordinal)) / 2);
            cookie = real[..middle] + (real[middle] == 'A' ? 'B' : 'A') + real[(middle + 1)..];
        }
        else if (credential == "control_token")
        {
            controlCredential = HostTestConfig.ControlToken;
        }

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, PageRoute, cookie, controlCredential);

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/page/sign-in", LanPageRig.LocationPath(response));
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(LanPageRig.ProgrammeId, body, StringComparison.Ordinal);
        Assert.DoesNotContain(LanPageRig.FirstEnglish, body, StringComparison.Ordinal);
    }

    /// <summary>The sign-in cookie alone does not open the development trigger: 401.</summary>
    [Fact]
    public async Task DevelopmentTrigger_CookieOnly_Gives401Async()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, "/control/prepare", cookie, method: HttpMethod.Post);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
