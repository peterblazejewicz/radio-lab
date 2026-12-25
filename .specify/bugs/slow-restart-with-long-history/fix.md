# Bug Fix: the restart gap grows with each earlier programme

- **Slug**: slow-restart-with-long-history
- **Fixed**: 2026-12-25
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

Playout reads the as-run log once at start-up and keeps the records, grouped by programme id, until the
start-up scan ends. An earlier programme that ended costs no read of the log, so the scan no longer
costs programmes times log lines.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Playout/PlayoutService.cs` | modified | `StartAsync` groups the records of its one read; `AirAsync` takes them for its first test for an ended programme; `ExecuteAsync` drops them when the scan ends |
| `tests/LabRadio.Tests/Playout/StartUpScanTests.cs` | added tests | see below |
| `tests/LabRadio.Tests/Support/PlayoutRig.cs` | modified | the as-run reader logs to a new `Warnings` list, so a test can count its reads; the running order of two pairs and the writer of `played` records are shared from here |
| `tests/LabRadio.Tests/Playout/CrashRestartTests.cs`, `MuteRestartTests.cs` | modified | use the two shared helpers |

## Diff Highlights

```csharp
ILookup<string, AsRunEntry> records = this._reader.Records().ToLookup(r => r.ProgrammeId, StringComparer.Ordinal);
this._adopted = [.. this._store.ProgrammeIds().Where(id => !records[id].Any(r => r.IsProgrammeLevel))];
this._startUpRecords = this._adopted.Count > 0 ? records : null;
```

These reads stay fresh: the one after the `interrupted` records are written, the check before a
programme-level record, and each programme that comes from the channel.

## Tests Added or Updated

In `tests/LabRadio.Tests/Playout/StartUpScanTests.cs`:

- `StartAsync_EarlierProgrammesEnded_ReadsTheLogTwiceBeforeTheFirstPlayAsync`: two reads up to the first
  player call, with one and with five earlier programmes that ended.
- `StartAsync_InterleavedProgrammes_AddsRecordsToTheCutOneOnlyAsync`,
  `StartAsync_LogWithoutStartedRecords_GoesOnAfterTheStoppedEntryAsync` and
  `StartAsync_TwoUnfinishedProgrammes_EndsTheFirstAndAirsTheSecondAsync`: the exact records that the scan
  adds, in file order, the same as before the fix.
- `StartAsync_ProgrammeLevelRecordAndRunningOrder_IsNotHandledAsync`: the scan leaves out a programme
  with a programme-level record.
- `Enqueue_RecordsWrittenAfterTheScan_AreReadAsync`: a programme of the channel gets a fresh read, after
  a start with and without an earlier programme.
- `StartAsync_LogCannotBeOpened_ThrowsAndFreesTheGateAsync`: a failed read releases the programme gate.

## Local Verification

- Before the fix, the two cases of the read count failed: 4 reads with one earlier programme and 8 with
  five, instead of 2. The other tests pin behaviour that the fix keeps, so they also pass without it; two
  cases came after that run (the programme-level record; the channel after a start with no earlier
  programme) and are shown to fail only by the broken versions below.
- Seven broken versions of the fix, one at a time, each failed at least one test: the records of every
  programme for each one, no records, no second read, records kept after the scan, records kept when the
  scan adopts nothing, the read outside the block that releases the gate, no test for a programme-level
  record.
- Commands run: `dotnet test --project tests/LabRadio.Tests -c Release` for the Playout, Station,
  Programme, Mcp and LanPage namespaces: 659 total, 0 failed, 1 skipped; for the Conventions namespace:
  207 total, 0 failed.
- `dotnet format` on the three C# files: no change left.
- Manual checks: none. The times of the assessment were not measured again.

## Deviations from Assessment

- The single read is in `StartAsync`, not in `ExecuteAsync` as the assessment prefers. `StartAsync` reads
  the log anyway for the programme-level records, so no extra read is needed. The records are held from
  the start of the host until the scan ends. Decided 2026-12-25.
- `AirAsync` keeps its signature: it takes the kept records while the scan is open, so its callers in the
  tests did not change.

## Follow-ups

- `AsRunReader.TerminalProgrammes()` stays: `PreparationRunner` uses it.
- The start still reads the running order of each earlier programme once, and the log once for the scan,
  so a small cost per earlier programme stays.
