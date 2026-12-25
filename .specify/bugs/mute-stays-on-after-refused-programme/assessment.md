# Bug Assessment: mute stays on after a programme that is refused without a run

- **Slug**: mute-stays-on-after-refused-programme
- **Created**: 2026-12-24
- **Source**: pasted text (finding of the M5 work on the preparation runner, 2026-12-24)
- **Verdict**: valid
- **Severity**: low

## Report (verbatim or summarized)

> The runner records a skip without a run and sets no holder of the programme gate, so the mute
> control gets no notice of the end. A temporary probe with a mute kept across a restart showed
> `missed_slot` and `preparation_failed` recorded and mute still on.

## Symptom

A programme is muted during its preparation, the host restarts, and the scheduled day is then refused
without a run. The programme has its programme-level record, but mute stays on and the room speaker
stays muted. Expected: the end of the programme ends its mute (M4 FR-011).

## Reproduction

Automated on a fake clock and a scripted player, with the real runner, gate and mute control
(temporary test, not committed):

1. Turn mute on while the scheduled programme prepares; the mute file names that programme.
2. Restart the host on the same state root: mute stays on, because the programme has not ended.
3. Let the runner refuse the day: the slot is missed (`missed_slot`), or its starts are used
   (`preparation_failed`).
4. The programme-level record is written; `status` still shows mute on and no unmute command runs.

Not probed: `workflow_failed` for a run that had finished before the restart (new in M5, the same
method).

## Suspected Code Paths

- `src/LabRadio.Director.Host/Programme/PreparationRunner.cs`: each skip that is recorded before a
  run opens. The gate is taken, but `ProgrammeGate.Hold` is not called.
- `src/LabRadio.Director.Host/Programme/ProgrammeGate.cs`, `Release()`: sends its notice only when a
  holder was set.
- `src/LabRadio.Director.Host/Playout/MuteControl.cs`, `AfterGateChangeAsync`: ends mute on that
  notice when the programme has ended; its rule is right.

## Root Cause Hypothesis

Mute ends on a change of the gate's holder. A refused day takes and releases the gate without a
holder, so there is no change and no notice. Confidence: high (probe and code).

## Proposed Remediation

**Preferred**: the one method that records a skip without a run names the programme as the holder of
the gate before it writes the record. The release that follows then sends the notice, and the mute
control ends mute by its present rule.

**Alternatives**:
- A holder for every scheduled day from its first check: also for a day that has its running order
  already, where `status` would show a preparation that does not run.
- The mute control reads the as-run log at each release, holder or not: a change of the gate's
  contract for one caller.

**Files likely to change**:
- `src/LabRadio.Director.Host/Programme/PreparationRunner.cs`
- `tests/LabRadio.Tests/Programme/ResumeTests.cs` or `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`

**Tests to add or update**:
- One Theory over the three refusals: mute kept across a restart, the day refused, then mute off, the
  sink unmuted and the mute file removed.

## Risks & Considerations

- The effect ends by itself when the next programme starts its preparation: another holder ends mute.
  No programme airs muted. Until then the speaker is muted for every other use, and `unmute` works.
- Long-standing for `missed_slot` and `preparation_failed` (M4); new for the finished run (M5).
- The holder is visible in `status` as a preparation for the time of one record write.

## Open Questions

- None.
