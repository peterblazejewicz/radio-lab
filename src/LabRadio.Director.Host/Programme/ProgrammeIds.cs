// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Programme ids: <c>yyyy-MM-dd</c>, the UTC date of the programme's
/// <c>start_at</c>, or <c>yyyy-MM-dd.&lt;n&gt;</c> for a development run, n from 1.
/// </summary>
internal static class ProgrammeIds
{
    private const string DayFormat = "yyyy-MM-dd";
    private const char SequenceSeparator = '.';

    /// <summary>The id of a scheduled programme: the UTC date of its start.</summary>
    /// <param name="startAt">The programme start.</param>
    /// <returns>The id.</returns>
    public static string Scheduled(DateTimeOffset startAt) => startAt.UtcDateTime.ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>The id of a development run: the day's id, a dot and the sequence number.</summary>
    /// <param name="dayId">The id of the day's scheduled programme.</param>
    /// <param name="sequence">The sequence number, from 1.</param>
    /// <returns>The id.</returns>
    public static string Development(string dayId, int sequence) =>
        dayId + SequenceSeparator + sequence.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether a text has the form of a programme id: a date, or a date, a dot and a sequence number from 1.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for either form.</returns>
    public static bool IsProgrammeId(string text) =>
        text.Length >= DayFormat.Length
        && DateOnly.TryParseExact(text.AsSpan(0, DayFormat.Length), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
        && (text.Length == DayFormat.Length || SequenceOf(text, text[..DayFormat.Length]) >= 1);

    /// <summary>The UTC date of a programme id, scheduled or development.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The date; null when the text is no programme id.</returns>
    public static DateOnly? DateOf(string programmeId) =>
        IsProgrammeId(programmeId) ? DateOnly.ParseExact(programmeId.AsSpan(0, DayFormat.Length), DayFormat, CultureInfo.InvariantCulture) : null;

    /// <summary>Whether an id is the id of a development run.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>True for the <c>yyyy-MM-dd.&lt;n&gt;</c> form.</returns>
    public static bool IsDevelopment(string programmeId)
    {
        return programmeId.Length > DayFormat.Length && SequenceOf(programmeId, programmeId[..DayFormat.Length]) is not null;
    }

    /// <summary>The sequence number of a development id of a given day.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="dayId">The id of the day's scheduled programme.</param>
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
