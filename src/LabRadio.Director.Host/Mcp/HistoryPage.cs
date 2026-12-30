// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Mcp;

/// <summary>One as-run record as stored, marked scheduled or development by its programme id.</summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="EntryIndex">The entry index; null on a programme-level record.</param>
/// <param name="Event">The event.</param>
/// <param name="Kind">The kind.</param>
/// <param name="RefIds">The ref ids.</param>
/// <param name="ScheduledAt">The programme's start.</param>
/// <param name="At">When the record was written.</param>
/// <param name="Outcome">The outcome; null on a <c>started</c> record.</param>
/// <param name="Reason">The reason, or null.</param>
/// <param name="FeedId">The feed id of the show of an <c>episode</c>; absent on the wire when the record has none.</param>
/// <param name="Fill">True on the record of an entry of fill; absent on the wire otherwise.</param>
/// <param name="Seconds">The length of a silence; absent on the wire otherwise.</param>
/// <param name="Development">Whether the programme is a development run.</param>
internal sealed record HistoryRecord(
    string ProgrammeId,
    int? EntryIndex,
    AsRunEvent Event,
    EntryKind Kind,
    IReadOnlyList<string> RefIds,
    DateTimeOffset ScheduledAt,
    DateTimeOffset At,
    AsRunOutcome? Outcome,
    AsRunReason? Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FeedId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Fill,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Seconds,
    bool Development);

/// <summary>The reply of <c>history</c>: one page of the matching records in log order and the continuation of the next page.</summary>
/// <param name="SchemaVersion">The reply schema version.</param>
/// <param name="Records">The records of the page.</param>
/// <param name="Continuation">The continuation; null when no further record matches.</param>
internal sealed record HistoryPage(int SchemaVersion, IReadOnlyList<HistoryRecord> Records, string? Continuation)
{
    private const string NoFilter = "all";
    private const string ProgrammeFilter = "p:";
    private const string RangeFilter = "r:";
    private const string RangeSeparator = "/";

    private static readonly string[] s_boundFormats =
    [
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
    ];

    /// <summary>
    /// Builds one page from the as-run records: no filter, one programme, or the records with <c>from</c> &lt;= <c>at</c> &lt;
    /// <c>to</c>; or gives the error code of an invalid request.
    /// </summary>
    /// <param name="log">Every as-run record, in file order.</param>
    /// <param name="programmeId">The programme filter, or null.</param>
    /// <param name="from">The start of the range, ISO 8601 with an offset, or null.</param>
    /// <param name="to">The end of the range, ISO 8601 with an offset, or null.</param>
    /// <param name="pageSize">The page size argument as sent; null for the largest.</param>
    /// <param name="continuation">The continuation of the previous page, or null.</param>
    /// <param name="maxPageSize">The largest page size.</param>
    /// <returns>The page, or the error code.</returns>
    public static (HistoryPage? Page, string? Error) Read(
        IReadOnlyList<AsRunEntry> log,
        string? programmeId,
        string? from,
        string? to,
        JsonElement? pageSize,
        string? continuation,
        int maxPageSize)
    {
        if (programmeId is not null && (from is not null || to is not null))
        {
            return (null, ToolErrors.InvalidFilter);
        }

        string filter = NoFilter;
        Func<AsRunEntry, bool> matches = _ => true;
        if (programmeId is not null)
        {
            filter = ProgrammeFilter + programmeId;
            matches = r => r.ProgrammeId == programmeId;
        }
        else if (from is not null || to is not null)
        {
            if (!TryParseBound(from, out DateTimeOffset start) || !TryParseBound(to, out DateTimeOffset end) || end <= start)
            {
                return (null, ToolErrors.InvalidRange);
            }

            filter = string.Concat(RangeFilter, start.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), RangeSeparator, end.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            matches = r => r.At >= start && r.At < end;
        }

        // A page size that is given must be a whole number from 1 to the maximum.
        int size = maxPageSize;
        if (pageSize is { ValueKind: not JsonValueKind.Null } given
            && (given.ValueKind != JsonValueKind.Number || !given.TryGetInt32(out size) || size < 1 || size > maxPageSize))
        {
            return (null, ToolErrors.InvalidPageSize);
        }

        int offset = 0;
        if (continuation is not null && !HistoryCursor.TryDecode(continuation, filter, out offset))
        {
            return (null, ToolErrors.InvalidContinuation);
        }

        AsRunEntry[] matching = [.. log.Where(matches)];
        HistoryRecord[] records =
        [
            .. matching.Skip(offset).Take(size).Select(r => new HistoryRecord(
                r.ProgrammeId,
                r.EntryIndex,
                r.Event,
                r.Kind,
                r.RefIds,
                r.ScheduledAt,
                r.At,
                r.Outcome,
                r.Reason,
                r.FeedId,
                r.Fill,
                r.Seconds,
                ProgrammeIds.IsDevelopment(r.ProgrammeId))),
        ];
        int next = offset + records.Length;
        string? nextContinuation = next < matching.Length ? HistoryCursor.Encode(next, filter) : null;
        return (new HistoryPage(StationTools.SchemaVersion, records, nextContinuation), null);
    }

    /// <summary>A bound is an ISO 8601 date and time, with or without a fraction of a second, that ends in an offset or <c>Z</c>.</summary>
    private static bool TryParseBound(string? text, out DateTimeOffset bound)
    {
        bound = default;
        return text is not null && DateTimeOffset.TryParseExact(text, s_boundFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out bound);
    }
}
