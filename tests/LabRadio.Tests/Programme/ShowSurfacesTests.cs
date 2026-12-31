// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Display;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>
/// The spoken link, the page, the display, the credit, the publisher link and the gain of an episode are those of its show in the
/// configuration. Two shows follow the podcast feed of the test feed list, each with values of its own; the episode entry of the
/// podcast result has an older credit and publisher link. The gain of podcast episodes is -9 dB.
/// </summary>
public sealed class ShowSurfacesTests
{
    private const string BlockId = "2026-12-15T0700";
    private const string ShowA = "show-a";
    private const string ShowB = "show-b";
    private const string OldCredit = "Old credit line";
    private const string OldPublisherLink = "https://old.example/show";
    private const string EpisodeId = "https://podcast.example/episodes/1";
    private static readonly string s_episodeKey = new('9', 64);

    private static SegmentResult NewsOmitted { get; } = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    private static SegmentResult PairsOmitted { get; } = new(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, []);

    /// <summary>The spoken link names the title and the publisher of the show.</summary>
    /// <param name="feedId">The feed id of the show.</param>
    /// <param name="expected">The expected text.</param>
    [Theory]
    [InlineData(ShowA, "And now, Title of show-a, from Publisher of show-a.")]
    [InlineData(ShowB, "And now, Title of show-b, from Publisher of show-b.")]
    public async Task HandleAsync_EpisodeOfAShow_SpeaksTheLinkOfTheShowAsync(string feedId, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, feedId);

        // Assert
        Assert.Equal(expected, Assert.Single(order.Entries, e => e.Kind == EntryKind.Link).DisplayText);
        Assert.Contains(expected, rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>The credit of the episode entry is the credit line of the show.</summary>
    /// <param name="feedId">The feed id of the show.</param>
    /// <param name="expected">The expected credit.</param>
    [Theory]
    [InlineData(ShowA, "Credit line of show-a")]
    [InlineData(ShowB, "Credit line of show-b")]
    public async Task HandleAsync_EpisodeOfAShow_HasTheCreditOfTheShowAsync(string feedId, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, feedId);

        // Assert
        Assert.Equal(expected, Episode(order).Credit);
    }

    /// <summary>The publisher link of the episode entry is that of the show.</summary>
    /// <param name="feedId">The feed id of the show.</param>
    /// <param name="expected">The expected link.</param>
    [Theory]
    [InlineData(ShowA, "https://publisher.show-a.example/show")]
    [InlineData(ShowB, "https://publisher.show-b.example/show")]
    public async Task HandleAsync_EpisodeOfAShow_HasThePublisherLinkOfTheShowAsync(string feedId, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, feedId);

        // Assert
        Assert.Equal(expected, Episode(order).PublisherLink);
    }

    /// <summary>The gain of the episode entry is the gain of podcast episodes plus the gain of the show; the other entries keep the speech gain.</summary>
    /// <param name="feedId">The feed id of the show.</param>
    /// <param name="expected">The expected gain in dB.</param>
    [Theory]
    [InlineData(ShowA, -12)]
    [InlineData(ShowB, -15.5)]
    public async Task HandleAsync_EpisodeOfAShow_AddsTheGainOfTheShowAsync(string feedId, double expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, feedId);

        // Assert
        Assert.Equal([0, 0, expected, 0], order.Entries.Select(e => e.GainDb));
    }

    /// <summary>The page shows the title, the credit and the publisher link of the show, and nothing of the older values.</summary>
    /// <param name="feedId">The feed id of the show.</param>
    /// <param name="text">The expected text of the podcast unit.</param>
    /// <param name="link">The expected link.</param>
    [Theory]
    [InlineData(ShowA, "On the room speaker only: Title of show-a: Placeholder episode 1. Credit line of show-a. https://publisher.show-a.example/show", "https://publisher.show-a.example/show")]
    [InlineData(ShowB, "On the room speaker only: Title of show-b: Placeholder episode 1. Credit line of show-b. https://publisher.show-b.example/show", "https://publisher.show-b.example/show")]
    public async Task Page_EpisodeOfAShow_ShowsTheValuesOfTheShowAsync(string feedId, string text, string link)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await StationRig.RecordsAsync(rig.Host.StateRoot, StationRig.Started(await OrderAsync(rig, feedId)));

        // Act
        XDocument page = await LanPageRig.PageAsync(rig.Host);

        // Assert
        XElement episode = Assert.Single(LanPageRig.With(page, "data-room-speaker-only"));
        Assert.Equal(text, episode.Value);
        Assert.Equal(link, Assert.Single(episode.Elements("a")).Attribute("href")!.Value);
        Assert.Contains("Podcast: Credit line of " + feedId, Assert.Single(LanPageRig.With(page, "data-credits")).Value, StringComparison.Ordinal);
        Assert.DoesNotContain(OldCredit, page.ToString(), StringComparison.Ordinal);
    }

    /// <summary>While the episode is on air the display gets the title and the credit of the show.</summary>
    /// <param name="feedId">The feed id of the show.</param>
    /// <param name="expected">The expected entry.</param>
    [Theory]
    [InlineData(ShowA, """{"kind":"episode","text":"Title of show-a: Placeholder episode 1","japanese":null,"english":null,"credit":"Credit line of show-a"}""")]
    [InlineData(ShowB, """{"kind":"episode","text":"Title of show-b: Placeholder episode 1","japanese":null,"english":null,"credit":"Credit line of show-b"}""")]
    public async Task GetDisplay_EpisodeOfAShow_GivesTheValuesOfTheShowAsync(string feedId, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        RunningOrder order = await OrderAsync(rig, feedId);
        using DisplayStateTests.Air air = await DisplayStateTests.Air.StartAsync(order, Episode(order).Index);

        // Act
        string body = await DisplayStateTests.ReadAsync(air.Host);

        // Assert
        using JsonDocument state = JsonDocument.Parse(body);
        Assert.Equal(expected, state.RootElement.GetProperty("entry").GetRawText());
    }

    /// <summary>The lowest gain of podcast episodes and the lowest gain of a show give -80 dB, which the player still gets as a volume above 0.</summary>
    [Fact]
    public async Task HandleAsync_BothGainsAtTheLowerLimit_PlaysAtTheirSumAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(podcastGain: "-40", gainOfA: -40);
        FakeAudioPlayer runner = new();
        using PlayoutRig playout = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);

        // Act
        RunningOrder order = await OrderAsync(rig, ShowA);
        await playout.WriteAsync(order);
        await playout.AirAsync();

        // Assert
        Assert.Equal(-80, Episode(order).GainDb);
        string file = playout.Paths.EpisodeFile(s_episodeKey);
        IReadOnlyList<string> play = Assert.Single(runner.Starts, s => s.Arguments.Contains(file)).Arguments;
        Assert.Equal("0.0001", play[play.ToList().IndexOf("--volume") + 1]);
    }

    /// <summary>The episode entry names its show; no other entry does.</summary>
    [Fact]
    public async Task HandleAsync_EpisodeOfAShow_NamesTheShowOnTheEpisodeOnlyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, ShowB);

        // Assert
        Assert.Equal([null, null, ShowB, null], order.Entries.Select(e => e.FeedId));
    }

    /// <summary>The running order says that an episode is a replay when the podcast result does, on the episode only and not in the spoken link.</summary>
    /// <param name="replay">Whether the episode aired before.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_Replay_IsMarkedOnTheEpisodeOnlyAsync(bool replay)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, ShowA, replay);

        // Assert
        Assert.Equal([false, false, replay, false], order.Entries.Select(e => e.Replay));
        Assert.Equal("And now, Title of show-a, from Publisher of show-a.", Assert.Single(order.Entries, e => e.Kind == EntryKind.Link).DisplayText);
    }

    /// <summary>An episode entry without a feed id is of the first dated show, also when a lasting show is before it in the list.</summary>
    [Fact]
    public async Task HandleAsync_EpisodeWithoutAFeedId_TakesTheFirstDatedShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            DirectorTestHost.AddDayBlock(values);
            values[TimetableSettings.ShowKey(0, 0)] = ShowA;
            DirectorTestHost.AddShow(values, 2, Lasting(ShowA));
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(ShowB) with { Gain = -6.5 });
        });

        // Act
        RunningOrder order = await OrderAsync(rig, feedId: null);

        // Assert
        Assert.Equal("And now, Title of show-b, from Publisher of show-b.", Assert.Single(order.Entries, e => e.Kind == EntryKind.Link).DisplayText);
        RunningOrderEntry episode = Episode(order);
        Assert.Equal(("Credit line of show-b", "https://publisher.show-b.example/show", -15.5), (episode.Credit, episode.PublisherLink, episode.GainDb));
    }

    /// <summary>
    /// An episode of a show that is not in the feed list, or that has the id of a news feed, airs with the credit and the link of its
    /// entry and the gain of podcast episodes, without a spoken link.
    /// </summary>
    /// <param name="feedId">The feed id.</param>
    [Theory]
    [InlineData("removed-show")]
    [InlineData("mainichi-en")]
    public async Task HandleAsync_ShowNotConfigured_KeepsTheValuesOfTheEntryAsync(string feedId)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        RunningOrder order = await OrderAsync(rig, feedId);

        // Assert
        Assert.Equal([EntryKind.Ident, EntryKind.Episode, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        RunningOrderEntry episode = Episode(order);
        Assert.Equal((OldCredit, OldPublisherLink, -9.0, feedId), (episode.Credit, episode.PublisherLink, episode.GainDb, episode.FeedId));
        Assert.Contains($"Show {feedId} is not configured: its episode airs without a link.", rig.Host.Logs.Messages);
    }

    /// <summary>An episode whose stored record has an older title, credit and link of its show airs with those of the configuration.</summary>
    [Fact]
    public async Task HandleAsync_RecordWithOldShowFields_TakesTheConfiguredOnesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, storedFrames: 25) with { Show = "Old show", Credit = OldCredit, PublisherLink = OldPublisherLink });

        // Act
        SegmentResult podcast = await rig.CandidateAsync(ProgrammeRig.Window());
        await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, podcast, new FakeWorkflowContext(ProgrammeRig.Window(programmeId: BlockId)));

        // Assert
        RunningOrderEntry episode = Episode(await ReadAsync(rig));
        Assert.Equal(("Example Show: Placeholder episode 1", "Example credit line", "https://publisher.example/show"), (episode.DisplayText, episode.Credit, episode.PublisherLink));
    }

    /// <summary>Starts a rig with a lasting and a dated show after the podcast feed of the test feed list.</summary>
    private static Task<ProgrammeRig> StartAsync(string podcastGain = "-9", double gainOfA = -3) =>
        ProgrammeRig.StartAsync(values =>
        {
            DirectorTestHost.AddDayBlock(values);
            values["LabRadio:Playback:Gain:Podcast"] = podcastGain;
            DirectorTestHost.AddShow(values, 3, Lasting(ShowA) with { Gain = gainOfA });
            DirectorTestHost.AddShow(values, 4, DirectorTestHost.Show(ShowB) with { Gain = -6.5 });
        });

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>Builds the running order of a programme with one episode of a show and no other segment.</summary>
    private static async Task<RunningOrder> OrderAsync(ProgrammeRig rig, string? feedId, bool replay = false)
    {
        SegmentEntry episode = new(EntryKind.Episode, s_episodeKey, 659.5, "Title of " + feedId + ": Placeholder episode 1", OldCredit, [EpisodeId], OldPublisherLink, feedId, replay);
        await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, new SegmentResult(SegmentKind.Podcast, SegmentStatus.Ready, null, [episode]), new FakeWorkflowContext(ProgrammeRig.Window(programmeId: BlockId))).ConfigureAwait(false);
        return await ReadAsync(rig).ConfigureAwait(false);
    }

    private static RunningOrderEntry Episode(RunningOrder order) => Assert.Single(order.Entries, e => e.Kind == EntryKind.Episode);

    private static async Task<RunningOrder> ReadAsync(ProgrammeRig rig) =>
        (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(BlockId, TestContext.Current.CancellationToken).ConfigureAwait(false))!;
}
