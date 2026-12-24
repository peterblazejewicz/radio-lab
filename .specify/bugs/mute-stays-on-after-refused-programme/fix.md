# Bug Fix: mute stays on after a programme that is refused without a run

- **Slug**: mute-stays-on-after-refused-programme
- **Fixed**: 2026-12-24
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The method that records a skip without a run now names the programme as the holder of the programme
gate before it writes the record. The release that follows sends the gate notice, and the mute
control ends the mute of the ended programme by its existing rule.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Programme/PreparationRunner.cs` | modified | `RefuseAsync`: holds the gate, logs the "not resumed" line, writes the record |
| `tests/LabRadio.Tests/Programme/ResumeTests.cs` | added test | one Theory over the three refusals |

## Diff Highlights

```csharp
this._gate.Hold(day.ProgrammeId, ProgrammePhase.Preparing);
this.LogNotResumed(day.ProgrammeId, NameOf(reason));
```

## Tests Added or Updated

- `tests/LabRadio.Tests/Programme/ResumeTests.cs::PrepareScheduledAsync_RefusedWithMuteOn_EndsMuteAsync`:
  for `missed_slot`, `preparation_failed` and `workflow_failed` of a finished run, a mute kept across
  a restart is off after the refusal, the sink is unmuted and the mute file is removed.

## Local Verification

- Before the fix, the new test failed in all 3 cases: mute was still on.
- With the hold removed again, all 3 cases failed.
- With the log call replaced by a discard, the 3 refusal cases of
  `PrepareScheduledAsync_DoesNotResume_LogsOneLineWithTheReasonAsync` failed. Deleting the call
  alone does not build, because the reason-name helper is then unused.
- Commands run: `dotnet test --project tests/LabRadio.Tests -c Release` for the Programme and
  Playout namespaces: 434 total, 0 failed, 1 skipped.
- `dotnet format LabRadio.slnx --verify-no-changes` on the two changed files: clean.
- Manual checks: none.

## Deviations from Assessment

The three callers of `RefuseAsync` each logged the "not resumed" line with the reason that they
passed on. The line moved into `RefuseAsync`; its text and count are unchanged.

## Follow-ups

- None.
