# Bug Fix: clock sync start-up check fails when NTP steps the clock

- **Slug**: clock-sync-after-cold-boot
- **Fixed**: 2026-12-18
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The clock sync wait and the model server health wait now measure elapsed time on the monotonic
clock of the injected `TimeProvider` (`GetTimestamp` / `GetElapsedTime`) instead of a wall-clock
deadline, so a step of the wall clock by a time sync neither ends nor lengthens either wait.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Startup/StartupChecks.cs` | modified | wait from `GetTimestamp`; probe cut at `SyncWait - elapsed`; fails when `elapsed >= SyncWait`; `ProbeUntilAsync` takes the remaining time |
| `src/LabRadio.Director.Host/Writer/ModelServerHealth.cs` | modified | remaining time is `HealthWait - elapsed` |
| `tests/LabRadio.Tests/Support/TrackingTimeProvider.cs` | modified | `StepWallClock(TimeSpan)`: steps `GetUtcNow` only; `GetTimestamp` and the timers keep the fake time; `WaitForTimersAsync(int, CancellationToken)` takes the next N timers in creation order |
| `tests/LabRadio.Tests/Startup/StartupChecksTests.cs` | added tests | 2 tests and the helper `AdvancePollsWithWallStepUntilAsync` |
| `tests/LabRadio.Tests/Writer/ModelServerHealthTests.cs` | added tests | 2 tests |

## Diff Highlights

```csharp
// StartupChecks.StartAsync
long started = time.GetTimestamp();
...
TimeSyncStatus status = await this.ProbeUntilAsync(clock.SyncWait - time.GetElapsedTime(started), cancellationToken)...
...
if (time.GetElapsedTime(started) >= clock.SyncWait) { throw new StartupCheckException(...); }

// ModelServerHealth.WaitHealthyAsync
TimeSpan remaining = writer.HealthWait - time.GetElapsedTime(started);
```

## Tests Added or Updated

- `StartupChecksTests.StartAsync_WallClockStepsForwardThenSynchronised_CompletesAsync` — a forward
  step of 7 h 40 min during the wait neither ends it nor cuts the probe; 3 probes, as without a step.
- `StartupChecksTests.StartAsync_WallClockStepsBackwardNeverSynchronised_ThrowsCheckFailureAtSyncWaitAsync`
  — a backward step of 1 h does not lengthen the wait; the check fails naming the key after 20 s of
  elapsed time with 5 probes, as without a step.
- `ModelServerHealthTests.WaitHealthyAsync_WallClockStepsForwardThenHealthy_IsHealthyAsync` — a
  forward step does not end the wait; a healthy answer within the health wait counts.
- `ModelServerHealthTests.WaitHealthyAsync_WallClockStepsBackwardNeverHealthy_IsUnhealthyAfterHealthWaitAsync`
  — a backward step does not lengthen the wait; unhealthy after 60 s of elapsed time, request count
  as without a step.

## Local Verification

- Red run on the unchanged production code:
  `dotnet test --project tests/LabRadio.Tests/LabRadio.Tests.csproj --no-build --filter-method "*WallClockSteps*"`
  → 4 of 4 failed, each ended on its own:
  - forward clock sync: `StartupCheckException: The clock is not synchronised within LabRadio:Clock:SyncWait.`
  - backward clock sync: `The start-up made more than 4 sync polls.`
  - forward health: `Assert.True() Failure`
  - backward health: `The work created more than 29 timers.`
- Green run after the fix: 4 of 4 pass.
- Delivery gate (TMP and TEMP on the data drive): `dotnet format --verify-no-changes` clean;
  Debug and Release `--no-incremental` builds 0 warnings; `dotnet test --solution LabRadio.slnx`
  1813 total, 1810 passed, 3 skipped, 0 failed (1809 before, plus the 4 new tests).
- Manual checks: the `FakeTimeProvider` 10.0.0 internals were read from the package binary:
  `GetTimestamp` returns the virtual `GetUtcNow().Ticks`, while `Advance` and the timer wake-up
  times use the private current time, so the test clock overrides both `GetUtcNow` and
  `GetTimestamp`.
- Board evidence of the defect (before the fix, on the M2 build): a second cold boot on
  2026-12-18 at 19:14 UTC failed the same way about 50 s after boot; the director was started by
  hand.

## Deviations from Assessment

- The assessment expected that `TrackingTimeProvider` could step the wall clock by overriding
  `GetUtcNow` alone. `FakeTimeProvider.GetTimestamp` reads the virtual `GetUtcNow`, so
  `GetTimestamp` is overridden too, to read the unstepped fake time. This models two clocks, as on
  the board; the assessment allowed a change of the test clock.
- `TrackingTimeProvider.WaitForTimersAsync` was added: the existing helper waits for a timer by due
  time, which a backward step changes on the old code (the red run would hang), and two timers of
  equal due time occur at the last poll.

## Follow-ups

- Deploy the fixed director to the director board, then cold-boot it once and check that the clock
  sync check passes without a manual start.
- Optional: a source-scan rule against elapsed-time deadlines built from `GetUtcNow` (a
  constitution change; see the assessment's Open Questions).
