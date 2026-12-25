# Bug Fix: mute is lost at a restart when an earlier programme has aired

- **Slug**: mute-lost-at-restart
- **Fixed**: 2026-12-24
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

Playout now reads the running order and the as-run records of a programme before it holds the
programme gate. A programme that had ended before, or whose running order cannot be read and that has a
record, returns without the gate, so it no longer ends the mute of the programme in progress.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Playout/PlayoutService.cs` | modified | `AirAsync`: the test for an ended programme comes before `Hold`; `EndInterruptedAsync` takes the records that are already read |
| `tests/LabRadio.Tests/Playout/MuteRestartTests.cs` | added and extended tests | see below |
| `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` | modified | one assertion, see "Deviations" |
| `tests/LabRadio.Tests/Support/PlayoutRig.cs` | modified | `WriteUnreadableOrderAsync` takes a programme id |

## Diff Highlights

```csharp
IReadOnlyList<AsRunEntry> records = this._reader.RecordsOf(programmeId);
if (order is null ? records.Count > 0 : AsRunReader.HasEnded(records, order))
{
    return;
}

this._gate.Hold(programmeId, ProgrammePhase.WaitingToAir);
```

## Tests Added or Updated

In `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`:

- `StartAsync_MuteOnAcrossARestart_StaysOnForTheSameProgrammeAsync`, now a Theory: no earlier
  programme, one that ended, one with an unreadable running order and a record. Mute and its file stay,
  the only unmute comes after the last entry, and the earlier programme gets no record.
- `StartAsync_StartUpEndsTheMutedProgramme_EndsItsMuteAsync`: a programme that this start ends still
  ends its own mute: last entry cut, found after the hard out with and without records, unreadable
  running order without a record.
- `StartAsync_RunningOrderNotJsonWithARecord_AddsNoRecordAndKeepsMuteOnAsync`: nothing plays, no record
  is added, its mute stays on.
- `StartAsync_NoFileOrEndedProgramme_UnmutesTheSinkAndStaysOffAsync` also takes the gate afterwards.

## Local Verification

- Before the fix, 2 of 21 cases of `MuteRestartTests` failed: the two with an earlier programme, mute
  off instead of on.
- Five broken versions of the fix, one at a time, each failed at least one test: `Hold` first again (3
  failed), the ended test after the `interrupted` records are written (1), no `Hold` for a programme
  found after its hard out (2), no `Hold` for an unreadable running order without a record (1), `Hold`
  for one with a record (1).
- Commands run: `dotnet test --project tests/LabRadio.Tests -c Release` for the Playout, Station,
  Programme, Mcp and LanPage namespaces: 650 total, 0 failed,
  1 skipped.
- `dotnet format LabRadio.slnx --verify-no-changes`: clean.
- Manual checks: none.

## Deviations from Assessment

- `AirAsync_EveryEntryEnded_EndsWithNoWaitAndNoPlayAsync` expected that an ended programme holds the
  gate. That is the cause of the bug, so the assertion now expects no holder.
- The assessment expects the rest of the muted programme to be recorded `muted`. It is recorded
  `played`: mute never writes that outcome.
- The assessment calls the lines the same in M4. M4 has the same fault, because `Hold` is the first
  step of `AirAsync` there too, but its test after the read is for a programme-level record only.
- The assessment says that `status` shows the programme as waiting to air while the files are read.
  That holds on the programme's own UTC day; after 00:00 UTC `status` shows the new day in that time.
  `mute` then replies `nothing_to_mute`.

## Follow-ups

- Carried to the next milestone: when a write of the as-run log fails, that programme does not end and
  the host runs on. If a later programme is then muted and the host restarts, the older one still holds
  the gate first and ends that mute. It needs a storage fault first. Found by reading, not run.
