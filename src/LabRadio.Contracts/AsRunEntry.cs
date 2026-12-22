// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>One as-run record: one per entry, or one per programme, never both.</summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="EntryIndex">The entry index; null on a programme-level record.</param>
/// <param name="Event"><c>ended</c> in M1.</param>
/// <param name="Kind">An entry kind, or <see cref="EntryKind.Programme"/>.</param>
/// <param name="RefIds">Copied from the entry.</param>
/// <param name="ScheduledAt">The programme's <c>start_at</c>.</param>
/// <param name="At">When the record is written.</param>
/// <param name="Outcome">The outcome.</param>
/// <param name="Reason">Null when played.</param>
public sealed record AsRunEntry(
    string ProgrammeId,
    int? EntryIndex,
    AsRunEvent Event,
    EntryKind Kind,
    IReadOnlyList<string> RefIds,
    DateTimeOffset ScheduledAt,
    DateTimeOffset At,
    AsRunOutcome Outcome,
    AsRunReason? Reason);

/// <summary>The as-run event. On the wire each is its snake_case name.</summary>
public enum AsRunEvent
{
    /// <summary>The entry or programme ended.</summary>
    Ended,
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

    /// <summary>The entry was muted; no M1 path writes it.</summary>
    Muted,
}

/// <summary>The closed list of as-run reasons. On the wire each is its snake_case name.</summary>
public enum AsRunReason
{
    /// <summary>Programme level: the slot passed before preparation.</summary>
    MissedSlot,

    /// <summary>Programme level: preparation did not end in time.</summary>
    PreparationTimeout,

    /// <summary>Programme level: the restart run was used up.</summary>
    PreparationFailed,

    /// <summary>Programme level: the run ended with a workflow error event or with no output.</summary>
    WorkflowFailed,

    /// <summary>Programme level: the news segment was omitted; written only by builds without the pairs segment, read in older records.</summary>
    NewsOmitted,

    /// <summary>Programme or entry level: the ident is not available or did not play.</summary>
    IdentUnavailable,

    /// <summary>Programme level: the running order could not be written.</summary>
    RunningOrderFailed,

    /// <summary>Programme level: playout could not read the running order (no file, not JSON, or a required field missing).</summary>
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
