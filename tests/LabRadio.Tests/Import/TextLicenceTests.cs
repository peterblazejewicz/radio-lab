// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import.Exports;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the text licence of a pair and the run's record of its source.</summary>
public sealed class TextLicenceTests
{
    private const string Cc0 = "CC0 1.0";
    private const string CcBy = "CC BY 2.0 FR";

    private static ExportRows Fixtures() => ExportReader.Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tatoeba"));

    /// <summary>Both sentences in the CC0 export give CC0 1.0; only one gives CC BY 2.0 FR.</summary>
    [Fact]
    public void Join_Cc0Export_GivesCc0OnlyWhenBothSentencesAreListed()
    {
        // Arrange
        ExportRows rows = Fixtures();

        // Act
        JoinResult result = PairJoin.Join(rows);

        // Assert
        Assert.Equal(Cc0, Assert.Single(result.Pairs, p => p.PairId == 9000011).TextLicence);
        Assert.Equal(CcBy, Assert.Single(result.Pairs, p => p.PairId == 9000012).TextLicence);
        Assert.Equal(6, result.Pairs.Count(p => p.TextLicence == CcBy));
    }

    /// <summary>With no CC0 export every pair is CC BY 2.0 FR.</summary>
    [Fact]
    public void Join_NoCc0Export_GivesCcByForEveryPair()
    {
        // Arrange
        ExportRows rows = Fixtures() with { Cc0 = null };

        // Act
        JoinResult result = PairJoin.Join(rows);

        // Assert
        Assert.Equal(7, result.Pairs.Count);
        Assert.All(result.Pairs, p => Assert.Equal(CcBy, p.TextLicence));
    }

    /// <summary>The run's start record names the source of the text licence: the CC0 export when present, else CC BY only.</summary>
    /// <param name="withCc0">Whether the CC0 export is present.</param>
    /// <param name="expected">The expected source.</param>
    [Theory]
    [InlineData(true, "cc0_export")]
    [InlineData(false, "cc_by_only")]
    public async Task Run_Cc0ExportPresentOrNot_LogsTheTextLicenceSourceAsync(bool withCc0, string expected)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        if (!withCc0)
        {
            File.Delete(rig.Under("import/exports/sentences_CC0.csv"));
        }

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(expected, Assert.Single(result.Events("run_started")).GetProperty("text_licence_source").GetString());
    }
}
