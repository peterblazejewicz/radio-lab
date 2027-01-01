// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Newsroom;

/// <summary>Tests for the routes of the newsroom page: who gets them, their headers, and the cards that the director writes into the page.</summary>
public sealed class NewsroomPageTests
{
    private const string PageRoute = "/page/newsroom";
    private const string SourceRoute = "/page/newsroom/source.js";
    private const string DisplayRoute = "/page/newsroom/page.js";
    private const string StyleRoute = "/page/newsroom/page.css";
    private const string ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; media-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    private const string Markup = "<script>alert(1)</script><b>bold</b> & \"quoted\" 'single'";

    /// <summary>With the sign-in cookie each route answers with its content type and the strict headers of the page.</summary>
    /// <param name="route">The route.</param>
    /// <param name="contentType">The content type.</param>
    [Theory]
    [InlineData(PageRoute, "text/html")]
    [InlineData(SourceRoute, "text/javascript")]
    [InlineData(DisplayRoute, "text/javascript")]
    [InlineData(StyleRoute, "text/css")]
    public async Task Route_SignInCookie_AnswersWithTheStrictHeadersAsync(string route, string contentType)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, route, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        AssertStrictHeaders(response);
    }

    /// <summary>
    /// Without a valid cookie the page leads to the sign-in form, and each of its files gets 401, not a redirect. No other credential of the
    /// radio helps. The strict headers are there too.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <param name="credential">The credential that the request carries.</param>
    [Theory]
    [InlineData(PageRoute, "none")]
    [InlineData(PageRoute, "forged_cookie")]
    [InlineData(PageRoute, "expired_cookie")]
    [InlineData(PageRoute, "control_token")]
    [InlineData(PageRoute, "read_only_token")]
    [InlineData(PageRoute, "page_token")]
    [InlineData(SourceRoute, "none")]
    [InlineData(SourceRoute, "forged_cookie")]
    [InlineData(SourceRoute, "expired_cookie")]
    [InlineData(SourceRoute, "control_token")]
    [InlineData(SourceRoute, "read_only_token")]
    [InlineData(SourceRoute, "page_token")]
    [InlineData(DisplayRoute, "none")]
    [InlineData(DisplayRoute, "forged_cookie")]
    [InlineData(DisplayRoute, "expired_cookie")]
    [InlineData(DisplayRoute, "control_token")]
    [InlineData(DisplayRoute, "read_only_token")]
    [InlineData(DisplayRoute, "page_token")]
    [InlineData(StyleRoute, "none")]
    [InlineData(StyleRoute, "forged_cookie")]
    [InlineData(StyleRoute, "expired_cookie")]
    [InlineData(StyleRoute, "control_token")]
    [InlineData(StyleRoute, "read_only_token")]
    [InlineData(StyleRoute, "page_token")]
    public async Task Route_NoValidCookie_IsRefusedAsync(string route, string credential)
    {
        // Arrange
        FakeTimeProvider time = new(PlayoutRig.StartAt - TimeSpan.FromHours(1));
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        string? cookie = credential switch
        {
            "forged_cookie" => LanPageRig.Forged(await LanPageRig.CookieAsync(host)),
            "expired_cookie" => await LanPageRig.CookieAsync(host),
            _ => null,
        };
        string? bearer = credential switch
        {
            "control_token" => HostTestConfig.ControlToken,
            "read_only_token" => DirectorTestHost.ReadOnlyToken,
            "page_token" => DirectorTestHost.LanPageToken,
            _ => null,
        };
        if (credential == "expired_cookie")
        {
            time.Advance(TimeSpan.FromDays(90) + TimeSpan.FromSeconds(1));
        }

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, route, cookie, bearer);

        // Assert
        if (route == PageRoute)
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/page/sign-in", LanPageRig.LocationPath(response));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        AssertStrictHeaders(response);
    }

    /// <summary>
    /// The page has the card of each of the 16 personas in the order of their numbers: name, responsibility, kind, every skill, and every
    /// limit with its mark and source. A limit that no code enforces says so, and no other one does.
    /// </summary>
    [Fact]
    public async Task Page_Cards_ShowEverySkillAndLimitAsync()
    {
        // Arrange
        IReadOnlyList<PersonaCard> cards = PersonaCards.Load().Cards;
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        XDocument page = await PageAsync(host);

        // Assert
        IReadOnlyList<XElement> personas = LanPageRig.With(page, "data-persona");
        Assert.Equal(16, personas.Count);
        Assert.Equal(
            ["feed_intake", "item_filter", "news_writing", "bulletin", "story_choice", "continuity", "pronunciation", "recordings", "voice", "playout", "as_run_record", "japanese_headlines", "translation", "translation_check", "podcast_choice", "timetable"],
            personas.Select(p => p.Attribute("data-persona")!.Value));
        Assert.All(personas.Zip(cards), pair =>
        {
            (XElement persona, PersonaCard card) = pair;
            XElement details = Assert.Single(persona.Elements("details"));
            XElement[] lists = [.. details.Elements("ul")];
            Assert.Equal(card.Name, Assert.Single(persona.Elements("h2")).Value);
            Assert.Equal([card.Responsibility, "Kind: " + KindOf(card)], details.Elements("p").Select(p => p.Value));
            Assert.Equal(["Skills", "Limits"], details.Elements("h3").Select(h => h.Value));
            Assert.Equal(card.Skills.Select(s => $"{s.Name}: {s.Description}"), lists[0].Elements("li").Select(li => li.Value));
            Assert.Equal(card.Limits.Select(LineOf), lists[1].Elements("li").Select(li => li.Value));
        });
        Assert.Contains("No code confirms the reading of a name [project] No code enforces this limit.", personas[6].Descendants("li").Select(li => li.Value));
        Assert.Contains("Delivers what the sources sent. [period, S p. 22]", personas[0].Descendants("li").Select(li => li.Value));
    }

    /// <summary>Before the first states the page says that it connects, and it knows no state.</summary>
    [Fact]
    public async Task Page_BeforeTheFirstStates_KnowsNoStateAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        XDocument page = await PageAsync(host);

        // Assert
        XElement connection = Assert.Single(LanPageRig.With(page, "role"));
        Assert.Equal(("status", "connection", "Connecting."), (connection.Attribute("role")!.Value, connection.Attribute("id")!.Value, connection.Value));
        Assert.All(LanPageRig.With(page, "data-persona"), persona =>
        {
            XElement line = Assert.Single(persona.Elements("p"));
            Assert.Equal("State: unknown (old). Started: unknown. Count: unknown.", line.Value);
            Assert.Equal(" (old)", Assert.Single(line.Elements(), e => e.Attribute("hidden") is not null).Value);
        });
    }

    /// <summary>Markup in every text of the cards shows as text: no element comes from it.</summary>
    [Fact]
    public async Task Page_MarkupInTheCards_ShowsAsTextAsync()
    {
        // Arrange
        PersonaCards cards = PersonaCards.FromFiles(PersonaCards.EmbeddedFiles().Select(f => (f.Name, WithMarkup(f.Text))));
        Assert.Empty(cards.Failures);
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(), configure: builder => builder.Services.AddSingleton(cards));

        // Act
        XDocument page = await PageAsync(host);

        // Assert
        Assert.Empty(page.Descendants("b"));
        Assert.Equal([DisplayRoute], page.Descendants("script").Select(s => s.Attribute("src")?.Value));
        Assert.All(LanPageRig.With(page, "data-persona").Zip(cards.Cards), pair =>
        {
            (XElement persona, PersonaCard card) = pair;
            Assert.Equal(card.Name, persona.Element("h2")!.Value);
            Assert.EndsWith(card.Name, persona.Element("details")!.Element("summary")!.Value, StringComparison.Ordinal);
            Assert.Equal(card.Responsibility, persona.Element("details")!.Element("p")!.Value);
            string[] lines = [.. persona.Descendants("li").Select(li => li.Value)];
            Assert.Equal([.. card.Skills.Select(s => $"{s.Name}: {s.Description}"), .. card.Limits.Select(LineOf)], lines);
            Assert.All(lines, line => Assert.Contains(Markup, line, StringComparison.Ordinal));
        });
        Assert.Contains(cards.Cards.SelectMany(c => c.Limits), l => l.Source?.EndsWith(Markup, StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// The page loads its own script and style only and names no other address, and it has no script, style or event handler inside its
    /// markup. Its files name no other address either, and the scripts write no markup and run no text as code.
    /// </summary>
    [Fact]
    public async Task Page_PartsOfThePage_ComeFromTheDirectorOnlyAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        XDocument page = await PageAsync(host);
        List<string> files = [];
        foreach (string route in new[] { SourceRoute, DisplayRoute, StyleRoute })
        {
            using HttpResponseMessage response = await LanPageRig.SendAsync(host, route, cookie);
            files.Add(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        // Assert
        XElement script = Assert.Single(page.Descendants("script"));
        Assert.Equal((DisplayRoute, "module", string.Empty), (script.Attribute("src")!.Value, script.Attribute("type")!.Value, script.Value));
        XElement link = Assert.Single(page.Descendants("link"));
        Assert.Equal((StyleRoute, "stylesheet"), (link.Attribute("href")!.Value, link.Attribute("rel")!.Value));
        Assert.Empty(page.Descendants("style"));
        Assert.DoesNotContain(page.Descendants().Attributes(), a => a.Name.LocalName == "style" || a.Name.LocalName.StartsWith("on", StringComparison.Ordinal));
        Assert.DoesNotContain("//", page.ToString(), StringComparison.Ordinal);
        Assert.All(files, f =>
        {
            Assert.Contains("SPDX-" + "License-Identifier: Apache-2.0", f, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"://|//\w|url\(|@import|\beval\b|\bFunction\b|innerHTML|outerHTML|insertAdjacentHTML|document\.write", f);
        });
    }

    /// <summary>
    /// The page can be read by its structure: one main part, headings without a gap, and a closed native element for each card, whose
    /// label names the persona. Every id stands once.
    /// </summary>
    [Fact]
    public async Task Page_Structure_HasHeadingsAndClosedCardsAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        XDocument page = await PageAsync(host);

        // Assert
        string[] ofOneCard = ["h2", "h3", "h3"];
        string[] headings = [.. page.Descendants().Select(e => e.Name.LocalName).Where(n => n is "h1" or "h2" or "h3" or "h4")];
        XElement[] details = [.. page.Descendants("details")];
        string[] labels = [.. details.Select(d => d.Elements().First()).Select(s => s.Name.LocalName + " " + s.Value)];
        string[] ids = [.. LanPageRig.With(page, "id").Select(e => e.Attribute("id")!.Value)];
        Assert.Equal("en", page.Root!.Attribute("lang")!.Value);
        Assert.Single(page.Descendants("main"));
        Assert.Equal(["h1", .. Enumerable.Repeat(ofOneCard, 16).SelectMany(h => h), "h2"], headings);
        Assert.All(details, d => Assert.Null(d.Attribute("open")));
        Assert.Equal(PersonaCards.Load().Cards.Select(c => "summary Card: " + c.Name), labels);
        Assert.Equal(ids.Distinct(), ids);
    }

    /// <summary>
    /// The notes of the page explain both marks, the three kinds and the short name of every source that a card cites, and what the count and the
    /// block of a persona are.
    /// </summary>
    [Fact]
    public async Task Page_Notes_ExplainEveryMarkKindAndSourceAsync()
    {
        // Arrange
        string[] cited = [.. PersonaCards.Load().Cards.SelectMany(c => c.Limits).Select(l => l.Source).OfType<string>().Select(s => s[..s.IndexOf(" p. ", StringComparison.Ordinal)]).Distinct()];
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        XDocument page = await PageAsync(host);

        // Assert
        XElement notes = LanPageRig.With(page, "id").Single(e => e.Attribute("id")!.Value == "notes");
        Dictionary<string, string> explained = notes.Descendants("dt").ToDictionary(t => t.Value, t => t.ElementsAfterSelf().First().Value);
        Assert.Superset(new HashSet<string> { "period", "project", "llm", "tool", "mechanical", "S", "YB45", "HB42" }, explained.Keys.ToHashSet());
        Assert.Superset(cited.ToHashSet(), explained.Keys.ToHashSet());
        Assert.StartsWith("Singleton, London Calling the World (1943)", explained["S"], StringComparison.Ordinal);
        Assert.StartsWith("BBC Year Book 1945", explained["YB45"], StringComparison.Ordinal);
        Assert.StartsWith("BBC Handbook 1942", explained["HB42"], StringComparison.Ordinal);
        Assert.Equal("The planned start of the block that the persona works for, or last worked for. Work for no block shows none.", explained["Block"]);
        Assert.StartsWith(
            "What the persona has passed on since the last preparation began. The two personas of the broadcast count from the start of the block on air, and the one that lays out the day from the start of the broadcast day.",
            explained["Count"],
            StringComparison.Ordinal);
        Assert.EndsWith("The persona that reads the feeds keeps its count until it reads them again.", explained["Count"], StringComparison.Ordinal);
        Assert.Contains(page.Descendants("a"), a => a.Attribute("href")!.Value == "#notes");
    }

    /// <summary>The page gives its script the time zone of the programme, by the name that a browser knows.</summary>
    [Fact]
    public async Task Page_TimeZone_IsThatOfTheProgrammeAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(adjust: v => v["LabRadio:Programme:TimeZone"] = "Asia/Tokyo");

        // Act
        XDocument page = await PageAsync(host);

        // Assert
        Assert.Equal("Asia/Tokyo", Assert.Single(LanPageRig.With(page, "data-time-zone")).Attribute("data-time-zone")!.Value);
    }

    /// <summary>The page of the programme links to the newsroom, with a programme and on a day before the first one, and the newsroom links back.</summary>
    /// <param name="programme">Whether there is a programme.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProgrammePage_AnyDay_LinksToTheNewsroomAsync(bool programme)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new TrackingTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)));
        if (programme)
        {
            await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        }

        // Act
        XDocument page = await LanPageRig.PageAsync(host);
        XDocument newsroom = await PageAsync(host);

        // Assert
        Assert.Equal(programme ? "current" : "before_first_programme", LanPageRig.State(page));
        Assert.Equal("Newsroom", Assert.Single(page.Descendants("a"), a => a.Attribute("href")!.Value == PageRoute).Value);
        Assert.Single(newsroom.Descendants("a"), a => a.Attribute("href")!.Value == "/page");
    }

    private static void AssertStrictHeaders(HttpResponseMessage response)
    {
        Assert.Equal(ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    private static async Task<XDocument> PageAsync(DirectorTestHost host)
    {
        string cookie = await LanPageRig.CookieAsync(host).ConfigureAwait(false);
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, PageRoute, cookie).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return XDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    private static string KindOf(PersonaCard card) => card.Kind switch
    {
        PersonaKind.Llm => "llm",
        PersonaKind.Tool => "tool",
        _ => "mechanical",
    };

    private static string LineOf(PersonaLimit limit) =>
        limit.Text + (limit.Mark == LimitMark.Period ? $" [period, {limit.Source}]" : " [project]") + (limit.Enforced ? string.Empty : " No code enforces this limit.");

    /// <summary>A card file with markup at the end of each text that can hold it.</summary>
    private static string WithMarkup(string text)
    {
        JsonObject card = JsonNode.Parse(text)!.AsObject();
        foreach ((JsonObject owner, string field) in new[] { (card, "name"), (card, "responsibility") }
            .Concat(card["skills"]!.AsArray().Select(s => (s!.AsObject(), "description")))
            .Concat(card["limits"]!.AsArray().SelectMany(l => new[] { (l!.AsObject(), "text"), (l.AsObject(), "source") }))
            .Where(f => f.Item1[f.Item2] is not null))
        {
            owner[field] = owner[field]!.GetValue<string>() + Markup;
        }

        return card.ToJsonString();
    }
}
