// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.Display;

/// <summary>
/// Builds the state that the display shows: the entry on air with its content, or the next start, and the mute state. It reads the pool
/// once per cue. Its lock is taken by display requests only, so a slow read of the pool holds up no other part of the host.
/// </summary>
/// <param name="player">The player of the blocks: the cue.</param>
/// <param name="findPair">Reads a pair of the pool by its id; null when the pool does not give it.</param>
/// <param name="mute">The mute control.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="clock">The programme clock, for the local time.</param>
/// <param name="index">The index of the as-run log.</param>
/// <param name="time">The clock.</param>
internal sealed class DisplayStateBuilder(
    BlockPlayer player,
    Func<string, PairRecord?> findPair,
    MuteControl mute,
    Timetable timetable,
    ProgrammeClock clock,
    AsRunIndex index,
    TimeProvider time)
{
    /// <summary>What the credit line of a pair gets when its readings are given: the change to the licensed text.</summary>
    private const string ReadingsAdded = "; readings added";

    private readonly Lock _lock = new();
    private (string ProgrammeId, int EntryIndex)? _pairCue;
    private PairRecord? _pair;

    /// <summary>Builds the present state. The cue is read once, so the content is that of the cue.</summary>
    /// <returns>The state.</returns>
    public DisplayState Build()
    {
        lock (this._lock)
        {
            // Read inside the lock: a request that waited for the read of an earlier one takes the cue of now.
            if (player.Cue is not { } cue)
            {
                DateTime? nextStart = this.NextStart();
                return new DisplayState(DisplayPhase.Idle, Cue: null, Entry: null, mute.State.On, mute.ProgrammeToMute is not null, nextStart);
            }

            DisplayEntry entry = RunningOrderUnits.IsPair(cue.Entry.Kind)
                ? this.PairEntry(cue)
                : new DisplayEntry(cue.Entry.Kind, (cue.Entry.Replay ? RunningOrderExecutor.RepeatMark : string.Empty) + cue.Entry.DisplayText, Japanese: null, English: null, cue.Entry.Credit);
            CueEvent cueEvent = new(cue.Order.ProgrammeId, cue.Entry.Index, cue.StartedAt);
            return new DisplayState(DisplayPhase.OnAir, cueEvent, entry, mute.State.On, mute.ProgrammeToMute is not null, NextStartLocal: null);
        }
    }

    /// <summary>
    /// The content of a sentence of a pair. The pool gives something only when its Japanese is that of the running order: the readings, and
    /// the English of a pair with no English entry, once its Japanese entry has ended.
    /// </summary>
    private DisplayEntry PairEntry(PlayoutCue cue)
    {
        RunningOrderEntry entry = cue.Entry;
        string pairId = entry.RefIds[0];
        RunningOrderEntry[] sentences = [.. cue.Order.Entries.Where(e => RunningOrderUnits.IsPair(e.Kind) && e.RefIds[0] == pairId)];
        string japanese = sentences.First(e => e.Kind == EntryKind.PairJapanese).DisplayText;
        PairRecord? pair = this.PairOf(cue, pairId) is { } found && found.Ja == japanese ? found : null;

        IReadOnlyList<ReadingPart> parts = pair?.Readings is { } readings && ReadingPart.TextOf(readings) == japanese ? readings : [new ReadingPart(japanese)];
        string? english = entry.Kind == EntryKind.PairEnglish ? entry.DisplayText
            : cue.Ended && sentences.All(e => e.Kind != EntryKind.PairEnglish) ? pair?.En
            : null;
        string? credit = parts.Any(p => p.Reading is not null) ? entry.Credit + ReadingsAdded : entry.Credit;
        return new DisplayEntry(entry.Kind, Text: null, parts, english, credit);
    }

    /// <summary>The pair of the cue, read from the pool at the first request of the cue; a pair that the pool did not give is kept too.</summary>
    private PairRecord? PairOf(PlayoutCue cue, string pairId)
    {
        (string, int) key = (cue.Order.ProgrammeId, cue.Entry.Index);
        if (this._pairCue != key)
        {
            this._pair = findPair(pairId);
            this._pairCue = key;
        }

        return this._pair;
    }

    /// <summary>
    /// The next scheduled start in local time: that of the first block that has not passed and has no as-run record but those of silences, which
    /// can come before the block begins; null when nothing is scheduled.
    /// </summary>
    private DateTime? NextStart() =>
        timetable.BlocksFrom(time.GetUtcNow()).FirstOrDefault(b => !index.HasRecord(b.Id)) is { } next ? clock.LocalTime(next.PlannedStart) : null;
}
