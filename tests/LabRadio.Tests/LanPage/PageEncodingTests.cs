// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the encoding of external text, the links and the security headers of the page.</summary>
public sealed class PageEncodingTests
{
    private const string Markup = "<script>alert(1)</script><b>bold</b> & \"quoted\" 'single'";
    private const string NewsroomRoute = "/page/newsroom";
    private const string ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; media-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";

    /// <summary>Markup in each external text field shows as text: no element comes from it, and the field shows the markup itself.</summary>
    /// <param name="field">The field that holds the markup.</param>
    [Theory]
    [InlineData("writer_text")]
    [InlineData("feed_attribution")]
    [InlineData("feed_source_name")]
    [InlineData("tatoeba_japanese")]
    [InlineData("tatoeba_english")]
    [InlineData("tatoeba_credit")]
    [InlineData("podcast_title")]
    [InlineData("podcast_credit")]
    public async Task Page_MarkupInAnExternalField_ShowsAsTextAsync(string field)
    {
        // Arrange
        RunningOrder order = LanPageRig.Programme();
        (int index, bool credit) = field switch
        {
            "writer_text" => (3, false),
            "feed_attribution" => (2, false),
            "feed_source_name" => (3, true),
            "tatoeba_japanese" => (5, false),
            "tatoeba_english" => (6, false),
            "tatoeba_credit" => (5, true),
            "podcast_title" => (10, false),
            _ => (10, true),
        };
        RunningOrderEntry entry = order.Entries[index];
        RunningOrderEntry changed = credit ? entry with { Credit = entry.Credit + Markup } : entry with { DisplayText = entry.DisplayText + Markup };
        order = order with { Entries = [.. order.Entries.Select(e => e.Index == index ? changed : e)] };
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, order);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Empty(page.Descendants("script"));
        Assert.Empty(page.Descendants("b"));
        Assert.Contains(Markup, page.Root!.Value, StringComparison.Ordinal);
    }

    /// <summary>The page source holds Japanese and English text as written and markup characters as character references.</summary>
    [Fact]
    public async Task Page_JapaneseWithMarkupCharacters_EncodesTheMarkupOnlyAsync()
    {
        // Arrange
        RunningOrder order = LanPageRig.Programme();
        order = order with { Entries = [.. order.Entries.Select(e => e.Index == 3 ? e with { DisplayText = "猫が好きです。ネコ！Cat<b>&\"'" } : e)] };
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, order);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, LanPageRig.PageRoute, cookie);
        string html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<p data-entry=\"3\">猫が好きです。ネコ！Cat&lt;b&gt;&amp;&quot;&#x27;</p>", html, StringComparison.Ordinal);
    }

    /// <summary>A publisher link with the <c>http</c> scheme shows as text, not as a link.</summary>
    [Fact]
    public async Task Page_HttpPublisherLink_ShowsAsTextAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(publisherLink: "http://publisher.example/show"));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal([NewsroomRoute], page.Descendants("a").Select(a => a.Attribute("href")!.Value));
        Assert.Contains("http://publisher.example/show", Assert.Single(LanPageRig.With(page, "data-room-speaker-only")).Value, StringComparison.Ordinal);
    }

    /// <summary>Markup in an https publisher link stays inside the encoded <c>href</c> and the link text: no element comes from it.</summary>
    [Fact]
    public async Task Page_MarkupInThePublisherLink_IsEncodedInTheHrefAsync()
    {
        // Arrange
        const string Link = "https://publisher.example/\"><b>x</b>";
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(publisherLink: Link));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Empty(page.Descendants("b"));
        Assert.Equal([NewsroomRoute, Link], page.Descendants("a").Select(a => a.Attribute("href")!.Value));
        Assert.Equal(Link, page.Descendants("a").Last().Value);
    }

    /// <summary>Every reply of the page and the sign-in routes carries the Content Security Policy, <c>nosniff</c> and no referrer.</summary>
    /// <param name="reply">The reply.</param>
    /// <param name="status">Its status code.</param>
    [Theory]
    [InlineData("sign_in_page", 200)]
    [InlineData("sign_in_accepted", 303)]
    [InlineData("sign_in_failed", 401)]
    [InlineData("sign_in_limited", 429)]
    [InlineData("page", 200)]
    [InlineData("page_without_cookie", 302)]
    public async Task Reply_PageRoutes_CarryTheSecurityHeadersAsync(string reply, int status)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        if (reply == "sign_in_limited")
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                (await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token")).Dispose();
            }
        }

        string? cookie = reply == "page" ? await LanPageRig.CookieAsync(host) : null;

        // Act
        using HttpResponseMessage response = reply switch
        {
            "sign_in_page" => await LanPageRig.SendAsync(host, LanPageRig.SignInRoute, cookie: null),
            "sign_in_accepted" or "sign_in_limited" => await LanPageRig.SignInAsync(host),
            "sign_in_failed" => await LanPageRig.SignInAsync(host, "wrong-lan-page-token-wrong-lan-page-token"),
            _ => await LanPageRig.SendAsync(host, LanPageRig.PageRoute, cookie),
        };

        // Assert
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }
}
