// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Fakes;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Support;

/// <summary>
/// A director host with the question sweeper on a fake clock, for the tests that ask questions. The sweep interval is longer than the
/// lifetime, so a question that is asked at the start expires before the first sweep, and one step of the clock never spans two sweeps.
/// </summary>
internal sealed class QuestionRig : IDisposable
{
    /// <summary>The fake time at which every rig starts.</summary>
    public static readonly DateTimeOffset StartAt = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The time in which a question can be answered.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The interval between two sweeps; the first one is due one interval after <see cref="StartAt"/>. Also the largest step of the clock,
    /// and a due time that no other timer of a starting host has.
    /// </summary>
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(20);

    private readonly ConcurrentDictionary<string, ActivityTraceId> _traces = new(StringComparer.Ordinal);
    private readonly ListLoggerProvider _errors;

    private QuestionRig(DirectorTestHost host, TrackingTimeProvider time, SpanRecorder spans, ListLoggerProvider errors)
    {
        this.Host = host;
        this.Time = time;
        this.Spans = spans;
        this._errors = errors;
    }

    /// <summary>Gets the director host.</summary>
    public DirectorTestHost Host { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the ended spans of this host and of the tests that run at the same time.</summary>
    public SpanRecorder Spans { get; }

    /// <summary>Gets the log lines of the host at error level or above.</summary>
    public IReadOnlyCollection<string> Errors => this._errors.Messages;

    /// <summary>Gets the questions of the host.</summary>
    public PendingQuestions Questions => this.Host.Services.GetRequiredService<PendingQuestions>();

    /// <summary>Starts the host and waits until the sweeper waits for its first sweep.</summary>
    /// <param name="workflow">Builds the workflow of each question; null for the question workflow of the host.</param>
    /// <param name="configure">More changes to the host builder.</param>
    /// <returns>The rig.</returns>
    public static async Task<QuestionRig> StartAsync(
        Func<Microsoft.Agents.AI.Workflows.Workflow>? workflow = null,
        Action<WebApplicationBuilder>? configure = null)
    {
        TrackingTimeProvider time = new(StartAt);
        SpanRecorder spans = new();
        ListLoggerProvider errors = new(LogLevel.Error);
        DirectorTestHost host = await DirectorTestHost.StartAsync(
            StationRig.SpeechPlaceholder,
            new FakeAudioPlayer(),
            time,
            adjust: values =>
            {
                values[QuestionSettings.LifetimeKey] = Lifetime.ToString("c");
                values[QuestionSettings.SweepIntervalKey] = SweepInterval.ToString("c");
            },
            configure: builder =>
            {
                builder.Logging.AddProvider(errors);
                builder.Services.AddQuestionSweeper();
                builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans));
                if (workflow is not null)
                {
                    builder.Services.AddSingleton(workflow);
                }

                configure?.Invoke(builder);
            }).ConfigureAwait(false);
        QuestionRig rig = new(host, time, spans, errors);
        await time.WaitForTimerAsync(SweepInterval).ConfigureAwait(false);
        return rig;
    }

    /// <summary>Asks the stub question under an activity of its own, and checks that it is open.</summary>
    /// <returns>The question id.</returns>
    public async Task<string> AskAsync()
    {
        using Activity asking = new("test");
        asking.SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        asking.Start();
        AskResult result = await this.Questions.AskAsync().WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.Equal(AskOutcome.Asked, result.Outcome);
        Assert.NotNull(result.QuestionId);
        this._traces[result.QuestionId] = asking.TraceId;
        return result.QuestionId;
    }

    /// <summary>Answers a question.</summary>
    /// <param name="questionId">The question id.</param>
    /// <param name="choice">The choice.</param>
    /// <returns><c>accepted</c> or an error code.</returns>
    public Task<string> AnswerAsync(string? questionId, string? choice) =>
        this.Questions.AnswerAsync(questionId, choice, TestContext.Current.CancellationToken);

    /// <summary>Asks a question, answers it with yes and waits for its end.</summary>
    /// <returns>The question id.</returns>
    public async Task<string> CloseAsync()
    {
        string id = await this.AskAsync().ConfigureAwait(false);
        Assert.Equal("accepted", await this.AnswerAsync(id, "yes").ConfigureAwait(false));
        await this.EndedAsync(id).ConfigureAwait(false);
        return id;
    }

    /// <summary>Closes a number of questions, one after the other.</summary>
    /// <param name="count">The number.</param>
    /// <returns>A task that completes when the last one has ended.</returns>
    public async Task CloseAsync(int count)
    {
        for (int i = 0; i < count; i++)
        {
            await this.CloseAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Waits for the log line of the end of a question. Its session has ended then and its run is released.</summary>
    /// <param name="questionId">The question id.</param>
    /// <returns>The end, as <see cref="EndsOf"/> gives it.</returns>
    public async Task<string> EndedAsync(string questionId)
    {
        await Eventually.HoldsAsync(() => this.EndsOf(questionId).Count > 0).ConfigureAwait(false);
        return this.EndsOf(questionId)[0];
    }

    /// <summary>
    /// The end of a question in each log line that names one: <c>answered</c>, <c>expired</c>, or <c>failed</c> with the type of the
    /// failure in parentheses. Once the host has stopped no more line comes.
    /// </summary>
    /// <param name="questionId">The question id.</param>
    /// <returns>The ends, one for each line.</returns>
    public IReadOnlyList<string> EndsOf(string questionId)
    {
        string prefix = $"Question {questionId} ended: ";
        return [.. this.Host.Logs.Messages.Where(m => m.StartsWith(prefix, StringComparison.Ordinal)).Select(m => m[prefix.Length..])];
    }

    /// <summary>The ended spans in the trace of a question that <see cref="AskAsync"/> asked.</summary>
    /// <param name="questionId">The question id.</param>
    /// <returns>The spans, in the order of their ends.</returns>
    public Activity[] SpansOf(string questionId) => [.. this.Spans.Ended.Where(s => s.TraceId == this._traces[questionId])];

    /// <summary>Stops the host, bounded by the test's token, and releases it.</summary>
    public void Dispose()
    {
        try
        {
            this.Host.StopAsync().GetAwaiter().GetResult();
        }
        finally
        {
            this.Host.Dispose();
            this._errors.Dispose();
            this.Time.Dispose();
        }
    }
}
