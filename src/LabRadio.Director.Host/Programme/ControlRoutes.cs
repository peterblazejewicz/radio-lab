// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// The routes <c>POST /control/pause</c> and <c>POST /control/resume</c>: behind the control token and from a loopback remote address only,
/// they pause the broadcast and end the pause. A caller that goes away while its call waits changes nothing, and that is no error.
/// </summary>
internal static class ControlRoutes
{
    /// <summary>The route that pauses the broadcast.</summary>
    public const string PauseRoute = "/control/pause";

    /// <summary>The route that ends the pause.</summary>
    public const string ResumeRoute = "/control/resume";

    /// <summary>Maps both routes; they need the control token through the authorization policy.</summary>
    /// <param name="app">The application.</param>
    public static void MapControlRoutes(this WebApplication app)
    {
        app.MapPost(PauseRoute, PauseAsync).RequireAuthorization();
        app.MapPost(ResumeRoute, ResumeAsync).RequireAuthorization();
    }

    private static async Task<IResult> PauseAsync(HttpContext context, BroadcastControl control, ILoggerFactory loggers)
    {
        if (!DevelopmentTrigger.IsFromLoopback(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        ILogger logger = loggers.CreateLogger(typeof(ControlRoutes));
        try
        {
            PausedBroadcast paused = await control.PauseAsync(context.RequestAborted).ConfigureAwait(false);
            if (logger.IsEnabled(LogLevel.Information))
            {
                string running = paused.Running.Count == 0 ? "none" : string.Join(", ", paused.Running.Select(RecordJson.NameOf));
                logger.LogInformation("Broadcast pause: {Broadcast}, running: {Running}.", RecordJson.NameOf(paused.Broadcast), running);
            }

            return Results.Json(paused, RecordJson.Options);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "Broadcast pause failed.");
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> ResumeAsync(HttpContext context, BroadcastControl control, ILoggerFactory loggers)
    {
        if (!DevelopmentTrigger.IsFromLoopback(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        ILogger logger = loggers.CreateLogger(typeof(ControlRoutes));
        try
        {
            BroadcastState? resumed = await control.ResumeAsync(context.RequestAborted).ConfigureAwait(false);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Broadcast resume: {Outcome}.", resumed is { } state ? RecordJson.NameOf(state) : DevelopmentTrigger.BusyOutcome);
            }

            return resumed is null
                ? Results.Json(new { Outcome = DevelopmentTrigger.BusyOutcome }, RecordJson.Options, statusCode: StatusCodes.Status409Conflict)
                : Results.Json(new { Broadcast = resumed }, RecordJson.Options);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "Broadcast resume failed.");
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }
}
