// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for the limit of eight questions: what holds a place, what gives it back, and the reply of <c>POST /control/ask</c> when no place
/// is free or when the session fails or ends before its question is open.
/// </summary>
public sealed class QuestionLimitTests
{
    private const string Route = "/control/ask";
    private const int Limit = 8;

    /// <summary>With eight open questions the next request gives 409 with only the outcome, starts no session and writes no error line.</summary>
    [Fact]
    public async Task PostAsk_NinthQuestion_Gives409AndStartsNoSessionAsync()
    {
        // Arrange
        int sessions = 0;
        using QuestionRig rig = await QuestionRig.StartAsync(() =>
        {
            Interlocked.Increment(ref sessions);
            return QuestionWorkflow.Build();
        });
        string[] open = await AskAsync(rig, Limit);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("""{"outcome":"too_many_open"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Limit, sessions);
        Assert.Empty(rig.Errors);
        IReadOnlyList<OpenQuestion> listed = await rig.Questions.ListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(open.Order(StringComparer.Ordinal), listed.Select(q => q.QuestionId).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Nine requests that all arrive while the first session starts: one of them, no matter which, gives 409, and the others give eight
    /// different questions.
    /// </summary>
    [Fact]
    public async Task PostAsk_NineRequestsAtOnce_RefusesExactlyOneAsync()
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        using ManualResetEventSlim arrived = new();
        int sessions = 0;
        using QuestionRig rig = await QuestionRig.StartAsync(() =>
        {
            if (Interlocked.Increment(ref sessions) == 1)
            {
                arrived.Wait(ending);
            }

            return QuestionWorkflow.Build();
        }, builder => builder.Logging.AddFilter("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogLevel.Information));

        // Act
        Task<HttpResponseMessage>[] requests = [.. Enumerable.Range(0, Limit + 1).Select(_ => rig.Host.PostAsync(Route))];
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Count(m => m.StartsWith("Executing endpoint", StringComparison.Ordinal) && m.Contains(Route, StringComparison.Ordinal)) == Limit + 1);
        arrived.Set();
        HttpResponseMessage[] responses = await Task.WhenAll(requests);

        // Assert
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        HashSet<string?> ids = new(StringComparer.Ordinal);
        foreach (HttpResponseMessage accepted in responses.Where(r => r.StatusCode == HttpStatusCode.Accepted))
        {
            using JsonDocument body = JsonDocument.Parse(await accepted.Content.ReadAsStringAsync(ending));
            ids.Add(body.RootElement.GetProperty("question_id").GetString());
        }

        Assert.Equal(Limit, ids.Count);
        Assert.Equal(Limit, sessions);
    }

    /// <summary>Eight sessions that still start hold all places: the next request gives 409, and the eight questions open after it.</summary>
    [Fact]
    public async Task PostAsk_EightSessionsStillStart_Gives409Async()
    {
        // Arrange
        WorkflowHold hold = new();
        int sessions = 0;
        using QuestionRig rig = await QuestionRig.StartAsync(() =>
        {
            Interlocked.Increment(ref sessions);
            return QuestionTestWorkflows.WaitsBeforeRequest(hold);
        });
        Task<HttpResponseMessage>[] starting = [.. Enumerable.Range(0, Limit).Select(_ => rig.Host.PostAsync(Route))];
        await Eventually.HoldsAsync(() => Volatile.Read(ref sessions) == Limit);

        // Act
        Task<HttpResponseMessage> ninth = rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => ninth.IsCompleted || Volatile.Read(ref sessions) > Limit);
        bool stillStarting = starting.All(s => !s.IsCompleted);
        hold.Release();
        using HttpResponseMessage response = await ninth.WaitAsync(TestContext.Current.CancellationToken);
        HttpResponseMessage[] opened = await Task.WhenAll(starting);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.True(stillStarting);
        Assert.All(opened, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        Assert.Equal(Limit, sessions);
    }

    /// <summary>An accepted answer gives the place back at once, while the session of the question still works on its output.</summary>
    [Fact]
    public async Task PostAsk_AfterAnAnswer_OnePlaceIsFreeAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.WaitsBeforeOutput(hold));
        string[] open = await AskAsync(rig, Limit);

        // Act
        string reply = await rig.AnswerAsync(open[0], "yes");
        (HttpStatusCode Next, HttpStatusCode OneMore) statuses = await PostTwiceAsync(rig);

        // Assert
        Assert.Equal("accepted", reply);
        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Conflict), statuses);
    }

    /// <summary>The sweep that ends an expired question gives its place back at once, while its session still works on its output.</summary>
    [Fact]
    public async Task PostAsk_AfterTheSweepOfAnExpiredQuestion_OnePlaceIsFreeAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.WaitsBeforeOutput(hold));
        await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(15));
        await AskAsync(rig, Limit - 1);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
        (HttpStatusCode Next, HttpStatusCode OneMore) statuses = await PostTwiceAsync(rig);

        // Assert
        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Conflict), statuses);
    }

    /// <summary>A question whose lifetime has passed holds its place until the sweep, although it is not listed any more.</summary>
    [Fact]
    public async Task PostAsk_ExpiredQuestionBeforeItsSweep_Gives409Async()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(15));
        await AskAsync(rig, Limit - 1);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(Limit - 1, (await rig.Questions.ListAsync(TestContext.Current.CancellationToken)).Count);
    }

    /// <summary>An open question whose session fails gives its place back.</summary>
    [Fact]
    public async Task PostAsk_AfterAFailedQuestion_OnePlaceIsFreeAsync()
    {
        // Arrange
        WorkflowHold first = new();
        WorkflowHold others = new();
        int sessions = 0;
        using QuestionRig rig = await QuestionRig.StartAsync(() =>
            QuestionTestWorkflows.FailsWhileRequestIsOpen(Interlocked.Increment(ref sessions) == 1 ? first : others));
        string[] open = await AskAsync(rig, Limit);

        // Act
        first.Release();
        string end = await rig.EndedAsync(open[0]);
        (HttpStatusCode Next, HttpStatusCode OneMore) statuses = await PostTwiceAsync(rig);

        // Assert
        Assert.Equal("failed (InvalidOperationException)", end);
        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Conflict), statuses);
    }

    /// <summary>
    /// A session that fails, or ends, before its question is open gives 500 with no body and one error line with its session id and the
    /// type of the exception that the executor threw, or <c>none</c>. No question is open then, and all eight places are free.
    /// </summary>
    /// <param name="fails">True for a session that fails, false for one that ends.</param>
    /// <param name="failure">The type in the error line.</param>
    [Theory]
    [InlineData(true, "InvalidOperationException")]
    [InlineData(false, "none")]
    public async Task PostAsk_NoRequestFromTheSession_Gives500AndFreesThePlaceAsync(bool fails, string failure)
    {
        // Arrange
        int sessions = 0;
        using QuestionRig rig = await QuestionRig.StartAsync(() => Interlocked.Increment(ref sessions) > 1
            ? QuestionWorkflow.Build()
            : fails ? QuestionTestWorkflows.FailsBeforeRequest() : QuestionTestWorkflows.EndsWithoutRequest());

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        IReadOnlyList<OpenQuestion> listed = await rig.Questions.ListAsync(TestContext.Current.CancellationToken);
        await AskAsync(rig, Limit);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(listed);
        string line = Assert.Single(rig.Errors);
        Assert.Contains(
            rig.Spans.Ended.Select(s => s.GetTagItem("session.id")).OfType<string>(),
            id => line == $"Question session {id} failed before its request ({failure})");
    }

    /// <summary>Asks questions one after another, and checks that each one is open.</summary>
    private static async Task<string[]> AskAsync(QuestionRig rig, int count)
    {
        string[] ids = new string[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = await rig.AskAsync().ConfigureAwait(false);
        }

        return ids;
    }

    /// <summary>Asks two more questions over the route: the first one shows a free place, the second one that there was only one.</summary>
    private static async Task<(HttpStatusCode Next, HttpStatusCode OneMore)> PostTwiceAsync(QuestionRig rig)
    {
        using HttpResponseMessage next = await rig.Host.PostAsync(Route).ConfigureAwait(false);
        using HttpResponseMessage oneMore = await rig.Host.PostAsync(Route).ConfigureAwait(false);
        return (next.StatusCode, oneMore.StatusCode);
    }
}
