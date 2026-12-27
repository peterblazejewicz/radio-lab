// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Display;

/// <summary>The routes of the display: behind the control token and from a loopback remote address only.</summary>
internal static class DisplayRoutes
{
    /// <summary>Maps the routes; they need the control token through the authorization policy.</summary>
    /// <param name="app">The application.</param>
    public static void MapDisplay(this WebApplication app) =>
        app.MapGet(DisplayState.Route, GetState).RequireAuthorization();

    private static IResult GetState(HttpContext context, DisplayStateBuilder state, ILoggerFactory loggers)
    {
        if (!DevelopmentTrigger.IsFromLoopback(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            return Results.Json(state.Build(), RecordJson.Options);
        }
        catch (Exception ex)
        {
            loggers.CreateLogger(typeof(DisplayRoutes)).LogError("Display state failed ({Failure})", ex.GetType().Name);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }
}
