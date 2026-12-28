// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the numbers of a Japanese headline, read as the values that the numbers rule gives for English.</summary>
public sealed class JapaneseNumbersTests
{
    private static readonly JapaneseNumbers s_numbers = TestGate.Data.Translation.Numbers;

    /// <summary>Each written form of a count, amount or share gives one value.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="expected">The value.</param>
    [Theory]
    [InlineData("本を340冊貸し出し", 340)]
    [InlineData("本を2,400冊貸し出し", 2_400)]
    [InlineData("本を３４０冊貸し出し", 340)]
    [InlineData("三人が合格", 3)]
    [InlineData("十五人が合格", 15)]
    [InlineData("二百四十人が合格", 240)]
    [InlineData("三千五百人が合格", 3_500)]
    [InlineData("二〇二六年に開館", 2_026)]
    [InlineData("二六人が合格", 26)]
    [InlineData("5千人が参加", 5_000)]
    [InlineData("12万人が参加", 120_000)]
    [InlineData("1億2000万円を寄付", 120_000_000)]
    [InlineData("1.2兆円の予算", 1_200_000_000_000)]
    [InlineData("三億円の予算", 300_000_000)]
    [InlineData("3割が賛成", 30)]
    [InlineData("初の開館", 1)]
    [InlineData("初めて開館", 1)]
    [InlineData("市内最初の図書館", 1)]
    [InlineData("三割が賛成", 30)]
    [InlineData("3割5分が賛成", 35)]
    [InlineData("3時間の会議", 3)]
    [InlineData("27年間続く店", 27)]
    [InlineData("27年ぶりに再開", 27)]
    [InlineData("27年連続の開催", 27)]
    [InlineData("27年前の開館", 27)]
    [InlineData("27年後に再開", 27)]
    [InlineData("27年以上続く店", 27)]
    [InlineData("27年目の開催", 27)]
    [InlineData("参加人数3人", 3)]
    [InlineData("個々数3件を公開", 3)]
    [InlineData("10数学教室が参加", 10)]
    [InlineData("3数値を公開", 3)]
    [InlineData("4数字を公開", 4)]
    [InlineData("5数量を公開", 5)]
    [InlineData("2025万博の図書館", 2_025)]
    [InlineData("25時の図書館", 25)]
    [InlineData("2027年に開館", 2_027)]
    public void Extract_CountForm_ReadsOneValue(string headline, long expected)
    {
        // Arrange & Act
        NumberValue number = Assert.Single(s_numbers.Extract(headline));

        // Assert
        Assert.Equal(NumberKind.Value, number.Kind);
        Assert.Equal(expected, number.Value);
        Assert.False(number.Exempt);
    }

    /// <summary>A half after a duration or a multiple adds a half.</summary>
    /// <param name="number">The number with its half.</param>
    [Theory]
    [InlineData("3時間半")]
    [InlineData("3年半")]
    [InlineData("3日半")]
    [InlineData("3週間半")]
    [InlineData("3か月半")]
    [InlineData("3カ月半")]
    [InlineData("3ヵ月半")]
    [InlineData("3ヶ月半")]
    [InlineData("3倍半")]
    public void Extract_UnitAndHalf_AddsHalf(string number)
    {
        // Arrange & Act
        NumberValue value = Assert.Single(s_numbers.Extract($"{number}の計画"));

        // Assert
        Assert.Equal(NumberKind.Value, value.Kind);
        Assert.Equal(3.5m, value.Value);
        Assert.Equal(number, value.Span);
    }

    /// <summary>A number of years with a half is no year of this century.</summary>
    [Fact]
    public void Extract_TwoDigitYearsAndHalf_GivesNoCalendarYear()
    {
        // Arrange & Act
        IReadOnlyList<NumberValue> numbers = s_numbers.Extract("27年半の計画");

        // Assert
        Assert.DoesNotContain(2_027m, numbers.Select(n => n.Value));
    }

    /// <summary>A clock time gives its minutes after midnight; without a half of the day the hour stands as written.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="minutes">The minutes after midnight.</param>
    [Theory]
    [InlineData("午後3時に開始", 15 * 60)]
    [InlineData("午後三時に開始", 15 * 60)]
    [InlineData("午後3時半に開始", (15 * 60) + 30)]
    [InlineData("午後3時15分に開始", (15 * 60) + 15)]
    [InlineData("午前9時に開始", 9 * 60)]
    [InlineData("午前0時に開始", 0)]
    [InlineData("午後0時に開始", 12 * 60)]
    [InlineData("午前一時に開始", 60)]
    [InlineData("正午に開始", 12 * 60)]
    [InlineData("18時に開始", 18 * 60)]
    [InlineData("18:30に開始", (18 * 60) + 30)]
    [InlineData("午後6:30に開始", (18 * 60) + 30)]
    [InlineData("24時に閉館", 24 * 60)]
    [InlineData("午後3時半数が退席", 15 * 60)]
    [InlineData("午後3時半年ぶりに再開", 15 * 60)]
    [InlineData("午後3時半ばに開始", 15 * 60)]
    [InlineData("午後3時半期の決算", 15 * 60)]
    public void Extract_ClockTime_ReadsMinutesAfterMidnight(string headline, int minutes)
    {
        // Arrange & Act
        NumberValue number = Assert.Single(s_numbers.Extract(headline));

        // Assert
        Assert.Equal(NumberKind.Time, number.Kind);
        Assert.Equal(minutes, number.Value);
    }

    /// <summary>A year of two digits is read as written and as a year of this century.</summary>
    [Fact]
    public void Extract_TwoDigitYear_ReadsBothValues()
    {
        // Arrange & Act
        IReadOnlyList<NumberValue> numbers = s_numbers.Extract("27年に開館");

        // Assert
        Assert.Equal([(NumberKind.Value, 27m), (NumberKind.Value, 2_027m)], numbers.Select(n => (n.Kind, n.Value)));
    }

    /// <summary>Several numbers of one headline are all read.</summary>
    [Fact]
    public void Extract_SeveralNumbers_ReadsEach()
    {
        // Arrange & Act
        IReadOnlyList<NumberValue> numbers = s_numbers.Extract("午後2時に3店で500個を配布");

        // Assert
        Assert.Equal([(NumberKind.Time, 840m), (NumberKind.Value, 3m), (NumberKind.Value, 500m)], numbers.Select(n => (n.Kind, n.Value)));
    }

    /// <summary>A numeral too large to read gives no value, not even that of its last part, and the other numbers are read.</summary>
    /// <param name="numeral">The numeral.</param>
    [Theory]
    [InlineData("999999999999999999999999999999")]
    [InlineData("九九九九九九九九九九九九九九九九九九九九九九九九九九九九九九")]
    [InlineData("99999999999999999999999999999千")]
    [InlineData("99999999999999999999999999999万")]
    [InlineData("79228162514264337593543950335千9")]
    [InlineData("77777777777777777777777777777割")]
    [InlineData("77777777777777777777777777777割5分")]
    [InlineData("午後999999999999999999999999999999時")]
    public void Extract_NumeralTooLarge_ReadsTheOthers(string numeral)
    {
        // Arrange
        string headline = $"図書館3館が{numeral}の本";

        // Act
        NumberValue number = Assert.Single(s_numbers.Extract(headline));

        // Assert
        Assert.Equal((NumberKind.Value, 3m), (number.Kind, number.Value));
    }

    /// <summary>A numeral inside a name or a word, a year of an era and an inexact count give no value.</summary>
    /// <param name="headline">The headline.</param>
    [Theory]
    [InlineData("三菱の新型車")]
    [InlineData("千葉の図書館")]
    [InlineData("九州の図書館")]
    [InlineData("万博の図書館")]
    [InlineData("四日市の図書館")]
    [InlineData("一時休館")]
    [InlineData("令和8年の統計")]
    [InlineData("平成30年の統計")]
    [InlineData("昭和60年の統計")]
    [InlineData("大正12年の統計")]
    [InlineData("明治45年の統計")]
    [InlineData("令和元年の統計")]
    [InlineData("一兆しの図書館")]
    [InlineData("数十人が参加")]
    [InlineData("10数人が参加")]
    [InlineData("新しい図書館")]
    public void Extract_NoExactNumber_ReadsNothing(string headline)
    {
        // Arrange & Act
        IReadOnlyList<NumberValue> numbers = s_numbers.Extract(headline);

        // Assert
        Assert.Empty(numbers);
    }
}
