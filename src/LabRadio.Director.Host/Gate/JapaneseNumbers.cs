// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LabRadio.Shared.Text;

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// Reads the numbers of a Japanese headline as the values and kinds that <see cref="NumberRule"/> gives for English: digits, kanji
/// numerals, large units, tenths, clock times and 初 as one. A year of an era is not converted and gives no value.
/// </summary>
/// <param name="counters">The counters that make a numeral of one kanji a number.</param>
/// <param name="exceptions">The words that hold a numeral but no number, as regular expressions.</param>
internal sealed partial class JapaneseNumbers(IReadOnlyList<string> counters, IReadOnlyList<string> exceptions)
{
    private const string KanjiDigits = "〇一二三四五六七八九";
    private const string Noon = "正午";
    private const string Afternoon = "午後";
    private const char Hour = '時';
    private const char Interval = '間';
    private const char MinuteOrHundredth = '分';
    private const char Tenth = '割';
    private const char Several = '数';
    private const char First = '初';
    private const int PercentPerTenth = 10;
    private const int CenturyStart = 2000;
    private const decimal Half = 0.5m;

    private readonly Regex _exceptions = new($@"\G(?:{string.Join('|', exceptions)})", RegexOptions.CultureInvariant);

    /// <summary>Reads every number of a headline: first in text order, then the two-digit years as years of this century.</summary>
    /// <param name="headline">The headline.</param>
    /// <returns>The numbers; none is exempt. A numeral that is too large to read gives none.</returns>
    public IReadOnlyList<NumberValue> Extract(string headline)
    {
        string text = headline.Normalize(NormalizationForm.FormKC);
        List<NumberValue> values = [];
        int i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, Noon, 0, Noon.Length) == 0)
            {
                values.Add(new NumberValue(NumberKind.Time, NumberRule.HoursPerHalfDay * NumberRule.MinutesPerHour, Noon, Exempt: false));
                i += Noon.Length;
            }
            else if (EraYear().Match(text, i) is { Success: true } era)
            {
                i += era.Length;
            }
            else if (HalfDay().Match(text, i) is { Success: true } marker
                && ReadClock(text, i + marker.Length, marker.Value == Afternoon, out int end, out decimal minutes))
            {
                values.Add(new NumberValue(NumberKind.Time, minutes, text[i..end], Exempt: false));
                i = end;
            }
            else if (this._exceptions.Match(text, i) is { Length: > 0 } word)
            {
                i += word.Length;
            }
            else if (text[i] == First)
            {
                values.Add(new NumberValue(NumberKind.Value, 1, text[i..(i + 1)], Exempt: false));
                i++;
            }
            else if (ReadClock(text, i, null, out end, out minutes))
            {
                values.Add(new NumberValue(NumberKind.Time, minutes, text[i..end], Exempt: false));
                i = end;
            }
            else if (ReadNumeral(text, i, out end, out decimal value))
            {
                if (this.Counts(text, i, end))
                {
                    int last = ReadUnit(text, end, ref value);
                    if (value != NumberRule.Unreadable)
                    {
                        values.Add(new NumberValue(NumberKind.Value, value, text[i..last], Exempt: false));
                    }

                    end = last;
                }

                i = end;
            }
            else
            {
                i++;
            }
        }

        values.AddRange(TwoDigitYear().Matches(text)
            .Select(m => new NumberValue(NumberKind.Value, CenturyStart + int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Value, Exempt: false)));
        return values;
    }

    [GeneratedRegex(@"\G(?:令和|平成|昭和|大正|明治)(?:元|[0-9〇一二三四五六七八九十]+)年?", RegexOptions.CultureInvariant)]
    private static partial Regex EraYear();

    /// <summary>A calendar year such as 27年, not a number of years and not a year of an era.</summary>
    [GeneratedRegex(@"(?<![0-9.,]|令和|平成|昭和|大正|明治)([0-9]{2})年(?!間|ぶり|半|前|後|以上|連続|目)", RegexOptions.CultureInvariant)]
    private static partial Regex TwoDigitYear();

    [GeneratedRegex(@"\G午[前後]", RegexOptions.CultureInvariant)]
    private static partial Regex HalfDay();

    [GeneratedRegex(@"\G[0-9]+(?:,[0-9]{3})*(?:\.[0-9]+)?", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();

    [GeneratedRegex(@"\G:([0-9]{2})(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex ColonMinutes();

    /// <summary>A half, but not the start of 半数, 半年, 半ば or 半期.</summary>
    [GeneratedRegex(@"\G半(?![数年ば期])", RegexOptions.CultureInvariant)]
    private static partial Regex HalfAfterHour();

    [GeneratedRegex(@"\G(?:年|時間|日|週間|[カヵヶか]月|倍)半(?![数年ば期])", RegexOptions.CultureInvariant)]
    private static partial Regex UnitAndHalf();

    /// <summary>The "some" of 10数人 (ten and some more), but not the start of 数学, 数値, 数字 or 数量.</summary>
    [GeneratedRegex(@"\G数(?![学値字量])", RegexOptions.CultureInvariant)]
    private static partial Regex AndSome();

    /// <summary>Reads 3時, 3時半, 3時15分 or 3:30, but not the duration 3時間.</summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The index of the hour.</param>
    /// <param name="afternoon">The half of the day; null leaves the hour as written.</param>
    /// <param name="end">The index after the time.</param>
    /// <param name="minutes">The minutes after midnight.</param>
    /// <returns>Whether a time starts there.</returns>
    private static bool ReadClock(string text, int start, bool? afternoon, out int end, out decimal minutes)
    {
        minutes = 0;
        if (!ReadNumeral(text, start, out end, out decimal hour) || hour > NumberRule.MaxClockHour || hour != decimal.Truncate(hour))
        {
            return false;
        }

        if (afternoon is { } secondHalf)
        {
            hour = (hour % NumberRule.HoursPerHalfDay) + (secondHalf ? NumberRule.HoursPerHalfDay : 0);
        }

        minutes = hour * NumberRule.MinutesPerHour;
        if (ColonMinutes().Match(text, end) is { Success: true } colon
            && int.Parse(colon.Groups[1].Value, CultureInfo.InvariantCulture) is < NumberRule.MinutesPerHour and int written)
        {
            end += colon.Length;
            minutes += written;
            return true;
        }

        if (!IsAt(text, end, Hour) || IsAt(text, end + 1, Interval))
        {
            return false;
        }

        end++;
        if (HalfAfterHour().IsMatch(text, end))
        {
            end++;
            minutes += NumberRule.MinutesPerHour / 2;
        }
        else if (ReadNumeral(text, end, out int minuteEnd, out decimal minute) && minute < NumberRule.MinutesPerHour && IsAt(text, minuteEnd, MinuteOrHundredth))
        {
            end = minuteEnd + 1;
            minutes += minute;
        }

        return true;
    }

    /// <summary>Reads digits, or kanji digits by place or with 十百千, and the units 万億兆 in falling order.</summary>
    private static bool ReadNumeral(string text, int start, out int end, out decimal value)
    {
        decimal total = 0;
        decimal section = 0;
        decimal? current = null;
        decimal lastSmall = decimal.MaxValue;
        decimal lastLarge = decimal.MaxValue;
        bool byPlace = false;
        int i = start;
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsAsciiDigit(c))
            {
                if (current is not null)
                {
                    break;
                }

                Match digits = Digits().Match(text, i);
                current = NumberRule.Read(digits.Value);
                byPlace = false;
                i += digits.Length;
                continue;
            }

            if (KanjiDigits.IndexOf(c, StringComparison.Ordinal) is >= 0 and int digit)
            {
                if (current is not null && !byPlace)
                {
                    break;
                }

                current = NumberRule.Plus(NumberRule.Times(current ?? 0, 10), digit);
                byPlace = true;
            }
            else if (SmallUnit(c) is { } small)
            {
                if (small >= lastSmall)
                {
                    break;
                }

                section = NumberRule.Plus(section, NumberRule.Times(current ?? 1, small));
                current = null;
                lastSmall = small;
            }
            else if (LargeUnit(text, i) is { } large)
            {
                decimal below = NumberRule.Plus(section, current ?? 0);
                if (below == 0 || large >= lastLarge)
                {
                    break;
                }

                total = NumberRule.Plus(total, NumberRule.Times(below, large));
                section = 0;
                current = null;
                lastSmall = decimal.MaxValue;
                lastLarge = large;
            }
            else
            {
                break;
            }

            i++;
        }

        end = i;
        value = NumberRule.Plus(NumberRule.Plus(total, section), current ?? 0);
        return end > start;
    }

    private static decimal? SmallUnit(char c) => c switch
    {
        '十' => 10,
        '百' => 100,
        '千' => 1_000,
        _ => null,
    };

    /// <summary>The value of 万, 億 or 兆, but not of the 万 in 万博 (a world exposition) and the 兆 in 兆し (a sign).</summary>
    private static decimal? LargeUnit(string text, int index) => text[index] switch
    {
        '万' when !IsAt(text, index + 1, '博') => 10_000,
        '億' => 100_000_000,
        '兆' when !IsAt(text, index + 1, 'し') => 1_000_000_000_000,
        _ => null,
    };

    /// <summary>Reads 割 as ten per cent, with 分 as one per cent, or a half after a duration; returns the index after them.</summary>
    private static int ReadUnit(string text, int end, ref decimal value)
    {
        if (IsAt(text, end, Tenth))
        {
            value = NumberRule.Times(value, PercentPerTenth);
            end++;
            if (ReadNumeral(text, end, out int partEnd, out decimal part) && part < PercentPerTenth && IsAt(text, partEnd, MinuteOrHundredth))
            {
                value = NumberRule.Plus(value, part);
                end = partEnd + 1;
            }

            return end;
        }

        if (UnitAndHalf().Match(text, end) is { Success: true } half)
        {
            value = NumberRule.Plus(value, Half);
            end += half.Length;
        }

        return end;
    }

    private static bool IsAt(string text, int index, char expected) => index < text.Length && text[index] == expected;

    /// <summary>Whether the character is a kanji; half of a surrogate pair is none.</summary>
    private static bool IsKanji(char c) => Rune.TryCreate(c, out Rune character) && JapaneseCharacters.IsKanji(character);

    /// <summary>
    /// Whether a numeral is a number: one kanji alone only beside a digit or before a counter, and none in an inexact count such as
    /// 数十人 or 10数人. A 数 that ends a longer word (人数3) does not make digits inexact.
    /// </summary>
    private bool Counts(string text, int start, int end)
    {
        bool hasDigits = text[start..end].Any(char.IsAsciiDigit);
        if (start > 0 && text[start - 1] == Several && (!hasDigits || start == 1 || !IsKanji(text[start - 2])))
        {
            return false;
        }

        if (AndSome().IsMatch(text, end))
        {
            return false;
        }

        return hasDigits
            || end - start > 1
            || (start > 0 && char.IsAsciiDigit(text[start - 1]))
            || counters.Any(c => string.CompareOrdinal(text, end, c, 0, c.Length) == 0);
    }
}
