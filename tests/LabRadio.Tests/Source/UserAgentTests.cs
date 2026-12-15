// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the User-Agent of the fetch etiquette (FR-002, FR-039, SC-017: unset info URL).</summary>
public sealed class UserAgentTests
{
    /// <summary>An unset info URL gives <c>LabRadio/&lt;major.minor.patch&gt;</c> with no comment; the revision is left out.</summary>
    [Fact]
    public void UserAgent_UnsetInfoUrl_HasNoComment()
    {
        // Arrange
        Version version = new(1, 2, 3, 4);

        // Act
        string agent = FetchEtiquette.UserAgent(version, infoUrl: null);

        // Assert
        Assert.Equal("LabRadio/1.2.3", agent);
    }

    /// <summary>A set info URL is the comment <c>(+&lt;info-url&gt;)</c>.</summary>
    [Fact]
    public void UserAgent_InfoUrl_IsTheComment()
    {
        // Arrange
        Version version = new(0, 4, 0);

        // Act
        string agent = FetchEtiquette.UserAgent(version, new Uri("https://info.example/radio"));

        // Assert
        Assert.Equal("LabRadio/0.4.0 (+https://info.example/radio)", agent);
    }
}
