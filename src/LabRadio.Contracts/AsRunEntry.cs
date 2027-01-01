// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>
/// One as-run record. A programme has either records of its planned entries or one programme-level <c>ended</c> record, never both; records
/// of fill and of silence may stand beside either. An entry that plays has a <c>started</c> and an <c>ended</c> record, and a phrase that
/// plays again one more <c>started</c> per start; a skipped entry and a programme-level skip have the <c>ended</c> one only.
/// </summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="EntryIndex">The entry index; null on a programme-level record and on a silence.</param>
/// <param name="Event">The event.</param>
/// <param name="Kind">An entry kind, or <see cref="EntryKind.Programme"/>.</param>
/// <param name="RefIds">Copied from the entry.</param>
/// <param name="ScheduledAt">The programme's <c>start_at</c>.</param>
/// <param name="At">
/// When the record is written: on <c>started</c> before the player starts, on <c>ended</c> after the entry or programme ended. An
/// <c>interrupted</c> record is written at the next start or later, so its time is not the time of the crash. On a silence: its start.
/// </param>
/// <param name="Outcome">The outcome; null on <c>started</c> and on a silence.</param>
/// <param name="Reason">Null on <c>started</c>, and when played or interrupted.</param>
/// <param name="FeedId">Copied from the entry: the feed id of the show of an <c>episode</c>; else null and absent on the wire.</param>
/// <param name="Fill">True on the record of an entry of fill; else false and absent on the wire.</param>
/// <param name="Seconds">The length of a silence; else null and absent on the wire.</param>
public sealed record AsRunEntry(
    string ProgrammeId,
    int? EntryIndex,
    AsRunEvent Event,
    EntryKind Kind,
    IReadOnlyList<string> RefIds,
    DateTimeOffset ScheduledAt,
    DateTimeOffset At,
    AsRunOutcome? Outcome,
    AsRunReason? Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FeedId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Fill = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Seconds = null)
{
    /// <summary>Gets a value indicating whether the record stands for a whole programme and not for one of its entries; false on a silence, which has no entry index and ends nothing; no field on the wire.</summary>
    [JsonIgnore]
    public bool IsProgrammeLevel => this.EntryIndex is null && this.Event != AsRunEvent.Silence;
}

/// <summary>The as-run event. On the wire each is its snake_case name.</summary>
public enum AsRunEvent
{
    /// <summary>The entry or programme ended.</summary>
    Ended,

    /// <summary>The entry is about to play; alone it does not end the entry.</summary>
    Started,

    /// <summary>A time with nothing on air; it has no entry index and does not end the programme.</summary>
    Silence,
}

/// <summary>The as-run outcome. On the wire each is its snake_case name.</summary>
public enum AsRunOutcome
{
    /// <summary>The entry played.</summary>
    Played,

    /// <summary>The entry or programme was skipped.</summary>
    Skipped,

    /// <summary>The entry failed.</summary>
    Failed,

    /// <summary>The entry was muted; no path writes it.</summary>
    Muted,

    /// <summary>A crash or a stop of the host cut the entry and it does not play again; the record is written at the next start or later.</summary>
    Interrupted,
}

/// <summary>The closed list of as-run reasons. On the wire each is its snake_case name.</summary>
public enum AsRunReason
{
    /// <summary>Programme level: too little of the block was left for its preparation, or it had passed.</summary>
    MissedSlot,

    /// <summary>Programme level: preparation did not end in time.</summary>
    PreparationTimeout,

    /// <summary>Programme level: preparation was interrupted and no further start of it is allowed.</summary>
    PreparationFailed,

    /// <summary>Programme level: the run ended with a workflow error event or with no output.</summary>
    WorkflowFailed,

    /// <summary>Programme level: the news segment was omitted; written only by builds without the pairs segment, read in older records.</summary>
    NewsOmitted,

    /// <summary>Entry level: the ident is not available or did not play; at programme level read in older records.</summary>
    IdentUnavailable,

    /// <summary>Programme level: the running order could not be written.</summary>
    RunningOrderFailed,

    /// <summary>Programme level: playout could not read the running order (no file, not JSON, a required field missing, or a unit without a kind).</summary>
    RunningOrderUnreadable,

    /// <summary>Programme or entry level: the audio sink is not available.</summary>
    SinkUnavailable,

    /// <summary>Programme or entry level: the hard out was reached.</summary>
    HardOut,

    /// <summary>Entry level: the unit of the entry is not complete.</summary>
    UnitIncomplete,

    /// <summary>Entry level: the director stopped during the entry.</summary>
    Shutdown,

    /// <summary>Entry level: the player failed.</summary>
    PlayerFailed,

    /// <summary>Programme level: the news, pairs and podcast segments were all omitted, and there was no fill either.</summary>
    ContentOmitted,

    /// <summary>An entry, a programme without a running order or a silence: the pause kept it off the air.</summary>
    Paused,

    /// <summary>Silence: no fill fits, or the stores have none.</summary>
    NothingFits,

    /// <summary>Silence: the director did not run.</summary>
    NotRunning,
}
