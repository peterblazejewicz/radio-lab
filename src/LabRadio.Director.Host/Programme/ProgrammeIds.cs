// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Programme ids: <c>yyyy-MM-ddTHHmm</c>, the broadcast day and the local start of a block of the timetable; or
/// <c>yyyy-MM-dd.&lt;n&gt;</c> for a development run of a broadcast day, n from 1. The earlier builds named the one programme of a day
/// <c>yyyy-MM-dd</c>, the UTC date of its start; their files and records keep that id.
/// </summary>
internal static class ProgrammeIds
{
    private const string DayFormat = "yyyy-MM-dd";
    private const string BlockStartFormat = "'T'HHmm";
    private const char SequenceSeparator = '.';

    /// <summary>The id of a broadcast day: its date.</summary>
    /// <param name="day">The broadcast day, a local date.</param>
    /// <returns>The id.</returns>
    public static string Day(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>The id of a block of the timetable; as text the ids sort in the order of air.</summary>
    /// <param name="day">The broadcast day, a local date.</param>
    /// <param name="start">The local start that the timetable gives.</param>
    /// <returns>The id.</returns>
    public static string Block(DateOnly day, TimeOnly start) =>
        Day(day) + start.ToString(BlockStartFormat, CultureInfo.InvariantCulture);

    /// <summary>Gets the start that the id of a block names, in local time.</summary>
    /// <param name="blockId">The id of a block of the timetable.</param>
    /// <returns>The start.</returns>
    public static TimeOnly StartOf(string blockId) => TimeOnly.ParseExact(blockId.AsSpan(DayFormat.Length), BlockStartFormat, CultureInfo.InvariantCulture);

    /// <summary>The id of a development run: the day's id, a dot and the sequence number.</summary>
    /// <param name="dayId">The id of the broadcast day.</param>
    /// <param name="sequence">The sequence number, from 1.</param>
    /// <returns>The id.</returns>
    public static string Development(string dayId, int sequence) =>
        dayId + SequenceSeparator + sequence.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether a text has the form of a programme id: a date, a date with the start of a block, or a date, a dot and a sequence number from 1.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True for each of the forms.</returns>
    public static bool IsProgrammeId(string text) =>
        text.Length >= DayFormat.Length
        && DateOnly.TryParseExact(text.AsSpan(0, DayFormat.Length), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
        && (text.Length == DayFormat.Length
            || SequenceOf(text, text[..DayFormat.Length]) >= 1
            || TimeOnly.TryParseExact(text.AsSpan(DayFormat.Length), BlockStartFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _));

    /// <summary>The date of a programme id: the broadcast day of a block or of a development run, else the UTC date.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The date; null when the text is no programme id.</returns>
    public static DateOnly? DateOf(string programmeId) =>
        IsProgrammeId(programmeId) ? DateOnly.ParseExact(programmeId.AsSpan(0, DayFormat.Length), DayFormat, CultureInfo.InvariantCulture) : null;

    /// <summary>Whether an id is the id of a block of the timetable.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>True for the <c>yyyy-MM-ddTHHmm</c> form.</returns>
    public static bool IsBlock(string programmeId) =>
        programmeId.Length > DayFormat.Length && IsProgrammeId(programmeId) && !IsDevelopment(programmeId);

    /// <summary>Whether an id is the id of a development run.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>True for the <c>yyyy-MM-dd.&lt;n&gt;</c> form.</returns>
    public static bool IsDevelopment(string programmeId)
    {
        return programmeId.Length > DayFormat.Length && SequenceOf(programmeId, programmeId[..DayFormat.Length]) is not null;
    }

    /// <summary>The sequence number of a development id of a given day.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="dayId">The id of the day.</param>
    /// <returns>The sequence number, or null when the id is not a development id of that day.</returns>
    public static int? SequenceOf(string programmeId, string dayId)
    {
        string prefix = dayId + SequenceSeparator;
        return programmeId.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(programmeId.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int sequence)
            ? sequence
            : null;
    }
}
