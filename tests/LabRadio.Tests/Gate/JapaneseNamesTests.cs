// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the table of places and organisations and its look-up in a headline.</summary>
public sealed class JapaneseNamesTests
{
    /// <summary>The look-up gives the English names in headline order: the longest form wins, forms do not overlap, each row comes once.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="expected">The English names, separated by a semicolon.</param>
    [Theory]
    [InlineData("東京都の図書館", "Tokyo")]
    [InlineData("京都の図書館", "Kyoto")]
    [InlineData("石川の図書館", "Ishikawa")]
    [InlineData("石川県の図書館", "Ishikawa Prefecture")]
    [InlineData("日銀が新しい図書館", "Bank of Japan")]
    [InlineData("中国電力の図書館", "Chugoku Electric Power")]
    [InlineData("大阪と京都と大阪の図書館", "Osaka;Kyoto")]
    [InlineData("新しい図書館", "")]
    public void Find_Headline_GivesTheLongestForms(string headline, string expected)
    {
        // Arrange & Act
        IReadOnlyList<NameRow> rows = TestGate.Data.Translation.Names.Find(headline);

        // Assert
        Assert.Equal(expected, string.Join(';', rows.Select(r => r.English)));
    }

    /// <summary>A longer place or organisation that holds a shorter form with another meaning gives its own name only.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="expected">The English name.</param>
    [Theory]
    [InlineData("ロンドン警視庁の図書館", "London Metropolitan Police")]
    [InlineData("韓国気象庁の図書館", "Korea Meteorological Administration")]
    [InlineData("韓国国税庁の図書館", "National Tax Service")]
    [InlineData("欧州特許庁の図書館", "European Patent Office")]
    [InlineData("中国自動車道の休憩所", "Chugoku Expressway")]
    [InlineData("中国山地の図書館", "Chugoku Mountains")]
    [InlineData("南アメリカの図書館", "South America")]
    [InlineData("北アメリカの図書館", "North America")]
    [InlineData("中央アメリカの図書館", "Central America")]
    [InlineData("北広島の図書館", "Kitahiroshima")]
    [InlineData("東広島の図書館", "Higashihiroshima")]
    public void Find_LongerFormWithAnotherMeaning_WinsOverTheShorter(string headline, string expected)
    {
        // Arrange & Act
        IReadOnlyList<NameRow> rows = TestGate.Data.Translation.Names.Find(headline);

        // Assert
        Assert.Equal(expected, Assert.Single(rows).English);
    }

    /// <summary>A city is found with and without 市, but not in the word for a major tsunami or in the name of an airport abroad.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="expected">The English name, or an empty text.</param>
    [Theory]
    [InlineData("松本の図書館", "Matsumoto")]
    [InlineData("松本市の図書館", "Matsumoto")]
    [InlineData("福山の図書館", "Fukuyama")]
    [InlineData("川口の図書館", "Kawaguchi")]
    [InlineData("高松の図書館", "Takamatsu")]
    [InlineData("堺の図書館", "Sakai")]
    [InlineData("香川口座の図書館", "Kagawa")]
    [InlineData("大津波に備える図書館", "")]
    [InlineData("台北松山空港の図書館", "Taipei")]
    public void Find_BareCityName_IsFoundOutsideOtherWords(string headline, string expected)
    {
        // Arrange & Act
        IReadOnlyList<NameRow> rows = TestGate.Data.Translation.Names.Find(headline);

        // Assert
        Assert.Equal(expected, string.Join(';', rows.Select(r => r.English)));
    }

    /// <summary>A form in katakana or Latin letters counts only as a whole word of its script; half-width and full-width forms are the same.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="expected">The English name, or an empty text.</param>
    [Theory]
    [InlineData("インドの図書館", "India")]
    [InlineData("ｲﾝﾄﾞの図書館", "India")]
    [InlineData("インドアの図書館", "")]
    [InlineData("メインドアの図書館", "")]
    [InlineData("JRの図書館", "JR")]
    [InlineData("ＪＲの図書館", "JR")]
    [InlineData("JRXの図書館", "")]
    [InlineData("XJRの図書館", "")]
    public void Find_FormGoesOnInTheSameScript_IsNoName(string headline, string expected)
    {
        // Arrange & Act
        IReadOnlyList<NameRow> rows = TestGate.Data.Translation.Names.Find(headline);

        // Assert
        Assert.Equal(expected, string.Join(';', rows.Select(r => r.English)));
    }

    /// <summary>A row without two sides, with an empty side or with a repeated Japanese form is reported by its number; the others stay.</summary>
    /// <param name="row">The second row of the table.</param>
    [Theory]
    [InlineData("京都")]
    [InlineData("京都 =")]
    [InlineData("= Kyoto")]
    [InlineData("京都 = Kyoto = Kioto")]
    [InlineData("東京 = Edo")]
    public void FromLines_BadRow_IsReported(string row)
    {
        // Arrange
        string[] lines = ["# names", "東京 = Tokyo", row, "大阪 = Osaka"];

        // Act
        TranslationData data = TranslationData.FromLines(["人"], ["一連"], lines, ["half"], ["school"], ["word"], ["010"]);

        // Assert
        Assert.Equal(["The table of Japanese names has a bad or repeated row (row 2)."], data.Failures);
        Assert.Equal(["Tokyo", "Osaka"], data.Names.Find("東京と大阪").Select(r => r.English));
    }
}
