// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>
/// A director host wired to a fake speech server and a fake model server on a fake clock, for the workflow, executor, runner and
/// trace tests of the programme preparation.
/// </summary>
internal sealed class ProgrammeRig : IDisposable
{
    /// <summary>The fake time at which every rig starts.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);

    private ProgrammeRig(DirectorTestHost host, FakeSpeechServer speech, FakeModelServer model, TrackingTimeProvider time)
    {
        this.Host = host;
        this.Speech = speech;
        this.Model = model;
        this.Time = time;
    }

    /// <summary>Gets the director host.</summary>
    public DirectorTestHost Host { get; }

    /// <summary>Gets the fake speech server.</summary>
    public FakeSpeechServer Speech { get; }

    /// <summary>Gets the fake model server.</summary>
    public FakeModelServer Model { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the services of the host.</summary>
    public IServiceProvider Services => this.Host.Services;

    /// <summary>The start message of the day's scheduled programme.</summary>
    /// <param name="speechReady">Whether the speech host was ready at preparation.</param>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The start message.</returns>
    public static PrepareProgramme Window(bool speechReady = true, string programmeId = "2026-12-15") =>
        new(programmeId, new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero), speechReady);

    /// <summary>An item of the feed.</summary>
    /// <param name="key">The last segment of its id.</param>
    /// <param name="title">The title.</param>
    /// <param name="lead">The lead.</param>
    /// <returns>The item.</returns>
    public static FeedItem Item(string key, string title, string lead = "A lead.") =>
        new("https://feed.example/" + key, DirectorTestHost.MainichiFeedId, DirectorTestHost.MainichiSourceName, title, lead, Now.AddHours(-1), Now.AddMinutes(-30), "https://feed.example/" + key);

    /// <summary>Starts the servers and the host.</summary>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <param name="configure">More changes to the host builder.</param>
    /// <param name="now">The fake time at the start; null for <see cref="Now"/>.</param>
    /// <param name="speechFault">
    /// An exception that the speech client's HTTP pipeline throws, before sending, on each <c>speak</c> request that carries a placeholder
    /// English text of <see cref="PairPoolSeed"/>: the first English call of the pairs executor and its retry fail, and the executor sends
    /// no English call after a failed one. Every other request passes. Null for no fault.
    /// </param>
    /// <returns>The rig.</returns>
    public static async Task<ProgrammeRig> StartAsync(Action<IDictionary<string, string?>>? adjust = null, Action<WebApplicationBuilder>? configure = null, DateTimeOffset? now = null, Exception? speechFault = null)
    {
        TrackingTimeProvider time = new(now ?? Now);
        FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        FakeModelServer model = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech.BaseUrl,
            new FakeAudioPlayer(),
            time,
            adjust: values =>
            {
                values[WriterSettings.BaseUrlKey] = model.BaseUrl.ToString();
                adjust?.Invoke(values);
            },
            configure: builder =>
            {
                if (speechFault is not null)
                {
                    builder.Services.AddHttpClient(SpeechClient.HttpClientName).AddHttpMessageHandler(() => new SpeechFaultHandler(speechFault));
                }

                configure?.Invoke(builder);
            }).ConfigureAwait(false);
        return new ProgrammeRig(host, speech, model, time);
    }

    /// <summary>Runs one preparation through the host's runner with the window of <see cref="Window"/> (start 07:00, hard out 22:00).</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token; null for the test's token.</param>
    /// <returns>The outcome.</returns>
    public Task<ProgrammeOutcome> RunAsync(string programmeId = "2026-12-15", CancellationToken? cancellationToken = null)
    {
        PrepareProgramme window = Window(programmeId: programmeId);
        return this.Services.GetRequiredService<PreparationRunner>().RunAsync(window.ProgrammeId, window.StartAt, window.HardOutAt, cancellationToken ?? TestContext.Current.CancellationToken);
    }

    /// <summary>Creates an executor with its dependencies from the host.</summary>
    /// <typeparam name="T">The executor type.</typeparam>
    /// <param name="id">The executor id.</param>
    /// <returns>The executor.</returns>
    public T Create<T>(string id) => ActivatorUtilities.CreateInstance<T>(this.Services, id);

    /// <summary>
    /// Sends a news result and then a pairs result to one new <see cref="RunningOrderExecutor"/> through one context, as the workflow
    /// delivers them in two supersteps, and returns the one outcome that the executor yielded.
    /// </summary>
    /// <param name="news">The news result.</param>
    /// <param name="pairs">The pairs result.</param>
    /// <param name="context">The workflow context; null for one with the window of <see cref="Window"/>.</param>
    /// <param name="cancellationToken">The run token; null for the test's token.</param>
    /// <returns>The outcome.</returns>
    public async Task<ProgrammeOutcome> RunningOrderAsync(SegmentResult news, SegmentResult pairs, FakeWorkflowContext? context = null, CancellationToken? cancellationToken = null)
    {
        RunningOrderExecutor executor = this.Create<RunningOrderExecutor>(ProgrammeWorkflow.RunningOrderId);
        context ??= new FakeWorkflowContext(Window());
        await executor.HandleAsync(news, context, cancellationToken ?? TestContext.Current.CancellationToken).ConfigureAwait(false);
        await executor.HandleAsync(pairs, context, cancellationToken ?? TestContext.Current.CancellationToken).ConfigureAwait(false);
        return Assert.IsType<ProgrammeOutcome>(Assert.Single(context.Outputs));
    }

    /// <summary>Stores items in the feed's item store.</summary>
    /// <param name="items">The items.</param>
    /// <returns>A task that completes when they are stored.</returns>
    public Task StoreAsync(params FeedItem[] items) =>
        this.Services.GetRequiredService<ItemStore>().MergeAsync(DirectorTestHost.MainichiFeedId, items, TestContext.Current.CancellationToken);

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Host.Dispose();
        this.Model.Dispose();
        this.Speech.Dispose();
        this.Time.Dispose();
    }

    /// <summary>Throws the rig's fault on each request whose body holds a placeholder English text.</summary>
    private sealed class SpeechFaultHandler(Exception fault) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null
                && (await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Contains(PairPoolSeed.EnglishPrefix, StringComparison.Ordinal))
            {
                throw fault;
            }

            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }
}
