// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;

namespace LabRadio.Tests.Shared.Configuration;

/// <summary>Tests for the parsers that the settings of every host share.</summary>
public sealed class SettingParserTests
{
    /// <summary>A whole number is digits only, so a sign is refused, also before zero.</summary>
    [Theory]
    [InlineData("+64")]
    [InlineData("-0")]
    public void TryWholeNumber_SignedText_IsRefused(string text)
    {
        // Arrange & Act
        bool read = SettingParser.TryWholeNumber(text, out _);

        // Assert
        Assert.False(read);
    }

    /// <summary>Digits are read as written.</summary>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("64", 64)]
    public void TryWholeNumber_Digits_ReadsValue(string text, int expected)
    {
        // Arrange & Act
        bool read = SettingParser.TryWholeNumber(text, out int value);

        // Assert
        Assert.True(read);
        Assert.Equal(expected, value);
    }

    /// <summary>A list index is <c>0</c>, or digits with no leading zero.</summary>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("10", 10)]
    public void TryListIndex_CanonicalKey_ReadsIndex(string key, int expected)
    {
        // Arrange & Act
        bool read = SettingParser.TryListIndex(key, out int index);

        // Assert
        Assert.True(read);
        Assert.Equal(expected, index);
    }

    /// <summary>A key with a leading zero, text that is no number and an empty key are no list index.</summary>
    [Theory]
    [InlineData("00")]
    [InlineData("01")]
    [InlineData("x")]
    [InlineData("")]
    public void TryListIndex_OtherKey_IsRefused(string key)
    {
        // Arrange & Act
        bool read = SettingParser.TryListIndex(key, out _);

        // Assert
        Assert.False(read);
    }

    /// <summary>A URL with a scheme, a host, a port and a path only is a base URL.</summary>
    [Theory]
    [InlineData("http://host.example")]
    [InlineData("http://host.example:1234/")]
    [InlineData("https://host.example/root")]
    public void HasNoQueryFragmentOrUserInfo_PlainUrl_ReturnsTrue(string url)
    {
        // Arrange & Act
        bool accepted = SettingParser.HasNoQueryFragmentOrUserInfo(new Uri(url));

        // Assert
        Assert.True(accepted);
    }

    /// <summary>A URL with a query, a fragment (also an empty one) or user information is no base URL.</summary>
    [Theory]
    [InlineData("http://host.example/?q=1")]
    [InlineData("http://host.example/#f")]
    [InlineData("http://host.example/?")]
    [InlineData("http://host.example/#")]
    [InlineData("http://user@host/")]
    [InlineData("http://user:placeholder@host/")]
    public void HasNoQueryFragmentOrUserInfo_ExtraPart_ReturnsFalse(string url)
    {
        // Arrange & Act
        bool accepted = SettingParser.HasNoQueryFragmentOrUserInfo(new Uri(url));

        // Assert
        Assert.False(accepted);
    }

    /// <summary>A duration in one of the documented forms, <c>[d.]hh:mm:ss[.fff]</c>, is read as written.</summary>
    [Theory]
    [InlineData("00:00:05", 0, 0, 0, 5, 0)]
    [InlineData("1.12:00:00", 1, 12, 0, 0, 0)]
    [InlineData("00:00:00.5", 0, 0, 0, 0, 500)]
    [InlineData("1.02:03:04.25", 1, 2, 3, 4, 250)]
    public void TryDuration_DocumentedForm_ReadsValue(string text, int days, int hours, int minutes, int seconds, int milliseconds)
    {
        // Arrange & Act
        bool read = SettingParser.TryDuration(text, out TimeSpan value);

        // Assert
        Assert.True(read);
        Assert.Equal(new TimeSpan(days, hours, minutes, seconds, milliseconds), value);
    }

    /// <summary>
    /// Any other text is refused: a bare number, which the standard parse reads as days, <c>hh:mm</c>, which it reads as hours and
    /// minutes, a sign, blank text and text that is no duration.
    /// </summary>
    [Theory]
    [InlineData("2")]
    [InlineData("00:05")]
    [InlineData("-00:00:01")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("not-a-duration")]
    public void TryDuration_OtherForm_IsRefused(string? text)
    {
        // Arrange & Act
        bool read = SettingParser.TryDuration(text, out _);

        // Assert
        Assert.False(read);
    }
}
