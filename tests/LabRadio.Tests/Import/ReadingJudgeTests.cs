// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabRadio.Pairs.Import.Readings;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>
/// The model that judges the readings of a sentence: what it is asked, which answers count, and how a sentence that is not judged, a
/// wrong model and a server that is not there differ.
/// </summary>
public sealed class ReadingJudgeTests : IDisposable
{
    private const string Sentence = "明日は 二人で家にいる一日。";
    private const string Right = """{"words":[{"word":"明日","reading":"あした","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"right","expected":""}],"sentence":"right"}""";
    private const string ProxyVariable = "http_proxy";
    private const string ClosedProxy = "http://127.0.0.1:1/";

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    /// <summary>A word of the analyser, one of the closed table, one more of the analyser, and one that has no reading.</summary>
    private static readonly SentenceWord[] s_words =
    [
        new(0, "明日", "あした", false, null),
        new(4, "二人", "ふたり", true, null),
        new(7, "家", "いえ", false, null),
        new(11, "一日", null, false, "held_back"),
    ];

    private readonly TrackingTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));

    /// <inheritdoc/>
    public void Dispose() => this._time.Dispose();

    /// <summary>When the model finds each reading right, every word stays as it is, after one request.</summary>
    [Fact]
    public async Task Judge_EveryReadingRight_KeepsTheWordsAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(Right));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_words, judged);
        Assert.Single(server.Requests);
    }

    /// <summary>A word that is wrong and has another reading named loses its reading, whatever characters name it; the named one is not used.</summary>
    [Theory]
    [InlineData("うち")]
    [InlineData("ウチ")]
    [InlineData("家屋")]
    public async Task Judge_WrongWithAnotherReading_TakesTheReadingAwayAsync(string named)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(Verdict("wrong", named)));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([s_words[0], s_words[1], new(7, "家", null, false, "judged_wrong"), s_words[3]], judged);
        Assert.Single(server.Requests);
    }

    /// <summary>A word keeps its reading when the model names no other one, also when it writes the same one in katakana.</summary>
    [Theory]
    [InlineData("wrong", "いえ")]
    [InlineData("wrong", "イエ")]
    [InlineData("wrong", "")]
    [InlineData("right", "うち")]
    [InlineData("none", "")]
    [InlineData("none", "うち")]
    [InlineData("none", "家")]
    public async Task Judge_NoOtherReadingNamedForAWrongWord_KeepsTheReadingAsync(string verdict, string named)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(Verdict(verdict, named)));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_words, judged);
        Assert.Single(server.Requests);
    }

    /// <summary>The same word twice in a sentence has a verdict for each place.</summary>
    [Fact]
    public async Task Judge_SameWordTwice_RejectsOnlyThePlaceMarkedWrongAsync()
    {
        // Arrange
        SentenceWord[] words = [new(0, "家", "いえ", false, null), new(2, "家", "いえ", false, null)];
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("""{"words":[{"word":"家","reading":"いえ","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"wrong","expected":"うち"}],"sentence":"wrong"}"""));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync("家と家", words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([words[0], new(2, "家", null, false, "judged_wrong")], judged);
    }

    /// <summary>An answer that cannot be used is asked for once more with the same request; after two of them the sentence is not judged.</summary>
    [Theory]
    [InlineData("no JSON", "Reply", 200, "The readings are right.")]
    [InlineData("JSON null", "Reply", 200, "null")]
    [InlineData("no words", "Reply", 200, """{"sentence":"right"}""")]
    [InlineData("a word is null", "Reply", 200, """{"words":[null,null]}""")]
    [InlineData("a word is missing", "Reply", 200, """{"words":[{"word":"明日","reading":"あした","verdict":"right","expected":""}]}""")]
    [InlineData("a word too many", "Reply", 200, """{"words":[{"word":"明日","reading":"あした","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"right","expected":""},{"word":"二人","reading":"ふたり","verdict":"right","expected":""}]}""")]
    [InlineData("another order", "Reply", 200, """{"words":[{"word":"家","reading":"いえ","verdict":"right","expected":""},{"word":"明日","reading":"あした","verdict":"right","expected":""}]}""")]
    [InlineData("another word", "Reply", 200, """{"words":[{"word":"明日は","reading":"あした","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"right","expected":""}]}""")]
    [InlineData("another reading than the given one", "Reply", 200, """{"words":[{"word":"明日","reading":"あす","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"right","expected":""}]}""")]
    [InlineData("the given reading in katakana", "Reply", 200, """{"words":[{"word":"明日","reading":"アシタ","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"right","expected":""}]}""")]
    [InlineData("an unknown verdict", "Reply", 200, """{"words":[{"word":"明日","reading":"あした","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"unsure","expected":""}]}""")]
    [InlineData("no named reading", "Reply", 200, """{"words":[{"word":"明日","reading":"あした","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"wrong"}]}""")]
    [InlineData("a reply without a choice", "Raw", 200, """{"choices":[]}""")]
    [InlineData("a reply that is no JSON", "Raw", 200, "<html>")]
    [InlineData("an error status", "Status", 500, "")]
    [InlineData("a connection that ends before the reply", "Abort", 200, "")]
    [InlineData("a connection that ends in the reply", "Cut", 200, "")]
    public async Task Judge_NoUsableAnswerTwice_IsNotJudgedAsync(string fault, string kind, int status, string text)
    {
        // Arrange
        ModelStep step = new(Enum.Parse<ModelStepKind>(kind), text, StatusCode: status);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(step, step, ModelStep.Reply(Right));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(judged is null, fault);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(server.Requests[0].Body, server.Requests[1].Body);
    }

    /// <summary>A usable reply with another status than 200 does not count.</summary>
    [Fact]
    public async Task Judge_UsableReplyWithAnotherStatus_IsNotJudgedAsync()
    {
        // Arrange
        ModelStep step = ModelStep.Raw(203, JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = Right } } } }));
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(step, step);
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(judged);
    }

    /// <summary>A usable answer to the second request counts.</summary>
    [Fact]
    public async Task Judge_UsableAnswerToTheSecondRequest_CountsAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Status(500), ModelStep.Reply(Verdict("wrong", "うち")));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([s_words[0], s_words[1], new(7, "家", null, false, "judged_wrong"), s_words[3]], judged);
        Assert.Equal(2, server.Requests.Count);
    }

    /// <summary>Each of the two requests has the whole time limit; a server that answers neither in time leaves the sentence not judged.</summary>
    [Fact]
    public async Task Judge_NoAnswerInTimeTwice_IsNotJudgedAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang, ModelStep.Hang);
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        Task<IReadOnlyList<SentenceWord>?> judging = judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(s_timeout);
        await server.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(s_timeout);
        IReadOnlyList<SentenceWord>? judged = await judging.ConfigureAwait(true);

        // Assert
        Assert.Null(judged);
        Assert.Equal(2, server.Requests.Count);
    }

    /// <summary>An interrupt ends the request in work as a cancellation, with no second request: the sentence is not taken as not judged.</summary>
    [Fact]
    public async Task Judge_Interrupted_IsCancelledWithoutASecondRequestAsync()
    {
        // Arrange
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang);
        using ReadingJudge judge = this.Judge(server.BaseUrl);
        Task<IReadOnlyList<SentenceWord>?> judging = judge.JudgeAsync(Sentence, s_words, interrupt.Token);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await interrupt.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => judging);
        Assert.Single(server.Requests);
    }

    /// <summary>A server that is gone after the first sentence is an error of its own, not a sentence that is not judged.</summary>
    [Fact]
    public async Task Judge_ServerGoneAfterTheFirstSentence_ThrowsAsync()
    {
        // Arrange
        ReadingJudge judge;
        IReadOnlyList<SentenceWord>? first;
        using (FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken))
        {
            server.Script(ModelStep.Reply(Right));
            judge = this.Judge(server.BaseUrl);
            first = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);
        }

        using ReadingJudge owned = judge;

        // Act
        HttpRequestException refused = await Assert.ThrowsAsync<HttpRequestException>(() => owned.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(s_words, first);
        Assert.Equal(HttpRequestError.ConnectionError, refused.HttpRequestError);
    }

    /// <summary>A sentence whose readings all come from the closed table, or that has none, makes no request.</summary>
    [Fact]
    public async Task Judge_NoReadingOfTheAnalyser_MakesNoRequestAsync()
    {
        // Arrange
        SentenceWord[] words = [s_words[1], s_words[3]];
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(words, judged);
        Assert.Empty(server.Requests);
        Assert.Empty(server.ModelListRequests);
    }

    /// <summary>
    /// The request is the measured one, to the byte of the message: the readings stand after their words at the right places of a sentence
    /// with a space, a reading of the table stands there but is not listed, and a word without a reading is plain text.
    /// </summary>
    [Fact]
    public async Task Judge_Request_IsTheMeasuredOneAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(Right));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        ModelRequest request = Assert.Single(server.Requests);
        Assert.Null(request.Authorization);
        JsonElement body = JsonElement.Parse(request.Body);
        Assert.Equal(
            ["model", "messages", "temperature", "seed", "max_tokens", "chat_template_kwargs", "response_format"],
            body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("fake-model", body.GetProperty("model").GetString());
        Assert.Equal(["system", "user"], body.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()));
        string[] contents = [.. body.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()!)];
        Assert.Equal("2776b4280006caedca863cb2fe4b84f16297b0c680be3ab566c21abb8d387074", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(contents[0]))));
        Assert.Equal(
            """{"sentence": "明日は 二人で家にいる一日。", "marked": "明日[あした]は 二人[ふたり]で家[いえ]にいる一日。", "words": [{"word": "明日", "reading": "あした"}, {"word": "家", "reading": "いえ"}]}""",
            contents[1]);
        Assert.Equal(0, body.GetProperty("temperature").GetInt32());
        Assert.Equal(1, body.GetProperty("seed").GetInt32());
        Assert.Equal(700, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal("""{"enable_thinking":false}""", body.GetProperty("chat_template_kwargs").GetRawText());
        Assert.Equal(
            """{"type":"json_schema","json_schema":{"name":"judge","strict":true,"schema":{"type":"object","properties":{"words":{"type":"array","items":{"type":"object","properties":{"word":{"type":"string"},"reading":{"type":"string"},"verdict":{"enum":["right","wrong","none"]},"expected":{"type":"string"}},"required":["word","reading","verdict","expected"]}},"sentence":{"enum":["right","wrong"]}},"required":["words","sentence"]}}}""",
            body.GetProperty("response_format").GetRawText());
    }

    /// <summary>A redirect is not followed: the other server gets neither the sentence nor the question for the models.</summary>
    [Fact]
    public async Task Judge_Redirect_IsNotFollowedAsync()
    {
        // Arrange
        using FakeModelServer other = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        other.Script(ModelStep.Reply(Right));
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.RedirectTo = other.BaseUrl;
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<HttpRequestException>(() => judge.HasModelAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(judged);
        Assert.Empty(other.Requests);
        Assert.Empty(other.ModelListRequests);
    }

    /// <summary>This test program, started again with a proxy in its environment and the explicit test only, passes that one test.</summary>
    [Fact]
    public async Task Judge_ProcessWithProxy_AsksTheServerItselfAsync()
    {
        // Arrange & Act
        (int exitCode, string output) = await ChildTestProcess.RunAsync(
            typeof(ReadingJudgeTests),
            nameof(this.Judge_EnvironmentNamesAProxy_AsksTheServerItselfAsync),
            ProxyVariable,
            ClosedProxy);

        // Assert
        Assert.True(exitCode == 0, output);
        Assert.Contains("Total: 1, Errors: 0, Failed: 0, Skipped: 0", output);
    }

    /// <summary>With a proxy in the environment that a client uses by default, the sentence still goes to the model server itself.</summary>
    [Fact(Explicit = true)]
    public async Task Judge_EnvironmentNamesAProxy_AsksTheServerItselfAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(Right));
        using ReadingJudge judge = this.Judge(server.BaseUrl);

        // Act
        IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(Sentence, s_words, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Uri(ClosedProxy), HttpClient.DefaultProxy.GetProxy(server.BaseUrl));
        Assert.Equal(s_words, judged);
    }

    /// <summary>The configured model is looked for by its exact name in the list of the server, with one request and no sentence.</summary>
    [Theory]
    [InlineData("fake-model", true)]
    [InlineData("Fake-Model", false)]
    [InlineData("other-model", false)]
    public async Task HasModel_ServerAnswers_ComparesTheNameAsync(string model, bool expected)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using ReadingJudge judge = new(server.BaseUrl, model, s_timeout, this._time);

        // Act
        bool found = await judge.HasModelAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, found);
        Assert.Null(Assert.Single(server.ModelListRequests).Authorization);
        Assert.Empty(server.Requests);
    }

    /// <summary>A server that is not there is an error, not a wrong model name.</summary>
    [Fact]
    public async Task HasModel_RefusedConnection_ThrowsAsync()
    {
        // Arrange
        using ReadingJudge judge = this.Judge(FakeSpeechServer.ClosedPortUrl());

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => judge.HasModelAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A server that takes the connection and does not answer in time is the same error.</summary>
    [Fact]
    public async Task HasModel_NoAnswerInTime_ThrowsAsync()
    {
        // Arrange
        using TcpListener silent = new(IPAddress.Loopback, 0);
        silent.Start();
        using ReadingJudge judge = this.Judge(UrlOf(silent));

        // Act
        Task<bool> asking = judge.HasModelAsync(TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(s_timeout);

        // Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => asking);
    }

    /// <summary>A server that answers with something else than a list of models is the same error.</summary>
    [Fact]
    public async Task HasModel_AnswerIsNoList_ThrowsAsync()
    {
        // Arrange
        using TcpListener other = new(IPAddress.Loopback, 0);
        other.Start();
        using ReadingJudge judge = this.Judge(UrlOf(other));

        // Act
        Task<bool> asking = judge.HasModelAsync(TestContext.Current.CancellationToken);
        using TcpClient connection = await other.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        using StreamReader request = new(connection.GetStream());
        while (await request.ReadLineAsync(TestContext.Current.CancellationToken) is { Length: > 0 })
        {
            // The answer is sent after the whole request.
        }

        await connection.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 6\r\n\r\n<html>"u8.ToArray(), TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => asking);
    }

    /// <summary>An interrupt of the question for the models is a cancellation, not a server that is not there.</summary>
    [Fact]
    public async Task HasModel_Interrupted_IsCancelledAsync()
    {
        // Arrange
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using TcpListener silent = new(IPAddress.Loopback, 0);
        silent.Start();
        using ReadingJudge judge = this.Judge(UrlOf(silent));
        Task<bool> asking = judge.HasModelAsync(interrupt.Token);

        // Act
        await interrupt.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
    }

    private static Uri UrlOf(TcpListener listener) => new($"http://{listener.LocalEndpoint}/");

    /// <summary>An answer for the two listed words with a verdict for the second one.</summary>
    private static string Verdict(string verdict, string named) =>
        $$"""{"words":[{"word":"明日","reading":"あした","verdict":"right","expected":""},{"word":"家","reading":"いえ","verdict":"{{verdict}}","expected":"{{named}}"}],"sentence":"wrong"}""";

    private ReadingJudge Judge(Uri baseUrl) => new(baseUrl, FakeModelServer.ModelName, s_timeout, this._time);
}
