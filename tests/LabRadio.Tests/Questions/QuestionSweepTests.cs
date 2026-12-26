// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for a sweep that fails for one of several expired questions: the others end in the same sweep. Each test starts that sweep itself
/// at the expiry, so an exception that leaves it fails the test; the sweeper makes the next one.
/// </summary>
public sealed class QuestionSweepTests
{
    private const string Expired = "expired";

    /// <summary>
    /// A clock that throws for one question gives one error line with the id of that question and the type of the failure, and no line with
    /// the text of the exception. The question stays open, and the next sweep ends it.
    /// </summary>
    [Fact]
    public async Task SweepAsync_ClockThrowsForOneQuestion_EndsTheOthersAndThatOneInTheNextSweepAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync(configure: builder => builder.Services
            .AddSingleton(services => new FailingOnceClock(services.GetRequiredService<TimeProvider>()))
            .AddSingleton(services => ActivatorUtilities.CreateInstance<PendingQuestions>(services, services.GetRequiredService<FailingOnceClock>())));
        string[] ids = [await rig.AskAsync(), await rig.AskAsync(), await rig.AskAsync()];
        rig.Time.Advance(QuestionRig.Lifetime);

        // Act
        rig.Host.Services.GetRequiredService<FailingOnceClock>().FailNextRead();
        await rig.Questions.SweepAsync(TestContext.Current.CancellationToken);
        string line = Assert.Single(rig.Errors);
        string failed = Assert.Single(ids, id => line == $"Sweep of question {id} failed (TimeoutException)");
        List<string> others = [];
        foreach (string id in ids.Where(id => id != failed))
        {
            others.Add(await rig.EndedAsync(id));
        }

        IReadOnlyList<string> endsBeforeTheNextSweep = rig.EndsOf(failed);
        rig.Time.Advance(QuestionRig.SweepInterval - QuestionRig.Lifetime);
        await rig.EndedAsync(failed);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal([Expired, Expired], others);
        Assert.Empty(endsBeforeTheNextSweep);
        Assert.All(ids, id => Assert.Equal([Expired], rig.EndsOf(id)));
        Assert.Equal([line], rig.Errors);
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains(FailingOnceClock.FailureText, StringComparison.Ordinal));
    }

    /// <summary>
    /// A session that refuses its response in a sweep makes its question failed, with that one error line and none of the sweep. It is the
    /// second of three questions, so one of the others comes after it in either order.
    /// </summary>
    [Fact]
    public async Task SweepAsync_SendThrowsForOneQuestion_FailsItAndEndsTheOthersAsync()
    {
        // Arrange
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = QuestionWorkflow.Build;
        using QuestionRig rig = await QuestionRig.StartAsync(() => next());
        string first = await rig.AskAsync();
        next = QuestionTestWorkflows.TakesAnotherResponseType;
        string failed = await rig.AskAsync();
        next = QuestionWorkflow.Build;
        string last = await rig.AskAsync();
        rig.Time.Advance(QuestionRig.Lifetime);

        // Act
        await rig.Questions.SweepAsync(TestContext.Current.CancellationToken);
        string[] ends = [await rig.EndedAsync(first), await rig.EndedAsync(failed), await rig.EndedAsync(last)];
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal([Expired, "failed (InvalidOperationException)", Expired], ends);
        Assert.Equal([$"Question {failed} ended: failed (InvalidOperationException)"], rig.Errors);
    }

    /// <summary>
    /// The clock of the host, which throws on one read when a test says so. In a sweep that is the read for the question that comes first,
    /// whichever it is, so every other one comes after the failure.
    /// </summary>
    /// <param name="inner">The clock of the host.</param>
    private sealed class FailingOnceClock(TimeProvider inner) : TimeProvider
    {
        public const string FailureText = "marked-text-of-the-clock-failure";

        private int _failures;

        public override long TimestampFrequency => inner.TimestampFrequency;

        public void FailNextRead() => Interlocked.Exchange(ref this._failures, 1);

        public override DateTimeOffset GetUtcNow()
        {
            this.ThrowOnce();
            return inner.GetUtcNow();
        }

        public override long GetTimestamp()
        {
            this.ThrowOnce();
            return inner.GetTimestamp();
        }

        private void ThrowOnce()
        {
            if (Interlocked.Exchange(ref this._failures, 0) == 1)
            {
                throw new TimeoutException(FailureText);
            }
        }
    }
}
