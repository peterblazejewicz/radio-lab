// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the sign-in page and its POST: the replies, the cookie and the rate limit.</summary>
public sealed class SignInTests
{
    private const string SignInRoute = "/page/sign-in";
    private const string Failed = "Sign-in failed.";

    /// <summary>The sign-in page and its POST answer a request with no cookie and no bearer; the form holds no secret.</summary>
    [Fact]
    public async Task SignIn_NoCredential_AnswersWithAFormThatHoldsNoSecretAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        using HttpResponseMessage page = await LanPageRig.SendAsync(host, SignInRoute, cookie: null);
        using HttpResponseMessage post = await host.Client.PostAsync(SignInRoute, new FormUrlEncodedContent([]), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        string form = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("<form method=\"post\" action=\"/page/sign-in\">", form, StringComparison.Ordinal);
        Assert.Contains("name=\"token\"", form, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", form, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(DirectorTestHost.LanPageToken, form, StringComparison.Ordinal);
        Assert.DoesNotContain(HostTestConfig.ControlToken, form, StringComparison.Ordinal);
        Assert.False(page.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// The correct token in the body gives 303 to the page and a cookie that is HttpOnly, SameSite=Strict, not Secure, expires the
    /// cookie lifetime after the sign-in on the clock, and holds neither the token nor its hash.
    /// </summary>
    [Fact]
    public async Task SignIn_CorrectToken_Gives303AndTheCookieAsync()
    {
        // Arrange
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        using DirectorTestHost host = await LanPageRig.StartAsync(time);

        // Act
        using HttpResponseMessage response = await LanPageRig.SignInAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/page", response.Headers.Location!.OriginalString);
        string setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        string[] parts = [.. setCookie.Split(';', StringSplitOptions.TrimEntries)];
        string value = parts[0][(parts[0].IndexOf('=', StringComparison.Ordinal) + 1)..];
        HashSet<string> attributes = [.. parts.Skip(1).Select(p => p.ToLowerInvariant())];
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/", attributes);
        Assert.DoesNotContain("secure", attributes);
        string expires = Assert.Single(parts.Skip(1), p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..];
        Assert.Equal(
            new DateTimeOffset(2027, 3, 15, 6, 0, 0, TimeSpan.Zero),
            DateTimeOffset.ParseExact(expires, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal));
        Assert.DoesNotContain(DirectorTestHost.LanPageToken, Uri.UnescapeDataString(value), StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(DirectorTestHost.LanPageToken))), Uri.UnescapeDataString(value), StringComparison.Ordinal);
    }

    /// <summary>A wrong token gets 401, the form with "Sign-in failed." and no cookie.</summary>
    [Fact]
    public async Task SignIn_WrongToken_Gives401AndNoCookieAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        using HttpResponseMessage response = await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(Failed, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>The token in the query string, with no token in the body, gets 401 and no cookie.</summary>
    [Fact]
    public async Task SignIn_TokenInTheQueryOnly_GivesNoCookieAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string route = SignInRoute + "?" + LanPageRig.CredentialField + "=" + Uri.EscapeDataString(DirectorTestHost.LanPageToken);

        // Act
        using HttpResponseMessage response = await host.Client.PostAsync(route, new FormUrlEncodedContent([]), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>A correct sign-in between failed ones does not count: the fifth failure still gets 401, and the next attempt 429.</summary>
    [Fact]
    public async Task SignIn_CorrectTokenBetweenFailures_IsNotCountedAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        for (int attempt = 0; attempt < 4; attempt++)
        {
            using HttpResponseMessage failed = await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using HttpResponseMessage signedIn = await LanPageRig.SignInAsync(host);

        // Act
        using HttpResponseMessage fifth = await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token");
        using HttpResponseMessage limited = await LanPageRig.SignInAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, signedIn.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, fifth.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    /// <summary>
    /// Past five failed attempts in the 15-minute window every attempt gets 429, the correct token included, until the clock passes the
    /// window counted from the first failed attempt; then the correct token is accepted.
    /// </summary>
    [Fact]
    public async Task SignIn_PastTheLimit_Gives429UntilTheWindowEndsAsync()
    {
        // Arrange
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using HttpResponseMessage failed = await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        // Act
        using HttpResponseMessage limited = await LanPageRig.SignInAsync(host);
        time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromTicks(1));
        using HttpResponseMessage stillLimited = await LanPageRig.SignInAsync(host);
        time.Advance(TimeSpan.FromTicks(1));
        using HttpResponseMessage after = await LanPageRig.SignInAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Contains(Failed, await limited.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.False(limited.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.TooManyRequests, stillLimited.StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, after.StatusCode);
    }

    /// <summary>Past the limit a wrong token gets the same reply as the correct one: 429, the same body and no cookie.</summary>
    [Fact]
    public async Task SignIn_WrongTokenPastTheLimit_Gives429AsTheCorrectTokenAsync()
    {
        // Arrange
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using HttpResponseMessage failed = await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        // Act
        using HttpResponseMessage wrong = await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token");
        using HttpResponseMessage correct = await LanPageRig.SignInAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, wrong.StatusCode);
        Assert.False(wrong.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.TooManyRequests, correct.StatusCode);
        Assert.Equal(
            await correct.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await wrong.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Sign-ins and page requests with no, wrong, forged and correct credentials, also with the token in the query, leave no token, no cookie
    /// value and no bearer header value in a log line.
    /// </summary>
    [Fact]
    public async Task SignIn_EachCredential_IsInNoLogLineAsync()
    {
        // Arrange
        const string WrongToken = "wrong-lan-page-token-wrong-lan-page-token";
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        (await LanPageRig.SignInAsync(host, WrongToken)).Dispose();
        string query = LanPageRig.SignInRoute + "?" + LanPageRig.CredentialField + "=" + Uri.EscapeDataString(DirectorTestHost.LanPageToken);
        (await host.Client.PostAsync(query, new FormUrlEncodedContent([]), TestContext.Current.CancellationToken)).Dispose();
        string cookie = await LanPageRig.CookieAsync(host);
        foreach ((string? sent, string? bearer) in new (string?, string?)[] { (null, null), (cookie + "x", null), (null, HostTestConfig.ControlToken), (cookie, null) })
        {
            (await LanPageRig.SendAsync(host, LanPageRig.PageRoute, sent, bearer)).Dispose();
        }

        // Assert
        Assert.NotEmpty(host.Logs.Messages);
        foreach (string secret in new[] { HostTestConfig.ControlToken, DirectorTestHost.LanPageToken, WrongToken, "Bearer ", cookie[(cookie.IndexOf('=', StringComparison.Ordinal) + 1)..] })
        {
            Assert.DoesNotContain(host.Logs.Messages, m => m.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }
}
