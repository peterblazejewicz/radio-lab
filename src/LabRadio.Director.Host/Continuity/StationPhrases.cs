// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Threading.Channels;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Stories;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Continuity;

/// <summary>
/// The fixed phrases of the station: the lines that are the same every day, so that a recording of each can wait for its use. It makes
/// each one that has no recording in the background, one after another, at the start of the host and after a question for a missing one.
/// A phrase that cannot be made goes behind the others, and the next try is after a fixed wait, so neither a speech host that is down nor a
/// line that it cannot read costs more than one try for each wait.
/// </summary>
/// <param name="phrases">The phrase index.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="services">The services: the speech client and the downloader are built for each phrase.</param>
/// <param name="feeds">The feed list, which gives the shows and the sources.</param>
/// <param name="stories">The list of the recorded stories.</param>
/// <param name="director">The director settings: the segment limit of a recording.</param>
/// <param name="time">The clock of the wait after a failure.</param>
/// <param name="logger">The logger.</param>
internal sealed class StationPhrases(
    PhraseIndex phrases,
    NewsroomStatus newsroom,
    IServiceProvider services,
    IOptions<FeedListSettings> feeds,
    StoryStore stories,
    IOptions<DirectorSettings> director,
    TimeProvider time,
    ILogger<StationPhrases> logger) : BackgroundService
{
    /// <summary>The time from a failed try to the next one (policy value).</summary>
    private static readonly TimeSpan s_retryWait = TimeSpan.FromMinutes(1);

    /// <summary>Holds one signal at most: several questions for missing phrases start one look at all of them.</summary>
    private readonly Channel<bool> _missing = Channel.CreateBounded<bool>(1);

    /// <summary>
    /// Lists the texts: ident, sign-off, the link of each lasting show and of each story, the link of each number of pairs, and the
    /// attributions of each source. A dated show airs only as planned, with a link that its preparation makes, so it has none here.
    /// </summary>
    /// <param name="feeds">The configured feeds.</param>
    /// <param name="stories">The recorded stories.</param>
    /// <returns>The texts, in the order in which they are first made.</returns>
    public static IReadOnlyList<string> TextsOf(IReadOnlyList<FeedDefinition> feeds, IReadOnlyList<StoryRecord> stories) =>
    [
        .. new[] { RunningOrderExecutor.Ident, RunningOrderExecutor.SignOff }
            .Concat(feeds.Where(f => f.Kind == ShowKind.Lasting).Select(f => RunningOrderExecutor.PodcastLink(f.ShowTitle!, f.Publisher!)))
            .Concat(stories.Select(s => RunningOrderExecutor.StoryLink(s.TitleEn)))
            .Concat(Enumerable.Range(1, PairSelection.MaxPairs).Select(RunningOrderExecutor.PairsLink))
            .Concat(feeds.Where(f => f.Role == FeedRole.News).Select(f => DateLine.Attribution(f.SourceName)))
            .Concat(feeds.Where(f => f.Role == FeedRole.NewsJapanese).Select(f => DateLine.JapaneseAttribution(f.SourceName))),
    ];

    /// <summary>
    /// Finds the recording of a text and uses its file. It never calls the speech host: when there is none, a fixed phrase is made in the
    /// background.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The recording; null when its file is not there or is longer than a segment may be.</returns>
    public async Task<PhraseEntry?> FindAsync(string text, CancellationToken cancellationToken) =>
        (await this.ReadFinderAsync(cancellationToken).ConfigureAwait(false))(text);

    /// <summary>Reads the phrase index once, for a caller that looks for many texts.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>Does what <see cref="FindAsync"/> does, with the index as it was read.</returns>
    public async Task<Func<string, PhraseEntry?>> ReadFinderAsync(CancellationToken cancellationToken)
    {
        Func<string, PhraseEntry?> lookUp = await phrases.ReadLookupAsync(cancellationToken).ConfigureAwait(false);
        return text =>
        {
            PhraseEntry? recording = this.Airable(lookUp(text));
            if (recording is null)
            {
                this._missing.Writer.TryWrite(true);
            }

            return recording;
        };
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The text that was looked at last is at the end.
        Queue<string> texts = new(TextsOf(feeds.Value.Feeds, stories.Read()));
        bool failing = false;
        try
        {
            while (true)
            {
                string? failure = null;
                try
                {
                    if (await this.NextMissingAsync(texts, stoppingToken).ConfigureAwait(false) is not { } text)
                    {
                        await this._missing.Reader.ReadAsync(stoppingToken).ConfigureAwait(false);

                        // Every text had a recording, so none waits for its turn. The list of the stories can have changed.
                        texts = new(TextsOf(feeds.Value.Feeds, stories.Read()));
                    }
                    else if (!await this.MakeAsync(text, stoppingToken).ConfigureAwait(false))
                    {
                        failure = "no recording";
                    }
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // An exception that leaves the service would stop the host.
                    failure = ex.GetType().Name;
                }

                if (failure is not null)
                {
                    if (!failing)
                    {
                        logger.LogWarning("A fixed phrase was not made ({Failure}); one is tried every {Wait} until it works.", failure, s_retryWait);
                    }

                    await Task.Delay(s_retryWait, time, stoppingToken).ConfigureAwait(false);
                }

                failing = failure is not null;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    /// <summary>Looks at each text once, from the front, and moves it to the end, until one has no recording.</summary>
    private async Task<string?> NextMissingAsync(Queue<string> texts, CancellationToken cancellationToken)
    {
        for (int looked = 0; looked < texts.Count; looked++)
        {
            string text = texts.Dequeue();
            texts.Enqueue(text);
            if (await this.LookupAsync(text, cancellationToken).ConfigureAwait(false) is null)
            {
                return text;
            }
        }

        return null;
    }

    private async Task<bool> MakeAsync(string text, CancellationToken cancellationToken)
    {
        if (await SpeechRendering.RenderAsync(
            services.GetRequiredService<SpeechClient>(),
            services.GetRequiredService<AudioDownloader>(),
            newsroom.NoBlock,
            text,
            cancellationToken).ConfigureAwait(false) is not { } recording)
        {
            return false;
        }

        await phrases.UpdateAsync(text, recording.Id, recording.Seconds, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<PhraseEntry?> LookupAsync(string text, CancellationToken cancellationToken) =>
        this.Airable(await phrases.LookupAsync(text, cancellationToken).ConfigureAwait(false));

    /// <summary>The recording, unless it is longer than a segment may be.</summary>
    private PhraseEntry? Airable(PhraseEntry? recording) =>
        recording is not null && director.Value.AllowsSegment(recording.Seconds) ? recording : null;
}
