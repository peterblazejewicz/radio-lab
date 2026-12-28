// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json.Serialization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// The development trigger <c>POST /control/prepare</c>: behind the control token and from a
/// loopback remote address only, it starts one development run of the current on-air day when the programme gate is free. The query can
/// name the one show that the run may play.
/// </summary>
internal static class DevelopmentTrigger
{
    /// <summary>The route.</summary>
    public const string Route = "/control/prepare";

    /// <summary>The outcome of a started run.</summary>
    public const string StartedOutcome = "started";

    /// <summary>The outcome when the programme gate is held.</summary>
    public const string BusyOutcome = "busy";

    /// <summary>The outcome outside the on-air hours.</summary>
    public const string OffAirOutcome = "off_air";

    /// <summary>The query value with the feed id of the show that the run plays.</summary>
    private const string FeedParameter = "feed";

    /// <summary>The error of a request whose <see cref="FeedParameter"/> is not the id of one configured show.</summary>
    private const string UnknownFeedError = "unknown_feed";

    /// <summary>Maps the route; it needs the control token through the authorization policy.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The route builder.</returns>
    public static IEndpointConventionBuilder MapDevelopmentTrigger(this WebApplication app) =>
        app.MapPost(Route, HandleAsync).RequireAuthorization();

    /// <summary>Tells whether a request comes from this machine; one without a remote address does not.</summary>
    /// <param name="context">The request.</param>
    /// <returns>True for a loopback remote address.</returns>
    public static bool IsFromLoopback(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);

    private static async Task<IResult> HandleAsync(
        HttpContext context,
        PreparationRunner runner,
        ProgrammeGate gate,
        ProgrammeClock clock,
        IOptions<FeedListSettings> feeds,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        if (!IsFromLoopback(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        // Read as a list: a value that comes twice is no id of one show.
        StringValues named = context.Request.Query[FeedParameter];
        if (named.Count > 0 && (named.Count > 1 || !feeds.Value.Feeds.Any(f => f.Role == FeedRole.Podcast && f.Id == named[0])))
        {
            return Results.Json(new { Error = UnknownFeedError }, RecordJson.Options, statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            DateTimeOffset now = time.GetUtcNow();
            ProgrammeDay day = clock.Day(clock.LocalDay(now));
            if (now < day.OnAirStartAt || now >= day.HardOutAt)
            {
                return Reply(StatusCodes.Status409Conflict, OffAirOutcome);
            }

            if (!gate.TryTake())
            {
                return Reply(StatusCodes.Status409Conflict, BusyOutcome);
            }

            // The runner owns the gate from here and releases it on every end but a written running order.
            string programmeId = await runner.StartDevelopmentAsync(day, named.Count > 0 ? named[0] : null, context.RequestAborted).ConfigureAwait(false);
            return Reply(StatusCodes.Status202Accepted, StartedOutcome, programmeId);
        }
        catch (Exception ex)
        {
            loggers.CreateLogger(typeof(DevelopmentTrigger)).LogError(ex, "Development trigger failed.");
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    private static IResult Reply(int status, string outcome, string? programmeId = null) =>
        Results.Json(new TriggerReply(outcome, programmeId), RecordJson.Options, statusCode: status);

    /// <summary>The reply body.</summary>
    /// <param name="Outcome">The outcome.</param>
    /// <param name="ProgrammeId">The development id of a started run.</param>
    private sealed record TriggerReply(
        string Outcome,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProgrammeId);
}
