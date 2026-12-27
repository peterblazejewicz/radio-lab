// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using LabRadio.Pairs.Import;

namespace LabRadio.Tests.Import;

/// <summary>The instruction text of the model that checks readings is fixed to the byte.</summary>
public sealed class JudgePromptTests
{
    private const string Resource = "LabRadio.Pairs.Import.Readings.judge-prompt.txt";
    private const string PromptSha256 = "2776b4280006caedca863cb2fe4b84f16297b0c680be3ab566c21abb8d387074";

    /// <summary>The embedded prompt has the bytes that were measured.</summary>
    [Fact]
    public void EmbeddedPrompt_Bytes_HaveThePinnedSha256()
    {
        // Arrange
        using Stream? stream = typeof(ImportApp).Assembly.GetManifestResourceStream(Resource);
        Assert.NotNull(stream);

        // Act
        string hash = Convert.ToHexStringLower(SHA256.HashData(stream));

        // Assert
        Assert.Equal(PromptSha256, hash);
    }
}
