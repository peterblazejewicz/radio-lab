# Bug Assessment: clock sync start-up check fails when NTP steps the clock

- **Slug**: clock-sync-after-cold-boot
- **Created**: 2026-12-18
- **Source**: pasted text (finding of the M2 board checks, `docs/experiments/2026-12-18-m2-exit.md` §5)
- **Verdict**: valid
- **Severity**: high

## Report (verbatim or summarized)

> The director's start-up clock sync check fails after a cold boot. `StartupChecks.StartAsync`
> (`src/LabRadio.Director.Host/Startup/StartupChecks.cs:55, :70, :85`) sets its deadline as
> `time.GetUtcNow() + SyncWait` and compares the wall clock against it. After a cold boot the
> clock can start behind; the first NTP sync steps it forward (7 h 40 min on 2026-12-18), so the
> next deadline check reads an expired wait and throws `StartupCheckException` ("The clock is not
> synchronised within LabRadio:Clock:SyncWait") at the moment the clock became correct. Exit 78;
> the unit does not restart on 78 (`RestartPreventExitStatus=78`), so the director stays down
> after every cold boot. Seen on the director board 2026-12-18 06:00 UTC. Expected: the wait is
> measured on a monotonic clock (`TimeProvider.GetTimestamp` / `GetElapsedTime`), the probe
> timeout is cut from the monotonic remainder, and a forward or backward step of the wall clock
> during the wait neither ends nor extends it; a test with a fake `TimeProvider` that steps the
> wall clock forward mid-wait and then reports synchronised passes the check. Decided 2026-12-18:
> fix test-first as a Spec Kit bug after the M2 board checks.

## Symptom

After a cold boot the director exits with code 78 and the start-up error "The clock is not
synchronised within LabRadio:Clock:SyncWait" at the moment the first NTP sync corrects the clock,
and it stays down until it is started by hand. Expected: the check waits up to `SyncWait` of
elapsed time, passes once the clock reports synchronised, and ignores steps of the wall clock.

## Reproduction

Observed on the director board (director journal, M1 build, the same code as `feature/m2`):

1. The board starts cold; its wall clock reads the time of the last shutdown, 7 h 40 min behind.
2. The director starts, passes the data checks and probes: `NTPSynchronized` is `no`.
3. About 30 s after boot the first NTP sync steps the wall clock forward by 7 h 40 min.
4. The director logs "Start-up check failed: The clock is not synchronised within
   LabRadio:Clock:SyncWait." and exits with 78; systemd does not restart it.

Automated equivalent (no board): `StartupChecks` with a fake clock whose wall time can be stepped
on its own, a probe scripted `Unsynchronised` then `Synchronised`, `SyncWait` 20 s and
`SyncPollInterval` 5 s; step the wall clock forward by hours during the first poll interval. Today
the next deadline check throws; expected, the next probe passes.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Startup/StartupChecks.cs:55` — the deadline is a wall-clock instant:
  `time.GetUtcNow() + clock.SyncWait`.
- `src/LabRadio.Director.Host/Startup/StartupChecks.cs:70` — `time.GetUtcNow() >= deadline`: a
  forward step ends the wait at once; a backward step lengthens it by the step.
- `src/LabRadio.Director.Host/Startup/StartupChecks.cs:85` — the probe cut
  `deadline - time.GetUtcNow()` drops to zero after a forward step, so the probe that would see
  the synchronised clock is cancelled and counts as unsynchronised.
- `src/LabRadio.Director.Host/Writer/ModelServerHealth.cs:31` and `:46` — the same pattern for the
  model server health wait (`HealthWait`): a forward step during the wait ends it early (the
  writer counts the server as unhealthy and the news is omitted); a backward step lengthens it,
  bounded only by the caller's news budget. Lower risk, because it runs after the clock check, but
  the same defect.

Not affected (wall-clock schedule times by design): `PreparationRunner.cs:270` (the hard-out fit)
and `FeedSourceService.cs:46` (the next fetch time, persisted across restarts).

## Root Cause Hypothesis

An elapsed-time bound is computed on the wall clock. `TimeProvider.GetUtcNow()` follows the
system clock, which NTP steps; the timers of `Task.Delay(..., time)` and
`new CancellationTokenSource(TimeSpan, time)` do not. A step of the wall clock therefore moves the
deadline relative to the timers: forward, the wait reads as expired; backward, it runs past
`SyncWait`. Confidence: high (the journal shows the failure at the step; the code compares wall
times; the spec states the wait as a duration, research.md of feature 002 "every
`Clock:SyncPollInterval` until `Clock:SyncWait`").

## Proposed Remediation

**Preferred**: measure both waits on the monotonic clock of the injected `TimeProvider`. In
`StartupChecks`, take `long started = time.GetTimestamp()` before the first probe; the remainder
is `clock.SyncWait - time.GetElapsedTime(started)`; the probe cut uses that remainder, and the
loop throws when it is zero or less. Do the same in `ModelServerHealth.WaitHealthyAsync` with
`writer.HealthWait`. No setting, contract or spec text changes: `SyncWait` and `HealthWait` are
already durations, and the error messages stay the same.

**Alternatives**:
- Order the unit after `time-sync.target` with `systemd-time-wait-sync.service`: rejected; the
  board rules forbid enabling that service, and the defect would remain for steps during a wait.
- Let the unit restart on exit 78: rejected; 78 means a configuration error by contract, and a
  restart loop would hide real configuration faults.

**Files likely to change**:
- `src/LabRadio.Director.Host/Startup/StartupChecks.cs`
- `src/LabRadio.Director.Host/Writer/ModelServerHealth.cs`
- `tests/LabRadio.Tests/Startup/StartupChecksTests.cs`
- the model server health tests in `tests/LabRadio.Tests/`
- `tests/LabRadio.Tests/Support/TrackingTimeProvider.cs` (a wall-clock step that moves neither the
  timers nor the timestamp), or one new test clock if that class cannot carry it

**Tests to add or update** (each first shown to fail against the current code):
- Clock sync: a forward step of the wall clock by hours during the wait, then a synchronised
  probe: start-up completes, probe count as without the step.
- Clock sync: a backward step during the wait with a clock never synchronised: the check fails
  after `SyncWait` of elapsed time, not later (the poll count stays at the no-step value).
- Model server health: a forward step during the wait with an unhealthy server, then a healthy
  answer within `HealthWait` of elapsed time: the wait returns true.
- Model server health: a backward step with a server never healthy: the wait ends after
  `HealthWait` of elapsed time.
- The existing clock sync and health tests stay green unchanged.

## Risks & Considerations

- The test clock must step `GetUtcNow` without firing timers or moving `GetTimestamp`.
  `FakeTimeProvider` 10.0.0 has `GetUtcNow` and `GetTimestamp` virtual (checked by reflection);
  whether its timers and `GetTimestamp` read the virtual `GetUtcNow` is to be confirmed in the fix
  step before the tests are trusted.
- `TimeProvider.System.GetTimestamp` is `Stopwatch.GetTimestamp`, a monotonic clock on Linux,
  unaffected by NTP steps.
- Behaviour without a step is unchanged; the existing tests pin the poll times and counts.
- Deploy: the fixed director must be published to the director board; until then a cold boot
  needs a manual `systemctl --user reset-failed` and start of the director after the clock syncs.
- Constitution "Test timing": the new tests run on the fake clock only.

## Open Questions

- None for the fix. Follow-up for a later pass: a source-scan rule against elapsed-time deadlines
  built from `GetUtcNow`, so the pattern cannot return (a constitution change, not part of this
  fix).
