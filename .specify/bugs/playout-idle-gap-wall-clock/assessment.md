# Bug Assessment: playout idle gap measured on the wall clock

- **Slug**: playout-idle-gap-wall-clock
- **Created**: 2026-12-20
- **Source**: finding of the wall-clock deadline source scan (constitution 1.6.0, principle IV),
  recorded after the fix `e2340be`
- **Verdict**: valid
- **Severity**: low

## Report (verbatim or summarized)

> The source scan for wall-clock deadlines and differences reports one finding outside its
> allow-list: `PlayoutService.ProgrammeAir.LeadInDue` computes `this.Now - ended`, where `ended`
> is the `GetUtcNow()` of the end of the last played entry. The idle gap that decides whether the
> lead-in plays again is an elapsed time inside one process, so it must be measured on the
> monotonic clock.

## Symptom

A step of the wall clock during a gap between two entries changes whether the lead-in plays
before the next entry. A forward step longer than the remaining gap plays a lead-in that is not
due; a backward step during a gap at or above `LabRadio:Playback:IdleGapLimit` drops a lead-in
that is due. Expected: the lead-in depends on the elapsed gap only.

## Reproduction

Not observed on a board. The director starts playout only after the start-up clock sync check
passes (`StartupChecks` is registered as a hosted service before `PlayoutService`, and hosted services start in order), so the
first time sync after a cold boot cannot fall into a gap. A later step of the wall clock during
programme air (a time sync that steps instead of slewing, or a manual clock change) can.

Automated equivalent (no board): `PlayoutService` on the fake clock (`TrackingTimeProvider`,
whose `StepWallClock` moves `GetUtcNow` only):

1. Gaps of 0.5 s, idle-gap limit 2 s; step the wall clock forward by 1 h during the first gap.
   Today the second entry gets a lead-in; expected, none.
2. A gap of 2 s (at the limit) after the fourth entry; step the wall clock back by 1 h during it.
   Today the fifth entry gets no lead-in; expected, the lead-in plays.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Playout/PlayoutService.cs` `ProgrammeAir._lastEnded` — a
  `DateTimeOffset?` set from `this.Now` after each played entry.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs` `ProgrammeAir.LeadInDue` —
  `this.Now - ended >= IdleGapLimit`, a wall-clock difference.

Not affected: the hard-out fit (`UnitFit.Fits` with `this.Now` and `HardOutAt`), which compares
instants on the air schedule by design.

## Root Cause Hypothesis

The pattern of `clock-sync-after-cold-boot`: an elapsed time computed as a difference of two
`GetUtcNow()` values, which a step of the wall clock moves while the timers do not. The code was
added in M1 (`aa02799`, "feat: M1 air the programme through playout"). Confidence: high (the
scan finding and the code read the same way).

## Proposed Remediation

**Preferred**: keep the end of the last entry as a monotonic timestamp (`long?` from
`TimeProvider.GetTimestamp()`) and test `GetElapsedTime(ended) >= IdleGapLimit`. No setting,
contract, as-run field or spec text changes.

**Alternatives**:
- Add the finding to the scan's allow-list: rejected; the gap is not a schedule instant and is
  not kept across restarts, so principle IV does not allow it.

**Files likely to change**:
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`
- `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`

**Tests to add or update** (each first shown to fail against the current code):
- A forward step of the wall clock during a gap below the limit: no lead-in before the next entry.
- A backward step during a gap at the limit: the lead-in plays before the next entry.
- The existing playout tests stay green unchanged.

## Risks & Considerations

- Behaviour without a step is unchanged; the existing lead-in tests pin it.
- Deploy: the fix takes effect on the director board only after the director is published again.
- Constitution "Test timing": the new tests run on the fake clock only.

## Open Questions

- None.
