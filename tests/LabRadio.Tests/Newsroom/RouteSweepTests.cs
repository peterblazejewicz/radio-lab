// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using AGUI.Abstractions;
using LabRadio.Tests.Support;
using LabRadio.Tests.WriterHost;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// The read-only token opens the newsroom stream and no other route of the director, and the token of the audio output agent opens none. The
/// routes come from the host itself, so a route that is added later is in the check without a change here.
/// </summary>
public sealed class RouteSweepTests
{
    private const string StreamRoute = "/newsroom";

    /// <summary>
    /// Every route that needs a credential, with each of its methods, refuses the token: 401, or for the page a redirect to the sign-in. Each
    /// request reaches the route that it is for. Only the sign-in needs no credential, and only the stream is an AG-UI route.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <param name="opensStream">Whether the token opens the stream, which is then not in the check.</param>
    [Theory]
    [InlineData(DirectorTestHost.ReadOnlyToken, true)]
    [InlineData(AudioOutputTestHost.AgentToken, false)]
    public async Task EveryRoute_TokenForAnotherUse_IsRefusedAsync(string token, bool opensStream)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        TestServer server = (TestServer)host.Services.GetRequiredService<IServer>();
        RouteEndpoint[] routes = [.. host.Services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>()];
        RouteEndpoint[] open = [.. routes.Where(r => r.Metadata.GetMetadata<IAllowAnonymous>() is not null)];
        RouteEndpoint[] closed = [.. routes.Except(open).Where(r => !opensStream || WriterRoutesTests.PathOf(r) != StreamRoute)];

        // Act
        List<(string Route, bool Reached, bool Refused)> answers = [];
        foreach ((RouteEndpoint route, string method) in closed.SelectMany(r => MethodsOf(r).Select(m => (r, m))))
        {
            HttpContext answer = await server.SendAsync(
                context =>
                {
                    context.Request.Method = method;
                    context.Request.Path = WriterRoutesTests.PathOf(route);
                    context.Request.ContentType = "application/json";
                    context.Request.Headers.Authorization = "Bearer " + token;
                },
                TestContext.Current.CancellationToken);
            answers.Add((NameOf(route, method), (answer.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText == route.RoutePattern.RawText, IsRefusal(answer.Response)));
        }

        // Assert
        Assert.Equal(["GET /page/sign-in", "POST /page/sign-in"], open.SelectMany(r => MethodsOf(r).Select(m => NameOf(r, m))).Order(StringComparer.Ordinal));
        Assert.Equal(StreamRoute, WriterRoutesTests.PathOf(Assert.Single(routes, r => r.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType == typeof(RunAgentInput))));
        Assert.Superset(new HashSet<string> { "GET /control/display", "POST /control/prepare", "GET /page", "GET /page/audio/x" }, answers.Select(a => a.Route).ToHashSet());
        Assert.Equal(!opensStream, answers.Any(a => a.Route == "POST " + StreamRoute));
        Assert.All(answers, a => Assert.Equal((a.Route, true, true), a));
        Assert.DoesNotContain(host.Logs.Messages, line => line.Contains(token, StringComparison.Ordinal));
    }

    /// <summary>The routes of the old question, MCP server and mute are not there, also with the control token.</summary>
    /// <param name="path">The old route.</param>
    [Theory]
    [InlineData("/control/ask")]
    [InlineData("/mcp")]
    [InlineData("/control/display/mute")]
    [InlineData("/control/display/unmute")]
    public async Task Post_OldRoute_Gives404Async(string path)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        using HttpResponseMessage response = await host.PostAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>The methods of a route; one without a list takes every method, so a GET stands for them.</summary>
    private static IReadOnlyList<string> MethodsOf(RouteEndpoint route) =>
        route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods is { Count: > 0 } methods ? methods : [HttpMethods.Get];

    private static string NameOf(RouteEndpoint route, string method) => method + " " + WriterRoutesTests.PathOf(route);

    private static bool IsRefusal(HttpResponse response) =>
        response.StatusCode == (int)HttpStatusCode.Unauthorized
        || (response.StatusCode == (int)HttpStatusCode.Redirect && new Uri(response.Headers.Location.ToString()).AbsolutePath == "/page/sign-in");
}
