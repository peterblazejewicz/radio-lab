// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using LabRadio.Director.Host.Mcp;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>Tests for the trust of the MCP route and the one log line of each tool call.</summary>
public sealed class McpTrustTests
{
    private const string Route = "/mcp";
    private const string ToolLogPrefix = "MCP tool ";
    private const string WrongToken = "wrong-token-wrong-token-wrong-token-0";
    private const string CallBody = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"mute","arguments":{}}}""";
    private const string SchemaVersionThree = """{"schema_version":3,""";
    private const string InvalidFilterReply = """{"schema_version":3,"error":"invalid_filter"}""";
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");

    /// <summary>A request with no token or a wrong token gets 401 and no tool runs: no tool log line.</summary>
    /// <param name="credential">The bearer credential, or null for no header.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(WrongToken)]
    public async Task PostMcp_MissingOrWrongToken_Gives401AndRunsNoToolAsync(string? credential)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using HttpRequestMessage request = new(HttpMethod.Post, Route)
        {
            Content = new StringContent(CallBody, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        }

        // Act
        using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(host.Logs.Messages, m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// A call of a question tool with no token or a wrong token gets 401 with no body and no tool runs: no tool log line, and the open
    /// question is still open and not in the reply.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="credential">The bearer credential, or null for no header.</param>
    [Theory]
    [InlineData("pending_questions", null)]
    [InlineData("pending_questions", WrongToken)]
    [InlineData("answer", null)]
    [InlineData("answer", WrongToken)]
    public async Task PostMcp_QuestionToolMissingOrWrongToken_Gives401AndRunsNoToolAsync(string tool, string? credential)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        string id = await rig.AskAsync();
        string arguments = tool == "answer" ? $$"""{"question_id":"{{id}}","choice":"yes"}""" : "{}";
        string call = $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""";
        using HttpRequestMessage request = new(HttpMethod.Post, Route)
        {
            Content = new StringContent(call, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        }

        // Act
        using HttpResponseMessage response = await rig.Host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal));
        Assert.Equal(id, Assert.Single(await rig.Questions.ListAsync(TestContext.Current.CancellationToken)).QuestionId);
    }

    /// <summary>A request with the sign-in cookie of a real sign-in and no bearer gets 401 and no tool runs.</summary>
    [Fact]
    public async Task PostMcp_SignInCookieOnly_Gives401AndRunsNoToolAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string cookie = await LanPageRig.CookieAsync(host);
        using HttpRequestMessage request = new(HttpMethod.Post, Route)
        {
            Content = new StringContent(CallBody, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("Cookie", cookie);

        // Act
        using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(host.Logs.Messages, m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// Over the trust cases run in one host (MCP and page requests with no, wrong, forged and correct credentials, and the sign-in
    /// replies), no log line holds the control token, the LAN page token, a cookie value or a bearer header value.
    /// </summary>
    [Fact]
    public async Task TrustCases_InOneHost_LogNoSecretAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        foreach (string? credential in new[] { null, WrongToken, HostTestConfig.ControlToken })
        {
            using HttpRequestMessage request = new(HttpMethod.Post, Route) { Content = new StringContent(CallBody, Encoding.UTF8, "application/json") };
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (credential is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
            }

            (await host.Client.SendAsync(request, TestContext.Current.CancellationToken)).Dispose();
        }

        (await LanPageRig.SignInAsync(host, WrongToken)).Dispose();
        string query = LanPageRig.SignInRoute + "?" + LanPageRig.CredentialField + "=" + Uri.EscapeDataString(DirectorTestHost.LanPageToken);
        (await host.Client.PostAsync(query, new FormUrlEncodedContent([]), TestContext.Current.CancellationToken)).Dispose();
        string cookie = await LanPageRig.CookieAsync(host);
        foreach ((string? sent, string? bearer) in new (string?, string?)[] { (null, null), (cookie + "x", null), (null, HostTestConfig.ControlToken), (cookie, null) })
        {
            (await LanPageRig.SendAsync(host, LanPageRig.PageRoute, sent, bearer)).Dispose();
        }

        (await LanPageRig.SendAsync(host, Route, cookie, method: HttpMethod.Post)).Dispose();

        // Assert
        Assert.NotEmpty(host.Logs.Messages);
        foreach (string secret in new[] { HostTestConfig.ControlToken, DirectorTestHost.LanPageToken, WrongToken, "Bearer ", cookie[(cookie.IndexOf('=', StringComparison.Ordinal) + 1)..] })
        {
            Assert.DoesNotContain(host.Logs.Messages, m => m.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// A stateless call at the contract route with the control token and no initialize runs the tool: 200 and one tool log line.
    /// </summary>
    [Fact]
    public async Task PostMcp_ControlTokenNoSession_RunsTheToolAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using HttpRequestMessage request = new(HttpMethod.Post, Route)
        {
            Content = new StringContent(CallBody, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HostTestConfig.ControlToken);

        // Act
        using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("MCP tool mute ended: nothing_to_mute", Assert.Single(host.Logs.Messages, m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal)));
    }

    /// <summary>A call of each of the four tools writes one tool log line with its outcome, <c>ok</c> for a read reply.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="outcome">The outcome of the call with nothing on air.</param>
    [Theory]
    [InlineData("status", "ok")]
    [InlineData("history", "ok")]
    [InlineData("mute", "nothing_to_mute")]
    [InlineData("unmute", "not_muted")]
    public async Task CallTool_EachTool_WritesOneLogLineWithTheReplyOutcomeAsync(string tool, string outcome)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(tool);

        // Assert
        Assert.False(reply.IsError);
        string line = Assert.Single(host.Logs.Messages, m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal));
        Assert.Equal($"MCP tool {tool} ended: {outcome}", line);
    }

    /// <summary>Every reply of the four tools and an error reply carry schema version 3 as their first field.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="pageSize">The page size argument, or null for none; 0 is refused.</param>
    /// <param name="isError">Whether the reply is an error reply.</param>
    [Theory]
    [InlineData("status", null, false)]
    [InlineData("history", null, false)]
    [InlineData("mute", null, false)]
    [InlineData("unmute", null, false)]
    [InlineData("history", 0, true)]
    public async Task CallTool_EveryReply_CarriesSchemaVersionThreeAsync(string tool, int? pageSize, bool isError)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Dictionary<string, object?>? arguments = pageSize is null ? null : new(StringComparer.Ordinal) { ["page_size"] = pageSize };

        // Act
        McpReply reply = await client.CallAsync(tool, arguments);

        // Assert
        Assert.Equal(isError, reply.IsError);
        Assert.StartsWith(SchemaVersionThree, Assert.NotNull(reply.Structured).GetRawText(), StringComparison.Ordinal);
        Assert.StartsWith(SchemaVersionThree, reply.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The error reply is <c>isError</c> true with the structured content <c>{"schema_version":3,"error":"&lt;code&gt;"}</c> and one text
    /// block holding the same JSON.
    /// </summary>
    [Fact]
    public async Task CallTool_ErrorReply_IsTheContractFormAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["programme_id"] = "2026-12-15", ["from"] = "2026-12-15T00:00:00+00:00" };

        // Act
        McpReply reply = await client.CallAsync("history", arguments);

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal(InvalidFilterReply, Assert.NotNull(reply.Structured).GetRawText());
        Assert.Equal(InvalidFilterReply, reply.Text);
    }

    /// <summary>The tool log line carries the programme id in its log scope when one applies, and no scope when none does.</summary>
    /// <param name="programmeId">The programme id, or null for none.</param>
    [Theory]
    [InlineData("2026-12-15")]
    [InlineData(null)]
    public void Ended_ProgrammeId_IsInTheLogScopeWhenGiven(string? programmeId)
    {
        // Arrange
        ScopeLogger logger = new();

        // Act
        ToolLog.Ended(logger, "mute", "muted", programmeId);

        // Assert
        (string message, IReadOnlyDictionary<string, object>? scope) = Assert.Single(logger.Lines);
        Assert.Equal("MCP tool mute ended: muted", message);
        if (programmeId is null)
        {
            Assert.Null(scope);
        }
        else
        {
            Assert.Equal(programmeId, scope!["programme_id"]);
        }
    }

    /// <summary>
    /// The <c>history</c> log line carries the requested <c>programme_id</c> in its log scope only when it has the form of a programme
    /// id; any other text stays out of the log.
    /// </summary>
    /// <param name="programmeId">The requested programme id.</param>
    /// <param name="inScope">Whether it is in the log scope.</param>
    [Theory]
    [InlineData("2026-12-15", true)]
    [InlineData("2026-12-15.2", true)]
    [InlineData("2026-12-15.0", false)]
    [InlineData("2026-13-01", false)]
    [InlineData("2026-12-15 extra", false)]
    public async Task History_ProgrammeIdArgument_IsInTheLogScopeOnlyAsAProgrammeIdAsync(string programmeId, bool inScope)
    {
        // Arrange
        ScopeLogger logger = new();
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt),
            configure: builder => builder.Logging.AddProvider(new ToolLoggerProvider(logger)));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("history", new Dictionary<string, object?>(StringComparer.Ordinal) { ["programme_id"] = programmeId });

        // Assert
        Assert.False(reply.IsError);
        (string message, IReadOnlyDictionary<string, object>? scope) = Assert.Single(logger.Lines, l => l.Message.StartsWith(ToolLogPrefix, StringComparison.Ordinal));
        Assert.Equal("MCP tool history ended: ok", message);
        Assert.Equal(inScope ? programmeId : null, scope?["programme_id"]);
    }

    /// <summary>Gives the tool logger to the category of the station tools only.</summary>
    private sealed class ToolLoggerProvider(ScopeLogger logger) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(StationTools).FullName ? logger : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }
    }

    /// <summary>A logger that records each line with the dictionary scope open at the time.</summary>
    private sealed class ScopeLogger : ILogger
    {
        private IReadOnlyDictionary<string, object>? _scope;

        public List<(string Message, IReadOnlyDictionary<string, object>? Scope)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            this._scope = state as IReadOnlyDictionary<string, object>;
            return new EndScope(this);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            this.Lines.Add((formatter(state, exception), this._scope));

        private sealed class EndScope(ScopeLogger logger) : IDisposable
        {
            public void Dispose() => logger._scope = null;
        }
    }
}
