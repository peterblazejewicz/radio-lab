// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Configuration;
using Microsoft.Agents.AI;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.WriterHost;

/// <summary>
/// Tests for the telemetry of the writer host: one trace from the A2A server to the model request, and no text and no secret in it, also
/// when the environment asks for the text. The library reads that variable once per process, so that check runs in a process of its own.
/// </summary>
public sealed class WriterTraceTests : IDisposable
{
    private const string CaptureVariable = "OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT";
    private const string AspNetCoreSource = "Microsoft.AspNetCore";
    private const string HttpClientSource = "System.Net.Http";
    private const string CorpusFile = "writer.jsonl";
    private const string KeyField = "idempotency_key";
    private const string Key = "k1";
    private const string Title = "Title-marker opens a hall";
    private const string Reply = "Reply-marker of the model.";
    private const string Reasoning = "Reasoning-marker of the model.";
    private const string ErrorMarker = "error-body-marker";
    private const string ErrorAddress = "model-host-marker.example";
    private const string PromptPart = "radio news bulletin";
    private const string ControlToken = "unit-test-control-token-0123456789-abcdef";
    private const string ModelApiKey = "unit-test-writer-api-key-0123456789";
    private const string OtlpKey = "x-otlp-api-key=test-key";

    /// <summary>An error body that repeats what the model server knows: its address, the key, the title and the prompt.</summary>
    private const string ErrorBody = $"{ErrorMarker} http://{ErrorAddress}:9/v1 {ModelApiKey} {ControlToken} {Title} {PromptPart}";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-trace-").FullName;
    private readonly SpanRecorder _spans = new();

    /// <inheritdoc/>
    public void Dispose()
    {
        this._spans.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>The request that reaches the model server is the end of one chain of spans that starts at the request to the writer host.</summary>
    [Fact]
    public async Task Write_OneCall_GivesOneTraceFromTheServerToTheModelRequestAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl);

        // Act
        (WriteEnvelope reply, ActivityContext caller) = await WriteAsync(host);
        Activity[] spans = await this.WaitForSpansAsync(caller, modelAnswers: true);

        // Assert
        Assert.NotNull(reply.Result);
        List<string> chain = [];
        for (Activity? span = ModelServerSpan(spans, caller); span is not null; span = spans.SingleOrDefault(s => s.SpanId == span.ParentSpanId))
        {
            chain.Insert(0, $"{span.Source.Name}: {span.DisplayName.Split('(')[0]}");
        }

        Assert.Equal(
            [
                "Microsoft.AspNetCore: Microsoft.AspNetCore.Hosting.HttpRequestIn",
                "A2A.AspNetCore: REST.SendMessage",
                "A2A: A2AServer.SendMessage",
                "Experimental.Microsoft.Agents.AI: invoke_agent labradio.writer",
                "Experimental.Microsoft.Agents.AI: invoke_agent labradio.writer.model",
                "Experimental.Microsoft.Agents.AI: chat test-model.gguf",
                "System.Net.Http: POST",
                "Microsoft.AspNetCore: Microsoft.AspNetCore.Hosting.HttpRequestIn",
            ],
            chain);
    }

    /// <summary>
    /// The span of the writer agent and every log line of the call carry the key of the request, by which they are joined with the log
    /// line of the director. The corpus is locked, so the classes below the agent write their log lines too.
    /// </summary>
    [Fact]
    public async Task Write_OneCall_CarriesTheKeyOnTheAgentSpanAndEveryLogLineAsync()
    {
        // Arrange
        string folder = Directory.CreateDirectory(Path.Combine(this._stateRoot, "replay")).FullName;
        using FileStream locked = new(Path.Combine(folder, CorpusFile), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        List<LogRecord> logs = [];
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, logs: logs);

        // Act
        (_, ActivityContext caller) = await WriteAsync(host, allowRecorded: true);
        Activity[] spans = await this.WaitForSpansAsync(caller, modelAnswers: true);

        // Assert
        Assert.Equal(Key, AgentSpan(spans).GetTagItem(KeyField));
        LogRecord[] lines = [.. logs.Where(l => l.TraceId == caller.TraceId && l.CategoryName!.StartsWith("LabRadio.Writer.Host.", StringComparison.Ordinal))];
        Assert.Equal(["ReplayCorpus", "RecordingChatClient", "WriterService"], lines.Select(l => l.CategoryName!.Split('.')[^1]));
        Assert.All(lines, l => Assert.Contains(new KeyValuePair<string, object?>(KeyField, Key), LogScopes.AttributesOf(l)));
    }

    /// <summary>A refused request carries its key in both places too; one whose key is not valid has none in either.</summary>
    /// <param name="key">The key of the request.</param>
    /// <param name="title">The title of the request.</param>
    /// <param name="carried">The key on the span and the log line, or null.</param>
    [Theory]
    [InlineData(Key, " ", Key)]
    [InlineData("a b", Title, null)]
    public async Task Write_RefusedRequest_CarriesOnlyAValidKeyAsync(string key, string title, string? carried)
    {
        // Arrange
        List<LogRecord> logs = [];
        using WriterTestHost host = await this.StartAsync(FakeSpeechServer.ClosedPortUrl(), logs: logs);

        // Act
        (WriteEnvelope reply, ActivityContext caller) = await WriteAsync(host, title: title, key: key);
        Activity[] spans = await this.WaitForSpansAsync(caller, modelAnswers: false);

        // Assert
        Assert.NotNull(reply.Error);
        Assert.Equal(carried, AgentSpan(spans).GetTagItem(KeyField));
        LogRecord line = Assert.Single(logs, l => l.TraceId == caller.TraceId);
        Assert.Equal(carried, LogScopes.AttributesOf(line).SingleOrDefault(a => a.Key == KeyField).Value);
    }

    /// <summary>An answered call and each fault of the model server leave no text and no secret in a span, a log line, an error or the card.</summary>
    [Fact]
    public async Task Write_AnswersAndFaults_LeaveNoTextAndNoSecretAsync()
    {
        // Arrange & Act
        CallRecord record = await this.CallWithEachFaultAsync();

        // Assert
        AssertNothingLeaks(record);
    }

    /// <summary>In the role <c>translator</c> the chat span names the model file, and an answer, an error body and a broken connection leave no text and no secret in a span, a log line or an error.</summary>
    [Fact]
    public async Task Translate_AnswersAndFaults_LeaveNoTextAndNoSecretAsync()
    {
        // Arrange
        const string JapaneseTitle = "新しい橋";
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(Reply), ModelStep.Raw(500, ErrorBody), ModelStep.Raw(200, ErrorBody), ModelStep.Abort);
        Dictionary<string, string?> values = WriterTestHost.ValidConfig(this._stateRoot, server.BaseUrl);
        WriterTestHost.UseTranslatorRole(values);
        using WriterTestHost host = await this.StartAsync(values);
        List<Activity> spans = [];
        List<WriteEnvelope> replies = [];

        // Act
        for (int call = 0; call < 4; call++)
        {
            (WriteEnvelope reply, ActivityContext caller) = await WriteAsync(host, title: JapaneseTitle, op: WriteEnvelope.TranslateOp);
            replies.Add(reply);
            spans.AddRange(await this.WaitForSpansAsync(caller, modelAnswers: true));
        }

        // Assert
        Assert.Equal(
            [null, WriteErrorCode.ModelError, WriteErrorCode.ModelError, WriteErrorCode.ModelUnreachable],
            replies.Select(r => r.Error?.Code));
        Assert.Equal(4, spans.Count(s => s.DisplayName == "chat test-translator.gguf"));
        string[] exposed = [.. spans.Select(SpanRecorder.Describe), .. replies.Skip(1).Select(WriteEnvelopeCodec.Serialize), .. host.Logs.Messages];
        Assert.All(exposed, text => Assert.All([JapaneseTitle, Reply, ErrorMarker, ErrorAddress, ControlToken, ModelApiKey], secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal)));
    }

    /// <summary>A corpus that cannot be read leaves its path in no span, log line or reply, whether the model server answers or nothing does.</summary>
    /// <param name="mode">The mode of the writer host.</param>
    [Theory]
    [InlineData(ModelSettings.LiveMode)]
    [InlineData(ModelSettings.ReplayMode)]
    public async Task Write_CorpusNotReadable_LeavesNoPathAsync(string mode)
    {
        // Arrange
        string folder = Directory.CreateDirectory(Path.Combine(this._stateRoot, "replay")).FullName;
        using FileStream locked = new(Path.Combine(folder, CorpusFile), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl, mode);

        // Act
        (WriteEnvelope reply, ActivityContext caller) = await WriteAsync(host, allowRecorded: true);
        Activity[] spans = await this.WaitForSpansAsync(caller, modelAnswers: reply.Result is not null);

        // Assert
        Assert.Equal(mode == ModelSettings.LiveMode ? null : WriteErrorCode.ReplayMiss, reply.Error?.Code);
        Assert.Contains(spans, s => s.DisplayName.StartsWith("chat", StringComparison.Ordinal));
        string[] exposed = [.. spans.Select(SpanRecorder.Describe), WriteEnvelopeCodec.Serialize(reply), .. host.Logs.Messages];
        Assert.All(exposed, text => Assert.DoesNotContain(CorpusFile, text, StringComparison.Ordinal));
        Assert.All(exposed, text => Assert.DoesNotContain(Path.GetFileName(this._stateRoot), text, StringComparison.Ordinal));
    }

    /// <summary>This test program, started again with the capture variable set and the explicit test only, passes that one test.</summary>
    [Fact]
    public async Task Write_ProcessWithCaptureVariable_LeavesNoTextAndNoSecretAsync()
    {
        // Arrange & Act
        (int exitCode, string output) = await ChildTestProcess.RunAsync(
            typeof(WriterTraceTests),
            nameof(this.Write_EnvironmentAsksForText_LeavesNoTextAndNoSecretAsync),
            CaptureVariable,
            "true");

        // Assert
        Assert.True(exitCode == 0, output);
        Assert.Contains("Total: 1, Errors: 0, Failed: 0, Skipped: 0", output);
    }

    /// <summary>With the variable set to <c>true</c>, under which an agent captures text by default, the writer host still leaves none.</summary>
    [Fact(Explicit = true)]
    public async Task Write_EnvironmentAsksForText_LeavesNoTextAndNoSecretAsync()
    {
        // Arrange
        using WriterTestHost host = await this.StartAsync(FakeSpeechServer.ClosedPortUrl());
        using OpenTelemetryAgent unguarded = new(host.Services.GetRequiredKeyedService<AIAgent>(WriteEnvelope.AgentName));

        // Act
        CallRecord record = await this.CallWithEachFaultAsync();

        // Assert
        Assert.True(unguarded.EnableSensitiveData);
        AssertNothingLeaks(record);
    }

    /// <summary>Sends one call with a trace context of its own, so that the spans of a call are found by its trace.</summary>
    private static async Task<(WriteEnvelope Reply, ActivityContext Caller)> WriteAsync(WriterTestHost host, bool allowRecorded = false, string title = Title, string key = Key, string op = WriteEnvelope.WriteOp)
    {
        ActivityContext caller = new(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        using HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{caller.TraceId}-{caller.SpanId}-01");
        WriteEnvelope reply = await WriterTestHost.WriteAsync(client, WriteEnvelope.Request(op, key, title, allowRecorded), TestContext.Current.CancellationToken).ConfigureAwait(false);
        return (reply, caller);
    }

    /// <summary>The span of the agent that the writer host serves.</summary>
    private static Activity AgentSpan(Activity[] spans) =>
        spans.Single(s => s.DisplayName.Split('(')[0] == "invoke_agent labradio.writer");

    /// <summary>The span of the fake model server, which runs in this process and joins the trace by the header that it gets.</summary>
    private static Activity? ModelServerSpan(Activity[] spans, ActivityContext caller) =>
        spans.SingleOrDefault(s => s.Source.Name == AspNetCoreSource && s.ParentSpanId != caller.SpanId);

    /// <summary>Checks that the calls ended as scripted and that nothing which leaves the host holds a text or a secret.</summary>
    private static void AssertNothingLeaks(CallRecord record)
    {
        Assert.Equal(
            [null, WriteErrorCode.Reasoning, WriteErrorCode.ModelError, WriteErrorCode.ModelError, WriteErrorCode.ModelUnreachable, WriteErrorCode.ModelUnreachable],
            record.Replies.Select(r => r.Error?.Code));

        // Each call has the spans of the served agent, of the agent over the model and of its chat call, so the checks below see them.
        Assert.Equal(3 * 6, record.Spans.Count(s => s.Source.Name == "Experimental.Microsoft.Agents.AI"));
        string[] planted = [Title, Reply, Reasoning, ErrorMarker, ErrorAddress, PromptPart, ControlToken, ModelApiKey, OtlpKey];
        string[] exposed = [.. record.Spans.Select(SpanRecorder.Describe), .. record.Replies.Skip(1).Select(WriteEnvelopeCodec.Serialize), .. record.Texts];
        Assert.All(exposed, text => Assert.All(planted, secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal)));

        // The span of the HTTP request has the address of the model server in its tags by design, so its error text may name it too. The
        // status and the events of every other span hold only the fixed message of the fault.
        Assert.All(
            record.Spans.Where(s => s.Source.Name != HttpClientSource).SelectMany(s => s.Events.Select(SpanRecorder.DescribeEvent).Append(s.StatusDescription ?? string.Empty)),
            text => Assert.DoesNotContain("127.0.0.1", text, StringComparison.Ordinal));
    }

    /// <summary>
    /// One call each for an answer, a reply with reasoning, two error bodies with planted text, a broken and a refused connection; then
    /// the card and the health route.
    /// </summary>
    private async Task<CallRecord> CallWithEachFaultAsync()
    {
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        server.Script(
            ModelStep.Reply(Reply),
            ModelStep.Reply(Reply, Reasoning),
            ModelStep.Raw(500, ErrorBody),
            ModelStep.Raw(200, ErrorBody),
            ModelStep.Abort);
        using WriterTestHost host = await this.StartAsync(server.BaseUrl).ConfigureAwait(false);
        using WriterTestHost down = await this.StartAsync(FakeSpeechServer.ClosedPortUrl()).ConfigureAwait(false);
        List<Activity> spans = [];
        List<WriteEnvelope> replies = [];
        for (int call = 0; call < 6; call++)
        {
            bool isDown = call == 5;
            (WriteEnvelope reply, ActivityContext caller) = await WriteAsync(isDown ? down : host).ConfigureAwait(false);
            replies.Add(reply);
            spans.AddRange(await this.WaitForSpansAsync(caller, modelAnswers: !isDown).ConfigureAwait(false));
        }

        using HttpClient client = host.CreateClient();
        string card = await client.GetStringAsync(new Uri("/writer/.well-known/agent-card.json", UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(false);
        string health = await client.GetStringAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(false);
        return new CallRecord(replies, spans, [.. host.Logs.Messages, .. down.Logs.Messages, card, health]);
    }

    private Task<WriterTestHost> StartAsync(Uri modelBaseUrl, string mode = ModelSettings.LiveMode, List<LogRecord>? logs = null) =>
        this.StartAsync(new Dictionary<string, string?>(WriterTestHost.ValidConfig(this._stateRoot, modelBaseUrl)) { [ModelSettings.ModeKey] = mode }, logs);

    private Task<WriterTestHost> StartAsync(Dictionary<string, string?> values, List<LogRecord>? logs = null) => WriterTestHost.StartAsync(
        values,
        configure: builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(this._spans));
            if (logs is not null)
            {
                // The test host sends no log line to telemetry; this test needs those of the writer host.
                builder.Logging.AddFilter<OpenTelemetryLoggerProvider>("LabRadio.Writer.Host", LogLevel.Information);
                builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(logs));
            }
        });

    /// <summary>Waits until the outermost span of the writer host and, when it answers, the span of the model server have ended.</summary>
    private async Task<Activity[]> WaitForSpansAsync(ActivityContext caller, bool modelAnswers)
    {
        Activity[] spans = [];
        await Eventually.HoldsAsync(() =>
        {
            spans = [.. this._spans.Ended.Where(s => s.TraceId == caller.TraceId).Distinct()];
            return spans.Any(s => s.ParentSpanId == caller.SpanId) && (!modelAnswers || ModelServerSpan(spans, caller) is not null);
        }).ConfigureAwait(false);
        return spans;
    }

    /// <summary>What the calls gave: the replies, the spans, and the log lines with the card and the health body.</summary>
    private sealed record CallRecord(IReadOnlyList<WriteEnvelope> Replies, IReadOnlyList<Activity> Spans, IReadOnlyList<string> Texts);
}
