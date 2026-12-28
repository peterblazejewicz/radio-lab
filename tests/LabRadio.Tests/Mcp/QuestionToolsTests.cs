// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Mcp;

/// <summary>
/// The tools <c>pending_questions</c> and <c>answer</c> over MCP: the list of the open questions, and the reply for a question that has
/// been answered or has expired. The lifetime is 10 s, and the first sweep is due 20 s after the start.
/// </summary>
public sealed class QuestionToolsTests
{
    private const string PendingQuestionsTool = "pending_questions";
    private const string AnswerTool = "answer";
    private const string Yes = "yes";
    private const string AcceptedReply = "{\"schema_version\":4,\"outcome\":\"accepted\"}";

    /// <summary>
    /// The list holds exactly the six fields of each open question with their JSON types, the oldest question first. A part of a second
    /// that is left counts as a whole one: 6.25 s are shown as 7.
    /// </summary>
    [Fact]
    public async Task PendingQuestions_FourOpen_GivesTheExactFieldsOldestFirstAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        TimeSpan second = TimeSpan.FromSeconds(1);
        string first = await rig.AskAsync();
        rig.Time.Advance(second);
        string next = await rig.AskAsync();
        rig.Time.Advance(second);
        string third = await rig.AskAsync();
        rig.Time.Advance(second);
        string last = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromMilliseconds(750));

        // Act
        McpReply reply = await client.CallAsync(PendingQuestionsTool);

        // Assert
        string questions = string.Join(
            ',',
            Question(first, "2026-12-26T12:00:00+00:00", 7),
            Question(next, "2026-12-26T12:00:01+00:00", 8),
            Question(third, "2026-12-26T12:00:02+00:00", 9),
            Question(last, "2026-12-26T12:00:03+00:00", 10));
        AssertList("{\"schema_version\":4,\"questions\":[" + questions + "]}", reply);
    }

    /// <summary>With no open question the list is there and empty.</summary>
    [Fact]
    public async Task PendingQuestions_NoneOpen_GivesAnEmptyListAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);

        // Act
        McpReply reply = await client.CallAsync(PendingQuestionsTool);

        // Assert
        AssertList("{\"schema_version\":4,\"questions\":[]}", reply);
    }

    /// <summary>
    /// The seconds left are rounded up, and only up: a whole number stays as it is, one tick less than it gives the same number, and the
    /// last tick of the lifetime shows 1.
    /// </summary>
    [Fact]
    public async Task PendingQuestions_PartOfASecondLeft_IsRoundedUpAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        TimeSpan tick = TimeSpan.FromTicks(1);
        TimeSpan second = TimeSpan.FromSeconds(1);
        await rig.AskAsync();

        // Act
        int whole = await SecondsLeftAsync(client);
        rig.Time.Advance(tick);
        int oneTickLess = await SecondsLeftAsync(client);
        rig.Time.Advance(second - tick);
        int oneSecondLess = await SecondsLeftAsync(client);
        rig.Time.Advance(QuestionRig.Lifetime - second - tick);
        int lastTick = await SecondsLeftAsync(client);

        // Assert
        Assert.Equal([10, 10, 9, 1], [whole, oneTickLess, oneSecondLess, lastTick]);
    }

    /// <summary>
    /// A question is not listed from the end of its lifetime on, while no sweep has ended it. A younger question is still listed.
    /// </summary>
    /// <param name="secondsAfterTheExpiry">The seconds from the end of the lifetime to the call.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task PendingQuestions_ExpiredBeforeTheSweep_IsNotListedAsync(int secondsAfterTheExpiry)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string expired = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        string open = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(5 + secondsAfterTheExpiry));

        // Act
        McpReply reply = await client.CallAsync(PendingQuestionsTool);

        // Assert
        Assert.Equal([open], reply.Structured!.Value.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("question_id").GetString()));
        Assert.Empty(rig.EndsOf(expired));
    }

    /// <summary>
    /// The accepted choice sent again is accepted again, in time and after the lifetime, while the session runs and after its end. The
    /// session still waits before its output at the second call, so a second response would end it as failed.
    /// </summary>
    /// <param name="secondsLater">The seconds from the first call to the second.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task Answer_SameChoiceAgain_IsAcceptedAgainAsync(int secondsLater)
    {
        // Arrange
        WorkflowHold hold = new();
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.WaitsBeforeOutput(hold));
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string id = await rig.AskAsync();

        // Act
        McpReply first = await AnswerAsync(client, id, Yes);
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(secondsLater));
        McpReply whileRunning = await AnswerAsync(client, id, Yes);
        hold.Release();
        string end = await rig.EndedAsync(id);
        McpReply afterTheEnd = await AnswerAsync(client, id, Yes);

        // Assert
        Assert.Equal("answered", end);
        Assert.All([first, whileRunning, afterTheEnd], reply => AssertReply(AcceptedReply, isError: false, reply));
    }

    /// <summary>
    /// Another choice, or none, for an answered question gives <c>already_answered</c>, also after the lifetime, and the list of the open
    /// questions stays the same.
    /// </summary>
    /// <param name="choice">The second choice, or null for a call without one.</param>
    /// <param name="secondsLater">The seconds from the answer to the second call.</param>
    [Theory]
    [InlineData("no", 0)]
    [InlineData("no", 10)]
    [InlineData(null, 0)]
    public async Task Answer_AnotherChoiceForAnAnsweredQuestion_GivesAlreadyAnsweredAsync(string? choice, int secondsLater)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string id = await rig.AskAsync();
        await AnswerAsync(client, id, Yes);
        await rig.EndedAsync(id);
        rig.Time.Advance(TimeSpan.FromSeconds(secondsLater));
        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply reply = await AnswerAsync(client, id, choice);

        // Assert
        AssertReply("{\"schema_version\":4,\"error\":\"already_answered\"}", isError: true, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    /// <summary>
    /// An answer to an expired question gives <c>expired</c> before and after the sweep that ends it, whatever the choice is, and the list
    /// of the open questions stays the same.
    /// </summary>
    /// <param name="swept">Whether the sweep has ended the question.</param>
    /// <param name="choice">The choice.</param>
    [Theory]
    [InlineData(false, "yes")]
    [InlineData(false, "maybe")]
    [InlineData(true, "yes")]
    public async Task Answer_ExpiredQuestion_GivesExpiredAsync(bool swept, string choice)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string id = await rig.AskAsync();
        rig.Time.Advance(swept ? QuestionRig.SweepInterval : QuestionRig.Lifetime);
        if (swept)
        {
            await rig.EndedAsync(id);
        }

        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply reply = await AnswerAsync(client, id, choice);

        // Assert
        AssertReply("{\"schema_version\":4,\"error\":\"expired\"}", isError: true, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    /// <summary>The JSON of one open question.</summary>
    private static string Question(string id, string askedAt, int secondsLeft) =>
        $$"""
        {"question_id":"{{id}}","text":"Is the room speaker loud enough?","choices":["yes","no","not_sure"],"default":"not_sure","asked_at":"{{askedAt}}","seconds_left":{{secondsLeft}}}
        """;

    private static void AssertList(string expected, McpReply reply)
    {
        Assert.False(reply.IsError);
        using JsonDocument list = JsonDocument.Parse(expected);
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        Assert.True(JsonElement.DeepEquals(list.RootElement, reply.Structured!.Value), reply.Structured.Value.GetRawText());
        Assert.True(JsonElement.DeepEquals(list.RootElement, text.RootElement), reply.Text);
    }

    private static void AssertReply(string expected, bool isError, McpReply reply)
    {
        Assert.Equal(isError, reply.IsError);
        Assert.Equal(expected, reply.Structured!.Value.GetRawText());
        Assert.Equal(expected, reply.Text);
    }

    private static Task<McpReply> AnswerAsync(McpTestClient client, string id, string? choice)
    {
        Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["question_id"] = id };
        if (choice is not null)
        {
            arguments["choice"] = choice;
        }

        return client.CallAsync(AnswerTool, arguments);
    }

    /// <summary>The whole list as JSON text, so two lists with equal texts are equal in every field.</summary>
    private static async Task<string> ListAsync(McpTestClient client) => (await client.CallAsync(PendingQuestionsTool).ConfigureAwait(false)).Structured!.Value.GetRawText();

    /// <summary>The seconds left of the one open question.</summary>
    private static async Task<int> SecondsLeftAsync(McpTestClient client)
    {
        McpReply reply = await client.CallAsync(PendingQuestionsTool).ConfigureAwait(false);
        return Assert.Single(reply.Structured!.Value.GetProperty("questions").EnumerateArray()).GetProperty("seconds_left").GetInt32();
    }
}
