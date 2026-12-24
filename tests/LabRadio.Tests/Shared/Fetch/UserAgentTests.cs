// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Fetch;

namespace LabRadio.Tests.Shared.Fetch;

/// <summary>Tests for the User-Agent of the fetch etiquette, including an unset info URL.</summary>
public sealed class UserAgentTests
{
    /// <summary>An unset info URL gives <c>LabRadio/&lt;major.minor.patch&gt;</c> with no comment; the revision is left out.</summary>
    [Fact]
    public void UserAgent_UnsetInfoUrl_HasNoComment()
    {
        // Arrange
        Version version = new(1, 2, 3, 4);

        // Act
        string agent = UserAgent.Format(version, infoUrl: null);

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
        string agent = UserAgent.Format(version, new Uri("https://info.example/radio"));

        // Assert
        Assert.Equal("LabRadio/0.4.0 (+https://info.example/radio)", agent);
    }

    /// <summary>No version is written as <c>0.0.0</c>.</summary>
    [Fact]
    public void VersionText_NoVersion_GivesZeros()
    {
        // Arrange
        Version? version = null;

        // Act
        string text = UserAgent.VersionText(version);

        // Assert
        Assert.Equal("0.0.0", text);
    }
}
