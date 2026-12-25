// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Authentication;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for <see cref="SecretCompare"/>.</summary>
public sealed class SecretCompareTests
{
    /// <summary>Two secrets are equal only when every character is, also a character outside ASCII.</summary>
    /// <param name="presented">The secret to check.</param>
    /// <param name="expected">The secret it must equal.</param>
    /// <param name="equal">Whether the two are equal.</param>
    [Theory]
    [InlineData("unit-test-token-0123456789-abcd\u00e9", "unit-test-token-0123456789-abcd\u00e9", true)]
    [InlineData("unit-test-token-0123456789-abcd\u00e9", "unit-test-token-0123456789-abcd\u00e8", false)]
    [InlineData("unit-test-token-0123456789-abcd", "unit-test-token-0123456789-abcde", false)]
    [InlineData("", "unit-test-token-0123456789-abcde", false)]
    public void FixedTimeEquals_TwoSecrets_AreEqualOnlyWhenEveryCharacterIs(string presented, string expected, bool equal)
    {
        // Arrange & Act
        bool result = SecretCompare.FixedTimeEquals(presented, expected);

        // Assert
        Assert.Equal(equal, result);
    }
}
