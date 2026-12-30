// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Newsroom;

/// <summary>Tests for who may open the newsroom stream, and for the number of streams that are open at once.</summary>
public sealed class NewsroomTrustTests
{
    private const string StreamRoute = "/newsroom";
    private const int Places = 8;

    /// <summary>The sign-in cookie of the page and the read-only token each open the stream.</summary>
    /// <param name="credential">The credential that the request carries.</param>
    [Theory]
    [InlineData("cookie")]
    [InlineData("read_only_token")]
    public async Task Stream_CookieOrReadOnlyToken_OpensAsync(string credential)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        HttpRequestMessage request = credential == "cookie"
            ? NewsroomStream.Request("{}", cookie: await LanPageRig.CookieAsync(host))
            : NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken);

        // Act
        using NewsroomStream stream = await NewsroomStream.SendAsync(host.Client, request);
        JsonNode first = await stream.NextAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, stream.Response.StatusCode);
        Assert.Equal("RUN_STARTED", (string?)first["type"]);
    }

    /// <summary>
    /// Every other request gets 401 with no body and no address to go to: no credential, a wrong token, each of the other two tokens, a
    /// cookie past its lifetime, and the read-only token in the URL or under another scheme than a bearer token.
    /// </summary>
    /// <param name="credential">The credential that the request carries.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("wrong_token")]
    [InlineData("control_token")]
    [InlineData("page_token")]
    [InlineData("expired_cookie")]
    [InlineData("read_only_token_in_the_url")]
    [InlineData("read_only_token_under_another_scheme")]
    public async Task Stream_NoValidCredential_Gives401AndNoRedirectAsync(string credential)
    {
        // Arrange
        FakeTimeProvider time = new(PlayoutRig.StartAt - TimeSpan.FromHours(1));
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        HttpRequestMessage request = NewsroomStream.Request(
            "{}",
            cookie: credential == "expired_cookie" ? await LanPageRig.CookieAsync(host) : null,
            bearerToken: credential switch
            {
                "wrong_token" => "wrong-token-wrong-token-wrong-token-0",
                "control_token" => HostTestConfig.ControlToken,
                "page_token" => DirectorTestHost.LanPageToken,
                _ => null,
            });
        if (credential == "read_only_token_in_the_url")
        {
            request.RequestUri = new Uri($"{StreamRoute}?token={DirectorTestHost.ReadOnlyToken}&access_token={DirectorTestHost.ReadOnlyToken}", UriKind.Relative);
        }
        else if (credential == "read_only_token_under_another_scheme")
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", DirectorTestHost.ReadOnlyToken);
        }

        time.Advance(TimeSpan.FromDays(90) + TimeSpan.FromSeconds(1));

        // Act
        using NewsroomStream stream = await NewsroomStream.SendAsync(host.Client, request);

        // Assert
        Assert.Equal((HttpStatusCode.Unauthorized, string.Empty), await stream.RefusalAsync());
        Assert.False(stream.Response.Headers.Contains("Location"));
    }

    /// <summary>The sign-in form refuses the read-only token as any wrong one: 401 and no cookie.</summary>
    [Fact]
    public async Task SignIn_ReadOnlyToken_Gives401AndNoCookieAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        using HttpResponseMessage response = await LanPageRig.SignInAsync(host, DirectorTestHost.ReadOnlyToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// With eight streams open one more gets 429, and the eight go on. A request without a valid credential, or with another method or
    /// content type, needs no place: it gets its own answer. When a client leaves, its place is free.
    /// </summary>
    [Fact]
    public async Task Stream_EightAreOpen_RefusesANinthUntilOneLeavesAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        NewsroomStream[] open = await Task.WhenAll(Enumerable.Range(0, Places).Select(_ => NewsroomStream.OpenAsync(host)));
        HttpRequestMessage otherType = NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken);
        otherType.Content = new StringContent("{}");

        // Act
        using NewsroomStream ninth = await NewsroomStream.OpenAsync(host);
        using NewsroomStream noCredential = await NewsroomStream.SendAsync(host.Client, NewsroomStream.Request("{}"));
        using HttpResponseMessage otherMethod = await LanPageRig.SendAsync(host, StreamRoute, null, DirectorTestHost.ReadOnlyToken);
        using NewsroomStream notJson = await NewsroomStream.SendAsync(host.Client, otherType);
        JsonNode[] first = await Task.WhenAll(open.Select(s => s.NextAsync()));
        open[0].Dispose();
        NewsroomStream later = await NewsroomStream.OpenWhenFreeAsync(host);

        HttpStatusCode afterOneLeft = later.Response.StatusCode;
        foreach (NewsroomStream stream in open.Append(later))
        {
            stream.Dispose();
        }

        // Assert
        Assert.All(open, s => Assert.Equal(HttpStatusCode.OK, s.Response.StatusCode));
        Assert.Equal((HttpStatusCode.TooManyRequests, string.Empty), await ninth.RefusalAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, noCredential.Response.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, otherMethod.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.Response.StatusCode);
        Assert.All(first, e => Assert.Equal("RUN_STARTED", (string?)e["type"]));
        Assert.Equal(HttpStatusCode.OK, afterOneLeft);
    }
}
