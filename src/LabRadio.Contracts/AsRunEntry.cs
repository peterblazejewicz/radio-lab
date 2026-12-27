// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>
/// One as-run record. A programme has either records of its entries or one programme-level record, never both. An entry that plays has a
/// <c>started</c> and an <c>ended</c> record, and a phrase that plays again one more <c>started</c> per start; a skipped entry and a
/// programme-level record have the <c>ended</c> one only.
/// </summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="EntryIndex">The entry index; null on a programme-level record.</param>
/// <param name="Event">The event.</param>
/// <param name="Kind">An entry kind, or <see cref="EntryKind.Programme"/>.</param>
/// <param name="RefIds">Copied from the entry.</param>
/// <param name="ScheduledAt">The programme's <c>start_at</c>.</param>
/// <param name="At">
/// When the record is written: on <c>started</c> before the player starts, on <c>ended</c> after the entry or programme ended. An
/// <c>interrupted</c> record is written at the next start or later, so its time is not the time of the crash.
/// </param>
/// <param name="Outcome">The outcome; null on <c>started</c> only.</param>
/// <param name="Reason">Null on <c>started</c>, and when played or interrupted.</param>
/// <param name="FeedId">Copied from the entry: the feed id of the show of an <c>episode</c>; else null and absent on the wire.</param>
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FeedId = null)
{
    /// <summary>Gets a value indicating whether the record stands for a whole programme and not for one of its entries; no field on the wire.</summary>
    [JsonIgnore]
    public bool IsProgrammeLevel => this.EntryIndex is null;
}

/// <summary>The as-run event. On the wire each is its snake_case name.</summary>
public enum AsRunEvent
{
    /// <summary>The entry or programme ended.</summary>
    Ended,

    /// <summary>The entry is about to play; alone it does not end the entry.</summary>
    Started,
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
    /// <summary>Programme level: the slot passed before preparation.</summary>
    MissedSlot,

    /// <summary>Programme level: preparation did not end in time.</summary>
    PreparationTimeout,

    /// <summary>Programme level: preparation was interrupted and no further start of it is allowed.</summary>
    PreparationFailed,

    /// <summary>Programme level: the run ended with a workflow error event or with no output.</summary>
    WorkflowFailed,

    /// <summary>Programme level: the news segment was omitted; written only by builds without the pairs segment, read in older records.</summary>
    NewsOmitted,

    /// <summary>Programme or entry level: the ident is not available or did not play.</summary>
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

    /// <summary>Programme level: the news, pairs and podcast segments were all omitted.</summary>
    ContentOmitted,
}
