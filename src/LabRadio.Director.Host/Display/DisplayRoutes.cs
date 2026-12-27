// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Display;

/// <summary>The routes of the display: behind the control token and from a loopback remote address only.</summary>
internal static class DisplayRoutes
{
    /// <summary>Maps the routes; they need the control token through the authorization policy.</summary>
    /// <param name="app">The application.</param>
    public static void MapDisplay(this WebApplication app)
    {
        app.MapGet(DisplayState.Route, GetState).RequireAuthorization();
        app.MapPost(DisplayState.MuteRoute, (HttpContext context, MuteControl mute, ILoggerFactory loggers) => ChangeMuteAsync(context, mute, "mute", mute.MuteAsync, loggers)).RequireAuthorization();
        app.MapPost(DisplayState.UnmuteRoute, (HttpContext context, MuteControl mute, ILoggerFactory loggers) => ChangeMuteAsync(context, mute, "unmute", mute.UnmuteAsync, loggers)).RequireAuthorization();
    }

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

    /// <summary>
    /// Runs a mute change to its end, also when the caller leaves, and gives its outcome with the mute state after it: 500 when the sink
    /// command failed, else 200. One log line per call, with the muted programme or else the one in progress in its scope.
    /// </summary>
    private static async Task<IResult> ChangeMuteAsync(HttpContext context, MuteControl mute, string command, Func<CancellationToken, Task<MuteChange>> change, ILoggerFactory loggers)
    {
        if (!DevelopmentTrigger.IsFromLoopback(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        ILogger logger = loggers.CreateLogger(typeof(DisplayRoutes));
        try
        {
            string? before = mute.State.ProgrammeId ?? mute.ProgrammeToMute?.ProgrammeId;
            MuteChange result = await change(CancellationToken.None).ConfigureAwait(false);
            if (logger.IsEnabled(LogLevel.Information))
            {
                using IDisposable? scope = (result.State.ProgrammeId ?? before) is { } programmeId
                    ? logger.BeginScope(new Dictionary<string, object> { [PreparationRunner.ProgrammeIdKey] = programmeId })
                    : null;
                logger.LogInformation("Display {Command} ended: {Outcome}", command, result.Outcome);
            }

            return Results.Json(
                new DisplayMuteReply(result.Outcome, result.State.On),
                RecordJson.Options,
                statusCode: result.Outcome == MuteControl.SinkControlFailed ? StatusCodes.Status500InternalServerError : StatusCodes.Status200OK);
        }
        catch (Exception ex)
        {
            logger.LogError("Display {Command} failed ({Failure})", command, ex.GetType().Name);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }
}
