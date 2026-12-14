// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;

namespace LabRadio.Speech.Host.FrontEnd;

/// <summary>
/// Expands English written forms that G2P misreads into their spoken forms, before the word check: a month abbreviation
/// before a day, a prefix currency or yen amount, a suffixed ordinal 1–999 and a year 1101–1999. One left-to-right pass:
/// at each position the rules are tried in the order month_day, dollars and yen, ordinal, decimal_year; every rule sees
/// the written text, and a span that a rule produced is not matched again. Expansion changes reading order and spelling,
/// never a value: the amount read back from a currency or yen replacement must equal the written amount. Pure and
/// culture-invariant.
/// </summary>
internal static partial class SpokenForm
{
    private const string MonthDayRule = "month_day";
    private const string DollarsRule = "dollars";
    private const string YenRule = "yen";
    private const string OrdinalRule = "ordinal";
    private const string YearRule = "decimal_year";


    private const string Dollar = "dollar";
    private const string Dollars = "dollars";
    private const string Euro = "euro";
    private const string Euros = "euros";
    private const string Pound = "pound";
    private const string Pounds = "pounds";
    private const string Yen = "yen";
    private const string Cent = "cent";
    private const string Cents = "cents";
    private const string Penny = "penny";
    private const string Pence = "pence";

    private const string YenSign = "¥";
    private const string Scale = "million|billion|trillion";

    // A period abbreviation of a month, followed by a space and a digit. "May" has no abbreviation.
    private const string MonthDayPattern =
        @"(?<![A-Za-z])(?<month>Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept?|Oct|Nov|Dec)\.(?= [0-9])";

    // A sign not after a letter or digit (so HK$ and A$ stay), an amount with optional comma groups and decimals, an
    // optional scale word; not followed by a letter, a digit, a range dash or a further number part.
    private const string MoneyPattern =
        @"(?<![A-Za-z0-9])(?<sign>US\$|[$€£¥])(?<amount>[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.(?<fraction>[0-9]+))?"
        + "(?: (?<scale>" + Scale + "))?(?![0-9A-Za-z\\-–]|[.,][0-9])";

    // 1–999 without a comma and a lower-case suffix; the suffix is checked against the number after the match.
    private const string OrdinalPattern =
        "(?<![0-9A-Za-z.,$€£¥])(?<ordinal>[1-9][0-9]{0,2})(?<suffix>st|nd|rd|th)(?![0-9A-Za-z])";

    // 1101–1999 without x00, a bare token: not in a decimal, a range or a word, not after a sign, and not followed by
    // "%", a scale word, "percent" or a currency word.
    private const string YearPattern =
        @"(?<![0-9A-Za-z.,$€£¥\-–])(?<year>1[1-9](?:0[1-9]|[1-9][0-9]))"
        + @"(?![0-9A-Za-z%\-–]|[.,][0-9]| (?:" + Scale + "|percent|dollars?|euros?|pounds?|cents?|pence|yen)(?![A-Za-z]))";

    private static readonly string[] s_ones =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] s_tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <summary>Expands the written forms of the text.</summary>
    /// <param name="text">The request text.</param>
    /// <param name="failedRule">The name of the rule that threw or broke the value invariant; null when none did.</param>
    /// <returns>The spoken text; the input unchanged when a rule failed.</returns>
    public static string Expand(string text, out string? failedRule)
    {
        string? rule = null;
        try
        {
            string spoken = WrittenForm().Replace(text, m =>
            {
                rule = RuleOf(m);
                return rule switch
                {
                    MonthDayRule => MonthName(m.Groups["month"].Value),
                    OrdinalRule => Ordinal(m),
                    YearRule => Year(int.Parse(m.Groups["year"].ValueSpan, CultureInfo.InvariantCulture)),
                    _ => Money(m),
                };
            });
            failedRule = null;
            return spoken;
        }
        catch (Exception)
        {
            failedRule = rule;
            return text;
        }
    }

    private static string RuleOf(Match m) =>
        m.Groups["month"].Success ? MonthDayRule
        : m.Groups["sign"].Success ? (m.Groups["sign"].Value == YenSign ? YenRule : DollarsRule)
        : m.Groups["ordinal"].Success ? OrdinalRule
        : YearRule;

    private static string MonthName(string abbreviation) => abbreviation switch
    {
        "Jan" => "January",
        "Feb" => "February",
        "Mar" => "March",
        "Apr" => "April",
        "Jun" => "June",
        "Jul" => "July",
        "Aug" => "August",
        "Sep" or "Sept" => "September",
        "Oct" => "October",
        "Nov" => "November",
        "Dec" => "December",
        _ => throw new InvalidOperationException("The month abbreviation has no full name."),
    };

    private static string Money(Match m)
    {
        string amount = m.Groups["amount"].Value;
        Group fraction = m.Groups["fraction"];
        Group scale = m.Groups["scale"];
        (string one, string many, string? subOne, string? subMany) = m.Groups["sign"].Value switch
        {
            "€" => (Euro, Euros, Cent, Cents),
            "£" => (Pound, Pounds, Penny, Pence),
            YenSign => (Yen, Yen, null, null),
            _ => (Dollar, Dollars, Cent, Cents),
        };

        string number = fraction.Success ? amount + "." + fraction.Value : amount;
        string spoken;
        bool split = false;
        if (scale.Success)
        {
            spoken = number + " " + scale.Value + " " + many;
        }
        else if (subOne is not null && subMany is not null && fraction.Length == 2)
        {
            int sub = int.Parse(fraction.ValueSpan, CultureInfo.InvariantCulture);
            string units = WithUnit(amount, one, many);
            string subunits = WithUnit(sub.ToString(CultureInfo.InvariantCulture), subOne, subMany);
            split = true;
            spoken = sub == 0 ? units : amount.AsSpan().TrimStart('0').Length == 0 ? subunits : units + " " + subunits;
        }
        else
        {
            spoken = fraction.Success ? number + " " + many : WithUnit(amount, one, many);
        }

        // Guards how Money builds the spoken amount: it catches a construction defect, not bad input.
        if (!ReadsBack(spoken, amount, fraction.Value, split))
        {
            throw new InvalidOperationException("The spoken amount differs from the written amount.");
        }

        return spoken;
    }

    private static string WithUnit(string number, string one, string many) =>
        number + " " + (string.Equals(number, "1", StringComparison.Ordinal) ? one : many);

    // Reads the numbers back from the spoken words and compares digit strings with the written amount. A split amount
    // (units and subunits) compares each part, a missing part counting as "0"; any other amount is one spoken number.
    private static bool ReadsBack(string spoken, string amount, string fraction, bool split)
    {
        string written = amount.Replace(",", string.Empty, StringComparison.Ordinal);
        MatchCollection numbers = SpokenAmount().Matches(spoken);
        if (!split)
        {
            return numbers.Count == 1
                && string.Equals(Digits(numbers[0]), fraction.Length == 0 ? written : written + "." + fraction, StringComparison.Ordinal);
        }

        string units = "0";
        string subunits = "0";
        foreach (Match m in numbers)
        {
            if (m.Groups["unit"].Value is Cent or Cents or Penny or Pence)
            {
                subunits = Digits(m);
            }
            else
            {
                units = Digits(m);
            }
        }

        return string.Equals(TrimZeros(units), TrimZeros(written), StringComparison.Ordinal)
            && string.Equals(TrimZeros(subunits), TrimZeros(fraction), StringComparison.Ordinal);
    }

    private static string Digits(Match m) => m.Groups["number"].Value.Replace(",", string.Empty, StringComparison.Ordinal);

    private static string TrimZeros(string digits) => digits.TrimStart('0') is { Length: > 0 } trimmed ? trimmed : "0";

    private static string Ordinal(Match m)
    {
        int n = int.Parse(m.Groups["ordinal"].ValueSpan, CultureInfo.InvariantCulture);
        string suffix = n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
        if (!string.Equals(suffix, m.Groups["suffix"].Value, StringComparison.Ordinal))
        {
            return m.Value;
        }

        string cardinal = Cardinal(n);
        int start = cardinal.LastIndexOfAny([' ', '-']) + 1;
        string word = cardinal[start..];
        return cardinal[..start] + word switch
        {
            "one" => "first",
            "two" => "second",
            "three" => "third",
            "five" => "fifth",
            "eight" => "eighth",
            "nine" => "ninth",
            "twelve" => "twelfth",
            _ when word.EndsWith('y') => word[..^1] + "ieth",
            _ => word + "th",
        };
    }

    // Two pairs: 1995 is "nineteen ninety-five", 1905 is "nineteen oh five".
    private static string Year(int year) =>
        Cardinal(year / 100) + " " + (year % 100 < 10 ? "oh " + s_ones[year % 100] : Cardinal(year % 100));

    // 0–999 in words, without "and".
    private static string Cardinal(int n) =>
        n >= 100 ? s_ones[n / 100] + " hundred" + (n % 100 == 0 ? string.Empty : " " + Cardinal(n % 100))
        : n >= 20 ? s_tens[n / 10] + (n % 10 == 0 ? string.Empty : "-" + s_ones[n % 10])
        : s_ones[n];

    [GeneratedRegex(MonthDayPattern + "|" + MoneyPattern + "|" + OrdinalPattern + "|" + YearPattern, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex WrittenForm();

    [GeneratedRegex("(?<number>[0-9][0-9,]*(?:\\.[0-9]+)?)(?: (?:" + Scale + "))? (?<unit>[a-z]+)", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex SpokenAmount();
}
