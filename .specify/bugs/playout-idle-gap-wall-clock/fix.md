# Bug Fix: playout idle gap measured on the wall clock

- **Slug**: playout-idle-gap-wall-clock
- **Fixed**: 2026-12-20
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The end of the last played entry is kept as a monotonic timestamp, and the lead-in is due when
the elapsed time since then reaches the idle-gap limit, so a step of the wall clock neither adds
nor drops a lead-in. Commit `e2340be`.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Playout/PlayoutService.cs` | modified | `_lastEnded` is a `long?` from `GetTimestamp()`; `LeadInDue` tests `GetElapsedTime(ended) >= IdleGapLimit` |
| `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` | added tests | 2 tests |

## Diff Highlights

```csharp
// ProgrammeAir
private long? _lastEnded;
private bool LeadInDue() => this._lastEnded is not { } ended
    || this._playout._time.GetElapsedTime(ended) >= this._playout._playout.IdleGapLimit;
...
this._lastEnded = this._playout._time.GetTimestamp();
```

## Tests Added or Updated

- `PlayoutServiceTests.AirAsync_WallClockStepsForwardDuringGap_PlaysNoLeadInAgainAsync` — a
  forward step of 1 h during a 0.5 s gap: only the first entry has the lead-in.
- `PlayoutServiceTests.AirAsync_WallClockStepsBackwardDuringGapAtLimit_PlaysLeadInAgainAsync` —
  a backward step of 1 h during a 2 s gap (the limit): the fifth entry has the lead-in again.

## Local Verification

- Red run on the code before the fix (`e2340be^` version of `PlayoutService.cs`, the new tests in
  place, `--no-incremental` build):
  `dotnet test --project tests/LabRadio.Tests/LabRadio.Tests.csproj --no-build --filter-method "*AirAsync_WallClockSteps*"`
  → 2 of 2 failed, each on its lead-in sequence:
  - forward: `Assert.Equal() Failure: Collections differ`; the second entry has a lead-in of 0.7 s.
  - backward: `Assert.Equal() Failure: Collections differ`; the fifth entry has no lead-in.
- Green run after the fix: 2 of 2 pass; `PlayoutServiceTests` 30 of 30.
- Delivery gate: `scripts/verify.sh` passed (Release build with the format verify, 0 warnings;
  1920 tests, 0 failed; `reuse lint` compliant).

## Deviations from Assessment

- None.

## Follow-ups

- Publish the director to the director board with the next deploy.
