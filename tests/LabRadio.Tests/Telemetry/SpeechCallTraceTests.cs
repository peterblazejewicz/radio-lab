// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Telemetry;

/// <summary>Tests for the telemetry of the director's calls to the speech host.</summary>
public sealed class SpeechCallTraceTests : IDisposable
{
    private const string ProgrammeId = "2026-12-15.63";
    private const string Reply = "The harbour hall is open.";
    private const string ControlToken = "unit-test-control-token-0123456789-abcdef";

    private readonly SpanRecorder _spans = new();

    /// <inheritdoc/>
    public void Dispose() => this._spans.Dispose();

    /// <summary>An error body that repeats the request reaches neither a span nor a log line; the span of the call holds a fixed message, and the log the code.</summary>
    [Fact]
    public async Task RunAsync_SpeechErrorRepeatsTheRequest_LeavesNoTextAndNoTokenAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(this._spans));
        });
        await rig.StoreAsync(ProgrammeRig.Item("a", "Harbour hall opens"));
        rig.Model.Script(WriterStep.Reply(Reply));

        // The date line and the attribution are spoken before the item.
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.EchoError);

        // Act
        await rig.RunAsync(ProgrammeId);

        // Assert
        Activity[] spans = this._spans.OfPreparation(ProgrammeId);
        string[] exposed = [.. spans.Select(SpanRecorder.Describe), .. rig.Host.Logs.Messages];
        Assert.Equal(Reply, rig.Speech.Calls[2].Text);
        Assert.All(exposed, text => Assert.All([Reply, ControlToken], secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal)));
        Assert.Contains("Speech call failed (a2a_InternalError); counted as a failed speak.", rig.Host.Logs.Messages);
        Assert.Single(spans, s => s.StatusDescription == "The host of the agent answered with an A2A error.");
    }
}
