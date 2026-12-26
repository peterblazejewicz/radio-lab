// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Telemetry;

/// <summary>
/// Tests for the telemetry of the director's calls to the writer host: no title, text or secret in a span or a log line of a
/// preparation, also not from an error that the other side sends, and also when the environment asks for the text. The library reads that
/// variable once per process, so that check runs in a process of its own.
/// </summary>
public sealed class WriterCallTraceTests : IDisposable
{
    private const string CaptureVariable = "OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT";
    private const string Title = "Harbour hall opens";
    private const string Reply = "The harbour hall is open.";
    private const string ErrorMarker = "error-body-marker";
    private const string ControlToken = "unit-test-control-token-0123456789-abcdef";
    private const string ModelApiKey = "unit-test-writer-api-key-0123456789";
    private const string OtlpKey = "x-otlp-api-key=test-key";
    private const string PromptPart = "radio news bulletin";

    /// <summary>An error text that repeats what the writer host knows.</summary>
    private const string ErrorText = $"{ErrorMarker} {ModelApiKey} {ControlToken} {Title} {Reply} {PromptPart}";

    private readonly SpanRecorder _spans = new();

    /// <inheritdoc/>
    public void Dispose() => this._spans.Dispose();

    /// <summary>An item that is written over both hosts and an answer of each unreadable kind leave no text and no secret.</summary>
    [Fact]
    public async Task RunAsync_AnswersAndFaults_LeaveNoTextAndNoSecretAsync()
    {
        // Arrange & Act
        RunRecord record = await this.PrepareWithEachAnswerAsync();

        // Assert
        AssertNothingLeaks(record);
    }

    /// <summary>This test program, started again with the capture variable set and the explicit test only, passes that one test.</summary>
    [Fact]
    public async Task RunAsync_ProcessWithCaptureVariable_LeavesNoTextAndNoSecretAsync()
    {
        // Arrange & Act
        (int exitCode, string output) = await ChildTestProcess.RunAsync(
            typeof(WriterCallTraceTests),
            nameof(this.RunAsync_EnvironmentAsksForText_LeavesNoTextAndNoSecretAsync),
            CaptureVariable,
            "true");

        // Assert
        Assert.True(exitCode == 0, output);
        Assert.Contains("Total: 1, Errors: 0, Failed: 0, Skipped: 0", output);
    }

    /// <summary>With the variable set to <c>true</c>, under which an agent captures text by default, the preparation still leaves none.</summary>
    [Fact(Explicit = true)]
    public async Task RunAsync_EnvironmentAsksForText_LeavesNoTextAndNoSecretAsync()
    {
        // Arrange & Act
        RunRecord record = await this.PrepareWithEachAnswerAsync();

        // Assert
        Assert.True(record.CapturesByDefault);
        AssertNothingLeaks(record);
    }

    /// <summary>Checks that the runs reached the text and each fault, and that nothing which they leave holds a text or a secret.</summary>
    private static void AssertNothingLeaks(RunRecord record)
    {
        Assert.Equal(2, record.SpokenTexts.Count(text => text == Reply));
        Assert.Equal(["a2a_InternalError.", "invalid_reply.", "invalid_reply."], record.Failures);

        // One call to the writer host and four to the fake one, so the spans of the calls are among those that are checked.
        Assert.Equal(5, record.Spans.Count(s => s.Source.Name == "System.Net.Http" && s.GetTagItem("url.full") is string url && url.EndsWith("/writer/message:send", StringComparison.Ordinal)));
        string[] planted = [Title, Reply, ErrorMarker, ControlToken, ModelApiKey, OtlpKey, PromptPart];
        string[] exposed = [.. record.Spans.Select(SpanRecorder.Describe), .. record.LogLines];
        Assert.All(exposed, text => Assert.All(planted, secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Runs one preparation with the writer host and one with a fake that answers with a text, an A2A error, a body that is no A2A reply
    /// and a reply for another call.
    /// </summary>
    private async Task<RunRecord> PrepareWithEachAnswerAsync()
    {
        using ProgrammeRig joined = await this.StartAsync(await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await joined.StoreAsync(ProgrammeRig.Item("a", Title)).ConfigureAwait(false);
        joined.WriterHost.Model.Script(ModelStep.Reply(Reply));
        using ProgrammeRig faults = await this.StartAsync(writerHost: null).ConfigureAwait(false);
        await faults.StoreAsync([.. "abcd".Select(key => ProgrammeRig.Item(key.ToString(), Title))]).ConfigureAwait(false);
        faults.Model.Script(
            WriterStep.Reply(Reply),
            WriterStep.Answer(500, """{"error":{"code":500,"message":"TEXT"}}""".Replace("TEXT", ErrorText, StringComparison.Ordinal)),
            WriterStep.Answer(200, ErrorText),
            WriterStep.OtherKey);
        await joined.RunAsync("2026-12-15.61").ConfigureAwait(false);
        await faults.RunAsync("2026-12-15.62").ConfigureAwait(false);

        using OpenTelemetryAgent unguarded = new(joined.WriterHost.Agent);
        return new RunRecord(
            unguarded.EnableSensitiveData,
            [.. joined.Speech.Calls.Concat(faults.Speech.Calls).Select(c => c.Text)],
            [.. faults.Host.Logs.Messages.Where(m => m.Contains("dropped: writer error ", StringComparison.Ordinal)).Select(m => m.Split(' ')[^1])],
            [.. this._spans.OfPreparation("2026-12-15.61"), .. this._spans.OfPreparation("2026-12-15.62")],
            [.. joined.Host.Logs.Messages, .. faults.Host.Logs.Messages]);
    }

    private Task<ProgrammeRig> StartAsync(WriterHostRig? writerHost) => ProgrammeRig.StartAsync(
        configure: builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(this._spans));
        },
        writerHost: writerHost);

    /// <summary>What the two runs gave: whether an agent of this process captures text by default, the texts, the failures and all that is exported.</summary>
    private sealed record RunRecord(
        bool CapturesByDefault,
        IReadOnlyList<string> SpokenTexts,
        IReadOnlyList<string> Failures,
        IReadOnlyList<Activity> Spans,
        IReadOnlyList<string> LogLines);
}
