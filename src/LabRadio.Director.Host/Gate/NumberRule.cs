// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LabRadio.Director.Host.Gate;

/// <summary>The kind of a number value; values of different kinds never match.</summary>
internal enum NumberKind
{
    /// <summary>A count, amount, ordinal or year.</summary>
    Value,

    /// <summary>A clock time, in minutes after midnight.</summary>
    Time,
}

/// <summary>One number read from a text.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Value">The value, or <see cref="NumberRule.Unreadable"/>.</param>
/// <param name="Span">The text of the number, reported as the token.</param>
/// <param name="Exempt">Whether it is a bare "one" that the rule ignores.</param>
internal sealed record NumberValue(NumberKind Kind, decimal Value, string Span, bool Exempt);

/// <summary>
/// The numbers rule of the restatement gate: every number of the output that is not exempt must be
/// a source value of the same kind. Currency signs and unit words are ignored.
/// </summary>
internal static partial class NumberRule
{
    /// <summary>The value of a number that is too large to read, or that has digits of another script; it matches no source value.</summary>
    public const decimal Unreadable = decimal.MaxValue;

    /// <summary>The minutes of an hour.</summary>
    internal const int MinutesPerHour = 60;

    /// <summary>The hours of a half of the day.</summary>
    internal const int HoursPerHalfDay = 12;

    /// <summary>The last hour of a clock time.</summary>
    internal const int MaxClockHour = 24;

    private const decimal Thousand = 1_000m;
    private const decimal Million = 1_000_000m;
    private const decimal Billion = 1_000_000_000m;
    private const decimal Trillion = 1_000_000_000_000m;
    private const decimal Dozen = 12m;
    private const decimal Hundred = 100m;
    private const int MinuteDigits = 2;
    private const string Bare = "one";
    private const string Article = "a";
    private const string And = "and";
    private const string Hyphen = "-";
    private const string Dot = ".";
    private const string Colon = ":";
    private const string Percent = "%";

    private static readonly FrozenDictionary<string, (decimal Value, WordClass Class)> s_cardinals = BuildCardinals();
    private static readonly FrozenDictionary<string, (decimal Value, WordClass Class)> s_ordinals = BuildOrdinals();

    private static readonly FrozenDictionary<string, decimal> s_scaleAbbreviations = new Dictionary<string, decimal>(StringComparer.Ordinal)
    {
        ["bn"] = Billion,
        ["bln"] = Billion,
        ["bil"] = Billion,
        ["mn"] = Million,
        ["mln"] = Million,
        ["mil"] = Million,
        ["tn"] = Trillion,
        ["tril"] = Trillion,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> s_currencySigns = new[] { "$", "¥", "€", "£" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> s_unitWords = new[]
    {
        "yen", "dollar", "dollars", "euro", "euros", "pound", "pounds", "percent",
        "year", "years", "month", "months", "week", "weeks", "day", "days",
        "hour", "hours", "minute", "minutes", "second", "seconds",
        "meter", "meters", "metre", "metres", "kilometer", "kilometers", "kilometre", "kilometres",
        "kilogram", "kilograms", "ton", "tons", "tonne", "tonnes", "degree", "degrees",
    }.ToFrozenSet(StringComparer.Ordinal);

    private enum TokenType
    {
        Number,
        Word,
        Symbol,
    }

    private enum WordClass
    {
        None,
        Unit,
        Teen,
        Tens,
        Hundred,
        Scale,
    }

    /// <summary>Returns the first output number that is not a source value of the same kind, or null.</summary>
    /// <param name="output">The brief text.</param>
    /// <param name="sourceTexts">The source texts.</param>
    /// <returns>The first failing number, or null.</returns>
    public static NumberValue? FirstFailure(string output, IReadOnlyList<string> sourceTexts) => FirstFailure(output, sourceTexts.SelectMany(Extract));

    /// <summary>Returns the first output number that is not exempt and not a source value of the same kind, or null.</summary>
    /// <param name="output">The output text.</param>
    /// <param name="sourceValues">The numbers of the source; one that is <see cref="Unreadable"/> matches nothing.</param>
    /// <returns>The first failing number, or null.</returns>
    public static NumberValue? FirstFailure(string output, IEnumerable<NumberValue> sourceValues)
    {
        HashSet<(NumberKind, decimal)> source = [.. sourceValues.Where(v => v.Value != Unreadable).Select(v => (v.Kind, v.Value))];
        return Extract(output).FirstOrDefault(v => !v.Exempt && !source.Contains((v.Kind, v.Value)));
    }

    /// <summary>Reads every number of a text in text order.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The numbers, exempt ones included.</returns>
    public static IReadOnlyList<NumberValue> Extract(string text)
    {
        string folded = TextNormaliser.Fold(text);
        List<Token> tokens = Tokenise(folded);
        List<NumberValue> values = [];
        int i = 0;
        while (i < tokens.Count)
        {
            Token token = tokens[i];
            int next = token.Type switch
            {
                TokenType.Number => ReadDigits(folded, tokens, i, values),
                TokenType.Word => ReadWords(folded, tokens, i, values),
                _ => i + 1,
            };
            i = Math.Max(next, i + 1);
        }

        return values;
    }

    /// <summary>The value of plain digits, with or without a decimal point, or <see cref="Unreadable"/>.</summary>
    /// <param name="digits">The digits; commas are skipped.</param>
    /// <returns>The value.</returns>
    internal static decimal Read(string digits) =>
        decimal.TryParse(digits.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) ? value : Unreadable;

    /// <summary>The product with a factor of at least 1, or <see cref="Unreadable"/> when it is too large.</summary>
    /// <param name="value">The value.</param>
    /// <param name="factor">The factor.</param>
    /// <returns>The product.</returns>
    internal static decimal Times(decimal value, decimal factor) => value >= Unreadable / factor ? Unreadable : value * factor;

    /// <summary>The sum of two values, or <see cref="Unreadable"/> when it is too large.</summary>
    /// <param name="value">The value.</param>
    /// <param name="added">The value to add.</param>
    /// <returns>The sum.</returns>
    internal static decimal Plus(decimal value, decimal added) => value >= Unreadable - added ? Unreadable : value + added;

    [GeneratedRegex(@"(?<number>\d+(?:,\d{3})*(?:\.\d+)?)(?<suffix>[A-Za-z]+)?|(?<word>[A-Za-z]+)|(?<symbol>[^\sA-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    private static List<Token> Tokenise(string text)
    {
        List<Token> tokens = [];
        foreach (Match match in TokenPattern().Matches(text))
        {
            if (match.Groups["number"].Success)
            {
                tokens.Add(new Token(TokenType.Number, match.Groups["number"].Value, match.Groups["suffix"].Value, match.Index, match.Index + match.Length));
            }
            else if (match.Groups["word"].Success)
            {
                tokens.Add(new Token(TokenType.Word, match.Value.ToLowerInvariant(), string.Empty, match.Index, match.Index + match.Length));
            }
            else
            {
                tokens.Add(new Token(TokenType.Symbol, match.Value, string.Empty, match.Index, match.Index + match.Length));
            }
        }

        return tokens;
    }

    /// <summary>Reads a digit number with its suffix, a clock time, or a magnitude word after it.</summary>
    private static int ReadDigits(string text, List<Token> tokens, int start, List<NumberValue> values)
    {
        Token token = tokens[start];
        decimal value = Read(token.Text);
        bool currency = start > 0 && IsSymbol(tokens[start - 1], s_currencySigns);
        int end = start;
        string suffix = token.Suffix;

        if (suffix.Length > 0)
        {
            if (value != Unreadable && TryTimeMarker(suffix, out bool suffixPm))
            {
                values.Add(Time(text, token, token, Hours(value, suffixPm) * MinutesPerHour));
                return start + 1;
            }

            value = Times(value, SuffixScale(suffix, currency));
        }
        else if (IsMinutes(tokens, start) && value <= MaxClockHour)
        {
            decimal minutes = decimal.Parse(tokens[start + 2].Text, CultureInfo.InvariantCulture);
            int last = start + 2;
            decimal hours = TryMarkerAfter(tokens, last, out bool pm, out int markerEnd) ? Hours(value, pm) : value;
            last = markerEnd;
            values.Add(Time(text, token, tokens[last], (hours * MinutesPerHour) + minutes));
            return last + 1;
        }
        else if (value != Unreadable && TryMarkerAfter(tokens, start, out bool pm, out int markerEnd) && markerEnd > start)
        {
            values.Add(Time(text, token, tokens[markerEnd], Hours(value, pm) * MinutesPerHour));
            return markerEnd + 1;
        }

        while (end + 1 < tokens.Count && TryScaleAfter(tokens, end + 1, out decimal scale, out int scaleEnd))
        {
            value = Times(value, scale);
            end = scaleEnd;
        }

        values.Add(new NumberValue(NumberKind.Value, value, Span(text, token, tokens[end]), Exempt: false));
        return end + 1;
    }

    /// <summary>Reads a phrase of number words ("three hundred and forty", "a dozen", "twenty-first").</summary>
    private static int ReadWords(string text, List<Token> tokens, int start, List<NumberValue> values)
    {
        int i = start;
        decimal total = 0;
        decimal current = 0;
        WordClass last = WordClass.None;
        int words = 0;
        int end = start;
        int resume = -1;

        // "a hundred", "a million", "a dozen": the article stands for one.
        if (tokens[i].Text == Article && i + 1 < tokens.Count && s_cardinals.TryGetValue(tokens[i + 1].Text, out (decimal Value, WordClass Class) afterArticle)
            && afterArticle.Class is WordClass.Hundred or WordClass.Scale)
        {
            current = 1;
            last = WordClass.Unit;
            words = 1;
            i++;
        }

        while (i < tokens.Count)
        {
            Token token = tokens[i];
            if (token.Type == TokenType.Word && s_cardinals.TryGetValue(token.Text, out (decimal Value, WordClass Class) cardinal) && Follows(last, cardinal.Class))
            {
                Apply(cardinal, ref total, ref current);
                last = cardinal.Class;
                words++;
                end = i;
                i++;
                continue;
            }

            if (token.Type == TokenType.Word && s_ordinals.TryGetValue(token.Text, out (decimal Value, WordClass Class) ordinal))
            {
                if (last is WordClass.Unit or WordClass.Teen)
                {
                    // A fraction ("one third", "one-fifth"): the denominator is not a value.
                    resume = s_unitWords.Contains(token.Text) ? -1 : i + 1;
                    break;
                }

                if (Follows(last, ordinal.Class))
                {
                    Apply(ordinal, ref total, ref current);
                    words++;
                    end = i;
                }

                break;
            }

            bool joins = i + 1 < tokens.Count && tokens[i + 1].Type == TokenType.Word;
            if (joins && IsSymbol(token, Hyphen) && last == WordClass.Tens
                && (IsClass(tokens[i + 1].Text, s_cardinals, WordClass.Unit) || IsClass(tokens[i + 1].Text, s_ordinals, WordClass.Unit)))
            {
                i++;
                continue;
            }

            if (joins && IsSymbol(token, Hyphen) && last is WordClass.Unit or WordClass.Teen && s_ordinals.ContainsKey(tokens[i + 1].Text))
            {
                resume = i + 2;
                break;
            }

            if (joins && token.Type == TokenType.Word && token.Text == And && last is WordClass.Hundred or WordClass.Scale
                && s_cardinals.TryGetValue(tokens[i + 1].Text, out (decimal Value, WordClass Class) afterAnd) && afterAnd.Class is WordClass.Unit or WordClass.Teen or WordClass.Tens)
            {
                i++;
                continue;
            }

            break;
        }

        if (words == 0)
        {
            return start + 1;
        }

        decimal value = Plus(total, current);
        if (words == 1 && value <= HoursPerHalfDay && s_cardinals.ContainsKey(tokens[start].Text) && TryMarkerAfter(tokens, end, out bool wordPm, out int wordMarkerEnd) && wordMarkerEnd > end)
        {
            values.Add(Time(text, tokens[start], tokens[wordMarkerEnd], Hours(value, wordPm) * MinutesPerHour));
            return wordMarkerEnd + 1;
        }

        bool currency = start > 0 && IsSymbol(tokens[start - 1], s_currencySigns);
        bool exempt = words == 1 && tokens[start].Text == Bare && !currency && !UnitFollows(tokens, end);
        values.Add(new NumberValue(NumberKind.Value, value, Span(text, tokens[start], tokens[end]), exempt));
        return resume > end ? resume : end + 1;
    }

    private static bool Follows(WordClass last, WordClass next) => last switch
    {
        WordClass.None => true,
        WordClass.Unit or WordClass.Teen => next is WordClass.Hundred or WordClass.Scale,
        WordClass.Tens => next is WordClass.Unit or WordClass.Scale,
        WordClass.Hundred => next is WordClass.Unit or WordClass.Teen or WordClass.Tens or WordClass.Scale,
        WordClass.Scale => next is WordClass.Unit or WordClass.Teen or WordClass.Tens or WordClass.Hundred,
        _ => false,
    };

    private static void Apply((decimal Value, WordClass Class) word, ref decimal total, ref decimal current)
    {
        switch (word.Class)
        {
            case WordClass.Hundred:
                current = Times(current == 0 ? 1 : current, word.Value);
                break;
            case WordClass.Scale:
                total = Plus(total, Times(current == 0 ? 1 : current, word.Value));
                current = 0;
                break;
            default:
                current = Plus(current, word.Value);
                break;
        }
    }

    private static bool IsClass(string word, FrozenDictionary<string, (decimal Value, WordClass Class)> table, WordClass wordClass) =>
        table.TryGetValue(word, out (decimal Value, WordClass Class) entry) && entry.Class == wordClass;

    private static decimal SuffixScale(string suffix, bool currency)
    {
        string lower = suffix.ToLowerInvariant();
        return suffix switch
        {
            "K" or "k" => Thousand,
            "M" => Million,
            "B" => Billion,
            "m" when currency => Million,
            "b" when currency => Billion,
            _ when s_scaleAbbreviations.TryGetValue(lower, out decimal scale) => scale,
            _ => 1,
        };
    }

    private static bool TryScaleAfter(List<Token> tokens, int index, out decimal scale, out int end)
    {
        Token token = tokens[index];
        end = index;
        scale = 1;
        if (token.Type != TokenType.Word)
        {
            return false;
        }

        if (s_cardinals.TryGetValue(token.Text, out (decimal Value, WordClass Class) word) && word.Class is WordClass.Hundred or WordClass.Scale)
        {
            scale = word.Value;
            return true;
        }

        if (s_scaleAbbreviations.TryGetValue(token.Text, out scale))
        {
            if (index + 1 < tokens.Count && IsSymbol(tokens[index + 1], Dot) && tokens[index + 1].Start == token.End)
            {
                end = index + 1;
            }

            return true;
        }

        return false;
    }

    private static bool IsMinutes(List<Token> tokens, int start) =>
        start + 2 < tokens.Count
        && IsSymbol(tokens[start + 1], Colon)
        && tokens[start + 2].Type == TokenType.Number
        && tokens[start + 2].Suffix.Length == 0
        && tokens[start + 2].Text.Length == MinuteDigits
        && tokens[start + 2].Text.All(char.IsAsciiDigit)
        && int.Parse(tokens[start + 2].Text, CultureInfo.InvariantCulture) < MinutesPerHour;

    /// <summary>Reads "am", "pm", "a.m." or "p.m." after the token at <paramref name="index"/>.</summary>
    private static bool TryMarkerAfter(List<Token> tokens, int index, out bool pm, out int end)
    {
        end = index;
        pm = false;
        int i = index + 1;
        if (i >= tokens.Count || tokens[i].Type != TokenType.Word)
        {
            return false;
        }

        if (TryTimeMarker(tokens[i].Text, out pm))
        {
            end = i;
            return true;
        }

        if (tokens[i].Text is "a" or "p" && i + 2 < tokens.Count && IsSymbol(tokens[i + 1], Dot) && tokens[i + 2].Text == "m")
        {
            pm = tokens[i].Text == "p";
            end = i + 3 < tokens.Count && IsSymbol(tokens[i + 3], Dot) ? i + 3 : i + 2;
            return true;
        }

        return false;
    }

    private static bool TryTimeMarker(string text, out bool pm)
    {
        string lower = text.ToLowerInvariant();
        pm = lower == "pm";
        return lower is "am" or "pm";
    }

    private static decimal Hours(decimal hour, bool pm) => (hour % HoursPerHalfDay) + (pm ? HoursPerHalfDay : 0);

    private static bool UnitFollows(List<Token> tokens, int end)
    {
        int i = end + 1;
        if (i < tokens.Count && IsSymbol(tokens[i], Hyphen))
        {
            i++;
        }

        return i < tokens.Count && (IsSymbol(tokens[i], Percent) || (tokens[i].Type == TokenType.Word && s_unitWords.Contains(tokens[i].Text)));
    }

    private static bool IsSymbol(Token token, string symbol) => token.Type == TokenType.Symbol && token.Text == symbol;

    private static bool IsSymbol(Token token, FrozenSet<string> symbols) => token.Type == TokenType.Symbol && symbols.Contains(token.Text);

    private static NumberValue Time(string text, Token first, Token last, decimal minutes) =>
        new(NumberKind.Time, minutes, Span(text, first, last), Exempt: false);

    private static string Span(string text, Token first, Token last) => text[first.Start..last.End];

    private static FrozenDictionary<string, (decimal Value, WordClass Class)> BuildCardinals()
    {
        Dictionary<string, (decimal, WordClass)> words = new(StringComparer.Ordinal);
        string[] units = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
        string[] teens = ["ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
        string[] tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
        for (int n = 0; n < units.Length; n++)
        {
            words[units[n]] = (n, WordClass.Unit);
        }

        for (int n = 0; n < teens.Length; n++)
        {
            words[teens[n]] = (n + teens.Length, WordClass.Teen);
        }

        for (int n = 0; n < tens.Length; n++)
        {
            words[tens[n]] = ((n + 2) * teens.Length, WordClass.Tens);
        }

        words["hundred"] = (Hundred, WordClass.Hundred);
        words["thousand"] = (Thousand, WordClass.Scale);
        words["million"] = (Million, WordClass.Scale);
        words["billion"] = (Billion, WordClass.Scale);
        words["trillion"] = (Trillion, WordClass.Scale);
        words["dozen"] = (Dozen, WordClass.Scale);
        return words.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, (decimal Value, WordClass Class)> BuildOrdinals()
    {
        Dictionary<string, (decimal, WordClass)> words = new(StringComparer.Ordinal);
        string[] units = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth"];
        string[] teens = ["tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth"];
        string[] tens = ["twentieth", "thirtieth", "fortieth", "fiftieth", "sixtieth", "seventieth", "eightieth", "ninetieth"];
        for (int n = 0; n < units.Length; n++)
        {
            words[units[n]] = (n + 1, WordClass.Unit);
        }

        for (int n = 0; n < teens.Length; n++)
        {
            words[teens[n]] = (n + teens.Length, WordClass.Teen);
        }

        for (int n = 0; n < tens.Length; n++)
        {
            words[tens[n]] = ((n + 2) * teens.Length, WordClass.Tens);
        }

        words["hundredth"] = (Hundred, WordClass.Hundred);
        words["thousandth"] = (Thousand, WordClass.Scale);
        return words.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private sealed record Token(TokenType Type, string Text, string Suffix, int Start, int End);
}
