// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the routes of the writer host over HTTP: the control token, the operation, the card and the model server that redirects.</summary>
public sealed class WriterRoutesTests : IDisposable
{
    private const string CardMark = "From the card: ";
    private const string SendPath = "/writer/message:send";
    private const string StreamPath = "/writer/message:stream";
    private const string CardPath = "/writer/.well-known/agent-card.json";
    private const string HealthPath = "/health";
    private const string WrongToken = "unit-test-wrong-token-0123456789-abcdefgh";
    private const string SendBody =
        """{"message":{"role":"ROLE_USER","messageId":"m1","parts":[{"text":"{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:hall:1\",\"payload\":{\"title\":\"Hall opens\",\"allow_recorded\":false}}"}]},"metadata":{"op":"write","version":1}}""";

    private const string TranslateBody =
        """{"message":{"role":"ROLE_USER","messageId":"m1","parts":[{"text":"{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"translate:hall:1\",\"payload\":{\"title\":\"新しい橋\",\"allow_recorded\":false}}"}]},"metadata":{"op":"translate","version":1}}""";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-routes-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// Every route that the host maps, with each of its methods, refuses the request with 401 and no body, and the model server gets nothing.
    /// The read-only token of the director and the token of the audio output agent are wrong tokens here.
    /// </summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>.</param>
    /// <param name="body">The body of a request that sends a message.</param>
    /// <param name="token">The token of the request; null for none.</param>
    [Theory]
    [InlineData(false, SendBody, null)]
    [InlineData(false, SendBody, WrongToken)]
    [InlineData(false, SendBody, DirectorTestHost.ReadOnlyToken)]
    [InlineData(false, SendBody, AudioOutputTestHost.AgentToken)]
    [InlineData(false, TranslateBody, null)]
    [InlineData(false, TranslateBody, WrongToken)]
    [InlineData(false, TranslateBody, DirectorTestHost.ReadOnlyToken)]
    [InlineData(false, TranslateBody, AudioOutputTestHost.AgentToken)]
    [InlineData(true, TranslateBody, null)]
    [InlineData(true, TranslateBody, WrongToken)]
    [InlineData(true, TranslateBody, DirectorTestHost.ReadOnlyToken)]
    [InlineData(true, TranslateBody, AudioOutputTestHost.AgentToken)]
    public async Task EveryRoute_MissingOrWrongToken_Gives401AndAsksNoModelAsync(bool translator, string body, string? token)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, translator);
        using HttpClient client = host.CreateClient(token);
        (string Method, string Path)[] routes =
        [
            .. host.Services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>().SelectMany(e =>
                e.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method => (method, PathOf(e)))),
        ];

        // Act
        List<(string Method, string Path, HttpStatusCode Status, string Body)> answers = [];
        foreach ((string method, string path) in routes)
        {
            using HttpRequestMessage request = new(new HttpMethod(method), path);
            if (method == "POST")
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            answers.Add((method, path, response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));
        }

        // Assert
        Assert.Contains(("POST", SendPath), routes);
        Assert.Contains(("GET", CardPath), routes);
        Assert.Contains(("GET", HealthPath), routes);
        Assert.All(answers, a => Assert.Equal((a.Method, a.Path, HttpStatusCode.Unauthorized, string.Empty), a));
        Assert.Empty(server.Requests);
        Assert.Empty(server.HealthRequests);
        Assert.DoesNotContain(host.Logs.Messages, line => token is not null && line.Contains(token, StringComparison.Ordinal));
    }

    /// <summary>A request in the wire form of the operation gives one agent message with one text part, the result envelope.</summary>
    [Fact]
    public async Task MessageSend_WireRequest_GivesTheResultEnvelopeAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."));
        using WriterTestHost host = await this.StartAsync(server.BaseUrl);
        using HttpClient client = host.CreateClient();
        using StringContent body = new(SendBody, Encoding.UTF8, "application/json");

        // Act
        using HttpResponseMessage response = await client.PostAsync(new Uri(SendPath, UriKind.Relative), body, TestContext.Current.CancellationToken);
        JsonElement reply = JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ROLE_AGENT", reply.GetProperty("message").GetProperty("role").GetString());
        Assert.Equal(
            """{"op":"write","version":1,"idempotency_key":"write:hall:1","result":{"text":"The hall opens.","prompt_sha256":"08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c","model_file":"test-model.gguf","source":"model","recorded":true}}""",
            Assert.Single(reply.GetProperty("message").GetProperty("parts").EnumerateArray()).GetProperty("text").GetString());
    }

    /// <summary>A <c>translate</c> request in its wire form gives the result envelope under its operation, with the prompt and the model of the role.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>.</param>
    /// <param name="expected">The reply envelope.</param>
    [Theory]
    [InlineData(false, """{"op":"translate","version":1,"idempotency_key":"translate:hall:1","result":{"text":"The new bridge.","prompt_sha256":"15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed","model_file":"test-model.gguf","source":"model","recorded":true}}""")]
    [InlineData(true, """{"op":"translate","version":1,"idempotency_key":"translate:hall:1","result":{"text":"The new bridge.","prompt_sha256":"4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549","model_file":"test-translator.gguf","source":"model","recorded":true}}""")]
    public async Task MessageSend_TranslateRequest_GivesTheResultOfTheRoleAsync(bool translator, string expected)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The new bridge."));
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, translator);
        using HttpClient client = host.CreateClient();

        // Act
        string? reply = await SendAsync(client, TranslateBody);

        // Assert
        Assert.Equal(expected, reply);
        Assert.Single(server.Requests);
    }

    /// <summary>A host with the role <c>translator</c> does not write: the request gives <c>unsupported_op</c> and asks no model.</summary>
    [Fact]
    public async Task MessageSend_WriteToTheTranslator_GivesUnsupportedOpAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, translator: true);
        using HttpClient client = host.CreateClient();

        // Act
        string? reply = await SendAsync(client, SendBody);

        // Assert
        Assert.Equal(
            """{"op":"write","version":1,"idempotency_key":"write:hall:1","error":{"code":"unsupported_op","message":"The operation is not supported.","detail":"write"}}""",
            reply);
        Assert.Empty(server.Requests);
    }

    /// <summary>The A2A client agent of another host puts the metadata where the writer agent reads it, and two calls share one corpus.</summary>
    [Fact]
    public async Task MessageSend_A2AClientAgent_GivesTheResultAndThenTheRecordAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."));
        using WriterTestHost host = await this.StartAsync(server.BaseUrl);
        using HttpClient client = host.CreateClient();

        // Act
        WriteEnvelope first = await WriterTestHost.WriteAsync(client, WriteEnvelope.Request(WriteEnvelope.WriteOp, "k1", "Hall opens", allowRecorded: false), TestContext.Current.CancellationToken);
        WriteEnvelope second = await WriterTestHost.WriteAsync(client, WriteEnvelope.Request(WriteEnvelope.WriteOp, "k2", "Hall opens", allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(("k1", "The hall opens.", WriteSource.Model), (first.IdempotencyKey, first.Result?.Text, first.Result?.Source));
        Assert.Equal(("k2", "The hall opens.", WriteSource.Corpus), (second.IdempotencyKey, second.Result?.Text, second.Result?.Source));
        Assert.Single(server.Requests);
    }

    /// <summary>The host serves no stream: a streaming request asks no model.</summary>
    [Fact]
    public async Task MessageStream_ValidRequest_AsksNoModelAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl);
        using HttpClient client = host.CreateClient();
        using StringContent body = new(SendBody, Encoding.UTF8, "application/json");

        // Act
        using HttpResponseMessage response = await client.PostAsync(new Uri(StreamPath, UriKind.Relative), body, TestContext.Current.CancellationToken);
        string reply = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("Streaming is not supported", reply, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    /// <summary>The card names the agent, its one interface at the configured public address, one skill for each operation of the role, and neither streaming nor push notifications.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>.</param>
    /// <param name="skills">The ids of the skills.</param>
    [Theory]
    [InlineData(false, new[] { "translate", "write" })]
    [InlineData(true, new[] { "translate" })]
    public async Task AgentCard_ValidToken_HoldsTheConfiguredPublicAddressAsync(bool translator, string[] skills)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, translator);
        using HttpClient client = host.CreateClient();

        // Act
        JsonElement card = JsonElement.Parse(await client.GetStringAsync(new Uri(CardPath, UriKind.Relative), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal("labradio.writer", card.GetProperty("name").GetString());
        Assert.Equal("1.0.0", card.GetProperty("version").GetString());
        JsonElement served = Assert.Single(card.GetProperty("supportedInterfaces").EnumerateArray());
        Assert.Equal("http://writer.example:18083/writer", served.GetProperty("url").GetString());
        Assert.Equal("HTTP+JSON", served.GetProperty("protocolBinding").GetString());
        Assert.Equal("1.0", served.GetProperty("protocolVersion").GetString());
        Assert.Equal(skills, card.GetProperty("skills").EnumerateArray().Select(skill => skill.GetProperty("id").GetString()).Order(StringComparer.Ordinal));
        Assert.All(card.GetProperty("skills").EnumerateArray(), skill => Assert.Equal(["news"], Texts(skill, "tags")));
        Assert.Equal(["text/plain"], Texts(card, "defaultInputModes"));
        Assert.Equal(["text/plain"], Texts(card, "defaultOutputModes"));
        Assert.False(card.GetProperty("capabilities").GetProperty("streaming").GetBoolean());
        Assert.False(card.GetProperty("capabilities").GetProperty("pushNotifications").GetBoolean());
        Assert.Empty(server.HealthRequests);
    }

    /// <summary>The skills on the card have the name of their operation as id and name, and the description of the persona card that holds the skill.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>.</param>
    /// <param name="skills">The names of the skills.</param>
    [Theory]
    [InlineData(false, new[] { "write", "translate" })]
    [InlineData(true, new[] { "translate" })]
    public async Task AgentCard_ChangedPersonaCards_HoldsTheirSkillTextsAsync(bool translator, string[] skills)
    {
        // Arrange
        PersonaCards cards = PersonaCards.FromFiles(PersonaCards.EmbeddedFiles()
            .Select(f => (f.Name, f.Text.Replace("\"description\": \"", "\"description\": \"" + CardMark, StringComparison.Ordinal))));
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, translator, builder => builder.Services.AddSingleton(cards));
        using HttpClient client = host.CreateClient();

        // Act
        JsonElement card = JsonElement.Parse(await client.GetStringAsync(new Uri(CardPath, UriKind.Relative), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            skills.Select(name => (name, name, cards.Cards.SelectMany(c => c.Skills).Single(s => s.Name == name).Description)),
            card.GetProperty("skills").EnumerateArray().Select(s => (s.GetProperty("id").GetString()!, s.GetProperty("name").GetString()!, s.GetProperty("description").GetString()!)));
        Assert.All(card.GetProperty("skills").EnumerateArray(), s => Assert.StartsWith(CardMark, s.GetProperty("description").GetString(), StringComparison.Ordinal));
    }

    /// <summary>A model server that redirects gives <c>model_error</c> for a call and <c>unreachable</c> for the health route; the other address gets no request.</summary>
    [Fact]
    public async Task ModelServer_Redirects_IsNotFollowedAsync()
    {
        // Arrange
        using FakeModelServer other = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.RedirectTo = other.BaseUrl;
        using WriterTestHost host = await this.StartAsync(server.BaseUrl);
        using HttpClient client = host.CreateClient();

        // Act
        WriteEnvelope reply = await WriterTestHost.WriteAsync(client, WriteEnvelope.Request(WriteEnvelope.WriteOp, "k1", "Hall opens", allowRecorded: false), TestContext.Current.CancellationToken);
        string health = await client.GetStringAsync(new Uri(HealthPath, UriKind.Relative), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteErrorCode.ModelError, reply.Error?.Code);
        Assert.Equal("""{"model_server":"unreachable"}""", health);
        Assert.Single(server.Requests);
        Assert.Single(server.HealthRequests);
        Assert.Empty(other.Requests);
        Assert.Empty(other.HealthRequests);
    }

    /// <summary>A token that a client puts into the query of a request is in no log line.</summary>
    [Fact]
    public async Task Health_TokenInTheQuery_IsNotLoggedAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl);
        using HttpClient client = host.CreateClient();

        // Act
        await client.GetStringAsync(new Uri(HealthPath + "?token=query-value", UriKind.Relative), TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(host.Logs.Messages);
        Assert.DoesNotContain(host.Logs.Messages, line => line.Contains("query-value", StringComparison.Ordinal));
    }

    /// <summary>The texts of a list.</summary>
    private static IEnumerable<string?> Texts(JsonElement owner, string list) => owner.GetProperty(list).EnumerateArray().Select(text => text.GetString());

    /// <summary>The path of a route with a value for each parameter.</summary>
    internal static string PathOf(RouteEndpoint endpoint) =>
        "/" + string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment =>
            string.Concat(segment.Parts.Select(part => part is Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal ? literal.Content
                : part is Microsoft.AspNetCore.Routing.Patterns.RoutePatternSeparatorPart separator ? separator.Content : "x"))));

    /// <summary>Sends a message and gives the envelope in the one text part of the reply.</summary>
    private static async Task<string?> SendAsync(HttpClient client, string body)
    {
        using StringContent content = new(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await client.PostAsync(new Uri(SendPath, UriKind.Relative), content, TestContext.Current.CancellationToken).ConfigureAwait(false);
        JsonElement reply = JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
        return Assert.Single(reply.GetProperty("message").GetProperty("parts").EnumerateArray()).GetProperty("text").GetString();
    }

    private Task<WriterTestHost> StartAsync(Uri modelBaseUrl, bool translator = false, Action<WebApplicationBuilder>? configure = null)
    {
        Dictionary<string, string?> values = WriterTestHost.ValidConfig(this._stateRoot, modelBaseUrl);
        if (translator)
        {
            WriterTestHost.UseTranslatorRole(values);
        }

        return WriterTestHost.StartAsync(values, configure: configure);
    }
}
