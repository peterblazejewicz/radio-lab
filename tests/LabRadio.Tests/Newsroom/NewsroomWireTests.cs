// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AGUI.Abstractions;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Newsroom;

/// <summary>Tests for the newsroom stream as a client gets it.</summary>
public sealed class NewsroomWireTests
{
    private const string StreamRoute = "/newsroom";

    private const string RunStarted = """{"type":"RUN_STARTED","threadId":"thread-1","runId":"run-1","protocolVersion":"1.0"}""";

    private const string AllWaiting = """
        {"type":"STATE_SNAPSHOT","snapshot":{"personas":[
          {"id":"feed_intake","name":"Tape machines and messengers","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"item_filter","name":"Copytaster","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"news_writing","name":"Sub-Editor","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"bulletin","name":"Chief Sub-Editor","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"story_choice","name":"Duty Editor","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"continuity","name":"Programme announcer","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"pronunciation","name":"Pronunciation Unit","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"recordings","name":"Recorded Programmes and Gramophone Library","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"voice","name":"Newsreader","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"playout","name":"Programme Engineer","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"as_run_record","name":"Programme as Broadcast record","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"japanese_headlines","name":"Monitor","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"translation","name":"Translator","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"translation_check","name":"Language Supervisor","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"podcast_choice","name":"News Talks Editor","state":"waiting","started_at":null,"count":0,"block":""},
          {"id":"timetable","name":"Programme Planner","state":"waiting","started_at":null,"count":0,"block":""}
        ]}}
        """;

    /// <summary>
    /// The first two events are the start of the run and the full states, and no other event is between them: the personas in the order of
    /// their numbers, each with its six fields.
    /// </summary>
    [Fact]
    public async Task Stream_ClientIsSignedIn_StartsTheRunAndGivesTheStatesOfAllPersonasAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host, cookie, """{"threadId":"thread-1","runId":"run-1"}""");
        JsonNode first = await stream.NextAsync();
        JsonNode second = await stream.NextAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, stream.Response.StatusCode);
        Assert.Equal("text/event-stream", stream.Response.Content.Headers.ContentType?.MediaType);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(RunStarted), first), first.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(AllWaiting), second), second.ToJsonString());
    }

    /// <summary>After a change the full states come again, each persona with its six fields; only what has changed differs from the first ones.</summary>
    [Fact]
    public async Task Stream_PersonaChanges_GivesTheStatesOfAllPersonasAgainAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 5, 20, 0, TimeSpan.Zero)));
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host);
        await stream.NextAsync();
        await stream.NextAsync();

        // Act
        using PersonaWork work = host.Services.GetRequiredService<NewsroomStatus>().NoBlock.Begin(PersonaId.FeedIntake);
        JsonNode begun = await stream.NextAsync();
        work.Add(42);
        JsonNode counted = await stream.NextAsync();

        // Assert
        const string Waits = """{"id":"feed_intake","name":"Tape machines and messengers","state":"waiting","started_at":null,"count":0,"block":""}""";
        const string Works = """{"id":"feed_intake","name":"Tape machines and messengers","state":"working","started_at":"2026-12-15T05:20:00+00:00","count":0,"block":""}""";
        const string HasRead = """{"id":"feed_intake","name":"Tape machines and messengers","state":"working","started_at":"2026-12-15T05:20:00+00:00","count":42,"block":""}""";
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(AllWaiting.Replace(Waits, Works, StringComparison.Ordinal)), begun), begun.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(AllWaiting.Replace(Waits, HasRead, StringComparison.Ordinal)), counted), counted.ToJsonString());
    }

    /// <summary>
    /// After the first states the run stays open until the client leaves. The states are an event in the place where the server looks for one:
    /// from any other place it sends nothing, and a client would wait without an error.
    /// </summary>
    [Fact]
    public async Task RunStreaming_AfterTheFirstStates_StaysOpenUntilTheClientLeavesAsync()
    {
        // Arrange
        using CancellationTokenSource client = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FakeTimeProvider time = new();
        NewsroomStatus status = TestSettings.CreateNewsroomStatus(time);
        NewsroomStatusAgent agent = new(status, time, NullLogger<NewsroomStatusAgent>.Instance, cut: () => { }, stopping: CancellationToken.None);
        await using IAsyncEnumerator<AgentResponseUpdate> run = agent.RunStreamingAsync(cancellationToken: client.Token).GetAsyncEnumerator(client.Token);
        Assert.True(await run.MoveNextAsync());
        Assert.IsType<StateSnapshotEvent>(run.Current.AsChatResponseUpdate().RawRepresentation);

        // Act
        Task<bool> next = run.MoveNextAsync().AsTask();
        bool endedByItself = next.IsCompleted;
        await client.CancelAsync();

        // Assert
        Assert.False(endedByItself);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        Assert.Equal("labradio.newsroom", agent.Name);
    }

    /// <summary>Only a POST opens the stream; every other method gets 405 with the one that is allowed.</summary>
    /// <param name="method">The method of the request.</param>
    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Stream_AnotherMethod_Gives405Async(string method)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, StreamRoute, cookie, method: new HttpMethod(method));

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["POST"], response.Content.Headers.Allow);
    }

    /// <summary>A POST with another content type than JSON gets 415, also one that is written in JSON but is no application type.</summary>
    /// <param name="contentType">The content type.</param>
    [Theory]
    [InlineData("text/plain")]
    [InlineData("model/gltf+json")]
    public async Task Stream_AnotherContentType_Gives415Async(string contentType)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        using HttpRequestMessage request = new(HttpMethod.Post, StreamRoute) { Content = new StringContent("{}", Encoding.UTF8, contentType) };
        request.Headers.Add("Cookie", await LanPageRig.CookieAsync(host));

        // Act
        using HttpResponseMessage response = await host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }
}
