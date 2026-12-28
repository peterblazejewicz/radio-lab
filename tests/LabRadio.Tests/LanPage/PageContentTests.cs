// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the content of the page: the units, the pairs, the podcast, the credits and the marks.</summary>
public sealed class PageContentTests
{
    private const string Kokoro = "English voice: Kokoro, a synthetic voice, https://huggingface.co/hexgrad/Kokoro-82M, Apache-2.0";

    /// <summary>Each unit is one section with its number and kind, in running-order order, and each entry shows its display text.</summary>
    [Fact]
    public async Task Page_Units_AreSectionsInRunningOrderOrderAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        IReadOnlyList<XElement> units = LanPageRig.With(page, "data-unit");
        Assert.All(units, u => Assert.Equal("section", u.Name.LocalName));
        Assert.Equal(["0:ident", "1:news", "2:pairs", "3:podcast", "4:sign_off"], units.Select(u => u.Attribute("data-unit")!.Value + ":" + u.Attribute("data-kind")!.Value));
        XElement item = Assert.Single(LanPageRig.With(page, "data-entry"), e => e.Attribute("data-entry")!.Value == "3");
        Assert.Equal(LanPageRig.NewsItemText, item.Value);
        Assert.Equal("1", item.Parent!.Attribute("data-unit")!.Value);
    }

    /// <summary>Each pair is one block with its Japanese in a <c>lang="ja"</c> paragraph and its English after it.</summary>
    [Fact]
    public async Task Page_Pairs_ShowTheJapaneseAndTheEnglishAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        IReadOnlyList<XElement> pairs = LanPageRig.With(page, "data-pair");
        Assert.Equal(["1001", "1002"], pairs.Select(p => p.Attribute("data-pair")!.Value));
        XElement[] lines = [.. pairs[0].Elements("p")];
        Assert.Equal("ja", lines[0].Attribute("lang")!.Value);
        Assert.Equal(LanPageRig.FirstJapanese, lines[0].Value);
        Assert.Null(lines[1].Attribute("lang"));
        Assert.Equal(LanPageRig.FirstEnglish, lines[1].Value);
        Assert.Equal("2", pairs[0].Parent!.Attribute("data-unit")!.Value);
    }

    /// <summary>
    /// A Japanese-only pairs unit shows each pair's English from the pair pool, looked up by pair id; a pair that is not in the pool
    /// shows its Japanese only. The English shows also when the pair's clip in the pool is no longer valid.
    /// </summary>
    /// <param name="validClip">Whether the pool clip of the pair is valid.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Page_JapaneseOnlyPairs_ShowTheEnglishFromThePoolAsync(bool validClip)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await PairPoolSeed.WriteAsync(host.StateRoot, [(1001, 6)], wrongRiffSize: validClip ? null : 1001);
        RunningOrder order = LanPageRig.Programme();
        order = order with { Entries = [.. order.Entries.Where(e => e.Kind != EntryKind.PairEnglish).Select((e, i) => e with { Index = i })] };
        await LanPageRig.WriteAsync(host, order);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        IReadOnlyList<XElement> pairs = LanPageRig.With(page, "data-pair");
        Assert.Equal(["1001", "1002"], pairs.Select(p => p.Attribute("data-pair")!.Value));
        Assert.Equal([LanPageRig.FirstJapanese, "Placeholder sentence 1001."], pairs[0].Elements("p").Where(p => p.Attribute("data-credit") is null).Select(p => p.Value));
        Assert.Equal(["雨です。"], pairs[1].Elements("p").Where(p => p.Attribute("data-credit") is null).Select(p => p.Value));
    }

    /// <summary>A pair sentence with no pair id is left out of the page; the other entries still show.</summary>
    [Fact]
    public async Task Page_PairEntryWithoutPairId_IsLeftOutAsync()
    {
        // Arrange
        RunningOrder order = LanPageRig.Programme();
        order = order with { Entries = [.. order.Entries.Select(e => e.Index == 7 ? e with { RefIds = [] } : e)] };
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, order);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        IReadOnlyList<XElement> pairs = LanPageRig.With(page, "data-pair");
        Assert.Equal(["1001", "1002"], pairs.Select(p => p.Attribute("data-pair")!.Value));
        Assert.Equal(["It is raining."], pairs[1].Elements("p").Where(p => p.Attribute("data-credit") is null).Select(p => p.Value));
        Assert.DoesNotContain("雨です。", page.Root!.Value, StringComparison.Ordinal);
        Assert.Equal(["0", "1", "2", "3", "4", "9", "11"], LanPageRig.With(page, "data-entry").Select(e => e.Attribute("data-entry")!.Value));
    }

    /// <summary>The podcast unit shows the show and episode title, the credit and the https publisher link, marked room speaker only.</summary>
    [Fact]
    public async Task Page_Podcast_IsMarkedRoomSpeakerOnlyWithItsCreditAndLinkAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement podcast = Assert.Single(LanPageRig.With(page, "data-room-speaker-only"));
        Assert.Equal("3", podcast.Parent!.Attribute("data-unit")!.Value);
        Assert.Contains(LanPageRig.EpisodeText, podcast.Value, StringComparison.Ordinal);
        Assert.Contains(LanPageRig.EpisodeCredit, podcast.Value, StringComparison.Ordinal);
        XElement link = Assert.Single(podcast.Elements("a"));
        Assert.Equal(LanPageRig.PublisherLink, link.Attribute("href")!.Value);
        Assert.Equal("noreferrer", link.Attribute("rel")!.Value);
    }

    /// <summary>The text of an episode that aired before starts with the word that marks a repeat; the text of any other one does not.</summary>
    /// <param name="replay">Whether the episode aired before.</param>
    /// <param name="start">The expected start of the podcast unit, before the text of the episode.</param>
    [Theory]
    [InlineData(true, "On the room speaker only: Repeat: ")]
    [InlineData(false, "On the room speaker only: ")]
    public async Task Page_Replay_IsMarkedAsARepeatAsync(bool replay, string start)
    {
        // Arrange
        RunningOrder order = LanPageRig.Programme();
        order = order with { Entries = [.. order.Entries.Select(e => e.Kind == EntryKind.Episode ? e with { Replay = replay } : e)] };
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, order);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement podcast = Assert.Single(LanPageRig.With(page, "data-room-speaker-only"));
        Assert.StartsWith(start + LanPageRig.EpisodeText, podcast.Value, StringComparison.Ordinal);
    }

    /// <summary>Each pair carries its Tatoeba credit line with the audio and the text licence; the credits footer repeats it.</summary>
    [Fact]
    public async Task Page_PairCredit_IsTheTatoebaLineWithBothLicencesAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement credit = Assert.Single(LanPageRig.With(page, "data-pair")[0].Elements("p"), p => p.Attribute("data-credit") is not null);
        Assert.Equal(LanPageRig.FirstPairCredit, credit.Value);
        Assert.Contains("CC BY 4.0", credit.Value, StringComparison.Ordinal);
        Assert.Contains("CC BY 2.0 FR", credit.Value, StringComparison.Ordinal);
        Assert.Contains(Assert.Single(LanPageRig.With(page, "data-credits")).Elements("p"), p => p.Value == LanPageRig.FirstPairCredit);
    }

    /// <summary>The credits footer names the source of the news feed.</summary>
    [Fact]
    public async Task Page_Credits_NameTheFeedSourceAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement footer = Assert.Single(LanPageRig.With(page, "data-credits"));
        Assert.Equal("footer", footer.Name.LocalName);
        Assert.Contains(footer.Elements("p"), p => p.Value.Contains(LanPageRig.NewsSource, StringComparison.Ordinal));
    }

    /// <summary>The credits footer holds the fixed Kokoro line.</summary>
    [Fact]
    public async Task Page_Credits_HoldTheKokoroLineAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Contains(Assert.Single(LanPageRig.With(page, "data-credits")).Elements("p"), p => p.Value == Kokoro);
    }

    /// <summary>A news fallback in the segment summary marks the news as an earlier bulletin.</summary>
    [Fact]
    public async Task Page_NewsFallback_IsMarkedAsAnEarlierBulletinAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(), LanPageRig.Summary(LanPageRig.ProgrammeId, news: SegmentStatus.Fallback));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement mark = Assert.Single(LanPageRig.With(page, "data-fallback"));
        Assert.Equal("Earlier bulletin", mark.Value);
        Assert.Equal("news", mark.Parent!.Attribute("data-kind")!.Value);
    }

    /// <summary>With two news units, the earlier-bulletin mark is on the first news unit only.</summary>
    [Fact]
    public async Task Page_NewsFallbackWithTwoNewsUnits_IsMarkedOnTheFirstOnlyAsync()
    {
        // Arrange
        RunningOrder order = LanPageRig.Programme();
        RunningOrderEntry second = order.Entries[3] with { Unit = 2, DisplayText = "A second item.", RefIds = ["https://news.example/2"] };
        RunningOrderEntry[] entries = [.. order.Entries.Take(4), second, .. order.Entries.Skip(4).Select(e => e with { Unit = e.Unit + 1 })];
        order = order with { Entries = [.. entries.Select((e, i) => e with { Index = i })] };
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, order, LanPageRig.Summary(LanPageRig.ProgrammeId, news: SegmentStatus.Fallback));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal(["1", "2"], LanPageRig.With(page, "data-kind").Where(u => u.Attribute("data-kind")!.Value == "news").Select(u => u.Attribute("data-unit")!.Value));
        Assert.Equal("1", Assert.Single(LanPageRig.With(page, "data-fallback")).Parent!.Attribute("data-unit")!.Value);
    }

    /// <summary>An omitted segment in the segment summary is named with its kind.</summary>
    [Fact]
    public async Task Page_OmittedSegment_IsNamedWithItsKindAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(), LanPageRig.Summary(LanPageRig.ProgrammeId, podcast: SegmentStatus.Omitted));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement omitted = Assert.Single(LanPageRig.With(page, "data-omitted"));
        Assert.Equal("podcast", omitted.Attribute("data-omitted")!.Value);
        Assert.Contains("podcast", omitted.Value, StringComparison.Ordinal);
    }

    /// <summary>A development run shows its id with "development run" in the heading.</summary>
    [Fact]
    public async Task Page_DevelopmentRun_IsMarkedInTheHeadingAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme("2026-12-15.1"));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement heading = Assert.Single(LanPageRig.With(page, "data-programme-id"));
        Assert.Equal("h1", heading.Name.LocalName);
        Assert.Equal("2026-12-15.1", heading.Attribute("data-programme-id")!.Value);
        Assert.Contains("2026-12-15.1", heading.Value, StringComparison.Ordinal);
        Assert.Contains("development run", heading.Value, StringComparison.Ordinal);
    }

    /// <summary>A programme with no segment summary shows no fallback mark and names no omitted segment; a scheduled one is not marked as a development run.</summary>
    [Fact]
    public async Task Page_NoSegmentSummary_ShowsNeitherMarkAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Empty(LanPageRig.With(page, "data-fallback"));
        Assert.Empty(LanPageRig.With(page, "data-omitted"));
        Assert.DoesNotContain("development run", Assert.Single(LanPageRig.With(page, "data-programme-id")).Value, StringComparison.Ordinal);
    }
}
