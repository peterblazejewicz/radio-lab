// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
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
    /// <summary>The A2A calls of one run: one write and 11 speak (date line, attribution, one item, 5 English sentences, ident, pairs link and sign-off).</summary>
    private const int AgentCalls = 12;

    private const string EnclosurePath = "/episodes/1.mp3";
    private const string PodcastCategory = "LabRadio.Director.Host.Workflow.PodcastCandidateExecutor";
    private const string PairsCategory = "LabRadio.Director.Host.Workflow.PairsExecutor";
    private const string Credential = "Bearer placeholder-credential";
    private const string HeaderName = "Authorization";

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

    /// <summary>The run's trace holds the build of its workflow, the workflow, the writer <c>invoke_agent</c> and <c>chat</c>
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
        Assert.Single(spans, a => a.DisplayName == "workflow.build");
        Assert.True(spans.Any(a => a.Source.Name == "Microsoft.Agents.AI.Workflows"), names);
        Assert.True(spans.Any(a => a.DisplayName.StartsWith("invoke_agent labradio.writer", StringComparison.Ordinal)), names);
        Assert.True(spans.Any(a => a.DisplayName.StartsWith("chat", StringComparison.Ordinal)), names);

        // The write call reaches the writer host. The date line, attribution, the item, the 5 English sentences, the ident, the pairs
        // link and the sign-off reach the fake speech agent, eleven speak calls; the 5 English ones under the pairs executor's span.
        Activity[] server = [.. spans.Where(a => a.Source.Name == "A2A.AspNetCore" && a.Kind == ActivityKind.Server)];
        Assert.Equal(12, server.Length);
        Activity pairs = Assert.Single(spans, a => a.GetTagItem("executor.id") as string == "pairs");
        Assert.Equal(5, server.Count(s => IsUnder(s, pairs, spans)));
    }

    /// <summary>
    /// One run has exactly one span of the podcast candidate and one of the pairs executor, each under the run's root, and every log
    /// line of the two branches carries the run's <c>programme_id</c>.
    /// </summary>
    [Fact]
    public async Task RunAsync_OneRun_EachBranchIsOneSpanUnderTheRunAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-15.43";
        List<Activity> exported = [];
        ScopeLoggerProvider logs = new();
        using ProgrammeRig rig = await StartAsync(exported, logs);

        // Act
        await rig.RunAsync(ProgrammeId);

        // Assert
        Activity[] spans = await WaitForRunAsync(rig, exported, ProgrammeId);
        Activity root = Assert.Single(spans, a => a.ParentSpanId == default);
        Activity podcast = Assert.Single(spans, a => a.GetTagItem("executor.id") as string == "podcast");
        Activity pairs = Assert.Single(spans, a => a.GetTagItem("executor.id") as string == "pairs");
        Assert.True(IsUnder(podcast, root, spans), podcast.DisplayName);
        Assert.True(IsUnder(pairs, root, spans), pairs.DisplayName);
        (string Category, string? ProgrammeId)[] branchLogs = [.. logs.Records.Where(r => r.Category is PodcastCategory or PairsCategory)];
        Assert.Contains(branchLogs, r => r.Category == PodcastCategory);
        Assert.Contains(branchLogs, r => r.Category == PairsCategory);
        Assert.All(branchLogs, r => Assert.Equal(ProgrammeId, r.ProgrammeId));
    }

    /// <summary>
    /// Two runs that overlap, here a whole one while the news step of the other goes on, have a trace each: every step of a run is under the
    /// root with its own id, and each log line of a step carries the id of its own run.
    /// </summary>
    [Fact]
    public async Task RunAsync_TwoRunsOverlap_EachHasItsOwnTraceAndLogsAsync()
    {
        // Arrange
        const string LongId = "2026-12-15T0744";
        const string ShortId = "2026-12-15T0745";
        List<Activity> exported = [];
        ScopeLoggerProvider logs = new();
        using ProgrammeRig rig = await StartAsync(exported, logs);
        rig.WriterHost.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        Task longRun;
        bool longRunHasEnded;
        using (TimerHold inTheNewsStep = rig.Time.HoldNextTimer(TimeSpan.FromMinutes(10)))
        {
            longRun = rig.RunAsync(LongId);
            await inTheNewsStep.WaitForTimerAsync();

            // The long run holds the first item.
            await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Hall opens again"));
            await rig.RunAsync(ShortId);
            longRunHasEnded = longRun.IsCompleted;
        }

        await longRun.ConfigureAwait(true);
        rig.Services.GetRequiredService<TracerProvider>().ForceFlush();

        // Assert
        Assert.False(longRunHasEnded);
        Activity[] spans = Snapshot(exported);
        Activity[] roots = [.. new[] { LongId, ShortId }.Select(id => Assert.Single(spans, a => IsRootOf(a, id)))];
        Assert.All(roots, root => Assert.Equal(default, root.ParentSpanId));
        Assert.NotEqual(roots[0].TraceId, roots[1].TraceId);
        foreach (Activity root in roots)
        {
            Activity[] trace = [.. spans.Where(a => a.TraceId == root.TraceId)];
            string?[] steps = [.. trace.Where(a => IsUnder(a, root, trace)).Select(a => a.GetTagItem("executor.id") as string).Where(id => id is not null).Order(StringComparer.Ordinal)];
            Assert.Equal(["news", "pairs", "podcast", "running-order", "running-order", "running-order", "select"], steps);
        }

        Assert.All([PairsCategory, PodcastCategory], category =>
            Assert.Equal([LongId, ShortId], logs.Records.Where(r => r.Category == category).Select(r => r.ProgrammeId).Distinct().Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// A downloaded episode that fits by the feed's seconds and not by its measured seconds: the candidate logs the id of the episode tried,
    /// each fit check with the start, the allowance, the seconds and their source, the hard out and the verdict, the download outcome
    /// with the enclosure host, the status, the bytes, the feed id and the episode id, and the measured seconds against the feed's; no line holds the query string of
    /// the enclosure URL.
    /// </summary>
    [Fact]
    public async Task CandidateAsync_EpisodeDownloaded_LogsChoiceFitAndOutcomeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1, feedSeconds: 45);
        await rig.SeedEpisodesAsync(episode with { EnclosureUrl = episode.EnclosureUrl + "?token=query-value" });
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        PrepareProgramme window = ProgrammeRig.Window(hardOutAt: new DateTimeOffset(2026, 12, 15, 7, 3, 50, TimeSpan.Zero));

        // Act
        SegmentResult result = await rig.CandidateAsync(window);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.EpisodeTooLong), (result.Status, result.Reason));
        Assert.Equal(
            [
                "Podcast episode tried: https://podcast.example/episodes/1.",
                "Podcast fit: start 2026-12-15T07:00:00.0000000+00:00 + allowance 00:03:00 + 45 s (feed) against hard out 2026-12-15T07:03:50.0000000+00:00: fits.",
                "Episode downloaded from localhost (200, 5200 bytes): feed radio-podcast-en, episode https://podcast.example/episodes/1.",
                "Podcast episode measured: 60 s; feed seconds 45.",
                "Podcast fit: start 2026-12-15T07:00:00.0000000+00:00 + allowance 00:03:00 + 60 s (measured) against hard out 2026-12-15T07:03:50.0000000+00:00: too long.",
                "Podcast segment Omitted (EpisodeTooLong).",
            ],
            CandidateLines(rig));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("query-value", StringComparison.Ordinal));
    }

    /// <summary>An episode with no feed seconds is measured after its download; the measured line says <c>feed seconds none</c>.</summary>
    [Fact]
    public async Task CandidateAsync_EpisodeWithoutFeedSeconds_LogsMeasuredSecondsAgainstNoneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, feedSeconds: null));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Contains("Podcast episode measured: 60 s; feed seconds none.", CandidateLines(rig));
    }

    /// <summary>
    /// A stored file is not downloaded again: the fit line gives its seconds as measured, and no download line is logged.
    /// </summary>
    [Fact]
    public async Task CandidateAsync_StoredFile_LogsMeasuredFitAndNoDownloadAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, storedFrames: 25));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        List<string> lines = CandidateLines(rig);
        Assert.Contains(lines, m => m.StartsWith("Podcast fit: ", StringComparison.Ordinal) && m.Contains("(measured)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, m => m.StartsWith("Episode download", StringComparison.Ordinal));
    }

    /// <summary>A refused download is logged with the enclosure host, the status, the reason and the bytes written.</summary>
    [Fact]
    public async Task CandidateAsync_DownloadRefused_LogsStatusReasonAndBytesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(206, GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.DownloadFailed), (result.Status, result.Reason));
        Assert.Equal(
            [
                "Podcast episode tried: https://podcast.example/episodes/1.",
                "Podcast fit: start 2026-12-15T07:00:00.0000000+00:00 + allowance 00:03:00 + 60 s (feed) against hard out 2026-12-15T22:00:00.0000000+00:00: fits.",
                "Episode download failed from localhost (206, headers_refused, 0 bytes).",
                "Podcast segment Omitted (DownloadFailed).",
            ],
            CandidateLines(rig));
    }

    /// <summary>
    /// A candidate run with a failed download, with every log level on and an <c>Authorization</c> header on the enclosure request:
    /// the header reaches the server, and 0 log lines hold the full header.
    /// </summary>
    [Fact]
    public async Task CandidateAsync_RunWithFailures_LogsNoAuthorizationHeaderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName).AddHttpMessageHandler(() => new CredentialHandler());
        });
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Status(500));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal(SegmentReason.DownloadFailed, result.Reason);
        Assert.Equal(Credential, Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath)).Header("authorization"));
        Assert.Contains(rig.Host.Logs.Messages, m => m.StartsWith("Episode download failed", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("Authorization: " + Credential, StringComparison.OrdinalIgnoreCase) || m.Contains("placeholder-credential", StringComparison.Ordinal));
    }

    private static async Task<ProgrammeRig> StartAsync(List<Activity> exported, ScopeLoggerProvider logs)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(
            configure: b =>
            {
                b.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported));
                b.Logging.AddProvider(logs);
            },
            writerHost: await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens")).ConfigureAwait(false);
        rig.WriterHost.Model.Script(ModelStep.Reply("The hall opens."));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)]).ConfigureAwait(false);
        return rig;
    }

    /// <summary>The log lines of the podcast candidate and of its enclosure download, in order.</summary>
    private static List<string> CandidateLines(ProgrammeRig rig) =>
        [.. rig.Host.Logs.Messages.Where(m =>
            m.StartsWith("Podcast episode ", StringComparison.Ordinal)
            || m.StartsWith("Podcast fit: ", StringComparison.Ordinal)
            || m.StartsWith("Podcast segment ", StringComparison.Ordinal)
            || m.StartsWith("Episode download", StringComparison.Ordinal))];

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
    /// Flushes and reads the exported spans until the run's trace holds its root and the server spans of its A2A calls; the server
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
            if (root is not null && spans.Count(a => a.TraceId == root.TraceId && a.Source.Name == "A2A.AspNetCore") >= AgentCalls)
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

    /// <summary>Puts an <c>Authorization</c> header on every request of the client.</summary>
    private sealed class CredentialHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Add(HeaderName, Credential);
            return base.SendAsync(request, cancellationToken);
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
