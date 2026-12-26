// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry.Logs;

namespace LabRadio.Tests.Questions;

/// <summary>
/// In these runs no text that a client sends as an answer, no unknown id, no token and no text of an exception comes out of the host again:
/// not in a log line, its attributes or its scopes, not on a span and not in a reply. Each test first shows that the texts that it searches
/// hold the lines, spans and replies of its calls.
/// </summary>
public sealed class QuestionLeakTests
{
    private const string Yes = "yes";
    private const string No = "no";
    private const string UnknownId = "marked-unknown-id-5e17";
    private const string UnknownIdInTheRightForm = "5e17c0de5e17c0de5e17c0de5e17c0de";
    private const string InvalidChoice = "marked-choice-92c4";
    private const int NumberArgument = 730915264;
    private const string WrongToken = "wrong-token-wrong-token-wrong-token-0";
    private const string QuestionFailed = "question_failed";
    private const string Failed = "failed (InvalidOperationException)";
    private const string SessionSpan = "workflow.session";

    /// <summary>An answered and an expired question, the errors of a client, the refusals of the trust checks and a start that throws.</summary>
    [Fact]
    public async Task Search_AnswersErrorsAndRefusals_FindsNoLeakAsync()
    {
        // Arrange
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = QuestionWorkflow.Build;
        using SearchedRun run = await SearchedRun.StartAsync(() => next());
        string answered = await run.AskAsync();
        string expired = await run.AskAsync();

        // Act
        string?[] inTime =
        [
            await run.AnswerAsync(UnknownId, Yes),
            await run.AnswerAsync(UnknownIdInTheRightForm, No),
            await run.AnswerAsync(NumberArgument, Yes),
            await run.AnswerAsync(answered, InvalidChoice),
            await run.AnswerAsync(answered, NumberArgument),
            await run.AnswerAsync(answered, new[] { InvalidChoice }),
            await run.AnswerAsync(answered, Yes),
            await run.AnswerAsync(answered, Yes),
            await run.AnswerAsync(answered, No),
            await run.AnswerAsync(answered, InvalidChoice),
            await run.ListAsync(),
        ];
        HttpStatusCode[] refused =
        [
            await run.PostAskAsync(credential: null),
            await run.PostAskAsync(WrongToken),
            await run.PostListAsync(credential: null),
            await run.PostListAsync(WrongToken),
            await run.PostAnswerAsync(expired, Yes, credential: null),
            await run.PostAnswerAsync(expired, Yes, WrongToken),
        ];
        run.Rig.Host.RemoteAddress = IPAddress.Parse("192.0.2.1");
        HttpStatusCode notLoopback = await run.PostAskAsync();
        run.Rig.Host.RemoteAddress = IPAddress.Loopback;
        next = () => throw new InvalidOperationException(QuestionTestWorkflows.FailureText);
        HttpStatusCode startThrows = await run.PostAskAsync();
        run.Rig.Time.Advance(QuestionRig.Lifetime);
        string? late = await run.AnswerAsync(expired, Yes);
        run.Rig.Time.Advance(QuestionRig.SweepInterval - QuestionRig.Lifetime);
        string[] ends = [await run.Rig.EndedAsync(answered), await run.Rig.EndedAsync(expired)];
        string? afterTheSweep = await run.AnswerAsync(expired, No);
        IReadOnlyList<Exposed> exposed = await run.StopAsync();

        // Assert
        Assert.Equal(
            [
                "unknown_question", "unknown_question", "unknown_question", "invalid_answer", "invalid_answer", "invalid_answer",
                "accepted", "accepted", "already_answered", "already_answered", null,
            ],
            inTime);
        Assert.All(refused, status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.InternalServerError), (notLoopback, startThrows));
        Assert.Equal(("expired", "expired"), (late, afterTheSweep));
        Assert.Equal(["answered", "expired"], ends);
        AssertHoldsLine(exposed, $"Question {answered} ended: answered");
        AssertHoldsLine(exposed, $"Question {expired} ended: expired");
        AssertHoldsLine(exposed, "MCP tool answer ended: unknown_question");
        AssertHoldsLine(exposed, "Question trigger failed (InvalidOperationException)");
        AssertHoldsEndSpan(exposed, answered);
        AssertHoldsEndSpan(exposed, expired);
        run.AssertNoLeak(exposed);
    }

    /// <summary>Questions whose session fails while they are open, after the answer and at the answer, a clock that throws, and one question too many.</summary>
    [Fact]
    public async Task Search_FailedQuestionsAndNoFreePlace_FindsNoLeakAsync()
    {
        // Arrange
        const int Places = 8;
        WorkflowHold hold = new();
        FailingClock clock = new();
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = () => QuestionTestWorkflows.FailsWhileRequestIsOpen(hold);
        using SearchedRun run = await SearchedRun.StartAsync(
            () => next(),
            services => services.AddSingleton(provider => ActivatorUtilities.CreateInstance<PendingQuestions>(provider, clock)));
        string failsOpen = await run.AskAsync();
        next = () => QuestionTestWorkflows.FailsAtTheEnd();
        string failsAfterTheAnswer = await run.AskAsync();
        next = QuestionTestWorkflows.TakesAnotherResponseType;
        string failsAtTheAnswer = await run.AskAsync();

        // Act
        clock.Fails = true;
        string?[] clockThrows = [await run.AnswerAsync(failsOpen, Yes), await run.ListAsync()];
        clock.Fails = false;
        hold.Release();
        string openEnd = await run.Rig.EndedAsync(failsOpen);
        string? accepted = await run.AnswerAsync(failsAfterTheAnswer, No);
        string answeredEnd = await run.Rig.EndedAsync(failsAfterTheAnswer);
        string?[] failed =
        [
            await run.AnswerAsync(failsOpen, Yes),
            await run.AnswerAsync(failsAfterTheAnswer, No),
            await run.AnswerAsync(failsAtTheAnswer, Yes),
            await run.AnswerAsync(failsAtTheAnswer, InvalidChoice),
        ];
        await run.Rig.EndedAsync(failsAtTheAnswer);
        next = QuestionWorkflow.Build;
        for (int i = 0; i < Places; i++)
        {
            await run.AskAsync();
        }

        HttpStatusCode oneTooMany = await run.PostAskAsync();
        IReadOnlyList<Exposed> exposed = await run.StopAsync();

        // Assert
        Assert.Equal(["internal_error", "internal_error"], clockThrows);
        Assert.Equal((Failed, "accepted", Failed), (openEnd, accepted, answeredEnd));
        Assert.Equal([QuestionFailed, QuestionFailed, QuestionFailed, QuestionFailed], failed);
        Assert.Equal(HttpStatusCode.Conflict, oneTooMany);
        AssertHoldsLine(exposed, $"Question {failsOpen} ended: {Failed}");
        AssertHoldsLine(exposed, $"Question {failsAfterTheAnswer} ended: {Failed}");
        AssertHoldsLine(exposed, $"Question {failsAtTheAnswer} ended: {Failed}");
        AssertHoldsLine(exposed, "MCP tool answer failed (TimeoutException).");
        AssertHoldsLine(exposed, "MCP tool answer ended: question_failed");
        AssertHoldsSessionSpans(exposed, 3 + Places);
        run.AssertNoLeak(exposed);
    }

    /// <summary>A session that fails before its question is open.</summary>
    [Fact]
    public async Task Search_SessionFailsBeforeItsRequest_FindsNoLeakAsync()
    {
        // Arrange
        using SearchedRun run = await SearchedRun.StartAsync(() => QuestionTestWorkflows.FailsBeforeRequest());

        // Act
        HttpStatusCode status = await run.PostAskAsync();
        IReadOnlyList<Exposed> exposed = await run.StopAsync();

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Contains(exposed, e => e.Text.EndsWith(" failed before its request (InvalidOperationException)", StringComparison.Ordinal));
        AssertHoldsSessionSpans(exposed, 1);
        run.AssertNoLeak(exposed);
    }

    /// <summary>The ids of an answered and of an open question from before a restart, sent to the host that starts after it.</summary>
    [Fact]
    public async Task Search_IdsFromBeforeARestart_FindsNoLeakAsync()
    {
        // Arrange
        string answeredBefore;
        string openBefore;
        using (QuestionRig stopped = await QuestionRig.StartAsync())
        {
            answeredBefore = await stopped.CloseAsync();
            openBefore = await stopped.AskAsync();
        }

        using SearchedRun run = await SearchedRun.StartAsync(QuestionWorkflow.Build);
        await run.AskAsync();

        // Act
        string?[] outcomes = [await run.AnswerAsync(answeredBefore, Yes), await run.AnswerAsync(openBefore, Yes)];
        IReadOnlyList<Exposed> exposed = await run.StopAsync();

        // Assert
        Assert.Equal(["unknown_question", "unknown_question"], outcomes);
        AssertHoldsLine(exposed, "MCP tool answer ended: unknown_question");
        run.AssertNoLeak(exposed);
        Assert.DoesNotContain(exposed, e => e.Text.Contains(answeredBefore, StringComparison.Ordinal) || e.Text.Contains(openBefore, StringComparison.Ordinal));
    }

    private static void AssertHoldsLine(IReadOnlyList<Exposed> exposed, string line) => Assert.Contains(new Exposed(Exposed.LogLine, line), exposed);

    /// <summary>Checks that the span of the end executor of a question is among the texts.</summary>
    private static void AssertHoldsEndSpan(IReadOnlyList<Exposed> exposed, string questionId) => Assert.Contains(
        exposed,
        e => e.Place == Exposed.Span
            && e.Text.StartsWith("executor.process question-end", StringComparison.Ordinal)
            && e.Text.Contains("question_id=" + questionId, StringComparison.Ordinal));

    /// <summary>Checks that the span of each session is among the texts.</summary>
    private static void AssertHoldsSessionSpans(IReadOnlyList<Exposed> exposed, int count) =>
        Assert.Equal(count, exposed.Count(e => e.Place == Exposed.Span && e.Text.StartsWith(SessionSpan, StringComparison.Ordinal)));

    /// <summary>One text that leaves the host.</summary>
    /// <param name="Place">Where it was found.</param>
    /// <param name="Text">The text.</param>
    private sealed record Exposed(string Place, string Text)
    {
        public const string LogLine = "log line";
        public const string LogRecord = "attributes, scopes and exception of a log line";
        public const string Span = "span";
        public const string Reply = "reply";
        public const string ListReply = "reply of pending_questions";
    }

    /// <summary>
    /// A host whose requests all carry one trace id, which tells their spans from those of the tests that run at the same time. It keeps
    /// each reply, each exported log line with its scopes and each span.
    /// </summary>
    private sealed class SearchedRun : IDisposable
    {
        private const string AspNetCoreSource = "Microsoft.AspNetCore";
        private const string AskRoute = "/control/ask";
        private const string McpRoute = "/mcp";
        private const string ListTool = "pending_questions";

        /// <summary>The tokens and keys, the unknown ids, the texts that are no choice and the text of each exception.</summary>
        private static readonly string[] s_marked =
        [
            HostTestConfig.ControlToken, DirectorTestHost.LanPageToken, HostTestConfig.OtlpHeaders, WrongToken,
            UnknownId, UnknownIdInTheRightForm, InvalidChoice, $"{NumberArgument}", QuestionTestWorkflows.FailureText,
        ];

        /// <summary>A choice as a word of its own: <c>no</c> is also a part of other words and of names such as <c>no-store</c>.</summary>
        private static readonly Regex s_choice = new(@"(?<![\w-])(?:yes|no|not_sure)(?![\w-])", RegexOptions.CultureInvariant);

        private readonly ActivityTraceId _trace = ActivityTraceId.CreateRandom();
        private readonly List<Exposed> _replies = [];
        private readonly List<LogRecord> _logs;
        private readonly McpTestClient _client;

        private SearchedRun(QuestionRig rig, McpTestClient client, List<LogRecord> logs)
        {
            this.Rig = rig;
            this._client = client;
            this._logs = logs;
        }

        public QuestionRig Rig { get; }

        /// <summary>Starts the host. It writes the log lines of its own code at every level, and exports each line that it writes.</summary>
        public static async Task<SearchedRun> StartAsync(Func<Microsoft.Agents.AI.Workflows.Workflow> workflow, Action<IServiceCollection>? services = null)
        {
            List<LogRecord> logs = [];
            QuestionRig rig = await QuestionRig.StartAsync(workflow, builder =>
            {
                builder.Logging.AddFilter("LabRadio", LogLevel.Trace);
                builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(logs));
                services?.Invoke(builder.Services);
            }).ConfigureAwait(false);
            return new SearchedRun(rig, await McpTestClient.ConnectAsync(rig.Host).ConfigureAwait(false), logs);
        }

        public void Dispose()
        {
            this._client.Dispose();
            this.Rig.Dispose();
        }

        /// <summary>Asks a question over the route and gives its id.</summary>
        public async Task<string> AskAsync()
        {
            (HttpStatusCode status, string body) = await this.SendAsync(AskRoute, content: null, HostTestConfig.ControlToken, Exposed.Reply).ConfigureAwait(false);
            Assert.Equal(HttpStatusCode.Accepted, status);
            using JsonDocument reply = JsonDocument.Parse(body);
            return reply.RootElement.GetProperty("question_id").GetString()!;
        }

        public async Task<HttpStatusCode> PostAskAsync(string? credential = HostTestConfig.ControlToken) =>
            (await this.SendAsync(AskRoute, content: null, credential, Exposed.Reply).ConfigureAwait(false)).Status;

        /// <summary>Calls the <c>answer</c> tool with arguments of any JSON type and gives the outcome or the error code.</summary>
        public async Task<string?> AnswerAsync(object questionId, object choice) =>
            CodeOf((await this.CallAnswerAsync(questionId, choice, HostTestConfig.ControlToken).ConfigureAwait(false)).Body);

        public async Task<HttpStatusCode> PostAnswerAsync(object questionId, object choice, string? credential) =>
            (await this.CallAnswerAsync(questionId, choice, credential).ConfigureAwait(false)).Status;

        /// <summary>Calls the <c>pending_questions</c> tool and gives the error code, or null for a list.</summary>
        public async Task<string?> ListAsync() =>
            CodeOf((await this.CallAsync(ListTool, new { }, HostTestConfig.ControlToken).ConfigureAwait(false)).Body);

        public async Task<HttpStatusCode> PostListAsync(string? credential) =>
            (await this.CallAsync(ListTool, new { }, credential).ConfigureAwait(false)).Status;

        /// <summary>
        /// Waits until the span of each request has ended, stops the host and gives every text that has left it. The path of the asking
        /// request, which the web server puts in a scope, shows that the scopes are among them; a line of the host's own code is there too.
        /// </summary>
        public async Task<IReadOnlyList<Exposed>> StopAsync()
        {
            await Eventually.HoldsAsync(() => this.Spans().Count(s => s.Source.Name == AspNetCoreSource) == this._replies.Count).ConfigureAwait(false);
            await this.Rig.Host.StopAsync().ConfigureAwait(false);
            Assert.Contains(this._logs, record => LogScopes.AttributesOf(record).Any(a => a.Key == "RequestPath" && $"{a.Value}" == AskRoute));
            Assert.Contains(this._logs, record => record.CategoryName?.StartsWith("LabRadio", StringComparison.Ordinal) == true);
            return
            [
                .. this._replies,
                .. this.Rig.Host.Logs.Messages.Select(line => new Exposed(Exposed.LogLine, line)),
                .. this._logs.Select(record => new Exposed(Exposed.LogRecord, Describe(record))),
                .. this.Spans().Select(s => new Exposed(Exposed.Span, SpanRecorder.Describe(s))),
            ];
        }

        /// <summary>
        /// Fails when a text holds a marked text or a choice, or a reply a value of the configuration. The list of the open questions shows
        /// the choices to the client on purpose.
        /// </summary>
        public void AssertNoLeak(IReadOnlyList<Exposed> exposed)
        {
            Exposed[] leaks =
            [
                .. exposed.Where(e =>
                    s_marked.Any(marked => e.Text.Contains(marked, StringComparison.OrdinalIgnoreCase))
                    || (e.Place != Exposed.ListReply && s_choice.IsMatch(e.Text))),
            ];
            Assert.Empty(leaks);
            Assert.All(this._replies, reply => this._client.AssertNoLeak(reply.Text));
        }

        /// <summary>The attributes, the scopes and the exception of a log line.</summary>
        private static string Describe(LogRecord record) => string.Join(
            '\n',
            [
                .. (record.Attributes ?? []).Concat(LogScopes.AttributesOf(record)).Select(a => $"{a.Key}={a.Value}"),
                $"{record.Exception}",
            ]);

        /// <summary>The error code or the outcome in the reply of a tool; null when it has neither.</summary>
        private static string? CodeOf(string body)
        {
            using JsonDocument reply = JsonDocument.Parse(body[body.IndexOf('{', StringComparison.Ordinal)..]);
            JsonElement content = reply.RootElement.GetProperty("result").GetProperty("structuredContent");
            return content.TryGetProperty("error", out JsonElement code) || content.TryGetProperty("outcome", out code) ? code.GetString() : null;
        }

        private Task<(HttpStatusCode Status, string Body)> CallAnswerAsync(object questionId, object choice, string? credential) =>
            this.CallAsync("answer", new { question_id = questionId, choice }, credential);

        private Task<(HttpStatusCode Status, string Body)> CallAsync(string tool, object arguments, string? credential)
        {
            string call = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } });
            StringContent content = new(call, Encoding.UTF8, "application/json");
            return this.SendAsync(McpRoute, content, credential, tool == ListTool ? Exposed.ListReply : Exposed.Reply);
        }

        /// <summary>Sends one POST in the trace of the run and keeps the reply with its headers.</summary>
        private async Task<(HttpStatusCode Status, string Body)> SendAsync(string route, HttpContent? content, string? credential, string place)
        {
            using HttpRequestMessage request = new(HttpMethod.Post, route) { Content = content };
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            request.Headers.Add("traceparent", $"00-{this._trace}-{ActivitySpanId.CreateRandom()}-01");
            if (credential is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
            }

            using HttpResponseMessage response = await this.Rig.Host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);

            // The value that the MCP library gives this header is one of the choices.
            response.Headers.Remove("X-Accel-Buffering");
            this._replies.Add(new Exposed(place, $"{response}\n{body}"));
            return (response.StatusCode, body);
        }

        private Activity[] Spans() => [.. this.Rig.Spans.Ended.Where(s => s.TraceId == this._trace)];
    }
}
