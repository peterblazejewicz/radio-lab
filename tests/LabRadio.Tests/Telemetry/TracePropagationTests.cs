// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Speech;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Telemetry;

/// <summary>Tests for trace propagation from the director to the speech agent.</summary>
public sealed class TracePropagationTests
{
    private const string ActivitySourceName = "labradio.director";

    /// <summary>A <c>speak</c> call under a director activity gives one trace id across the director host and the fake speech server.</summary>
    [Fact]
    public async Task Speak_CallUnderDirectorActivity_GivesOneTraceIdAcrossDirectorHostAndFakeSpeechServerAsync()
    {
        // Arrange
        List<Activity> exported = [];
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech.BaseUrl,
            new FakeAudioPlayer(),
            configure: b => b.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported))).ConfigureAwait(true);

        SpeechClient client = host.Services.GetRequiredService<SpeechClient>();

        // Act
        SpeechCallResult result;
        using (Activity? activity = DirectorApp.Source.StartActivity("trace_probe"))
        {
            result = await client.SpeakAsync("A trace probe.", TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        SpeechCall call = Assert.Single(speech.Calls);
        Assert.NotNull(call.TraceId);
        ActivityTraceId trace = ActivityTraceId.CreateFromString(call.TraceId);
        Activity[] spans = await WaitForSpansAsync(host, exported, trace);

        Activity root = Assert.Single(spans, a => a.ParentSpanId == default);
        Assert.Equal(ActivitySourceName, root.Source.Name);

        // The speech server's request span is a child of the director's outgoing HTTP call: the trace context crossed the hop.
        Activity[] outgoing = [.. spans.Where(a => a.Kind == ActivityKind.Client && a.Source.Name == "System.Net.Http")];
        Assert.NotEmpty(outgoing);
        Activity[] speechServer = [.. spans.Where(a => a.Source.Name == "Microsoft.AspNetCore" && a.ParentSpanId != default)];
        Assert.NotEmpty(speechServer);
        Assert.All(speechServer, s => Assert.Contains(outgoing, o => o.SpanId == s.ParentSpanId));
        Assert.Contains(spans, a => a.Source.Name == "A2A.AspNetCore" && a.Kind == ActivityKind.Server);
        Assert.Contains(spans, a => a.Source.Name == "Experimental.Microsoft.Agents.AI");
    }

    /// <summary>Flushes and reads the exported spans of the trace until it holds the director's root span and the speech server's span.</summary>
    private static async Task<Activity[]> WaitForSpansAsync(DirectorTestHost host, List<Activity> exported, ActivityTraceId trace)
    {
        TracerProvider provider = host.Services.GetRequiredService<TracerProvider>();
        while (true)
        {
            provider.ForceFlush();
            Activity[] spans = Snapshot(exported, trace);
            if (spans.Any(a => a.Source.Name == ActivitySourceName && a.ParentSpanId == default)
                && spans.Any(a => a.Source.Name == "Microsoft.AspNetCore" && a.ParentSpanId != default))
            {
                return spans;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private static Activity[] Snapshot(List<Activity> exported, ActivityTraceId trace)
    {
        // The exporter adds from other threads; a torn read is retried by the polling loop.
        try
        {
            return [.. exported.ToArray().Where(a => a?.TraceId == trace)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }
}
