# Bug Verification: clock sync start-up check fails when NTP steps the clock

- **Slug**: clock-sync-after-cold-boot
- **Tested**: 2026-12-18 (board cold boot: 2026-12-18 22:02 UTC)
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The automated reproduction (a wall-clock step during each wait on a fake clock) no longer fails,
and the full suite passes with no regression. On the director board with the fix deployed, a cold
boot stepped the clock forward by 43 min 43 s during the sync wait, and the check passed with no
manual start.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction, automated (post-fix) | `dotnet test --project tests/LabRadio.Tests/LabRadio.Tests.csproj --no-build --filter-method "*WallClockSteps*"` | pass | 4 of 4; the same 4 tests failed on the unchanged code (red run in fix.md) |
| Reproduction, board cold boot (post-fix, `496acf2` deployed) | `sudo poweroff` of the director board at 21:18 UTC, power on at 22:01 UTC | pass | the clock started at the last recorded time (21:18:09 UTC); the first NTP sync, 25 s after the director started, stepped it forward by 43 min 43 s, more than the sync wait (5 min); "Clock sync check passed." 2 s after the sync, no manual start; before the fix, 2 of 2 cold boots on 2026-12-18 failed the check (06:00 UTC and 19:14 UTC) |
| Board warm reboot (post-fix, `496acf2` deployed) | `sudo systemctl reboot` of the director board | pass | the director waited for the first NTP sync (about 1 min after boot) and logged "Clock sync check passed." 3 s after it, no manual start; a warm reboot keeps the time, so the clock stepped by seconds only: this does not reproduce the cold-boot step |
| Changed modules | same project, `--filter-class "*StartupChecksTests" --filter-class "*ModelServerHealthTests"` | pass | 19 of 19 |
| Regression suite | `dotnet test --solution LabRadio.slnx --no-build` | pass | 1813 total, 1810 passed, 3 skipped, 0 failed |
| Build | `dotnet build LabRadio.slnx --no-incremental` | pass | 0 warnings, 0 errors |
| Format | `dotnet format LabRadio.slnx --verify-no-changes` | pass | no changes |

The automated checks ran on the working tree over `b28fcd1` with the five files of fix.md changed
and not committed; the board checks ran on `496acf2` deployed.

## Output Excerpts

```text
WallClockSteps:   total: 4     failed: 0  succeeded: 4
Changed modules:  total: 19    failed: 0  succeeded: 19
Full suite:       total: 1813  failed: 0  succeeded: 1810  skipped: 3
```

## Residual Risks

- One cold boot with a forward step is observed on the board. A backward step during the wait is
  proven on the fake clock only.
- The test clock models the two clocks by an override of `FakeTimeProvider.GetTimestamp`; a
  later package version that changes how `GetTimestamp` or the timers read the time can change
  what these tests prove.

## Recommendation

Close the bug — verified end-to-end: the automated reproduction, the regression suite and one cold
boot of the director board with a forward clock step larger than the sync wait.
