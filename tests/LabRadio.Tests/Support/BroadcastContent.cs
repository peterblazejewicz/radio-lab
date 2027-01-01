// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>What a <see cref="SimulatedBroadcast"/> has to air: three lasting shows and a dated one, each on hosts of its own, news and sentence pairs.</summary>
internal sealed class BroadcastContent
{
    /// <summary>The index of the first show in the feed list, after the two news feeds.</summary>
    private const int FirstShowEntry = 2;

    /// <summary>The highest number of an episode of a lasting show; a bulletin has a higher one.</summary>
    private const int LastEpisode = 300;

    /// <summary>The length of a bulletin.</summary>
    private const int BulletinSeconds = 300;

    /// <summary>The first day on which an episode of the archive aired.</summary>
    private static readonly DateTimeOffset s_airedFrom = new(2026, 12, 1, 7, 0, 0, TimeSpan.Zero);

    /// <summary>Gets the lasting shows.</summary>
    public static IReadOnlyList<FeedDefinition> Shows { get; } =
        [.. new[] { "show-a", "show-b", "show-c" }.Select(id => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null })];

    /// <summary>Gets the dated show, whose newest bulletin takes the place of the news.</summary>
    public static FeedDefinition BulletinShow { get; } = DirectorTestHost.Show("show-news");

    /// <summary>Gets fourteen episodes of 26 minutes; a block of an hour can take two.</summary>
    public static IReadOnlyList<(int Number, int Seconds)> LongEpisodes { get; } = [.. Enumerable.Range(1, 14).Select(n => (n, 26 * 60))];

    /// <summary>Gets the episodes that fill the rest of the blocks: some of three to six minutes, others of about one minute.</summary>
    public static IReadOnlyList<(int Number, int Seconds)> ShortEpisodes { get; } =
        [.. Enumerable.Range(1, 18).Select(n => (100 + n, 180 + (10 * n))), .. Enumerable.Range(1, 30).Select(n => (200 + n, 60 + n))];

    /// <summary>Gets the briefs of the writer, each of another text, so that each story has audio of its own; more than a day has stories.</summary>
    public static WriterStep[] Briefs { get; } =
    [
        .. from place in new[] { "hall", "garden", "library", "bridge", "market", "museum", "park", "school" }
           from season in new[] { "spring", "summer", "autumn", "winter" }
           select WriterStep.Reply($"The {place} opens in {season}."),
    ];

    /// <summary>Gets the number of sentence pairs in the pool.</summary>
    public int Pairs { get; init; } = 300;

    /// <summary>Gets the episodes that have aired on earlier days, with their files.</summary>
    public List<(int Number, int Seconds)> Aired { get; } = [];

    /// <summary>Gets the episodes that the feeds of the shows have new.</summary>
    public List<(int Number, int Seconds)> New { get; } = [];

    /// <summary>Gets a value indicating whether an earlier read of the feeds has stored the records of the new episodes, so that a preparation at the start finds them.</summary>
    public bool IsNewKnown { get; init; }

    /// <summary>Gets the stories that the first news feed gives, one list for each fetch; the last one goes on.</summary>
    public IReadOnlyList<FeedItem[]> News { get; init; } = [[]];

    /// <summary>Gets the bulletins that are new in the feed of the dated show, one list for each fetch; the feed keeps them, and later fetches find no new one.</summary>
    public IReadOnlyList<(int Number, DateTimeOffset PublishedAt)[]> Bulletins { get; init; } = [];

    /// <summary>Gets the episode meter, which knows the length of each new episode.</summary>
    public FakeEpisodeMeter Meter { get; } = new();

    /// <summary>The show of an episode or a bulletin.</summary>
    /// <param name="number">The number of the episode.</param>
    /// <returns>The show.</returns>
    public static FeedDefinition ShowOf(int number) => number > LastEpisode ? BulletinShow : Shows[number % Shows.Count];

    /// <summary>The stories of a day: at each fetch eight that the one before it did not have.</summary>
    /// <param name="start">The time of the first fetch; the next ones follow at the interval of the first news feed.</param>
    /// <returns>The stories of each fetch.</returns>
    public static FeedItem[][] NewStories(DateTimeOffset start) =>
        [.. Enumerable.Range(0, 8).Select(fetch => Enumerable.Range(1, 8).Select(n => Item((8 * fetch) + n, start.AddHours(3 * fetch).AddMinutes(-n))).ToArray())];

    /// <summary>A news item.</summary>
    /// <param name="number">Its number, which makes its title and link its own.</param>
    /// <param name="publishedAt">The time of its publication.</param>
    /// <returns>The item.</returns>
    private static FeedItem Item(int number, DateTimeOffset publishedAt)
    {
        string text = number.ToString(CultureInfo.InvariantCulture);
        return ProgrammeRig.Item("story-" + text, $"Reading room {text} opens") with { PublishedAt = publishedAt };
    }

    /// <summary>Writes the shows in place of that of the test feed list.</summary>
    /// <param name="values">The configuration values.</param>
    public static void AddShows(IDictionary<string, string?> values)
    {
        foreach ((int index, FeedDefinition show) in Shows.Append(BulletinShow).Index())
        {
            DirectorTestHost.AddShow(values, FirstShowEntry + index, show);
        }
    }

    /// <summary>Writes the content into a state root and gives the server the bodies of the feeds and the files of the new episodes.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="server">The server of the feeds and the enclosures.</param>
    /// <returns>A task that completes when the content is there.</returns>
    public async Task SeedAsync(string stateRoot, FakeClipServer server)
    {
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(stateRoot, [.. Enumerable.Range(1, this.Pairs).Select(n => (9000000L + n, 1 + (n % 20)))]).ConfigureAwait(false);

        // As the episodes, the clips are shorter than what the record says, which is what a play takes.
        await PairPoolSeed.WritePoolAsync(stateRoot, pairs.Select(p => JsonSerializer.Serialize(p with { Seconds = 4 }, RecordJson.Options))).ConfigureAwait(false);
        foreach (FeedDefinition show in Shows)
        {
            EpisodeRecord[] aired = [.. this.Aired.Where(e => ShowOf(e.Number) == show).Select(e => Episode(e.Number, e.Seconds, storedFrames: 25) with { Seconds = e.Seconds })];
            EpisodeRecord[] listed = [.. this.New.Where(e => ShowOf(e.Number) == show).Select(e => Episode(e.Number, e.Seconds, storedFrames: null))];
            await EpisodeStoreSeed.WriteShowAsync(stateRoot, show.Id, this.IsNewKnown ? [.. aired, .. listed] : aired).ConfigureAwait(false);
            server.Script(show.Url.Host + show.Url.AbsolutePath, Feed(FeedBodies.Podcast(listed)));
        }

        foreach ((int number, int seconds) in this.New.Concat(this.Bulletins.SelectMany(b => b).Select(b => (b.Number, BulletinSeconds))))
        {
            Uri url = UrlOf(number);
            server.Script(url.AbsolutePath, ClipAnswer.Bytes(GeneratedMp3.Build(25, "episode " + number)));
            this.Meter.Script(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url.ToString()))) + ".part.mp3", seconds);
        }

        for (int index = 0; index < this.Aired.Count; index++)
        {
            DateTimeOffset at = s_airedFrom.AddMinutes(index);
            await EpisodeStoreSeed.AsRunShowAsync(stateRoot, "2026-12-01T0700", at, ShowOf(this.Aired[index].Number).Id, EpisodeStoreSeed.EpisodeId(this.Aired[index].Number), index: index).ConfigureAwait(false);
        }

        await JsonLines.AppendAsync(new StateRootPaths(stateRoot).GateResults, new GateResult("https://feed.example/story-0", GateVerdict.Pass, null, null, 0, "2026-12-01T0700", DirectorTestHost.MainichiFeedId, s_airedFrom), TestContext.Current.CancellationToken).ConfigureAwait(false);

        // More answers than a day has fetches.
        const int Fetches = 24;
        for (int fetch = 0; fetch < Fetches; fetch++)
        {
            server.Script("feed.example/rss", Feed(FeedBodies.News(this.News[Math.Min(fetch, this.News.Count - 1)])));
            server.Script("news.example/rss", Feed(FeedBodies.News()));
            EpisodeRecord[] bulletins = [.. this.Bulletins.Take(fetch + 1).SelectMany(b => b).Select(b => Episode(b.Number, BulletinSeconds, storedFrames: null) with { PublishedAt = b.PublishedAt })];
            server.Script(BulletinShow.Url.Host + BulletinShow.Url.AbsolutePath, Feed(FeedBodies.Podcast(bulletins)));
        }

        EpisodeRecord Episode(int number, int seconds, int? storedFrames) =>
            EpisodeStoreSeed.Episode(stateRoot, number, UrlOf(number), s_airedFrom.AddDays(storedFrames is null ? 13 : 0), seconds, storedFrames, "episode " + number, ShowOf(number));
    }

    private static Uri UrlOf(int number) => ProgrammeRig.EnclosureUrl(ShowOf(number).EnclosureHosts[0], number + ".mp3");

    private static ClipAnswer Feed(string body) => ClipAnswer.Bytes(Encoding.UTF8.GetBytes(body), "application/rss+xml");
}
