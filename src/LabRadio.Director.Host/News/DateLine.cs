// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;

namespace LabRadio.Director.Host.News;

/// <summary>The date line and the attributions of the news segment.</summary>
internal static class DateLine
{
    /// <summary>The attribution read after the date line: "From &lt;source name&gt;.".</summary>
    /// <param name="sourceName">The source name of the feed.</param>
    /// <returns>The attribution text.</returns>
    public static string Attribution(string sourceName) => "From " + sourceName + ".";

    /// <summary>The attribution read before the first item from Japanese, which says that a model translated the headlines.</summary>
    /// <param name="sourceName">The source name of the feed of Japanese headlines.</param>
    /// <returns>The attribution text.</returns>
    public static string JapaneseAttribution(string sourceName) => "From Japanese headlines of " + sourceName + ", translated by a language model.";

    private static readonly CompositeFormat s_format = CompositeFormat.Parse("Here is the news from Japan of {0}, {1} {2}.");

    private static readonly string[] s_units = ["", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth"];

    private static readonly string[] s_teens =
        ["tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth"];

    private static readonly string[] s_tens = ["", "", "twenty", "thirty"];

    private static readonly string[] s_tensOrdinals = ["", "", "twentieth", "thirtieth"];

    /// <summary>The date line of a programme: the local date of <paramref name="startAt"/> in <paramref name="zone"/>.</summary>
    /// <param name="startAt">The programme start.</param>
    /// <param name="zone">The programme time zone.</param>
    /// <returns>The date line text.</returns>
    public static string For(DateTimeOffset startAt, TimeZoneInfo zone)
    {
        DateTime local = TimeZoneInfo.ConvertTime(startAt, zone).DateTime;
        DateTimeFormatInfo names = CultureInfo.InvariantCulture.DateTimeFormat;
        return string.Format(CultureInfo.InvariantCulture, s_format, names.GetDayName(local.DayOfWeek), names.GetMonthName(local.Month), OrdinalDay(local.Day));
    }

    private static string OrdinalDay(int day)
    {
        int tens = day / s_teens.Length;
        int units = day % s_teens.Length;
        return tens switch
        {
            0 => s_units[units],
            1 => s_teens[units],
            _ when units == 0 => s_tensOrdinals[tens],
            _ => s_tens[tens] + "-" + s_units[units],
        };
    }
}
