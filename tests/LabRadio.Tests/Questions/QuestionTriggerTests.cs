// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>Tests for the route <c>POST /control/ask</c>: the reply with the id of the open question, and the callers that it refuses.</summary>
public sealed class QuestionTriggerTests
{
    private const string Route = "/control/ask";

    /// <summary>
    /// Each request gives 202 with exactly the outcome and the id of its own question: the ids that <c>pending_questions</c> lists, in the
    /// order of the requests.
    /// </summary>
    [Fact]
    public async Task PostAsk_TwoRequests_ReplyWithTheIdsThatPendingQuestionsListsAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);

        // Act
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        using HttpResponseMessage second = await rig.Host.PostAsync(Route);
        McpReply pending = await client.CallAsync("pending_questions");

        // Assert
        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Accepted), (first.StatusCode, second.StatusCode));
        JsonElement questions = Assert.NotNull(pending.Structured).GetProperty("questions");
        string[] listed = [.. questions.EnumerateArray().Select(q => $$"""{"outcome":"asked","question_id":"{{q.GetProperty("question_id").GetString()}}"}""")];
        string[] replies =
        [
            await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
        ];
        Assert.Equal(listed, replies);
    }

    /// <summary>A missing or wrong control token gives 401 with no body and opens no question.</summary>
    /// <param name="credential">The bearer credential, or null for no header.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token-wrong-token-wrong-token-0")]
    public async Task PostAsk_MissingOrWrongToken_Gives401AndOpensNoQuestionAsync(string? credential)
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route, credential);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await rig.Questions.ListAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>With the control token, a remote address that is not loopback, and then a missing one, gives 403 with no body and opens no question.</summary>
    [Fact]
    public async Task PostAsk_RemoteAddressNotLoopback_Gives403AndOpensNoQuestionAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();

        // Act
        rig.Host.RemoteAddress = IPAddress.Parse("192.0.2.10");
        using HttpResponseMessage other = await rig.Host.PostAsync(Route);
        rig.Host.RemoteAddress = null;
        using HttpResponseMessage missing = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (other.StatusCode, missing.StatusCode));
        Assert.Empty(await other.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await rig.Questions.ListAsync(TestContext.Current.CancellationToken));
    }
}
