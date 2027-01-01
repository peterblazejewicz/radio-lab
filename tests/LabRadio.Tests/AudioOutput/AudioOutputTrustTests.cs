// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Tests.WriterHost;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;

namespace LabRadio.Tests.AudioOutput;

/// <summary>Tests for the trust of the audio output agent: its own token as a bearer token opens its one route, and nothing else does.</summary>
public sealed class AudioOutputTrustTests : IDisposable
{
    private const string Route = "/mcp";
    private const string AgentToken = "unit-test-audio-output-token-0123456789-abcdef";
    private const string WrongToken = "wrong-token-wrong-token-wrong-token-0";
    private const string ControlToken = "unit-test-control-token-0123456789-abcdef";
    private const string PageToken = "unit-test-lan-page-token-0123456789-abcdef";
    private const string ReadOnlyToken = "unit-test-read-only-token-0123456789-abcdef";
    private const string MuteBody = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"mute","arguments":{}}}""";

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-speaker-trust-").FullName;
    private readonly ScriptedSink _sink = new();

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>
    /// Every other credential gets 401 with no body and changes nothing: none, a wrong token, each token of the radio, and the token of the
    /// agent in the URL. One log line says that the request is refused; no line holds a token.
    /// </summary>
    /// <param name="credential">The bearer token; null for no header.</param>
    /// <param name="query">The query of the URL.</param>
    [Theory]
    [InlineData(null, "")]
    [InlineData(WrongToken, "")]
    [InlineData(ControlToken, "")]
    [InlineData(PageToken, "")]
    [InlineData(ReadOnlyToken, "")]
    [InlineData(null, "?access_token=" + AgentToken + "&token=" + AgentToken)]
    public async Task PostMcp_OtherCredential_Gives401AndChangesNothingAsync(string? credential, string query)
    {
        // Arrange
        using AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._folder, this._sink);
        using HttpClient client = host.CreateClient(credential);
        using HttpRequestMessage request = MuteRequest(query);

        // Act
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Empty(this._sink.Changes);
        Assert.Equal(
            credential is null ? "Credential AudioOutputToken missing; request refused." : "Credential AudioOutputToken present but not accepted; request refused.",
            Assert.Single(Refusals(host)));
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains("token-", StringComparison.Ordinal));
    }

    /// <summary>The check of a token alone writes no line: the challenge does, which only a refused request reaches.</summary>
    /// <param name="credential">The bearer token; null for no header.</param>
    /// <param name="line">The line.</param>
    [Theory]
    [InlineData(null, "Credential AudioOutputToken missing; request refused.")]
    [InlineData(WrongToken, "Credential AudioOutputToken present but not accepted; request refused.")]
    public async Task Challenge_OtherCredential_WritesTheRefusedLineAsync(string? credential, string line)
    {
        // Arrange
        using AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._folder, this._sink);
        using IServiceScope scope = host.Services.CreateScope();
        DefaultHttpContext context = new() { RequestServices = scope.ServiceProvider };
        context.Request.Headers.Authorization = credential is null ? null : "Bearer " + credential;
        AuthenticateResult checkedToken = await context.AuthenticateAsync();
        string[] before = Refusals(host);

        // Act
        await context.ChallengeAsync();

        // Assert
        Assert.NotNull(checkedToken.Failure);
        Assert.Empty(before);
        Assert.Equal([line], Refusals(host));
    }

    /// <summary>The token of the agent opens the route; no line says that a request is refused, and none holds a token.</summary>
    [Fact]
    public async Task PostMcp_OwnToken_MutesAsync()
    {
        // Arrange
        using AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._folder, this._sink);
        using HttpClient client = host.CreateClient();
        using HttpRequestMessage request = MuteRequest(string.Empty);

        // Act
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["set-mute 47 1"], this._sink.Changes);
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains("refused", StringComparison.Ordinal) || m.Contains("token-", StringComparison.Ordinal));
    }

    /// <summary>The agent has one route; any other one gives 401 without the token and 404 with it.</summary>
    /// <param name="path">The path.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/health")]
    [InlineData("/.well-known/agent-card.json")]
    [InlineData("/mcp/sse")]
    public async Task Get_OtherPath_IsNotThereAsync(string path)
    {
        // Arrange
        using AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._folder, this._sink);
        using HttpClient anonymous = host.CreateClient(token: null);
        using HttpClient client = host.CreateClient();

        // Act
        using HttpResponseMessage refused = await anonymous.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        using HttpResponseMessage missing = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.NotFound), (refused.StatusCode, missing.StatusCode));
        RouteEndpoint route = Assert.Single(host.Services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>());
        Assert.Equal(Route, WriterRoutesTests.PathOf(route).TrimEnd('/'));
        Assert.Equal(["POST"], route.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods);
    }

    /// <summary>The agent registers no data protection, whose start-up would write a key file into the home folder of the account.</summary>
    [Fact]
    public async Task Services_Agent_HoldNoDataProtectionProviderAsync()
    {
        // Arrange
        using AudioOutputTestHost host = await AudioOutputTestHost.StartAsync(this._folder, this._sink);

        // Act
        IDataProtectionProvider? provider = host.Services.GetService<IDataProtectionProvider>();

        // Assert
        Assert.Null(provider);
    }

    private static string[] Refusals(AudioOutputTestHost host) => [.. host.Logs.Messages.Where(m => m.Contains("refused", StringComparison.Ordinal))];

    private static HttpRequestMessage MuteRequest(string query)
    {
        HttpRequestMessage request = new(HttpMethod.Post, Route + query) { Content = new StringContent(MuteBody, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        return request;
    }
}
