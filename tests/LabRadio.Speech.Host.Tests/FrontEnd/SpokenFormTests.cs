// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;
using LabRadio.Speech.Host.FrontEnd;

namespace LabRadio.Speech.Host.Tests.FrontEnd;

/// <summary>Tests for the written-form expansion before G2P (bug speech-misreads-written-forms).</summary>
public sealed partial class SpokenFormTests
{
    /// <summary>Gets each gate input with its exact spoken form.</summary>
    public static TheoryData<string, string> SpokenForms { get; } = new()
    {
        // month_day
        { "on Dec. 13 in", "on December 13 in" },
        { "Jan. 5", "January 5" },
        { "Feb. 5", "February 5" },
        { "Mar. 5", "March 5" },
        { "Apr. 5", "April 5" },
        { "Jun. 5", "June 5" },
        { "Jul. 5", "July 5" },
        { "Aug. 5", "August 5" },
        { "Sep. 5", "September 5" },
        { "Sept. 5", "September 5" },
        { "Oct. 5", "October 5" },
        { "Nov. 5", "November 5" },
        { "Dec. 14, 1995", "December 14, nineteen ninety-five" },

        // dollars
        { "$3.50", "3 dollars 50 cents" },
        { "$3.05", "3 dollars 5 cents" },
        { "$0.50", "50 cents" },
        { "$0.01", "1 cent" },
        { "$1.00", "1 dollar" },
        { "$1,250.75", "1,250 dollars 75 cents" },
        { "$3.5 million", "3.5 million dollars" },
        { "€40 million", "40 million euros" },
        { "$1,250", "1,250 dollars" },
        { "$1", "1 dollar" },
        { "US$5", "5 dollars" },
        { "€1", "1 euro" },
        { "€2.01", "2 euros 1 cent" },
        { "£1", "1 pound" },
        { "£3.50", "3 pounds 50 pence" },
        { "£0.01", "1 penny" },
        { "$1995", "1995 dollars" },
        { "€1995 million", "1995 million euros" },
        { "It cost $5.", "It cost 5 dollars." },
        { "It cost $1234567890123456789012345678901.", "It cost 1234567890123456789012345678901 dollars." },
        { "$1234567890123456789012345678901.50", "1234567890123456789012345678901 dollars 50 cents" },

        // yen
        { "¥500", "500 yen" },
        { "¥2.4 trillion", "2.4 trillion yen" },
        { "¥1", "1 yen" },
        { "¥1234567890123456789012345678901", "1234567890123456789012345678901 yen" },

        // ordinal
        { "1st", "first" },
        { "2nd", "second" },
        { "3rd", "third" },
        { "4th", "fourth" },
        { "11th", "eleventh" },
        { "12th", "twelfth" },
        { "13th", "thirteenth" },
        { "21st", "twenty-first" },
        { "22nd", "twenty-second" },
        { "23rd", "twenty-third" },
        { "42nd", "forty-second" },
        { "100th", "one hundredth" },
        { "111th", "one hundred eleventh" },
        { "250th", "two hundred fiftieth" },
        { "999th", "nine hundred ninety-ninth" },

        // decimal_year
        { "1995", "nineteen ninety-five" },
        { "1905", "nineteen oh five" },
        { "1958", "nineteen fifty-eight" },
        { "1910", "nineteen ten" },
        { "1101", "eleven oh one" },
        { "the 1995 earthquake", "the nineteen ninety-five earthquake" },
        { "fiscal 1995", "fiscal nineteen ninety-five" },
        { "in 1995.", "in nineteen ninety-five." },
    };

    /// <summary>Gets each gate input that no rule may change.</summary>
    public static TheoryData<string> Unchanged { get; } =
    [
        "May 5",
        "Dec 13",
        "Dec. Officials",
        "1,995 people",
        "1995 yen",
        "1995 dollars",
        "1995 million",
        "1995%",
        "1995 percent",
        "2005",
        "2026",
        "1900",
        "2.5",
        "1990s",
        "HK$5",
        "A$5",
        "$3-5 million",
        "10-15%",
        "3-1",
        "2.4.1",
        "No. 1",
        "U.S.",
        "21th",
        "10 a.m. Officials said",
        "45%",
    ];

    /// <summary>Gets each sentence of the expansion fixture with its exact spoken form.</summary>
    public static TheoryData<string, string> FixtureSentences { get; } = new()
    {
        { "The vote was held on Dec. 13 in Tokyo.", "The vote was held on December 13 in Tokyo." },
        { "The festival begins on Aug. 5 in Osaka.", "The festival begins on August 5 in Osaka." },
        { "Officials set the deadline for Nov. 21 for all ports.", "Officials set the deadline for November 21 for all ports." },
        { "The city approved $1,250 for the repairs.", "The city approved 1,250 dollars for the repairs." },
        { "The company paid €40 million for the site.", "The company paid 40 million euros for the site." },
        { "Tickets cost $3.50 at the gate.", "Tickets cost 3 dollars 50 cents at the gate." },
        { "The fare rose to ¥500 in Tokyo.", "The fare rose to 500 yen in Tokyo." },
        { "The market opened at 150 yen to the dollar.", "The market opened at 150 yen to the dollar." },
        { "Exports earned ¥2.4 trillion last year.", "Exports earned 2.4 trillion yen last year." },
        { "Prices rose 2.5% in March.", "Prices rose 2.5% in March." },
        { "Turnout reached 45% in Osaka.", "Turnout reached 45% in Osaka." },
        { "Unemployment fell to 3.8% last month.", "Unemployment fell to 3.8% last month." },
        { "She finished 3rd in the race.", "She finished third in the race." },
        { "It was the 21st meeting of the board.", "It was the twenty-first meeting of the board." },
        { "The team won its 100th game in Tokyo.", "The team won its one hundredth game in Tokyo." },
        { "The train leaves at 9:30 a.m. from Osaka.", "The train leaves at 9:30 a.m. from Osaka." },
        { "The doors open at 7:45 p.m. for guests.", "The doors open at 7:45 p.m. for guests." },
        { "The call is set for 10 a.m. on Monday.", "The call is set for 10 a.m. on Monday." },
        { "The average score was 2.5 this term.", "The average score was 2.5 this term." },
        { "The bridge was built in 1995 near Osaka.", "The bridge was built in nineteen ninety-five near Osaka." },
        { "The plan runs until 2026 in Tokyo.", "The plan runs until 2026 in Tokyo." },
    };

    /// <summary>A written form gives its exact spoken form, and expanding the spoken form again changes nothing.</summary>
    /// <param name="text">The written text.</param>
    /// <param name="expected">The spoken text.</param>
    [Theory]
    [MemberData(nameof(SpokenForms))]
    public void Expand_WrittenForm_GivesSpokenFormOnce(string text, string expected)
    {
        // Arrange

        // Act
        string spoken = SpokenForm.Expand(text, out string? failedRule);
        string again = SpokenForm.Expand(spoken, out _);

        // Assert
        Assert.Equal(expected, spoken);
        Assert.Equal(spoken, again);
        Assert.Null(failedRule);
    }

    /// <summary>A form outside every rule stays unchanged.</summary>
    /// <param name="text">The text.</param>
    [Theory]
    [MemberData(nameof(Unchanged))]
    public void Expand_FormOutsideRules_IsUnchanged(string text)
    {
        // Arrange

        // Act
        string spoken = SpokenForm.Expand(text, out string? failedRule);

        // Assert
        Assert.Equal(text, spoken);
        Assert.Null(failedRule);
    }

    /// <summary>Each expansion fixture sentence gives its exact spoken form; percent and clock times stay as written.</summary>
    /// <param name="sentence">The fixture sentence.</param>
    /// <param name="expected">The spoken sentence.</param>
    [Theory]
    [MemberData(nameof(FixtureSentences))]
    public void Expand_FixtureSentence_GivesSpokenSentence(string sentence, string expected)
    {
        // Arrange

        // Act
        string spoken = SpokenForm.Expand(sentence, out string? failedRule);

        // Assert
        Assert.Equal(expected, spoken);
        Assert.Null(failedRule);
    }

    /// <summary>For each of 1 to 999 exactly one suffix expands; the 999 ordinals are distinct words without digits.</summary>
    [Fact]
    public void Expand_OrdinalsOneToNineHundredNinetyNine_GivesDistinctWords()
    {
        // Arrange
        string[] suffixes = ["st", "nd", "rd", "th"];
        List<string> ordinals = [];

        // Act
        for (int n = 1; n <= 999; n++)
        {
            string number = n.ToString(CultureInfo.InvariantCulture);
            string[] expanded = [.. suffixes.Select(s => number + s).Select(t => SpokenForm.Expand(t, out _)).Where(s => !s.StartsWith(number, StringComparison.Ordinal))];
            Assert.Single(expanded);
            ordinals.Add(expanded[0]);
        }

        // Assert
        Assert.Equal(999, ordinals.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ordinals, o => Assert.Matches(Words(), o));
    }

    /// <summary>Years 1101 to 1999 without x00 expand to distinct words without digits; every other year of 1000 to 2099 stays.</summary>
    [Fact]
    public void Expand_YearsOneThousandToTwoThousandNinetyNine_ExpandsOnlyYearRange()
    {
        // Arrange
        List<string> years = [];
        List<string> unchanged = [];

        // Act
        for (int y = 1000; y <= 2099; y++)
        {
            string number = y.ToString(CultureInfo.InvariantCulture);
            string spoken = SpokenForm.Expand(number, out _);
            (spoken == number ? unchanged : years).Add(spoken);
        }

        // Assert
        Assert.Equal(1999 - 1101 + 1 - 8, years.Count);
        Assert.Equal(years.Count, years.Distinct(StringComparer.Ordinal).Count());
        Assert.All(years, y => Assert.Matches(Words(), y));
        Assert.Equal(1100 - years.Count, unchanged.Count);
        Assert.DoesNotContain("1101", unchanged);
        Assert.DoesNotContain("1999", unchanged);
        Assert.Contains("1100", unchanged);
        Assert.Contains("1900", unchanged);
        Assert.Contains("2005", unchanged);
    }

    [GeneratedRegex("^[a-z]+(?:[ -][a-z]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
