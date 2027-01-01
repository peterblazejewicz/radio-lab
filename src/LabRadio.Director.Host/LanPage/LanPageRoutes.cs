// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.LanPage;

/// <summary>
/// The routes of the LAN page: the sign-in form and its POST, open without a credential, and the page and its audio under the cookie
/// policy. The POST reads the token from the form body only: a fixed-time compare, then the rate limit, which counts only a failed
/// compare, then the cookie and 303 to the page. A refused attempt gets the form again with 401, or 429 over the limit, and no reply
/// says why. The page reads the day and the block on air, and the pair pool only when a pair of it has no English entry. The audio route
/// serves the WAV of an entry of the playlist of the block on air only, its run-time fill included, and answers a request without a
/// valid cookie with 401, not a redirect.
/// </summary>
internal static class LanPageRoutes
{
    /// <summary>The page route; every route of the page is under it.</summary>
    public const string PageRoute = "/page";

    /// <summary>The sign-in route.</summary>
    public const string SignInRoute = "/page/sign-in";

    /// <summary>The audio route; an audio key follows it as the last path segment.</summary>
    public const string AudioRoute = "/page/audio";

    /// <summary>The form field of the sign-in credential.</summary>
    public const string CredentialField = "token";

    private const string HtmlType = "text/html; charset=utf-8";

    private const string WavType = "audio/wav";

    /// <summary>Maps the sign-in and page routes.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    public static WebApplication MapLanPage(this WebApplication app)
    {
        app.MapGet(SignInRoute, () => Html(PageRenderer.SignIn(failed: false), StatusCodes.Status200OK)).AllowAnonymous();
        app.MapPost(SignInRoute, SignInAsync).AllowAnonymous();
        app.MapGet(PageRoute, PageAsync).RequireAuthorization(LanPageAuthentication.PolicyName);
        app.MapGet(AudioRoute + "/{key}", AudioAsync).RequireAuthorization(LanPageAuthentication.PolicyName).DisableCookieRedirect();
        return app;
    }

    private static async Task<IResult> SignInAsync(HttpContext context, SignInLimiter limiter, IOptions<LanPageSettings> settings)
    {
        string presented = context.Request.HasFormContentType
            ? (await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false))[CredentialField].ToString()
            : string.Empty;
        string expected = settings.Value.Token;
        bool correct = SecretCompare.FixedTimeEquals(presented, expected);

        // A connection with no remote address, such as one over a local socket, shares one window.
        if (!limiter.TryAttempt(context.Connection.RemoteIpAddress ?? IPAddress.None, correct))
        {
            return Html(PageRenderer.SignIn(failed: true), StatusCodes.Status429TooManyRequests);
        }

        if (!correct)
        {
            return Html(PageRenderer.SignIn(failed: true), StatusCodes.Status401Unauthorized);
        }

        await context.SignInAsync(LanPageAuthentication.SchemeName, LanPageAuthentication.Principal(expected), new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);
        context.Response.Headers.Location = PageRoute;
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }

    private static async Task<IResult> PageAsync(StationDay station, SegmentSummaryStore segments, PairPool pool, IOptions<FeedListSettings> feeds, ProgrammeClock clock, CancellationToken cancellationToken)
    {
        DayState day = await station.ReadAsync(cancellationToken).ConfigureAwait(false);
        RunningOrder? order = null;
        SegmentSummary? summary = null;
        if (day.OnAir is { } onAir)
        {
            order = await station.ReadOrderAsync(onAir.Block.Id, cancellationToken).ConfigureAwait(false);
            summary = await segments.ReadAsync(onAir.Block.Id, cancellationToken).ConfigureAwait(false);
        }

        HashSet<long> missing = [.. MissingEnglish(order)];
        Dictionary<string, string> english = missing.Count == 0
            ? []
            : pool.EnglishOf(missing).ToDictionary(p => PairRecord.RefId(p.Key), p => p.Value, StringComparer.Ordinal);
        return Html(PageRenderer.Page(day, order, summary, english, feeds.Value.Feeds, clock), StatusCodes.Status200OK);
    }

    /// <summary>
    /// The WAV of one playlist entry of the block on air, with range requests. A key that is not of the key form gets 404 before
    /// any lookup, so no request value reaches a path; a key of no playlist entry and a missing file get 404 too.
    /// </summary>
    private static async Task<IResult> AudioAsync(string key, StationDay station, StateRootPaths paths, CancellationToken cancellationToken)
    {
        if (!SpeechEnvelopeCodec.IsValidId(key))
        {
            return Results.NotFound();
        }

        DayState day = await station.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (day.OnAir is not { } onAir
            || await station.ReadOrderAsync(onAir.Block.Id, cancellationToken).ConfigureAwait(false) is not { } order
            || !PageRenderer.Playlist(order).Any(e => e.AudioKey == key))
        {
            return Results.NotFound();
        }

        string path = paths.AudioFile(key);
        return File.Exists(path) ? Results.File(path, WavType, enableRangeProcessing: true) : Results.NotFound();
    }

    /// <summary>The pair ids of the Japanese sentences with no English entry in the running order, as when speech was down at the build.</summary>
    private static IEnumerable<long> MissingEnglish(RunningOrder? order)
    {
        if (order is null)
        {
            yield break;
        }

        HashSet<string> withEnglish = [.. order.Entries.Where(e => e.Kind == EntryKind.PairEnglish && e.RefIds.Count > 0).Select(e => e.RefIds[0])];
        foreach (RunningOrderEntry japanese in order.Entries.Where(e => e.Kind == EntryKind.PairJapanese && e.RefIds.Count > 0 && !withEnglish.Contains(e.RefIds[0])))
        {
            if (long.TryParse(japanese.RefIds[0], NumberStyles.None, CultureInfo.InvariantCulture, out long pairId))
            {
                yield return pairId;
            }
        }
    }

    /// <summary>A reply with a page.</summary>
    /// <param name="html">The page.</param>
    /// <param name="status">The status code.</param>
    /// <returns>The reply.</returns>
    internal static IResult Html(string html, int status) => Results.Content(html, HtmlType, Encoding.UTF8, status);
}
