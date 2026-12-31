// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using LabRadio.Speech.Host.Tests.Support;
using Microsoft.AspNetCore.Routing.Patterns;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>
/// The read-only token of the director and the token of the audio output agent open no route of the speech host, for which they are wrong
/// tokens. The routes come from the host itself, so a route that is added later is in the check without a change here.
/// </summary>
public sealed class RouteSweepTests : IDisposable
{
    private const string ReadOnlyToken = "unit-test-read-only-token-0123456789-abcdef";
    private const string AudioOutputToken = "unit-test-audio-output-token-0123456789-abcdef";

    private readonly SpeechHostFactory _factory = new();

    /// <inheritdoc/>
    public void Dispose() => this._factory.Dispose();

    /// <summary>
    /// Every route, with each of its methods, refuses the token with 401, and nothing is spoken. Each request reaches the route that it is
    /// for.
    /// </summary>
    /// <param name="token">The token.</param>
    [Theory]
    [InlineData(ReadOnlyToken)]
    [InlineData(AudioOutputToken)]
    public async Task EveryRoute_TokenForAnotherUse_Gives401Async(string token)
    {
        // Arrange
        RouteEndpoint[] routes = [.. this._factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>()];

        // Act
        List<(string Route, bool Reached, int Status)> answers = [];
        foreach ((RouteEndpoint route, string method) in routes.SelectMany(r => r.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(m => (r, m))))
        {
            string path = PathOf(route);
            HttpContext answer = await this._factory.Server.SendAsync(
                context =>
                {
                    context.Request.Method = method;
                    context.Request.Path = path;
                    context.Request.ContentType = "application/json";
                    context.Request.Headers.Authorization = "Bearer " + token;
                },
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            answers.Add((
                method + " " + path,
                (answer.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText == route.RoutePattern.RawText,
                answer.Response.StatusCode));
        }

        // Assert
        Assert.Superset(new HashSet<string> { "POST /speech/message:send", "GET /speech/.well-known/agent-card.json", "GET /audio/x" }, answers.Select(a => a.Route).ToHashSet());
        Assert.All(answers, a => Assert.Equal((a.Route, true, (int)HttpStatusCode.Unauthorized), a));
        Assert.Equal(0, this._factory.Synthesiser.Calls);
    }

    /// <summary>The path of a route with a value for each parameter.</summary>
    private static string PathOf(RouteEndpoint route) =>
        "/" + string.Join('/', route.RoutePattern.PathSegments.Select(segment =>
            string.Concat(segment.Parts.Select(part => part is RoutePatternLiteralPart literal ? literal.Content
                : part is RoutePatternSeparatorPart separator ? separator.Content : "x"))));
}
