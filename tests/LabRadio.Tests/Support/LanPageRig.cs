// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Director.Host.LanPage;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Pairs.Import.Exports;
using LabRadio.Pairs.Import.Pool;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// Sign-in and page requests against a director host, and a hand-written programme with every unit kind. The page is well-formed
/// XML, so a test reads its <c>data-</c> attributes from an <see cref="XDocument"/>. Every text of the programme is invented.
/// </summary>
internal static class LanPageRig
{
    /// <summary>The sign-in route.</summary>
    public const string SignInRoute = LanPageRoutes.SignInRoute;

    /// <summary>The page route.</summary>
    public const string PageRoute = LanPageRoutes.PageRoute;

    /// <summary>The form field of the sign-in credential.</summary>
    public const string CredentialField = LanPageRoutes.CredentialField;

    /// <summary>The source name on the news entries of the programme.</summary>
    public const string NewsSource = "Example Wire";

    /// <summary>The Japanese sentence of the first pair.</summary>
    public const string FirstJapanese = "猫が好きです。";

    /// <summary>The English sentence of the first pair.</summary>
    public const string FirstEnglish = "I like cats.";

    /// <summary>The credit line of the first pair.</summary>
    public static readonly string FirstPairCredit = Credit(1001);

    /// <summary>The display text of the episode: show title and episode title.</summary>
    public const string EpisodeText = "Example Show: Episode one";

    /// <summary>The credit of the episode.</summary>
    public const string EpisodeCredit = "Example credit line";

    /// <summary>The publisher link of the episode.</summary>
    public const string PublisherLink = "https://publisher.example/show";

    /// <summary>The display text of the news item.</summary>
    public const string NewsItemText = "The ferry adds a late run.";

    /// <summary>The on-air day of the programme.</summary>
    public const string ProgrammeId = PlayoutRig.ProgrammeId;

    /// <summary>
    /// Starts a host at 06:00 UTC of the on-air day with an earlier day's record only, so playout adopts nothing and the page shows
    /// what a test writes after the start.
    /// </summary>
    /// <param name="now">The clock; null for 06:00 UTC of the on-air day.</param>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <returns>The running host.</returns>
    public static Task<DirectorTestHost> StartAsync(FakeTimeProvider? now = null, Action<IDictionary<string, string?>>? adjust = null) =>
        StationRig.StartAsync(now ?? new TrackingTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)), root => StationRig.RecordsAsync(root, StationRig.EarlierDay()), adjust: adjust);

    /// <summary>
    /// The programme: the ident (unit 0); the date line, the attribution and one item (unit 1); the pairs link and two pairs (unit 2);
    /// the podcast link and the episode (unit 3); the sign-off (unit 4).
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="startAt">The start.</param>
    /// <param name="publisherLink">The publisher link of the episode.</param>
    /// <returns>The running order.</returns>
    public static RunningOrder Programme(string programmeId = ProgrammeId, DateTimeOffset? startAt = null, string publisherLink = PublisherLink)
    {
        DateTimeOffset start = startAt ?? PlayoutRig.StartAt;
        RunningOrderEntry[] entries =
        [
            Entry(0, 0, EntryKind.Ident, RunningOrderExecutor.Ident, null, []),
            Entry(1, 1, EntryKind.DateLine, DateLine.For(start, TimeZoneInfo.Utc), null, []),
            Entry(2, 1, EntryKind.Attribution, DateLine.Attribution(NewsSource), null, []),
            Entry(3, 1, EntryKind.NewsItem, NewsItemText, NewsSource, ["https://news.example/1"]),
            Entry(4, 2, EntryKind.Link, RunningOrderExecutor.PairsLink(2), null, []),
            Entry(5, 2, EntryKind.PairJapanese, FirstJapanese, FirstPairCredit, ["1001"]),
            Entry(6, 2, EntryKind.PairEnglish, FirstEnglish, FirstPairCredit, ["1001"]),
            Entry(7, 2, EntryKind.PairJapanese, "雨です。", Credit(1002), ["1002"]),
            Entry(8, 2, EntryKind.PairEnglish, "It is raining.", Credit(1002), ["1002"]),
            Entry(9, 3, EntryKind.Link, RunningOrderExecutor.PodcastLink("Example Show", "Example Publisher"), null, []),
            Entry(10, 3, EntryKind.Episode, EpisodeText, EpisodeCredit, ["https://podcast.example/episodes/1"]) with { PublisherLink = publisherLink },
            Entry(11, 4, EntryKind.SignOff, RunningOrderExecutor.SignOff, null, []),
        ];
        return new RunningOrder(programmeId, start, start + TimeSpan.FromHours(1), entries);
    }

    /// <summary>
    /// Writes a running order and, when given, its segment summary to the state root of a running host, once playout waits, so that playout
    /// does not take the running order, and the start of its first entry, so that the block is on air. For a block of a development run that
    /// run is started.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="order">The running order.</param>
    /// <param name="summary">The segment summary, or null for none.</param>
    /// <returns>A task that completes when the files are written.</returns>
    public static async Task WriteAsync(DirectorTestHost host, RunningOrder order, SegmentSummary? summary = null)
    {
        await StationRig.PlayoutIdleAsync(host).ConfigureAwait(false);
        if (summary is not null)
        {
            await new SegmentSummaryStore(new StateRootPaths(host.StateRoot)).WriteAsync(summary, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        await StateSeed.RunningOrderAsync(host.StateRoot, order).ConfigureAwait(false);
        if (ProgrammeIds.IsDevelopment(order.ProgrammeId))
        {
            await PlayoutRig.StartRunAsync(host.Services.GetRequiredService<BroadcastControl>(), PlayoutRig.Run(order.ProgrammeId)).ConfigureAwait(false);
        }

        await StationRig.RecordsAsync(host.StateRoot, StationRig.Started(order)).ConfigureAwait(false);
    }

    /// <summary>Adds units to the fill order of a block, as playout does before it plays them.</summary>
    /// <param name="host">The host.</param>
    /// <param name="blockId">The id of a block of the day of now.</param>
    /// <param name="units">The units; their indexes and unit numbers are those of the fill order.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public static Task AddFillAsync(DirectorTestHost host, string blockId, params RunningOrderEntry[][] units)
    {
        DateTimeOffset now = host.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        Block block = host.Services.GetRequiredService<Timetable>().BlocksFrom(now).First(b => b.Id == blockId);
        return new RunningOrderStore(new StateRootPaths(host.StateRoot)).AddFillAsync(block, units, TestContext.Current.CancellationToken);
    }

    /// <summary>A segment summary with every segment ready but the ones given.</summary>
    /// <param name="programmeId">The programme.</param>
    /// <param name="news">The news status.</param>
    /// <param name="podcast">The podcast status.</param>
    /// <returns>The summary.</returns>
    public static SegmentSummary Summary(string programmeId, SegmentStatus news = SegmentStatus.Ready, SegmentStatus podcast = SegmentStatus.Ready) =>
        new(
            programmeId,
            [
                new(SegmentKind.News, news, news == SegmentStatus.Ready ? null : SegmentReason.NoItems, news == SegmentStatus.Fallback ? PlayoutRig.StartAt - TimeSpan.FromDays(1) : null),
                new(SegmentKind.Pairs, SegmentStatus.Ready, null, null),
                new(SegmentKind.Podcast, podcast, podcast == SegmentStatus.Ready ? null : SegmentReason.EpisodeTooLong, null),
            ]);

    /// <summary>Posts a sign-in form with the credential in the body.</summary>
    /// <param name="host">The host.</param>
    /// <param name="credential">The credential.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> SignInAsync(DirectorTestHost host, string credential = DirectorTestHost.LanPageToken) =>
        host.Client.PostAsync(SignInRoute, new FormUrlEncodedContent([new(CredentialField, credential)]), TestContext.Current.CancellationToken);

    /// <summary>Signs in with the LAN page token and returns the cookie as a request sends it.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The <c>name=value</c> pair of the sign-in cookie.</returns>
    public static async Task<string> CookieAsync(DirectorTestHost host)
    {
        using HttpResponseMessage response = await SignInAsync(host).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        string setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        return setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];
    }

    /// <summary>A real cookie with one character in the middle of its value changed, so the ticket no longer decrypts.</summary>
    /// <param name="real">The <c>name=value</c> pair of a real sign-in cookie.</param>
    /// <returns>The forged <c>name=value</c> pair.</returns>
    public static string Forged(string real)
    {
        int equals = real.IndexOf('=', StringComparison.Ordinal);
        int middle = equals + ((real.Length - equals) / 2);
        return real[..middle] + (real[middle] == 'A' ? 'B' : 'A') + real[(middle + 1)..];
    }

    /// <summary>Writes a generated silent WAV as the audio file of one key in a state root.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="key">The audio key.</param>
    /// <returns>The file bytes.</returns>
    public static byte[] Wav(string stateRoot, string key)
    {
        byte[] wav = TestClips.Build(1, StoredWav.SampleRate, 480);
        string path = new StateRootPaths(stateRoot).AudioFile(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, wav);
        return wav;
    }

    /// <summary>Requests a route with a cookie, a bearer credential, both or neither.</summary>
    /// <param name="host">The host.</param>
    /// <param name="route">The route.</param>
    /// <param name="cookie">The <c>name=value</c> cookie, or null for none.</param>
    /// <param name="bearer">The bearer credential, or null for none.</param>
    /// <param name="method">The method; null for GET.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> SendAsync(DirectorTestHost host, string route, string? cookie, string? bearer = null, HttpMethod? method = null)
    {
        using HttpRequestMessage request = new(method ?? HttpMethod.Get, route);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, bearer);
        }

        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Signs in, requests the page and parses it; the reply must be 200.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The page.</returns>
    public static async Task<XDocument> PageAsync(DirectorTestHost host)
    {
        string cookie = await CookieAsync(host).ConfigureAwait(false);
        using HttpResponseMessage response = await SendAsync(host, PageRoute, cookie).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return XDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    /// <summary>The elements of a page that carry an attribute.</summary>
    /// <param name="page">The page.</param>
    /// <param name="attribute">The attribute name.</param>
    /// <returns>The elements, in document order.</returns>
    public static IReadOnlyList<XElement> With(XDocument page, string attribute) =>
        [.. page.Descendants().Where(e => e.Attribute(attribute) is not null)];

    /// <summary>The path of a redirect's <c>Location</c>, absolute or relative.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The path, without the query.</returns>
    public static string LocationPath(HttpResponseMessage response) =>
        new Uri(new Uri("http://localhost/"), response.Headers.Location!).AbsolutePath;

    /// <summary>The <c>data-state</c> of the page's <c>main</c> element.</summary>
    /// <param name="page">The page.</param>
    /// <returns>The state.</returns>
    public static string State(XDocument page) => Assert.Single(page.Descendants("main")).Attribute(PageRenderer.StateAttribute)!.Value;

    // Only the id, the contributor and the two licences reach the credit line.
    private static string Credit(long pairId) =>
        PairCredit.Credit(
            PairCredit.SourceUrl(new Uri(PairPoolSeed.ClipHost), pairId),
            new JoinedPair(pairId, string.Empty, string.Empty, 0, 0, "one contributor", "CC BY 4.0", 0, TextLicence.CcBy));

    private static RunningOrderEntry Entry(int index, int unit, EntryKind kind, string text, string? credit, IReadOnlyList<string> refIds) =>
        new(index, unit, kind, new string("0123456789ab"[index], 64), 2, index == 11 ? 0 : 0.5, 0, text, credit, refIds);
}
