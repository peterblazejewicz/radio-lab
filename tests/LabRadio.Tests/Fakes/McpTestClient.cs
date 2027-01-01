// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LabRadio.AudioOutput.Host;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace LabRadio.Tests.Fakes;

/// <summary>The reply of one tool call.</summary>
/// <param name="Structured">The structured content, or null when the reply has none.</param>
/// <param name="IsError">Whether the reply is a tool error.</param>
/// <param name="Text">The text of the text blocks, joined.</param>
internal sealed record McpReply(JsonElement? Structured, bool IsError, string Text);

/// <summary>
/// An MCP client of the audio output agent under test: Streamable HTTP over the in-memory test server (no socket), with the bearer header on
/// each request. Every reply passes one leak check, which the replies of the director pass too: no IP literal, no host name of the test
/// configuration, no rooted or state-root path, no token, no exception type name or stack line.
/// </summary>
internal sealed class McpTestClient : IDisposable
{
    private static readonly Regex s_ipLiteral = new(@"\b\d{1,3}(?:\.\d{1,3}){3}\b|\[?::1\]?|\bfe80:", RegexOptions.CultureInvariant);
    private static readonly Regex s_rootedPath = new(@"\b[A-Za-z]:[\\/]|(?:^|[\s""'(=])/[\w.-]+/", RegexOptions.CultureInvariant);
    private static readonly Regex s_exceptionName = new(@"\b\w*Exception\b", RegexOptions.CultureInvariant);
    private static readonly Regex s_stackLine = new(@"\bat [\w.`<>]+\(", RegexOptions.CultureInvariant);
    private static readonly Regex s_hostName = new(@"^(?:[a-z0-9-]+\.)+[a-z0-9-]+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly McpClient _client;
    private readonly IReadOnlyList<string> _secrets;

    private McpTestClient(McpClient client, IReadOnlyList<string> secrets)
    {
        this._client = client;
        this._secrets = secrets;
    }

    /// <summary>Connects to the audio output agent with its token.</summary>
    /// <param name="host">The agent under test.</param>
    /// <param name="client">The client that carries the requests, or null for one of the agent.</param>
    /// <returns>The connected client.</returns>
    public static async Task<McpTestClient> ConnectAsync(AudioOutputTestHost host, HttpClient? client = null)
    {
        HttpClient http = client ?? host.CreateClient(token: null);
        HttpClientTransportOptions options = new()
        {
            Endpoint = new Uri(http.BaseAddress!, SpeakerState.Route),
            TransportMode = HttpTransportMode.StreamableHttp,
            ConnectionTimeout = Timeout.InfiniteTimeSpan,
            AdditionalHeaders = new Dictionary<string, string>(StringComparer.Ordinal) { ["Authorization"] = ControlTokenAuthenticationHandler.BearerScheme + " " + AudioOutputTestHost.AgentToken },
        };
        HttpClientTransport transport = new(options, http, NullLoggerFactory.Instance, ownsHttpClient: false);
        McpClient connected = await McpClient.CreateAsync(
            transport,
            new McpClientOptions { InitializationTimeout = Timeout.InfiniteTimeSpan },
            NullLoggerFactory.Instance,
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return new McpTestClient(connected, [AudioOutputTestHost.AgentToken, AudioOutputTestHost.SinkName, host.Services.GetRequiredService<IConfiguration>()[AudioOutputSettings.StateFolderKey]!, "localhost"]);
    }

    /// <summary>Lists the tools of the server.</summary>
    /// <returns>The tools, in the server's order.</returns>
    public async Task<IReadOnlyList<Tool>> ListToolsAsync()
    {
        IList<McpClientTool> tools = await this._client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(false);
        return [.. tools.Select(t => t.ProtocolTool)];
    }

    /// <summary>Calls a tool and checks its reply for leaks.</summary>
    /// <param name="tool">The tool name.</param>
    /// <param name="arguments">The arguments, or null for none.</param>
    /// <returns>The reply.</returns>
    public async Task<McpReply> CallAsync(string tool, IReadOnlyDictionary<string, object?>? arguments = null)
    {
        CallToolResult result = await this._client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(false);
        StringBuilder text = new();
        foreach (TextContentBlock block in result.Content.OfType<TextContentBlock>())
        {
            text.Append(block.Text);
        }

        McpReply reply = new(result.StructuredContent, result.IsError ?? false, text.ToString());
        this.AssertNoLeak(reply.Structured?.GetRawText() ?? string.Empty);
        this.AssertNoLeak(reply.Text);
        return reply;
    }

    /// <inheritdoc/>
    public void Dispose() => this._client.DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>Fails when a reply text holds a value it must never show.</summary>
    /// <param name="text">The reply text.</param>
    public void AssertNoLeak(string text) => AssertNoLeak(text, this._secrets);

    /// <summary>Fails when the body of a route of the director holds a value that no reply must ever show.</summary>
    /// <param name="host">The director under test.</param>
    /// <param name="body">The body.</param>
    public static void AssertNoLeak(DirectorTestHost host, string body) => AssertNoLeak(body, Secrets(host));

    private static void AssertNoLeak(string text, IReadOnlyList<string> secrets)
    {
        Assert.DoesNotMatch(s_ipLiteral, text);
        Assert.DoesNotMatch(s_rootedPath, text);
        Assert.DoesNotMatch(s_exceptionName, text);
        Assert.DoesNotMatch(s_stackLine, text);
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// The values of the test configuration that a reply must not hold: the tokens and keys, the state root, and the name of every
    /// lab host. A feed is a public source, not a lab host.
    /// </summary>
    private static List<string> Secrets(DirectorTestHost host)
    {
        IConfiguration configuration = host.Services.GetRequiredService<IConfiguration>();
        List<string> secrets = [host.StateRoot, HostTestConfig.ControlToken, "localhost"];
        if (configuration[LanPageSettings.TokenKey] is { Length: > 0 } token)
        {
            secrets.Add(token);
        }

        foreach ((string key, string? value) in configuration.AsEnumerable())
        {
            if (string.IsNullOrEmpty(value) || key.StartsWith(FeedListSettings.FeedsKey + ConfigurationPath.KeyDelimiter, StringComparison.Ordinal))
            {
                continue;
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out Uri? url) && !url.IsFile && url.Host.Length > 0)
            {
                secrets.Add(url.Host);
            }
            else if (s_hostName.IsMatch(value))
            {
                secrets.Add(value);
            }
        }

        return secrets;
    }
}
