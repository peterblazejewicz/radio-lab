// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the audio playlist of the page: one element per speech or Tatoeba entry by unit, and none for the podcast.</summary>
public sealed class AudioPlaylistTests
{
    private const string AudioRoute = "/page/audio/";

    /// <summary>
    /// Each speech and Tatoeba entry has one audio element with controls, no preload and its key's route, in running-order order,
    /// inside the section of its unit.
    /// </summary>
    [Fact]
    public async Task Page_Playlist_HoldsOneAudioPerEntryByUnitInOrderAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement[] audio = [.. page.Descendants("audio")];
        Assert.Equal(
            [.. "012345678b".Select(c => AudioRoute + new string(c, 64))],
            audio.Select(a => a.Attribute("src")!.Value));
        Assert.Equal(["0", "1", "1", "1", "2", "2", "2", "2", "2", "4"], audio.Select(a => a.Ancestors("section").Single().Attribute("data-unit")!.Value));
        Assert.All(audio, a => Assert.NotNull(a.Attribute("controls")));
        Assert.All(audio, a => Assert.Equal("none", a.Attribute("preload")!.Value));
    }

    /// <summary>The podcast unit has no audio element, and no element of the page points to the audio of its link or its episode.</summary>
    [Fact]
    public async Task Page_Playlist_HoldsNoPodcastLinkAndNoEpisodeAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        XElement podcast = Assert.Single(LanPageRig.With(page, "data-kind"), u => u.Attribute("data-kind")!.Value == "podcast");
        Assert.Empty(podcast.Descendants("audio"));
        string[] sources = [.. page.Descendants().Attributes().Where(a => a.Name.LocalName is "src" or "href").Select(a => a.Value)];
        Assert.DoesNotContain(sources, s => s.Contains(new string('9', 64), StringComparison.Ordinal));
        Assert.DoesNotContain(sources, s => s.Contains(new string('a', 64), StringComparison.Ordinal));
    }

    /// <summary>With speech down the pairs unit holds Japanese clips only, so each pair has the audio of its Japanese entry alone.</summary>
    [Fact]
    public async Task Page_PlaylistWithSpeechDown_HoldsTheJapaneseClipsOnlyAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        RunningOrder order = LanPageRig.Programme();
        order = order with { Entries = [.. order.Entries.Where(e => e.Kind != EntryKind.PairEnglish).Select((e, i) => e with { Index = i })] };
        await LanPageRig.WriteAsync(host, order);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        IReadOnlyList<XElement> pairs = LanPageRig.With(page, "data-pair");
        Assert.Equal([AudioRoute + new string('5', 64)], pairs[0].Descendants("audio").Select(a => a.Attribute("src")!.Value));
        Assert.Equal([AudioRoute + new string('7', 64)], pairs[1].Descendants("audio").Select(a => a.Attribute("src")!.Value));
    }
}
