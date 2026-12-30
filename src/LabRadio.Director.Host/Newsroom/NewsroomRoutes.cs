// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net.Mime;
using AGUI.Abstractions;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.LanPage;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>
/// The route of the newsroom stream, behind the sign-in cookie of the LAN page or the read-only token, and the routes of the page that shows
/// it, behind the cookie only.
/// </summary>
internal static class NewsroomRoutes
{
    /// <summary>The route of the stream.</summary>
    public const string StreamRoute = "/newsroom";

    /// <summary>The route of the page.</summary>
    public const string PageRoute = LanPageRoutes.PageRoute + "/newsroom";

    /// <summary>The route of the script that shows the states. It imports the one that gets them from the same folder.</summary>
    public const string DisplayRoute = PageRoute + "/" + DisplayFile;

    /// <summary>The route of the style sheet.</summary>
    public const string StyleRoute = PageRoute + "/" + StyleFile;

    /// <summary>The name of the rate limiter policy of the open streams.</summary>
    public const string LimiterPolicy = "newsroom";

    private const string DisplayFile = "page.js";

    private const string StyleFile = "page.css";

    /// <summary>The start of the resource names of the files of the page.</summary>
    private const string PageFiles = "LabRadio.Director.Host.Newsroom.Page.";

    /// <summary>The most bytes of the body of a request.</summary>
    private const int MaxBodyBytes = 16384;

    /// <summary>
    /// Keeps what a client may put in the headers of a request for the stream out of the spans and the logs. It comes before the routing and
    /// the authentication, so it covers their log lines and a refused request too.
    /// </summary>
    /// <param name="app">The application.</param>
    public static void UseNewsroomRedaction(this WebApplication app) =>
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(StreamRoute))
            {
                // The span holds the trace headers of the client, so it is not exported.
                Activity.Current?.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;

                // Each log line has the ids of the current activity: from here on those of a new trace, which is not exported either.
                Activity.Current = null;
                context.Response.RegisterForDispose(new Activity(StreamRoute).Start());

                // JSON has no charset parameter, and the framework fails on an unknown one with an exception that holds it. The type stays as it
                // is, because the routing refuses a wrong one.
                if (context.Request.GetTypedHeaders().ContentType is { } contentType)
                {
                    context.Request.ContentType = contentType.MediaType.Value;
                }
            }

            return next(context);
        });

    /// <summary>
    /// Maps the stream: a POST of JSON opens it, while a place of the limiter policy is free. Another content type gets 415, another
    /// method 405, and a request without a valid credential 401, not a redirect.
    /// </summary>
    /// <param name="app">The application.</param>
    public static void MapNewsroom(this WebApplication app)
    {
        // The cookie scheme comes first: the other one then takes the address of the sign-in form out of a refusal.
        RouteGroupBuilder stream = app.MapGroup(StreamRoute).RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes(LanPageAuthentication.SchemeName, ReadOnlyTokenAuthentication.SchemeName).RequireAuthenticatedUser());
        stream.MapAGUIServer(string.Empty, context =>
                ActivatorUtilities.CreateInstance<NewsroomStatusAgent>(context.RequestServices, (Action)context.Abort, app.Lifetime.ApplicationStopping))
            .RequireRateLimiting(LimiterPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
            .AddEndpointFilter(KeepOnlyIdsAsync);

        // The framework's own 405 and 415 have no policy, so the fallback policy would refuse a signed-in client with 401 before them.
        stream.Map(string.Empty, (HttpContext context) =>
        {
            if (HttpMethods.IsPost(context.Request.Method))
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            context.Response.Headers.Allow = HttpMethods.Post;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        });

        MapPage(app);
    }

    /// <summary>
    /// Maps the page and its files, under the path of the LAN page, so its strict headers are on them. Without a valid cookie the page leads to
    /// the sign-in form, and a file gets 401, because a browser would take the form for a script.
    /// </summary>
    private static void MapPage(WebApplication app)
    {
        RouteGroupBuilder page = app.MapGroup(PageRoute).RequireAuthorization(LanPageAuthentication.PolicyName);
        page.MapGet(string.Empty, (PersonaCards cards, IOptions<ProgrammeSettings> programme) => LanPageRoutes.Html(NewsroomPage.Render(cards, programme.Value.TimeZone), StatusCodes.Status200OK));
        MapFile("source.js", MediaTypeNames.Text.JavaScript);
        MapFile(DisplayFile, MediaTypeNames.Text.JavaScript);
        MapFile(StyleFile, MediaTypeNames.Text.Css);

        void MapFile(string name, string contentType) =>
            page.MapGet("/" + name, () => Results.Stream(typeof(NewsroomRoutes).Assembly.GetManifestResourceStream(PageFiles + name)!, contentType)).DisableCookieRedirect();
    }

    /// <summary>
    /// Drops all that a client sends except the ids of its thread and its run. The AG-UI server turns the messages and the tools into its own
    /// types before it asks the agent, and on one that it cannot turn it fails with an exception that holds the text of the client.
    /// </summary>
    private static ValueTask<object?> KeepOnlyIdsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        // Null is an empty body or a JSON null, which the AG-UI server refuses.
        if (context.Arguments[0] is RunAgentInput input)
        {
            context.Arguments[0] = new RunAgentInput { ThreadId = input.ThreadId, RunId = input.RunId };
        }

        return next(context);
    }
}
