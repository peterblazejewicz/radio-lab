// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>
/// The fixed error codes of <c>history</c>: each error reply is <c>{"schema_version":2,"error":"&lt;code&gt;"}</c> and holds no record
/// (the page size maximum of the test configuration is 100).
/// </summary>
public sealed class HistoryErrorTests
{
    private const string HistoryTool = "history";

    /// <summary>A programme filter together with a time bound gives <c>invalid_filter</c>.</summary>
    /// <param name="bound">The bound given with the programme.</param>
    [Theory]
    [InlineData("from")]
    [InlineData("to")]
    public async Task History_ProgrammeWithABound_GivesInvalidFilterAsync(string bound)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("programme_id", "2026-12-14"), (bound, "2026-12-14T00:00:00+00:00")));

        // Assert
        AssertError(reply, "invalid_filter");
    }

    /// <summary>An end before the start gives <c>invalid_range</c>.</summary>
    [Fact]
    public async Task History_EndBeforeStart_GivesInvalidRangeAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("from", "2026-12-15T00:00:00+00:00"), ("to", "2026-12-14T00:00:00+00:00")));

        // Assert
        AssertError(reply, "invalid_range");
    }

    /// <summary>One bound alone, an end equal to the start, and a bound that does not parse or has no offset give <c>invalid_range</c>.</summary>
    /// <param name="from">The start, or null.</param>
    /// <param name="to">The end, or null.</param>
    [Theory]
    [InlineData("2026-12-14T00:00:00+00:00", null)]
    [InlineData(null, "2026-12-14T00:00:00+00:00")]
    [InlineData("2026-12-14T00:00:00+00:00", "2026-12-14T01:00:00+01:00")]
    [InlineData("yesterday", "2026-12-15T00:00:00+00:00")]
    [InlineData("2026-12-14T00:00:00", "2026-12-15T00:00:00+00:00")]
    public async Task History_OtherBadRanges_GiveInvalidRangeAsync(string? from, string? to)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("from", from), ("to", to)));

        // Assert
        AssertError(reply, "invalid_range");
    }

    /// <summary>A page size over the maximum, or below 1, gives <c>invalid_page_size</c>.</summary>
    /// <param name="pageSize">The page size.</param>
    [Theory]
    [InlineData(101)]
    [InlineData(0)]
    public async Task History_PageSizeOutOfRange_GivesInvalidPageSizeAsync(int pageSize)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("page_size", pageSize)));

        // Assert
        AssertError(reply, "invalid_page_size");
    }

    /// <summary>
    /// A continuation that does not decode, has another version, a negative offset, too few parts or the fingerprint of another filter
    /// gives <c>invalid_continuation</c>.
    /// </summary>
    /// <param name="text">The decoded text of the continuation, or null for one that is not base64url.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("2.0.all")]
    [InlineData("1.-1.all")]
    [InlineData("1.0")]
    [InlineData("1.0.p:2026-12-14")]
    public async Task History_BadContinuation_GivesInvalidContinuationAsync(string? text)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        string continuation = text is null ? "not base64url!" : Encode(text);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("continuation", continuation)));

        // Assert
        AssertError(reply, "invalid_continuation");
    }

    /// <summary>
    /// Encodes the text of a continuation as base64url without padding; a last part that names a filter text (<c>all</c> or
    /// <c>p:&lt;id&gt;</c>) is replaced by that filter's fingerprint, the first 16 lower-case hex digits of its SHA-256.
    /// </summary>
    private static string Encode(string text)
    {
        string[] parts = text.Split('.', 3);
        if (parts.Length == 3)
        {
            parts[2] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(parts[2])))[..16];
        }

        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(string.Join('.', parts)));
    }

    /// <summary>A page size that is not a whole number, or not a number, gives <c>invalid_page_size</c> and its tool log line.</summary>
    /// <param name="pageSize">The page size argument.</param>
    [Theory]
    [InlineData(2.5)]
    [InlineData("two")]
    public async Task History_PageSizeNotAWholeNumber_GivesInvalidPageSizeAsync(object pageSize)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("page_size", pageSize)));

        // Assert
        AssertError(reply, "invalid_page_size");
        Assert.Equal("MCP tool history ended: invalid_page_size", Assert.Single(host.Logs.Messages, m => m.StartsWith("MCP tool ", StringComparison.Ordinal)));
    }

    /// <summary>A bound that is a time with an offset, but not in the ISO 8601 form, gives <c>invalid_range</c>.</summary>
    /// <param name="from">The start.</param>
    [Theory]
    [InlineData("12/14/2026 00:00:00 +00:00")]
    [InlineData("2026-12-14 00:00:00+00:00")]
    [InlineData("Mon, 14 Dec 2026 00:00:00 GMT")]
    public async Task History_BoundNotIso8601_GivesInvalidRangeAsync(string from)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("from", from), ("to", "2026-12-15T00:00:00+00:00")));

        // Assert
        AssertError(reply, "invalid_range");
    }

    private static void AssertError(McpReply reply, string code)
    {
        Assert.True(reply.IsError);
        Assert.Equal("{\"schema_version\":2,\"error\":\"" + code + "\"}", reply.Structured!.Value.GetRawText());
    }

    private static Dictionary<string, object?> Args(params (string Name, object? Value)[] arguments) =>
        arguments.Where(a => a.Value is not null).ToDictionary(a => a.Name, a => a.Value, StringComparer.Ordinal);

    private static Task<DirectorTestHost> StartAsync() =>
        StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt),
            root => StationRig.RecordsAsync(root, new AsRunEntry("2026-12-14", 0, AsRunEvent.Ended, EntryKind.Ident, [], PlayoutRig.StartAt, PlayoutRig.StartAt, AsRunOutcome.Played, null)));
}
