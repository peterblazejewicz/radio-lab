// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using LabRadio.Pairs.Import.Exports;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the join of the exports into pairs.</summary>
public sealed class PairJoinTests
{
    private static ExportRows Fixtures() => ExportReader.Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tatoeba"));

    /// <summary>
    /// Exactly the expected pairs are kept: a CC BY or CC BY-NC recording with a contributor, a link in either
    /// column order, the lowest audio and English ids, and at most 20 code points of the NFC text.
    /// </summary>
    [Fact]
    public void Join_Fixtures_KeepsExactlyTheExpectedPairs()
    {
        // Arrange
        ExportRows rows = Fixtures();

        // Act
        JoinResult result = PairJoin.Join(rows);

        // Assert
        Assert.Equal([9000001L, 9000002L, 9000006L, 9000008L, 9000009L, 9000011L, 9000012L], result.Pairs.Select(p => p.PairId));
        Assert.Equal([9200001L, 9200002L, 9200006L, 9200009L, 9200010L, 9200012L, 9200013L], result.Pairs.Select(p => p.AudioId));
        Assert.Equal([9100001L, 9100002L, 9100007L, 9100008L, 9100009L, 9100011L, 9100012L], result.Pairs.Select(p => p.EnId));
        Assert.Equal(["CC BY 4.0", "CC BY-NC 4.0", "CC BY 4.0", "CC BY 4.0", "CC BY 4.0", "CC BY 4.0", "CC BY 4.0"], result.Pairs.Select(p => p.AudioLicence));
        Assert.All(result.Pairs, p => Assert.Equal("<contributor>", p.Contributor));
    }

    /// <summary>The length rule counts code points of the NFC text: 21 as written and 20 after NFC is kept, with its NFC text; 21 after NFC is dropped.</summary>
    [Fact]
    public void Join_LengthRule_CountsCodePointsOfTheNfcText()
    {
        // Arrange
        ExportRows rows = Fixtures();
        string decomposed = rows.Japanese[9000009];

        // Act
        JoinResult result = PairJoin.Join(rows);

        // Assert
        Assert.Equal(21, decomposed.EnumerateRunes().Count());
        JoinedPair kept = Assert.Single(result.Pairs, p => p.PairId == 9000009);
        Assert.Equal(20, kept.JaLength);
        Assert.Equal(new string('あ', 19) + "が", kept.Ja);
        Assert.True(kept.Ja.IsNormalized(NormalizationForm.FormC));
        Assert.DoesNotContain(result.Pairs, p => p.PairId == 9000010);
    }

    /// <summary>The join never gives an empty text, a length of 0 or a repeated pair id.</summary>
    [Fact]
    public void Join_Fixtures_GivesNoEmptyTextZeroLengthOrRepeatedId()
    {
        // Arrange
        ExportRows rows = Fixtures();

        // Act
        JoinResult result = PairJoin.Join(rows);

        // Assert
        Assert.All(result.Pairs, p =>
        {
            Assert.NotEmpty(p.Ja);
            Assert.NotEmpty(p.En);
            Assert.True(p.JaLength >= 1, p.PairId.ToString(CultureInfo.InvariantCulture));
        });
        Assert.Equal(result.Pairs.Count, result.Pairs.Select(p => p.PairId).Distinct().Count());
    }

    /// <summary>The join counts: Japanese sentences, with a licensed recording, linked to English, within the length, pairs, and the skipped lines per file.</summary>
    [Fact]
    public void Join_Fixtures_CountsEachStep()
    {
        // Arrange
        ExportRows rows = Fixtures();

        // Act
        JoinCounts counts = PairJoin.Join(rows).Counts;

        // Assert
        Assert.Equal(13, counts.JapaneseSentences);
        Assert.Equal(9, counts.WithLicensedAudio);
        Assert.Equal(8, counts.LinkedToEnglish);
        Assert.Equal(7, counts.WithinLength);
        Assert.Equal(7, counts.Pairs);
        Assert.Equal(2, counts.LinesSkipped["jpn_sentences.tsv"]);
    }
}
