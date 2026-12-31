// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Display;

/// <summary>The route of the display: behind the control token, within a bound of requests served at once, and from a loopback remote address only.</summary>
internal static class DisplayRoutes
{
    /// <summary>The name of the rate limiter policy of the route.</summary>
    public const string LimiterPolicy = "display";

    /// <summary>Maps the route; it needs the control token through the authorization policy and a place of the limiter policy.</summary>
    /// <param name="app">The application.</param>
    public static void MapDisplay(this WebApplication app)
    {
        app.MapGet(DisplayState.Route, GetStateAsync).RequireAuthorization().RequireRateLimiting(LimiterPolicy);
    }

    /// <summary>
    /// Gives the present state. The display asks for it several times a second, so the span of an answered request is not exported; that of a
    /// refused or failed one is.
    /// </summary>
    private static async Task<IResult> GetStateAsync(HttpContext context, DisplayStateBuilder state, ILoggerFactory loggers)
    {
        ILogger logger = loggers.CreateLogger(typeof(DisplayRoutes));
        if (!DevelopmentTrigger.IsFromLoopback(context))
        {
            return DevelopmentTrigger.RefuseRemote(DisplayState.Route, logger);
        }

        try
        {
            DisplayState present = await state.BuildAsync(context.RequestAborted).ConfigureAwait(false);
            Activity.Current?.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
            return Results.Json(present, RecordJson.Options);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError("Display state failed ({Failure})", ex.GetType().Name);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }
}
