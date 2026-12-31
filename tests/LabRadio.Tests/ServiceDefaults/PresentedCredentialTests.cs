// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Authentication;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for the bearer token that <see cref="PresentedCredential"/> reads; the tests of each scheme cover its log line.</summary>
public sealed class PresentedCredentialTests
{
    /// <summary>The token is what follows the bearer scheme, which has no case, without the spaces around it; any other header has none.</summary>
    /// <param name="header">The header; null for none.</param>
    /// <param name="expected">The token.</param>
    [Theory]
    [InlineData("Bearer unit-test", "unit-test")]
    [InlineData("bearer unit-test", "unit-test")]
    [InlineData("Bearer   unit-test ", "unit-test")]
    [InlineData("Bearer  ", "")]
    [InlineData("Bearer", "")]
    [InlineData("Bearerunit-test", "")]
    [InlineData("Basic unit-test", "")]
    [InlineData(null, "")]
    public void BearerToken_Header_GivesTheTokenOrNothing(string? header, string expected)
    {
        // Arrange
        DefaultHttpContext context = new();
        context.Request.Headers.Authorization = header;

        // Act
        string presented = PresentedCredential.BearerToken(context.Request);

        // Assert
        Assert.Equal(expected, presented);
    }
}
