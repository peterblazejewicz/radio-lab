// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Podcast;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the episode choice: an episode is eligible when its file is stored or its enclosure was never requested; the newest
/// eligible episode wins, by publication time, else by the time of the first read, then by episode id in ordinal order.
/// </summary>
public sealed class EpisodeChoiceTests
{
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly string s_storedSha = new('a', 64);
    private static readonly string s_missingSha = new('b', 64);

    /// <summary>A requested episode whose file is stored is chosen.</summary>
    [Fact]
    public void Choose_RequestedAndStored_ChoosesIt()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("stored", s_t0, s_t0, requestedAt: s_t0, sha256: s_storedSha)];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, IsStored);

        // Assert
        Assert.Equal("stored", chosen?.EpisodeId);
    }

    /// <summary>An episode whose enclosure was never requested is chosen.</summary>
    [Fact]
    public void Choose_Unrequested_ChoosesIt()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("fresh", s_t0, s_t0)];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, IsStored);

        // Assert
        Assert.Equal("fresh", chosen?.EpisodeId);
    }

    /// <summary>
    /// A newer episode that was requested and has no stored file, with no SHA-256 or with one whose file is gone, is passed over for
    /// an older eligible one; alone it gives no choice.
    /// </summary>
    /// <param name="withSha">Whether the requested record holds a SHA-256 whose file is gone.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_RequestedNotStored_PassesItOver(bool withSha)
    {
        // Arrange
        EpisodeRecord requested = Episode("requested", s_t0.AddHours(1), s_t0, requestedAt: s_t0, sha256: withSha ? s_missingSha : null);
        EpisodeRecord older = Episode("older", s_t0, s_t0);

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose([requested, older], IsStored);
        EpisodeRecord? alone = EpisodeChoice.Choose([requested], IsStored);

        // Assert
        Assert.Equal("older", chosen?.EpisodeId);
        Assert.Null(alone);
    }

    /// <summary>The episode with the latest publication time is chosen, whatever the order of the store.</summary>
    [Fact]
    public void Choose_SeveralPublished_ChoosesTheNewest()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("middle", s_t0.AddHours(1), s_t0),
            Episode("newest", s_t0.AddHours(2), s_t0),
            Episode("oldest", s_t0, s_t0),
        ];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, IsStored);

        // Assert
        Assert.Equal("newest", chosen?.EpisodeId);
    }

    /// <summary>
    /// An episode with no publication time is ordered by the time of its first read: read at 08:00 it beats one published at 07:00
    /// and read at 09:00.
    /// </summary>
    [Fact]
    public void Choose_NoPublicationTime_OrdersByFirstRead()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("published", s_t0.AddHours(1), s_t0.AddHours(3)),
            Episode("unpublished", null, s_t0.AddHours(2)),
        ];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, IsStored);

        // Assert
        Assert.Equal("unpublished", chosen?.EpisodeId);
    }

    /// <summary>Equal times are decided by episode id in ordinal order, so an upper-case id goes before a lower-case one.</summary>
    [Fact]
    public void Choose_EqualTimes_OrdersByEpisodeIdOrdinal()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("a", s_t0, s_t0),
            Episode("C", s_t0, s_t0),
            Episode("B", s_t0, s_t0),
        ];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, IsStored);

        // Assert
        Assert.Equal("B", chosen?.EpisodeId);
    }

    private static bool IsStored(string sha256) => sha256 == s_storedSha;

    private static EpisodeRecord Episode(string id, DateTimeOffset? publishedAt, DateTimeOffset fetchedAt, DateTimeOffset? requestedAt = null, string? sha256 = null) =>
        new(id, "Example Show", "Placeholder episode", "https://podcast.example/" + id + ".mp3", 60, publishedAt, fetchedAt, "Example credit line", "https://publisher.example/show", new DateOnly(2000, 1, 1), requestedAt, sha256);
}
