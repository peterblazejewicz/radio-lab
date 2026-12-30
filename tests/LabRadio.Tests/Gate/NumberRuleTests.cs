// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the numbers rule of the restatement gate.</summary>
public sealed class NumberRuleTests
{
    /// <summary>
    /// Every number value of the output must be a source value of the same kind; one pass and one drop per form. Some numbers in words are not
    /// read, so they pass.
    /// </summary>
    /// <param name="text">The brief text.</param>
    /// <param name="title">The source title.</param>
    /// <param name="verdict">The expected verdict.</param>
    /// <param name="token">The expected failing span, or null on a pass.</param>
    [Theory]
    [InlineData("The library lent 340 books in a week.", "Library lends 340 books in a week", GateVerdict.Pass, null)]
    [InlineData("The library lent 350 books in a week.", "Library lends 340 books in a week", GateVerdict.Drop, "350")]
    [InlineData("The hall seats 2400 guests.", "Hall seats 2,400 guests", GateVerdict.Pass, null)]
    [InlineData("Twelve boats sailed out.", "12 boats sail out", GateVerdict.Pass, null)]
    [InlineData("Eleven boats sailed out.", "12 boats sail out", GateVerdict.Drop, "Eleven")]
    [InlineData("The fund holds three hundred and forty bonds.", "Fund holds 340 bonds", GateVerdict.Pass, null)]
    [InlineData("The city set aside $8M for parks.", "City sets aside 8 million dollars for parks", GateVerdict.Pass, null)]
    [InlineData("The city set aside 8 billion yen for parks.", "City sets aside 8 million yen for parks", GateVerdict.Drop, "8 billion")]
    [InlineData("The firm owes 270 bil. yen.", "Firm owes 270 billion yen", GateVerdict.Pass, null)]
    [InlineData("A team placed 4th in the relay.", "Team finishes fourth in relay", GateVerdict.Pass, null)]
    [InlineData("A team placed fifth in the relay.", "Team finishes fourth in relay", GateVerdict.Drop, "fifth")]
    [InlineData("The shops close at 6 p.m. today.", "Shops close at 18:00 today", GateVerdict.Pass, null)]
    [InlineData("The shops close at 7 p.m. today.", "Shops close at 18:00 today", GateVerdict.Drop, "7 p.m.")]
    [InlineData("The shops close at 6 p.m. today.", "Shops close after 6 hours", GateVerdict.Drop, "6 p.m.")]
    [InlineData("One of the old bridges was rebuilt.", "Old bridge rebuilt", GateVerdict.Pass, null)]
    [InlineData("In all, one third of the boats sailed out.", "Boats sail out", GateVerdict.Pass, null)]
    [InlineData("In all, a quarter of the boats sailed out.", "Boats sail out", GateVerdict.Pass, null)]
    [InlineData("In all, half of the boats sailed out.", "Boats sail out", GateVerdict.Pass, null)]
    [InlineData("In all, thousands of boats sailed out.", "Boats sail out", GateVerdict.Pass, null)]
    [InlineData("The bridge closed for one month.", "Bridge closes for repairs", GateVerdict.Drop, "one")]
    [InlineData("It is the first snow of the year.", "Snow falls in the hills", GateVerdict.Drop, "first")]
    [InlineData("It is the first snow in 1 town.", "Snow falls in 1 town", GateVerdict.Pass, null)]
    [InlineData("Fares rose 3 percent.", "Fares up 3%", GateVerdict.Pass, null)]
    [InlineData("Fares rose 4 percent.", "Fares up 3%", GateVerdict.Drop, "4")]
    public void Check_NumberValue_PassesOnlyWhenTheSourceHasIt(string text, string title, GateVerdict verdict, string? token)
    {
        // Arrange & Act
        GateCheck check = TestGate.Check(text, title);

        // Assert
        Assert.Equal(verdict, check.Verdict);
        Assert.Equal(verdict == GateVerdict.Drop ? GateRule.Number : null, check.Rule);
        Assert.Equal(token, check.Token);
    }

    /// <summary>The extractor reads each number form as one value.</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The value.</param>
    [Theory]
    [InlineData("$3M", 3_000_000)]
    [InlineData("$3m", 3_000_000)]
    [InlineData("3 million", 3_000_000)]
    [InlineData("three million", 3_000_000)]
    [InlineData("a million", 1_000_000)]
    [InlineData("7bn", 7_000_000_000)]
    [InlineData("12 mln", 12_000_000)]
    [InlineData("2,500,000", 2_500_000)]
    [InlineData("one thousand four hundred", 1_400)]
    [InlineData("forty-two", 42)]
    [InlineData("20K", 20_000)]
    [InlineData("3rd", 3)]
    [InlineData("third", 3)]
    [InlineData("thirty-first", 31)]
    [InlineData("the 1980s", 1_980)]
    [InlineData("a dozen", 12)]
    [InlineData("F1", 1)]
    public void Extract_NumberForm_ReadsOneValue(string text, long expected)
    {
        // Arrange & Act
        NumberValue value = Assert.Single(NumberRule.Extract(text));

        // Assert
        Assert.Equal(NumberKind.Value, value.Kind);
        Assert.Equal(expected, value.Value);
    }

    /// <summary>A number too large to read, or in digits of another script, fails with its whole span, also when the source has the same one.</summary>
    /// <param name="number">The number.</param>
    [Theory]
    [InlineData("999999999999999999999999999999")]
    [InlineData("99999999999999999999bn")]
    [InlineData("9 million million million million million")]
    [InlineData("999999999999999999999999999999 million")]
    [InlineData("999999999999999999999999999999pm")]
    [InlineData("nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred nine hundred")]
    [InlineData("\u0663")]
    public void Check_UnreadableNumber_DropsWithItsSpan(string number)
    {
        // Arrange
        string text = $"The library lent {number} books.";

        // Act
        GateCheck check = TestGate.Check(text, text);

        // Assert
        Assert.Equal((GateVerdict.Drop, GateRule.Number, number), (check.Verdict, check.Rule, check.Token));
    }

    /// <summary>A number of the source that is too large to read gives no value, not even that of its last word, and does not fail the item.</summary>
    /// <param name="text">The brief text.</param>
    /// <param name="verdict">The expected verdict.</param>
    /// <param name="token">The expected failing span, or null on a pass.</param>
    [Theory]
    [InlineData("The library lent 340 books.", GateVerdict.Pass, null)]
    [InlineData("The library lent 1 million books.", GateVerdict.Drop, "1 million")]
    public void Check_UnreadableNumberInSource_GivesNoValue(string text, GateVerdict verdict, string? token)
    {
        // Arrange
        const string Title = "Library lends 340 of 999999999999999999999999999999 million books";

        // Act
        GateCheck check = TestGate.Check(text, Title);

        // Assert
        Assert.Equal((verdict, token), (check.Verdict, check.Token));
    }

    /// <summary>Clock times are read as minutes after midnight, of their own kind.</summary>
    /// <param name="text">The text.</param>
    /// <param name="minutes">The minutes after midnight.</param>
    [Theory]
    [InlineData("8 a.m.", 480)]
    [InlineData("8 pm", 1_200)]
    [InlineData("20:00", 1_200)]
    [InlineData("8:15 p.m.", 1_215)]
    [InlineData("12 a.m.", 0)]
    [InlineData("12 p.m.", 720)]
    public void Extract_ClockTime_ReadsMinutesOfKindTime(string text, long minutes)
    {
        // Arrange & Act
        NumberValue value = Assert.Single(NumberRule.Extract(text));

        // Assert
        Assert.Equal(NumberKind.Time, value.Kind);
        Assert.Equal(minutes, value.Value);
    }

    /// <summary>A lower-case <c>m</c> without a currency sign is a unit, not a magnitude; two numbers in a list stay two values.</summary>
    [Fact]
    public void Extract_UnitLetterAndList_GiveThePlainValues()
    {
        // Arrange & Act
        long[] wall = [.. NumberRule.Extract("a 9m fence").Select(v => (long)v.Value)];
        long[] list = [.. NumberRule.Extract("gates 5,6").Select(v => (long)v.Value)];

        // Assert
        Assert.Equal([9L], wall);
        Assert.Equal([5L, 6L], list);
    }

    /// <summary>A fraction word does not add to the number before it, and month names are not values.</summary>
    [Fact]
    public void Extract_FractionAndMonth_AddNoValue()
    {
        // Arrange & Act
        long[] fraction = [.. NumberRule.Extract("one-fifth of the land").Select(v => (long)v.Value)];
        long[] months = [.. NumberRule.Extract("in March and in Oct.").Select(v => (long)v.Value)];
        long[] day = [.. NumberRule.Extract("on Oct. 9").Select(v => (long)v.Value)];

        // Assert
        Assert.DoesNotContain(6L, fraction);
        Assert.Empty(months);
        Assert.Equal([9L], day);
    }

    /// <summary>A bare "one" is exempt; a digit 1 and a "one" with a currency sign, a time marker, a unit or a magnitude, or at the end of a number, are not.</summary>
    [Fact]
    public void Extract_BareOne_IsExemptAndOtherOnesAreNot()
    {
        // Arrange & Act
        NumberValue bare = Assert.Single(NumberRule.Extract("no one was hurt"));
        NumberValue digit = Assert.Single(NumberRule.Extract("1 car"));
        NumberValue unit = Assert.Single(NumberRule.Extract("for one week"));
        NumberValue magnitude = Assert.Single(NumberRule.Extract("one million"));
        NumberValue currency = Assert.Single(NumberRule.Extract("£one"));
        NumberValue hour = Assert.Single(NumberRule.Extract("at one p.m."));
        NumberValue end = Assert.Single(NumberRule.Extract("twenty-one boats"));

        // Assert
        Assert.True(bare.Exempt);
        Assert.False(digit.Exempt);
        Assert.False(unit.Exempt);
        Assert.False(magnitude.Exempt);
        Assert.False(currency.Exempt);
        Assert.False(hour.Exempt);
        Assert.False(end.Exempt);
    }
}
