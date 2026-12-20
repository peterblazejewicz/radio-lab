// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the credit fields of the pool records.</summary>
public sealed class PairCreditTests
{
    private const string SentencePath = "/en/sentences/show/";

    /// <summary>Each record carries the sentence URL, the credit line and both licences.</summary>
    [Fact]
    public async Task Run_StoredPairs_CarryTheCreditFieldsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string origin = rig.Server.Origin.GetLeftPart(UriPartial.Authority);

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<PairRecord> pool = rig.Pool();
        Assert.Equal(7, pool.Count);
        PairRecord byNc = Assert.Single(pool, r => r.PairId == 9000002);
        Assert.Equal(origin + SentencePath + "9000002", byNc.SourceUrl);
        Assert.Equal($"Tatoeba, {origin}{SentencePath}9000002; audio: <contributor>, CC BY-NC 4.0, loudness-normalised; text: CC BY 2.0 FR", byNc.Credit);
        Assert.Equal("CC BY-NC 4.0", byNc.AudioLicence);
        Assert.Equal("CC BY 2.0 FR", byNc.TextLicence);
        PairRecord cc0 = Assert.Single(pool, r => r.PairId == 9000011);
        Assert.Equal($"Tatoeba, {origin}{SentencePath}9000011; audio: <contributor>, CC BY 4.0, loudness-normalised; text: CC0 1.0", cc0.Credit);
        Assert.Equal("CC0 1.0", cc0.TextLicence);
        Assert.All(pool, r => Assert.Equal(origin + SentencePath + r.PairId.ToString(System.Globalization.CultureInfo.InvariantCulture), r.SourceUrl));
    }
}
