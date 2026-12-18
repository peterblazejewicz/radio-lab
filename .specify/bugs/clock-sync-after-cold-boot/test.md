# Bug Verification: clock sync start-up check fails when NTP steps the clock

- **Slug**: clock-sync-after-cold-boot
- **Tested**: 2026-12-18
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: partial

## Summary

The automated reproduction (a wall-clock step during each wait on a fake clock) no longer fails,
and the full suite passes with no regression. The board reproduction (a cold boot of the director
board) was not run on the fixed build, because the fix is not deployed yet.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction, automated (post-fix) | `dotnet test --project tests/LabRadio.Tests/LabRadio.Tests.csproj --no-build --filter-method "*WallClockSteps*"` | pass | 4 of 4; the same 4 tests failed on the unchanged code (red run in fix.md) |
| Reproduction, board cold boot (post-fix) | cold boot of the director board with the fixed director | not-run | fixed build not deployed; before the fix, 2 of 2 cold boots on 2026-12-18 failed the check (06:00 UTC and 19:14 UTC) |
| Changed modules | same project, `--filter-class "*StartupChecksTests" --filter-class "*ModelServerHealthTests"` | pass | 19 of 19 |
| Regression suite | `dotnet test --solution LabRadio.slnx --no-build` | pass | 1813 total, 1810 passed, 3 skipped, 0 failed |
| Build | `dotnet build LabRadio.slnx --no-incremental` | pass | 0 warnings, 0 errors |
| Format | `dotnet format LabRadio.slnx --verify-no-changes` | pass | no changes |

Checked on the working tree over `b28fcd1` with the five files of fix.md changed and not committed.

## Output Excerpts

```text
WallClockSteps:   total: 4     failed: 0  succeeded: 4
Changed modules:  total: 19    failed: 0  succeeded: 19
Full suite:       total: 1813  failed: 0  succeeded: 1810  skipped: 3
```

## Residual Risks

- The fix is proven on a fake clock only. On the board, `TimeProvider.System.GetTimestamp` is
  `Stopwatch.GetTimestamp` (a monotonic clock on Linux); that the NTP step leaves it unchanged is
  not yet observed on the board.
- The test clock models the two clocks by an override of `FakeTimeProvider.GetTimestamp`; a
  later package version that changes how `GetTimestamp` or the timers read the time can change
  what these tests prove.
- Until the fixed director is deployed, a cold boot of the director board still needs a manual
  start of the director.

## Recommendation

Hold — the automated reproduction and the regression suite pass, but the board reproduction is not
done. Commit the fix, deploy the director to the director board, cold-boot it once, and confirm
that the journal shows "Clock sync check passed." with no manual start; then close the bug.
