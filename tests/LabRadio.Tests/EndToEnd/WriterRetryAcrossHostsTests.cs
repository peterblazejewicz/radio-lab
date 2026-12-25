// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Workflow;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// The one retry of an item over both hosts: the record of the writer host answers it when there is one, and an item costs at most two
/// model calls.
/// </summary>
public sealed class WriterRetryAcrossHostsTests
{
    private const string Text = "The hall opens.";

    /// <summary>A retry delay that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromSeconds(4);

    /// <summary>The model server answered, and the reply of the writer host does not reach the director: the retry gets the record and makes no model call.</summary>
    [Fact]
    public async Task HandleAsync_ReplyIsLost_AnswersTheRetryFromTheRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(builder =>
            builder.Services.AddHttpClient(WriterClient.HttpClientName).AddHttpMessageHandler(() => new LoseFirstReplyHandler()));
        rig.WriterHost.Model.Script(ModelStep.Reply(Text), ModelStep.Reply("A second reply."));

        // Act
        Task<SegmentResult> run = RunNewsAsync(rig);
        await rig.Time.AdvanceTimerAsync(s_retryDelay);
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal([Text], TextsOf(result));
        Assert.Single(rig.Host.Logs.Messages, m => m.EndsWith("source corpus, recorded True.", StringComparison.Ordinal));
        Assert.Single(rig.WriterHost.Model.Requests);
        Assert.Single(await File.ReadAllLinesAsync(rig.WriterHost.CorpusPath, TestContext.Current.CancellationToken));
    }

    /// <summary>A model call that the limit of the writer host ends leaves no record, so the retry asks the model server.</summary>
    [Fact]
    public async Task HandleAsync_LimitEndsTheFirstModelCall_AsksTheModelServerAgainAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.WriterHost.Model.Script(ModelStep.Hang, ModelStep.Reply(Text));

        // Act
        Task<SegmentResult> run = RunNewsAsync(rig);
        await EndModelCallAtTheLimitAsync(rig, 1);
        await rig.Time.WaitForTimerAsync(s_retryDelay, TestContext.Current.CancellationToken);
        bool recorded = File.Exists(rig.WriterHost.CorpusPath);
        rig.Time.Advance(s_retryDelay);
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.False(recorded);
        Assert.Equal([Text], TextsOf(result));
        Assert.Single(rig.Host.Logs.Messages, m => m.EndsWith("source model, recorded True.", StringComparison.Ordinal));
        Assert.Equal(2, rig.WriterHost.Model.Requests.Count);
        Assert.Single(await File.ReadAllLinesAsync(rig.WriterHost.CorpusPath, TestContext.Current.CancellationToken));
    }

    /// <summary>When the limit ends the model call of the retry too, the item drops: neither host makes a third call.</summary>
    [Fact]
    public async Task HandleAsync_LimitEndsBothModelCalls_DropsTheItemAfterTwoModelCallsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.WriterHost.Model.Script(ModelStep.Hang, ModelStep.Hang, ModelStep.Reply(Text));

        // Act
        Task<SegmentResult> run = RunNewsAsync(rig);
        await EndModelCallAtTheLimitAsync(rig, 1);
        await rig.Time.AdvanceTimerAsync(s_retryDelay);
        await EndModelCallAtTheLimitAsync(rig, 2);
        Task anotherRetry = rig.Time.WaitForTimerAsync(s_retryDelay, TestContext.Current.CancellationToken);
        Task firstToEnd = await Task.WhenAny(run, anotherRetry);

        // Assert
        Assert.Same(run, firstToEnd);
        SegmentResult result = await run.ConfigureAwait(true);
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.AllItemsDropped), (result.Status, result.Reason));
        Assert.Contains("Item https://feed.example/a dropped: writer error model_timeout.", rig.Host.Logs.Messages);
        Assert.Equal(2, rig.WriterHost.Model.Requests.Count);
        Assert.False(File.Exists(rig.WriterHost.CorpusPath));
    }

    private static async Task<ProgrammeRig> StartAsync(Action<WebApplicationBuilder>? configure = null) =>
        await ProgrammeRig.StartAsync(
            adjust: values => values[WriterClientSettings.RetryDelayKey] = s_retryDelay.ToString(),
            configure: configure,
            writerHost: await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);

    /// <summary>Runs the news step with one item.</summary>
    private static Task<SegmentResult> RunNewsAsync(ProgrammeRig rig) =>
        rig.Create<NewsExecutor>(ProgrammeWorkflow.NewsId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken).AsTask();

    /// <summary>Waits until a request has reached the model server and lets the limit of the writer host pass.</summary>
    private static async Task EndModelCallAtTheLimitAsync(ProgrammeRig rig, int request)
    {
        await rig.WriterHost.Model.WaitForRequestsAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
        rig.WriterHost.Time.Advance(WriterTestHost.CallTimeout);
    }

    private static IEnumerable<string> TextsOf(SegmentResult result) => result.Entries.Where(e => e.Kind == EntryKind.NewsItem).Select(e => e.DisplayText);

    /// <summary>Drops the reply to the first <c>write</c> request after the writer host has sent it, as a broken connection does.</summary>
    private sealed class LoseFirstReplyHandler : DelegatingHandler
    {
        private bool _lost;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (this._lost || request.Method != HttpMethod.Post)
            {
                return response;
            }

            this._lost = true;
            response.Dispose();
            throw new HttpRequestException("The connection broke.");
        }
    }
}
