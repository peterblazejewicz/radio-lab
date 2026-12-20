# Bug Verification: playout idle gap measured on the wall clock

- **Slug**: playout-idle-gap-wall-clock
- **Tested**: 2026-12-20
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The automated reproduction (a wall-clock step during a gap on the fake clock) no longer fails,
and the full suite passes with no regression. The defect was not reproduced on a board: playout
starts only after the clock sync check, and a later clock step cannot be caused on demand.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction, automated (post-fix) | `dotnet test --project tests/LabRadio.Tests/LabRadio.Tests.csproj --no-build --filter-method "*AirAsync_WallClockSteps*"` | pass | 2 of 2; the same 2 tests failed on the code before the fix (red run in fix.md) |
| Reproduction, board | a wall-clock step during programme air on the director board | not-run | no natural trigger: the first time sync after a boot ends before playout starts; a manual clock change on the board is outside the board tasks |
| Changed module | same project, `--filter-class "*PlayoutServiceTests"` | pass | 30 of 30 |
| Regression suite and build | `scripts/verify.sh` | pass | Release build 0 warnings with the format verify; 1920 total, 0 failed; `reuse lint` compliant |
| Source scan | `WallClockDeadlineScanTests` (part of the suite) | pass | no finding left in `PlayoutService.cs`; the allow-list holds no entry for it |

## Output Excerpts

```text
Red (before the fix):  total: 2   failed: 2   succeeded: 0
WallClockSteps:        total: 2   failed: 0   succeeded: 2
PlayoutServiceTests:   total: 30  failed: 0   succeeded: 30
Full suite:            total: 1920  failed: 0
```

## Residual Risks

- The fix is proven on the fake clock only. The test clock models two clocks (`StepWallClock`
  moves `GetUtcNow` and not `GetTimestamp`), as in `clock-sync-after-cold-boot`; the same package
  version risk applies.
- Until the next deploy the director board runs the code before the fix.

## Recommendation

Close the bug after the next deploy, with the board's lead-in behaviour (a lead-in at the start
of the session and after a gap at the limit, none after a shorter gap) checked in the as-run log.
