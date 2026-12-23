// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the refusals of the audio route: only the sign-in cookie opens it, and a refusal is 401, not a redirect.</summary>
public sealed class AudioTrustTests
{
    /// <summary>The key of the Japanese clip of the first pair of the current programme.</summary>
    private const string JapaneseKey = "5555555555555555555555555555555555555555555555555555555555555555";

    private const string AudioRoute = "/page/audio/" + JapaneseKey;

    /// <summary>The audio route with no cookie, a forged cookie or the control token only gets 401 and no audio.</summary>
    /// <param name="credential">The credential the request carries.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("forged_cookie")]
    [InlineData("control_token")]
    public async Task AudioRoute_WithoutAValidCookie_Gives401Async(string credential)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        LanPageRig.Wav(host.StateRoot, JapaneseKey);
        string? cookie = credential == "forged_cookie" ? LanPageRig.Forged(await LanPageRig.CookieAsync(host)) : null;
        string? controlCredential = credential == "control_token" ? HostTestConfig.ControlToken : null;

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute, cookie, controlCredential);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }
}
