// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Telemetry;

/// <summary>
/// Tests for the trace and the logs of one preparation run, with a pool of 5 pairs. Activity listeners are process-wide, so
/// every host's exporter also sees the <c>prepare_programme</c> roots of other tests: each test runs its own programme id, selects its
/// root by that <c>programme_id</c> tag, and the class runs alone.
/// </summary>
[Collection(nameof(TraceSerial))]
public sealed class ProgrammeTraceTests
{
    /// <summary>The speak calls of one run: date line, attribution, one item, 5 English sentences, ident, pairs link and sign-off.</summary>
    private const int SpeakCalls = 11;

    /// <summary>One <c>prepare_programme</c> trace is tagged with the run's <c>programme_id</c>, and the run's logs carry it.</summary>
    [Fact]
    public async Task RunAsync_OneRun_TraceAndLogsCarryTheProgrammeIdAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-15.41";
        List<Activity> exported = [];
        ScopeLoggerProvider logs = new();
        using ProgrammeRig rig = await StartAsync(exported, logs);

        // Act
        await rig.RunAsync(ProgrammeId);

        // Assert
        Activity root = Assert.Single(await WaitForRunAsync(rig, exported, ProgrammeId), a => a.ParentSpanId == default);
        Assert.Equal(("labradio.director", "prepare_programme"), (root.Source.Name, root.DisplayName));
        Assert.Equal(ProgrammeId, root.GetTagItem("programme_id"));
        (string Category, string? ProgrammeId)[] runLogs = [.. logs.Records.Where(r => IsRunCategory(r.Category))];
        Assert.All(runLogs, r => Assert.Equal(ProgrammeId, r.ProgrammeId));
        Assert.Contains(runLogs, r => r.Category.StartsWith("LabRadio.Director.Host.Programme.", StringComparison.Ordinal));

        // A log written inside the workflow run (the writer's health wait) carries the id too: the scope flows into the executors.
        Assert.Contains(
            runLogs,
            r => r.Category.StartsWith("LabRadio.Director.Host.Writer.", StringComparison.Ordinal) || r.Category.StartsWith("LabRadio.Director.Host.Workflow.", StringComparison.Ordinal));
        Assert.Contains(runLogs, r => r.Category == "LabRadio.Director.Host.Workflow.PairsExecutor");
    }

    /// <summary>The run's trace holds the workflow, the writer <c>invoke_agent</c> and <c>chat</c>
    /// spans and the <c>speak</c> spans as children.</summary>
    [Fact]
    public async Task RunAsync_OneRun_TraceHoldsWriterAndSpeakSpansAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-15.42";
        List<Activity> exported = [];
        using ProgrammeRig rig = await StartAsync(exported, new ScopeLoggerProvider());

        // Act
        await rig.RunAsync(ProgrammeId);

        // Assert
        Activity[] spans = await WaitForRunAsync(rig, exported, ProgrammeId);
        Activity root = Assert.Single(spans, a => a.ParentSpanId == default);
        Assert.All(spans, s => Assert.True(IsUnder(s, root, spans), s.DisplayName));
        string names = string.Join(", ", spans.Select(s => s.Source.Name + ":" + s.DisplayName));
        Assert.True(spans.Any(a => a.Source.Name == "Microsoft.Agents.AI.Workflows"), names);
        Assert.True(spans.Any(a => a.DisplayName.StartsWith("invoke_agent labradio.writer", StringComparison.Ordinal)), names);
        Assert.True(spans.Any(a => a.DisplayName.StartsWith("chat", StringComparison.Ordinal)), names);

        // Date line, attribution, the item, the 5 English sentences, the ident, the pairs link and the sign-off: eleven speak calls
        // reach the fake speech agent in this trace; the 5 English ones under the pairs executor's span.
        Activity[] server = [.. spans.Where(a => a.Source.Name == "A2A.AspNetCore" && a.Kind == ActivityKind.Server)];
        Assert.Equal(11, server.Length);
        Activity pairs = Assert.Single(spans, a => a.GetTagItem("executor.id") as string == "pairs");
        Assert.Equal(5, server.Count(s => IsUnder(s, pairs, spans)));
    }

    private static async Task<ProgrammeRig> StartAsync(List<Activity> exported, ScopeLoggerProvider logs)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b =>
        {
            b.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported));
            b.Logging.AddProvider(logs);
        }).ConfigureAwait(false);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens")).ConfigureAwait(false);
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)]).ConfigureAwait(false);
        return rig;
    }

    private static bool IsRunCategory(string category) =>
        category.StartsWith("LabRadio.Director.Host.Programme.", StringComparison.Ordinal)
        || category.StartsWith("LabRadio.Director.Host.Writer.", StringComparison.Ordinal)
        || category.StartsWith("LabRadio.Director.Host.Workflow.", StringComparison.Ordinal);

    private static bool IsUnder(Activity span, Activity root, Activity[] spans)
    {
        Activity? current = span;
        while (current is not null && current.SpanId != root.SpanId)
        {
            ActivitySpanId parent = current.ParentSpanId;
            current = spans.FirstOrDefault(a => a.SpanId == parent);
        }

        return current is not null;
    }

    /// <summary>
    /// Flushes and reads the exported spans until the run's trace holds its root and the eleven speak calls' server spans; the server
    /// spans end after the client has its reply, so they can arrive after the run has ended.
    /// </summary>
    private static async Task<Activity[]> WaitForRunAsync(ProgrammeRig rig, List<Activity> exported, string programmeId)
    {
        TracerProvider provider = rig.Services.GetRequiredService<TracerProvider>();
        while (true)
        {
            provider.ForceFlush();
            Activity[] spans = Snapshot(exported);
            Activity? root = spans.FirstOrDefault(a => IsRootOf(a, programmeId));
            if (root is not null && spans.Count(a => a.TraceId == root.TraceId && a.Source.Name == "A2A.AspNetCore") >= SpeakCalls)
            {
                return [.. spans.Where(a => a.TraceId == root.TraceId)];
            }

            await Task.Delay(100, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Whether an activity is the <c>prepare_programme</c> activity of one programme.</summary>
    private static bool IsRootOf(Activity activity, string programmeId) =>
        activity.DisplayName == PreparationRunner.ActivityName && activity.GetTagItem(PreparationRunner.ProgrammeIdKey) as string == programmeId;

    private static Activity[] Snapshot(List<Activity> exported)
    {
        // The exporter adds from other threads; a torn read is retried by the polling loop.
        try
        {
            return [.. exported.ToArray().Where(a => a is not null)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Records each log line's category and the <c>programme_id</c> of its logger scopes.</summary>
    private sealed class ScopeLoggerProvider : ILoggerProvider, ISupportExternalScope
    {
        private readonly ConcurrentQueue<(string Category, string? ProgrammeId)> _records = new();
        private IExternalScopeProvider? _scopes;

        public IReadOnlyCollection<(string Category, string? ProgrammeId)> Records => this._records;

        public ILogger CreateLogger(string categoryName) => new ScopeLogger(this, categoryName);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => this._scopes = scopeProvider;

        public void Dispose()
        {
        }

        private sealed class ScopeLogger(ScopeLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => provider._scopes?.Push(state);

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                string? programmeId = null;
                provider._scopes?.ForEachScope(
                    (scope, _) =>
                    {
                        if (scope is IEnumerable<KeyValuePair<string, object>> pairs)
                        {
                            programmeId ??= pairs.FirstOrDefault(p => p.Key == PreparationRunner.ProgrammeIdKey).Value as string;
                        }
                    },
                    (object?)null);
                provider._records.Enqueue((category, programmeId));
            }
        }
    }
}

/// <summary>The trace tests run alone: no other test's activities reach their exporters while they run.</summary>
[CollectionDefinition(nameof(TraceSerial), DisableParallelization = true)]
public sealed class TraceSerial;
