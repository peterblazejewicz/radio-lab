# Bug Fix: unreadable running-order file leaves no as-run record

- **Slug**: running-order-unreadable
- **Fixed**: 2026-12-17
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

Playout now records one programme-level `skipped` record with the new reason
`running_order_unreadable` when it cannot read a running order (no file, not JSON, or a required
field missing); a programme with no record before becomes terminal, so the start-up scan does
not adopt it again. A programme that already has entry records gets no programme-level record
(`RecordProgrammeSkipAsync` writes none then), stays non-terminal, and is adopted again with the
same warning on each start, as before the fix.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Contracts/AsRunEntry.cs` | modified | `AsRunReason.RunningOrderUnreadable` |
| `src/LabRadio.Director.Host/Playout/PlayoutService.cs` | modified | `AirAsync`: a null read or a `JsonException` records the skip; other exceptions keep the old path |
| `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` | modified | one test updated, two added, one removed (see Deviations) |
| `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs` | modified | wire-name row |
| `specs/002-first-bulletin/spec.md` | modified | FR-028 rule, FR-048 closed list |
| `specs/002-first-bulletin/data-model.md` | modified | `scheduled_at` for this reason, closed list, lifecycle transition |
| `specs/002-first-bulletin/contracts/state-root.md` | modified | the running-order file at air time |

## Diff Highlights (optional)

```csharp
catch (JsonException ex)
{
    this._logger.LogWarning(ex, "The running order is unreadable; nothing airs.");
}

if (order is null)
{
    // The start time is in the file that cannot be read, so the record carries the time of the read.
    await this._asRun.RecordProgrammeSkipAsync(programmeId, this._time.GetUtcNow(), AsRunReason.RunningOrderUnreadable, CancellationToken.None).ConfigureAwait(false);
    return;
}
```

## Tests Added or Updated

- `PlayoutServiceTests.StartAsync_IncompleteRunningOrder_RecordsProgrammeUnreadableAndFreesTheGateAsync`:
  renamed from `..._AirsNothingAndFreesTheGateAsync`; a file without `start_at` gives one
  programme-level `running_order_unreadable` record at the time of the read, the programme is
  terminal, nothing plays, the gate is free.
- `PlayoutServiceTests.StartAsync_RunningOrderNotJson_RecordsProgrammeUnreadableAndFreesTheGateAsync`:
  the same for a file that is not JSON.
- `PlayoutServiceTests.AirAsync_NoRunningOrderFile_RecordsProgrammeUnreadableAsync`: the same for
  a programme handed to playout with no file.
- `HandoffRecordTests.AsRunReason_EachValue_HasContractText`: row
  `running_order_unreadable`.

## Local Verification

- Red first: with the enum value added and the old `AirAsync`, the three playout tests failed
  ("Assert.Single() Failure: The collection was empty").
- `dotnet format LabRadio.slnx --verify-no-changes` → exit 0.
- `dotnet build LabRadio.slnx -c Debug --no-incremental` → 0 warnings, 0 errors.
- `dotnet test` → total 1505, failed 0, succeeded 1502, skipped 3.
- `dotnet build LabRadio.slnx -c Release --no-incremental` → 0 warnings, 0 errors.
- `reuse lint` → compliant.

## Deviations from Assessment

- Removed `PlayoutServiceTests.AirAsync_NoRunningOrderFile_PlaysNothingAndRecordsNothingAsync`.
  The assessment did not list it; it pinned the old behaviour of the same case and is replaced by
  `AirAsync_NoRunningOrderFile_RecordsProgrammeUnreadableAsync`.
- "A second start-up adopts nothing" is checked through `AsRunReader.TerminalProgrammes()`, the
  set the start-up scan uses, inside the three tests, not by a second start of the same service.
- Open questions of the assessment took the recommended answers: `scheduled_at` is the time of
  the read; the bad file is not renamed.

## Follow-ups

- M2 plan: a running order written by the M1 build must still read under the M2 build, or that
  programme ends as `running_order_unreadable` (assessment, Risks).
- Deploy to the director board with the next M2 deploy, or on its own if wanted.
