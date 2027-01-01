// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// The development trigger <c>POST /control/prepare</c>: behind the control token and from a loopback remote address only, it starts one
/// development run in the on-air hours, when <see cref="BroadcastControl"/> lets one start. The query can give the number of blocks, the
/// minutes of each and the one show that the run may play. A caller that goes away while its call waits starts nothing, and that is no error.
/// </summary>
internal static class DevelopmentTrigger
{
    /// <summary>The route.</summary>
    public const string Route = "/control/prepare";

    /// <summary>The outcome of a started run.</summary>
    public const string StartedOutcome = "started";

    /// <summary>The outcome while the broadcast is on or another run goes on.</summary>
    public const string BusyOutcome = "busy";

    /// <summary>The outcome of a run that is not wholly in the on-air hours.</summary>
    public const string OffAirOutcome = "off_air";

    /// <summary>The query value with the number of blocks.</summary>
    private const string BlocksParameter = "blocks";

    /// <summary>The query value with the minutes of each block.</summary>
    private const string MinutesParameter = "minutes";

    /// <summary>The query value with the feed id of the show that the run plays.</summary>
    private const string FeedParameter = "feed";

    /// <summary>The error of a request whose <see cref="BlocksParameter"/> or <see cref="MinutesParameter"/> is outside its limits.</summary>
    private const string InvalidRunError = "invalid_run";

    /// <summary>The error of a request whose <see cref="FeedParameter"/> is not the id of one configured show.</summary>
    private const string UnknownFeedError = "unknown_feed";

    private const int MaxBlocks = 6;
    private const int MinMinutes = 5;
    private const int MaxMinutes = 60;

    /// <summary>The most minutes of all blocks together.</summary>
    private const int MaxRunMinutes = 120;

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

    /// <summary>Refuses a request that does not come from this machine, with one log line that names the route and not the address.</summary>
    /// <param name="route">The route.</param>
    /// <param name="logger">The logger of the route.</param>
    /// <returns>The reply 403.</returns>
    public static IResult RefuseRemote(string route, ILogger logger)
    {
        logger.LogWarning("Route {Route}: not from this machine; request refused.", route);
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        HttpContext context,
        PreparationRunner runner,
        ProgrammeClock clock,
        IOptions<FeedListSettings> feeds,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        ILogger logger = loggers.CreateLogger(typeof(DevelopmentTrigger));
        if (!IsFromLoopback(context))
        {
            return RefuseRemote(Route, logger);
        }

        IQueryCollection query = context.Request.Query;
        if (!TryRead(query[BlocksParameter], 1, MaxBlocks, unnamed: 1, out int blocks)
            || !TryRead(query[MinutesParameter], MinMinutes, MaxMinutes, unnamed: MaxMinutes, out int minutes)
            || blocks * minutes > MaxRunMinutes)
        {
            return Refuse(InvalidRunError);
        }

        // Read as a list: a value that comes twice is no id of one show.
        StringValues named = query[FeedParameter];
        if (named.Count > 0 && (named.Count > 1 || !feeds.Value.Feeds.Any(f => f.Role == FeedRole.Podcast && f.Id == named[0])))
        {
            return Refuse(UnknownFeedError);
        }

        try
        {
            DateTimeOffset now = time.GetUtcNow();
            ProgrammeDay day = clock.Day(clock.LocalDay(now));
            TimeSpan left = day.HardOutAt - now;
            TimeSpan length = TimeSpan.FromMinutes(minutes);
            if (!query.ContainsKey(BlocksParameter) && !query.ContainsKey(MinutesParameter) && left < length && left >= TimeSpan.FromMinutes(MinMinutes))
            {
                // Without a number the run takes what is left of the on-air hours.
                length = left;
            }

            if (now < day.OnAirStartAt || blocks * length > left)
            {
                return Decline(OffAirOutcome);
            }

            if (await runner.StartDevelopmentAsync(now, blocks, length, named.Count > 0 ? named[0] : null, context.RequestAborted).ConfigureAwait(false) is not { } run)
            {
                return Decline(BusyOutcome);
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Development run {ProgrammeId} started: {Blocks} blocks of {Minutes} minutes.", run.Blocks[0].Id, run.Blocks.Count, run.Minutes);
            }

            return Reply(StatusCodes.Status202Accepted, new TriggerReply(StartedOutcome, run.Blocks[0].Id, run.Blocks));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "Development trigger failed.");
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }

        IResult Refuse(string error)
        {
            LogRefused(error);
            return Results.Json(new { Error = error }, RecordJson.Options, statusCode: StatusCodes.Status400BadRequest);
        }

        IResult Decline(string outcome)
        {
            LogRefused(outcome);
            return Reply(StatusCodes.Status409Conflict, new TriggerReply(outcome));
        }

        void LogRefused(string why)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Development run refused: {Outcome}.", why);
            }
        }
    }

    /// <summary>Reads a whole number of the query between two limits; without the value it is the given one.</summary>
    /// <returns>False for another number, a value that is no whole number, and one that comes twice.</returns>
    private static bool TryRead(StringValues values, int least, int most, int unnamed, out int number)
    {
        number = unnamed;
        return values.Count == 0
            || (values.Count == 1 && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= least && number <= most);
    }

    private static IResult Reply(int status, TriggerReply reply) => Results.Json(reply, RecordJson.Options, statusCode: status);

    /// <summary>The reply body.</summary>
    /// <param name="Outcome">The outcome.</param>
    /// <param name="ProgrammeId">The id of the first block of a started run.</param>
    /// <param name="Blocks">The blocks of a started run.</param>
    private sealed record TriggerReply(
        string Outcome,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProgrammeId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<RunBlock>? Blocks = null);
}
