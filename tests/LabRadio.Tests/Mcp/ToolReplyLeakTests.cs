// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Speech;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>
/// No reply and no tool error of <c>status</c> and <c>history</c> holds an address, a host name, a path, a token or exception text:
/// every call of these tests passes the leak check of the MCP test client.
/// </summary>
public sealed class ToolReplyLeakTests
{
    private const string FaultHost = "board-a.example";
    private const string InternalErrorReply = """{"schema_version":5,"error":"internal_error"}""";

    /// <summary>
    /// A speech probe that throws with a state-root path and a host name in its message gives <c>internal_error</c> and none of that
    /// text. The log has the line of the failure, with the type only, and the line of the end of the call.
    /// </summary>
    [Fact]
    public async Task Status_SpeechProbeThrowsWithAPathAndAHostName_GivesInternalErrorOnlyAsync()
    {
        // Arrange
        string message = string.Empty;
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt),
            root =>
            {
                message = "Cannot read " + Path.Combine(root, "as-run", "as-run.jsonl") + " from " + FaultHost;
                return Task.CompletedTask;
            },
            configure: builder => builder.Services.AddHttpClient(AudioDownloader.HttpClientName).AddHttpMessageHandler(() => new FaultHandler(message)));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal(InternalErrorReply, reply.Structured!.Value.GetRawText());
        Assert.Equal(InternalErrorReply, reply.Text);
        Assert.DoesNotContain(FaultHost, reply.Text, StringComparison.Ordinal);
        Assert.Equal(
            ["MCP tool status failed (InvalidOperationException).", "MCP tool status ended: internal_error"],
            host.Logs.Messages.Where(m => m.StartsWith("MCP tool ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The <c>status</c> reply of each programme phase passes the leak check and holds no feed or enclosure host name: status names
    /// them by feed id and index.
    /// </summary>
    /// <param name="phase">The phase.</param>
    [Theory]
    [InlineData("not_prepared")]
    [InlineData("preparing")]
    [InlineData("waiting_to_air")]
    [InlineData("airing")]
    [InlineData("ended")]
    [InlineData("skipped")]
    public async Task Status_EachPhase_HoldsNoLeakAsync(string phase)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync(phase);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal(phase, reply.Structured!.Value.GetProperty("programme").GetProperty("phase").GetString());
        FeedListSettings feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value;
        string[] hosts = [.. feeds.Feeds.Select(f => f.Url.Host), .. feeds.Feeds.SelectMany(f => f.EnclosureHosts)];
        Assert.NotEmpty(hosts);
        Assert.All(hosts, h => Assert.DoesNotContain(h, reply.Text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A <c>history</c> page and each <c>history</c> error passes the leak check.</summary>
    /// <param name="name">An argument name, or null for none.</param>
    /// <param name="value">Its value.</param>
    /// <param name="error">The expected error code, or null for a page.</param>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("programme_id", "2026-12-15", null)]
    [InlineData("from", "2026-12-15T00:00:00+00:00", "invalid_range")]
    [InlineData("page_size", "0", "invalid_page_size")]
    [InlineData("continuation", "not base64url!", "invalid_continuation")]
    public async Task History_EachReplyForm_HoldsNoLeakAsync(string? name, string? value, string? error)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("ended");
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Dictionary<string, object?>? arguments = name is null
            ? null
            : new(StringComparer.Ordinal) { [name] = name == "page_size" ? int.Parse(value!, System.Globalization.CultureInfo.InvariantCulture) : value };

        // Act
        McpReply reply = await client.CallAsync("history", arguments);

        // Assert
        Assert.Equal(error is not null, reply.IsError);
        if (error is not null)
        {
            Assert.Equal(error, reply.Structured!.Value.GetProperty("error").GetString());
        }
    }

    /// <summary>A filter of both kinds passes the leak check as <c>invalid_filter</c>.</summary>
    [Fact]
    public async Task History_BothFilters_HoldsNoLeakAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("ended");
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["programme_id"] = "2026-12-15", ["to"] = "2026-12-16T00:00:00+00:00" };

        // Act
        McpReply reply = await client.CallAsync("history", arguments);

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal("invalid_filter", reply.Structured!.Value.GetProperty("error").GetString());
    }

    /// <summary>Throws, before sending, an error whose message holds lab text.</summary>
    private sealed class FaultHandler(string message) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(message);
    }
}
