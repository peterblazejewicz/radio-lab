// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the match of an enclosure URL with a configured enclosure host: an exact name, or the family of a domain.</summary>
public sealed class EnclosureHostRuleTests
{
    private const string Family = "*.cdn.example";

    /// <summary>A family covers each host below its domain, at any depth, also one written in upper case and one in the ASCII form of an international name.</summary>
    /// <param name="url">The enclosure URL.</param>
    [Theory]
    [InlineData("https://media.cdn.example/1.mp3")]
    [InlineData("https://a.b.c.cdn.example/1.mp3")]
    [InlineData("https://MEDIA.CDN.EXAMPLE/1.mp3")]
    [InlineData("https://xn--bcher-kva.cdn.example/1.mp3")]
    public void Matches_HostBelowTheDomain_IsTrue(string url)
    {
        // Arrange
        Uri enclosure = new(url);

        // Act
        bool matches = EnclosureHostRule.Matches(Family, enclosure);

        // Assert
        Assert.True(matches);
    }

    /// <summary>
    /// A family covers no other host: not the domain itself, a name that ends with the same letters, one that only contains the domain,
    /// a name with a final dot, or an IP address.
    /// </summary>
    /// <param name="url">The enclosure URL.</param>
    [Theory]
    [InlineData("https://cdn.example/1.mp3")]
    [InlineData("https://notcdn.example/1.mp3")]
    [InlineData("https://media-cdn.example/1.mp3")]
    [InlineData("https://media.cdn.example.other.example/1.mp3")]
    [InlineData("https://cdn.example./1.mp3")]
    [InlineData("https://media.cdn.example./1.mp3")]
    [InlineData("https://192.0.2.1/1.mp3")]
    [InlineData("https://[2001:db8::1]/1.mp3")]
    public void Matches_HostNotBelowTheDomain_IsFalse(string url)
    {
        // Arrange
        Uri enclosure = new(url);

        // Act
        bool matches = EnclosureHostRule.Matches(Family, enclosure);

        // Assert
        Assert.False(matches);
    }

    /// <summary>
    /// A host written with a character outside ASCII is not covered, although its ASCII form is: one host would have two fetch states,
    /// and a stop of one would not hold the other.
    /// </summary>
    /// <param name="url">The enclosure URL.</param>
    [Theory]
    [InlineData("https://b\u00FCcher.cdn.example/1.mp3")]
    [InlineData("https://\uFF4Dedia.cdn.example/1.mp3")]
    [InlineData("https://media\u3002cdn.example/1.mp3")]
    [InlineData("https://media\u200D.cdn.example/1.mp3")]
    public void Matches_HostNotInAscii_IsFalse(string url)
    {
        // Arrange
        Uri enclosure = new(url);

        // Act
        bool matches = EnclosureHostRule.Matches(Family, enclosure);

        // Assert
        Assert.False(matches);
    }

    /// <summary>A host of 246 characters is covered, one more is not: the file of its fetch state could not be written.</summary>
    /// <param name="length">The length of the host.</param>
    /// <param name="expected">Whether the family covers it.</param>
    [Theory]
    [InlineData(246, true)]
    [InlineData(247, false)]
    [InlineData(254, false)]
    public void Matches_LongHost_IsTrueUpToTheLimit(int length, bool expected)
    {
        // Arrange
        const string Domain = ".cdn.example";
        string labels = string.Concat(Enumerable.Repeat("a.", 100));
        Uri enclosure = new("https://" + labels + new string('b', length - labels.Length - Domain.Length) + Domain + "/1.mp3");

        // Act
        bool matches = EnclosureHostRule.Matches(Family, enclosure);

        // Assert
        Assert.Equal(expected, matches);
    }

    /// <summary>A family of address parts covers no IP address.</summary>
    [Fact]
    public void Matches_AddressThatEndsWithTheText_IsFalse()
    {
        // Arrange
        Uri enclosure = new("https://192.0.2.1/1.mp3");

        // Act
        bool matches = EnclosureHostRule.Matches("*.0.2.1", enclosure);

        // Assert
        Assert.False(matches);
    }

    /// <summary>An exact name covers that host only, in any case of the URL, none below it, and not the host in another spelling.</summary>
    /// <param name="url">The enclosure URL.</param>
    /// <param name="expected">Whether the name covers it.</param>
    [Theory]
    [InlineData("https://media.example/1.mp3", true)]
    [InlineData("https://MEDIA.example/1.mp3", true)]
    [InlineData("https://a.media.example/1.mp3", false)]
    [InlineData("https://media.example./1.mp3", false)]
    [InlineData("https://\uFF4Dedia.example/1.mp3", false)]
    public void Matches_ExactName_IsTrueForThatHostOnly(string url, bool expected)
    {
        // Arrange
        Uri enclosure = new(url);

        // Act
        bool matches = EnclosureHostRule.Matches("media.example", enclosure);

        // Assert
        Assert.Equal(expected, matches);
    }

    /// <summary>The check of a feed accepts a host that any entry of its list covers, an exact name or a family.</summary>
    /// <param name="url">The enclosure URL.</param>
    /// <param name="expected">The failed check, or null.</param>
    [Theory]
    [InlineData("https://media.example/1.mp3", null)]
    [InlineData("https://one.cdn.example/1.mp3", null)]
    [InlineData("https://cdn.example/1.mp3", "host_not_configured")]
    public void FailedEnclosureCheck_ExactNameAndFamily_AcceptsBoth(string url, string? expected)
    {
        // Arrange
        FeedDefinition feed = DirectorTestHost.PodcastShow with { EnclosureHosts = ["media.example", Family] };

        // Act
        string? failed = feed.FailedEnclosureCheck(new Uri(url));

        // Assert
        Assert.Equal(expected, failed);
    }
}
