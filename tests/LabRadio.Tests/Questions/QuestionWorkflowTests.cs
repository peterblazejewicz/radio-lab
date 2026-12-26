// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for the workflow of a question: the stub question, its one request, the answer as its output and its spans; and for the test
/// workflows that wait, fail or end at another point, with the behaviour of a session that the host relies on.
/// </summary>
public sealed class QuestionWorkflowTests
{
    private const string PortId = "question";
    private const string EndId = "question-end";
    private const string QuestionIdTag = "question_id";
    private const string WorkflowsSourceName = "Microsoft.Agents.AI.Workflows";

    private static readonly Answer s_yes = new("yes", Expired: false);

    /// <summary>The stub question has its fixed text, a closed list of three choices and the last one as its default.</summary>
    [Fact]
    public void Stub_TextChoicesAndDefault_AreFixed()
    {
        // Arrange & Act
        Question stub = Question.Stub;

        // Assert
        Assert.Equal("Is the room speaker loud enough?", stub.Text);
        Assert.Equal(["yes", "no", "not_sure"], stub.Choices);
        Assert.Equal("not_sure", stub.Default);
    }

    /// <summary>The workflow holds a port and the end executor, and nothing else: no agent.</summary>
    [Fact]
    public void Build_Graph_HoldsOnlyThePortAndTheEndExecutor()
    {
        // Arrange & Act
        Microsoft.Agents.AI.Workflows.Workflow workflow = QuestionWorkflow.Build();

        // Assert
        Assert.Equal(PortId, workflow.StartExecutorId);
        Assert.Equal(PortId, Assert.Single(workflow.ReflectPorts()).Key);
        Dictionary<string, ExecutorBinding> executors = workflow.ReflectExecutors();
        Assert.Equal([PortId, EndId], executors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(typeof(QuestionEndExecutor), executors[EndId].ExecutorType);
    }

    /// <summary>A session makes one request with the question, yields the given answer as its only output and writes no checkpoint.</summary>
    [Fact]
    public async Task Run_RequestAnswered_YieldsOnlyTheGivenAnswerAsync()
    {
        // Arrange
        StreamingRun run = await StartAsync(QuestionWorkflow.Build());
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        ExternalRequest request = await RequestAsync(run);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        List<WorkflowEvent> rest = await WatchAsync(run);

        // Assert
        Assert.True(request.TryGetDataAs(out Question? asked));
        Assert.Same(Question.Stub, asked);
        Assert.DoesNotContain(rest, e => e is RequestInfoEvent or ExecutorFailedEvent or WorkflowErrorEvent);
        Assert.Equal(s_yes, Assert.Single(rest.OfType<WorkflowOutputEvent>()).Data);
        Assert.False(run.IsCheckpointingEnabled);
        Assert.Empty(run.Checkpoints);
    }

    /// <summary>
    /// In the trace of a session only the span of the end executor holds the id of the request, as <c>question_id</c>, and no span holds
    /// the choice. The session span ends when the session is disposed, not at the output.
    /// </summary>
    [Fact]
    public async Task Run_RequestAnswered_TagsTheEndSpanAndNoSpanHoldsTheChoiceAsync()
    {
        // Arrange
        const string Choice = "marked-choice-41c7";
        const string SessionSpan = "workflow.session";
        SpanRecorder spans = new();
        using TracerProvider provider = Sdk.CreateTracerProviderBuilder().AddSource(WorkflowsSourceName).AddProcessor(spans).Build();
        StreamingRun run = await StartAsync(QuestionWorkflow.Build());
        ExternalRequest request;
        ActivityTraceId trace;
        bool endedAtOutput;
        await using (run.ConfigureAwait(true))
        {
            // Act
            request = await RequestAsync(run);
            await run.SendResponseAsync(request.CreateResponse(new Answer(Choice, Expired: false)));
            await WatchAsync(run);
            trace = Assert.Single(spans.Ended, s => s.GetTagItem(QuestionIdTag) as string == request.RequestId).TraceId;
            endedAtOutput = spans.Ended.Any(s => s.TraceId == trace && s.DisplayName == SessionSpan);
        }

        // Assert
        Activity[] ended = [.. spans.Ended.Where(s => s.TraceId == trace)];
        Assert.False(endedAtOutput);
        Assert.Single(ended, s => s.DisplayName == SessionSpan);
        Assert.Equal("executor.process " + EndId, Assert.Single(ended, s => s.GetTagItem(QuestionIdTag) is not null).DisplayName);
        Assert.All(ended, s => Assert.DoesNotContain(Choice, SpanRecorder.Describe(s), StringComparison.Ordinal));
    }

    /// <summary>The host registers a builder of question workflows that gives a new one at each call, beside the builder of the programme workflow.</summary>
    [Fact]
    public async Task Services_BothWorkflowBuilders_GiveTheirOwnWorkflowAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(new Uri("http://127.0.0.1:18081/"), new FakeAudioPlayer());
        Func<Microsoft.Agents.AI.Workflows.Workflow> buildQuestion = host.Services.GetRequiredService<Func<Microsoft.Agents.AI.Workflows.Workflow>>();

        // Act
        Microsoft.Agents.AI.Workflows.Workflow first = buildQuestion();
        Microsoft.Agents.AI.Workflows.Workflow second = buildQuestion();
        Microsoft.Agents.AI.Workflows.Workflow programme = host.Services.GetRequiredService<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>()(false);

        // Assert
        Assert.NotSame(first, second);
        Assert.Equal("labradio.question", first.Name);
        Assert.Equal("labradio.programme", programme.Name);
    }

    /// <summary>A session whose first executor waits makes its request after the release, and can then be answered.</summary>
    [Fact]
    public async Task Run_WaitsBeforeRequest_RequestsAfterTheReleaseAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.WaitsBeforeRequest(hold));
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
        hold.Release();
        ExternalRequest request = await RequestAsync(run);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        List<WorkflowEvent> rest = await WatchAsync(run);

        // Assert
        Assert.Equal(s_yes, Assert.Single(rest.OfType<WorkflowOutputEvent>()).Data);
    }

    /// <summary>Disposal ends a session whose first executor waits, with no release.</summary>
    [Fact]
    public async Task Dispose_WaitsBeforeRequest_EndsTheSessionAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.WaitsBeforeRequest(hold));
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        await run.DisposeAsync().AsTask().WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(RunStatus.Ended, await run.GetStatusAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A session that fails before its request gives its failure and the end of the stream, and no request.</summary>
    [Fact]
    public async Task Run_FailsBeforeRequest_GivesTheFailureAndNoRequestAsync()
    {
        // Arrange
        StreamingRun run = await StartAsync(QuestionTestWorkflows.FailsBeforeRequest());
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        List<WorkflowEvent> events = await WatchAsync(run);

        // Assert
        AssertFailed(events);
        Assert.Empty(events.OfType<RequestInfoEvent>());
    }

    /// <summary>A session with nothing left to do ends its stream with no request, no output and no failure.</summary>
    [Fact]
    public async Task Run_EndsWithoutRequest_EndsTheStreamAsync()
    {
        // Arrange
        StreamingRun run = await StartAsync(QuestionTestWorkflows.EndsWithoutRequest());
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        List<WorkflowEvent> events = await WatchAsync(run);

        // Assert
        Assert.Single(events.OfType<ExecutorCompletedEvent>());
        Assert.DoesNotContain(events, e => e is RequestInfoEvent or WorkflowOutputEvent or ExecutorFailedEvent or WorkflowErrorEvent);
    }

    /// <summary>A session gives its request while another executor still runs; when that one fails, the stream ends with the request open.</summary>
    [Fact]
    public async Task Run_FailsWhileRequestIsOpen_GivesTheRequestThenTheFailureAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.FailsWhileRequestIsOpen(hold));
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        ExternalRequest request = await RequestAsync(run);
        hold.Release();
        List<WorkflowEvent> rest = await WatchAsync(run);

        // Assert
        Assert.True(request.IsDataOfType<Question>());
        AssertFailed(rest);
    }

    /// <summary>Disposal ends a session with an open request while another executor waits.</summary>
    [Fact]
    public async Task Dispose_FailsWhileRequestIsOpen_EndsTheSessionAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.FailsWhileRequestIsOpen(hold));
        await RequestAsync(run);
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        await run.DisposeAsync().AsTask().WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(RunStatus.Ended, await run.GetStatusAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A session whose end executor fails gives its failure and no output; a response that is sent afterwards does not throw.</summary>
    [Fact]
    public async Task Run_FailsAtTheEnd_GivesTheFailureAndTakesALaterResponseAsync()
    {
        // Arrange
        StreamingRun run = await StartAsync(QuestionTestWorkflows.FailsAtTheEnd());
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        ExternalRequest request = await RequestAsync(run);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        List<WorkflowEvent> rest = await WatchAsync(run);
        Exception? later = await Record.ExceptionAsync(async () => await run.SendResponseAsync(request.CreateResponse(s_yes)).ConfigureAwait(false));

        // Assert
        AssertFailed(rest);
        Assert.Null(later);
    }

    /// <summary>A response is only queued, so the send returns while the step before the output waits; the output comes after the release.</summary>
    [Fact]
    public async Task Run_WaitsBeforeOutput_YieldsTheAnswerAfterTheReleaseAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.WaitsBeforeOutput(hold));
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        ExternalRequest request = await RequestAsync(run);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
        hold.Release();
        List<WorkflowEvent> rest = await WatchAsync(run);

        // Assert
        Assert.Equal(s_yes, Assert.Single(rest.OfType<WorkflowOutputEvent>()).Data);
    }

    /// <summary>A second response to the request, sent before the output, reaches no executor: it ends the session with an error and no output.</summary>
    [Fact]
    public async Task Run_SecondResponseBeforeOutput_EndsWithAnErrorAndNoOutputAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.WaitsBeforeOutput(hold));
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        ExternalRequest request = await RequestAsync(run);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        hold.Release();
        List<WorkflowEvent> rest = await WatchAsync(run);

        // Assert
        Assert.Single(rest.OfType<WorkflowErrorEvent>());
        Assert.Empty(rest.OfType<ExecutorFailedEvent>());
        Assert.Empty(rest.OfType<WorkflowOutputEvent>());
    }

    /// <summary>Disposal ends an answered session whose step before the output waits.</summary>
    [Fact]
    public async Task Dispose_WaitsBeforeOutput_EndsTheSessionAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        StreamingRun run = await StartAsync(QuestionTestWorkflows.WaitsBeforeOutput(hold));
        ExternalRequest request = await RequestAsync(run);
        await run.SendResponseAsync(request.CreateResponse(s_yes));
        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        await run.DisposeAsync().AsTask().WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(RunStatus.Ended, await run.GetStatusAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A port of another response type refuses the answer with an exception, and the request stays open for a response of its type.</summary>
    [Fact]
    public async Task Run_TakesAnotherResponseType_RefusesTheAnswerAndStaysOpenAsync()
    {
        // Arrange
        StreamingRun run = await StartAsync(QuestionTestWorkflows.TakesAnotherResponseType());
        await using ConfiguredAsyncDisposable session = run.ConfigureAwait(true);

        // Act
        ExternalRequest request = await RequestAsync(run);
        Exception? refused = Record.Exception(() => request.CreateResponse(s_yes));
        await run.SendResponseAsync(request.CreateResponse("text"));
        List<WorkflowEvent> rest = await WatchAsync(run);

        // Assert
        Assert.IsType<InvalidOperationException>(refused);
        Assert.Single(rest.OfType<ExecutorCompletedEvent>(), e => e.Data is ExternalResponse);
        Assert.DoesNotContain(rest, e => e is ExecutorFailedEvent or WorkflowErrorEvent);
    }

    /// <summary>Starts a session with the stub question and no checkpoint manager.</summary>
    private static async Task<StreamingRun> StartAsync(Microsoft.Agents.AI.Workflows.Workflow workflow) =>
        await InProcessExecution.RunStreamingAsync(workflow, Question.Stub, cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(false);

    /// <summary>Reads the events of a session up to its request.</summary>
    private static async Task<ExternalRequest> RequestAsync(StreamingRun run)
    {
        await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
        {
            if (evt is RequestInfoEvent info)
            {
                return info.Request;
            }
        }

        throw new InvalidOperationException("The session ended without a request.");
    }

    /// <summary>
    /// Asserts that a session gave no output and one failure: the exception of the executor in the first event, and the same one inside a
    /// wrapper in the second.
    /// </summary>
    private static void AssertFailed(List<WorkflowEvent> events)
    {
        Assert.Empty(events.OfType<WorkflowOutputEvent>());
        InvalidOperationException original = Assert.IsType<InvalidOperationException>(Assert.Single(events.OfType<ExecutorFailedEvent>()).Data);
        TargetInvocationException wrapper = Assert.IsType<TargetInvocationException>(Assert.Single(events.OfType<WorkflowErrorEvent>()).Exception);
        Assert.Same(original, wrapper.InnerException);
    }

    /// <summary>Reads the events of a session that are left, to the end of the stream.</summary>
    private static async Task<List<WorkflowEvent>> WatchAsync(StreamingRun run)
    {
        List<WorkflowEvent> events = [];
        await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
        {
            events.Add(evt);
        }

        return events;
    }
}
