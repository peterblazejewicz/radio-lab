# Bug Verification: unreadable running-order file leaves no as-run record

- **Slug**: running-order-unreadable
- **Tested**: 2026-12-17
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

Both reproduction paths of the assessment now give one programme-level `skipped` record with
`running_order_unreadable`, the programme is terminal, and nothing plays (for a programme with
no earlier record; see Residual Risks). The full suite and the Release build pass; no regression found. Checked on the working tree: `e0cbd89` plus the
uncommitted fix.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction, path 1 (incomplete file) | `StartAsync_IncompleteRunningOrder_RecordsProgrammeUnreadableAndFreesTheGateAsync` | pass | the assessment's steps: write a running order, remove `start_at`, start playout |
| Reproduction, path 1 (not JSON) | `StartAsync_RunningOrderNotJson_RecordsProgrammeUnreadableAndFreesTheGateAsync` | pass | same path, parse failure |
| Reproduction, path 2 (no file) | `AirAsync_NoRunningOrderFile_RecordsProgrammeUnreadableAsync` | pass | `AirAsync` with no file |
| Red before the fix | recorded in `fix.md` | pass | the three tests failed on the old `AirAsync` ("collection was empty") |
| Contract text | `--filter-method "*AsRunReason_EachValue_HasContractText*"` | pass | 13 of 13, with `running_order_unreadable` |
| Playout regression | `--filter-namespace "LabRadio.Tests.Playout"` | pass | 89 of 89 |
| Full suite | `dotnet test` | pass | 1505 total, 1502 passed, 3 skipped, 0 failed |
| Format | `dotnet format LabRadio.slnx --verify-no-changes` | pass | exit 0 |
| Release build | `dotnet build LabRadio.slnx -c Release --no-incremental` | pass | 0 warnings, 0 errors |
| Director board | deploy and adopt a bad running order on the board | skipped | not needed for the logic; the board runs the M1 build until the next deploy |

## Output Excerpts

```text
--filter-method "*RecordsProgrammeUnreadable*"   total: 3   failed: 0   succeeded: 3
dotnet test                                      total: 1505  failed: 0  succeeded: 1502  skipped: 3
Release build                                    0 Warning(s)  0 Error(s)
```

## Residual Risks

- A partly aired programme (entry records exist) whose running order becomes unreadable gets no
  programme-level record and stays non-terminal: each start-up adopts it again and logs the
  warning, as before the fix. Its unrecorded entries are listed only in the file that cannot be
  read, so no entry-level record can be written.
- A second start-up that adopts nothing is shown through `AsRunReader.TerminalProgrammes()`, the
  set the start-up scan reads, not by restarting the same service in a test.
- A transient I/O error during the read is not recorded as unreadable by design; it keeps the old
  path (error log, adopted again on the next start).
- A running order written by the M1 build and read by an M2 build that cannot read it ends as
  `running_order_unreadable` (assessment, Risks); the M2 plan has to cover it.

## Recommendation

Close the bug: both reproduction paths of the assessment were exercised by the tests that
reproduce them, they failed before the fix and pass after it, and the full gate is green. Commit
the fix on `main`; deploy with the next director deploy.
