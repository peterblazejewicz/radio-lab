// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Telemetry;

/// <summary>Tests for trace propagation from the director to the speech agent (FR-021, SC-009 workstation half).</summary>
public sealed class TracePropagationTests
{
    private const string ActivitySourceName = "labradio.director";

    /// <summary>An ident call gives one trace id across the director host and the fake speech server.</summary>
    [Fact]
    public async Task PostIdent_Call_GivesOneTraceIdAcrossDirectorHostAndFakeSpeechServerAsync()
    {
        // Arrange
        List<Activity> exported = [];
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech.BaseUrl,
            new FakeAudioPlayer(),
            configure: b => b.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported))).ConfigureAwait(true);

        // Act
        using HttpResponseMessage response = await host.PostIdentAsync();
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("""{"outcome":"played"}""", body);
        SpeechCall call = Assert.Single(speech.Calls);
        Assert.NotNull(call.TraceId);
        ActivityTraceId trace = ActivityTraceId.CreateFromString(call.TraceId);
        Activity[] spans = await WaitForSpansAsync(host, exported, trace);

        Activity root = Assert.Single(spans, a => a.Source.Name == "Microsoft.AspNetCore" && a.ParentSpanId == default);
        Activity ident = Assert.Single(spans, a => a.Source.Name == ActivitySourceName);
        Assert.Equal(root.SpanId, ident.ParentSpanId);

        // The speech server's request span is a child of the director's outgoing HTTP call: the trace context crossed the hop.
        Activity[] outgoing = [.. spans.Where(a => a.Kind == ActivityKind.Client && a.Source.Name == "System.Net.Http")];
        Assert.NotEmpty(outgoing);
        Activity[] speechServer = [.. spans.Where(a => a.Source.Name == "Microsoft.AspNetCore" && a.ParentSpanId != default)];
        Assert.NotEmpty(speechServer);
        Assert.All(speechServer, s => Assert.Contains(outgoing, o => o.SpanId == s.ParentSpanId));
        Assert.Contains(spans, a => a.Source.Name == "A2A.AspNetCore" && a.Kind == ActivityKind.Server);
        Assert.Contains(spans, a => a.Source.Name == "Experimental.Microsoft.Agents.AI");
    }

    private static async Task<Activity[]> WaitForSpansAsync(DirectorTestHost host, List<Activity> exported, ActivityTraceId trace)
    {
        TracerProvider provider = host.Services.GetRequiredService<TracerProvider>();
        for (int attempt = 0; attempt < 50; attempt++)
        {
            provider.ForceFlush(1000);
            Activity[] spans = Snapshot(exported, trace);
            if (spans.Any(a => a.Source.Name == "Microsoft.AspNetCore" && a.ParentSpanId == default)
                && spans.Count(a => a.Source.Name == "Microsoft.AspNetCore") >= 3
                && spans.Any(a => a.Source.Name == ActivitySourceName))
            {
                return spans;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return Snapshot(exported, trace);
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
