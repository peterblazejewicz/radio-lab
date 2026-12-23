# Bug Fix: a failed link does not make playout probe the sink

- **Slug**: link-failure-skips-probe
- **Fixed**: 2026-12-22
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The preferred remediation is applied. `PlayoutService.PlayUnitAsync` now requests a sink probe
for every failed entry, links included, so the probe runs before the next unit. The unit skip,
the `unit_incomplete` result and the sink-in-doubt flag (`sink_unavailable` when no unit fits
before a probe has run) stay limited to entries that are not links. No probe runs inside a unit.
The method's doc comment states the behaviour.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Playout/PlayoutService.cs` | modified | probe request set before the link check; doc comment |
| `tests/LabRadio.Tests/Playout/PodcastPlayoutTests.cs` | modified | two tests added; one doc comment corrected |

## Diff Highlights (optional)

```csharp
this._needProbe = true;
if (entry.Kind != EntryKind.Link)
{
    await this.RecordAsync(unit[(i + 1)..], AsRunOutcome.Skipped, AsRunReason.UnitIncomplete).ConfigureAwait(false);
    this._sinkLost = true;
    return AsRunReason.UnitIncomplete;
}
```

## Tests Added or Updated

- `PodcastPlayoutTests.AirAsync_LinkFailsAndEpisodePlays_ProbesTheSinkBeforeTheSignOffAsync`:
  the episode starts one gap after the failed link with no probe between them; one probe runs
  one gap after the episode; then the sign-off plays.
- `PodcastPlayoutTests.AirAsync_LinkFailsAndProbesFail_SkipsTheSignOffWithSinkUnavailableAsync`:
  probes at 81.4 and 111.4 s fail; then the sign-off no longer fits and is `skipped`,
  `sink_unavailable`.
- Doc comment of `AirAsync_EpisodeFails_...` corrected (no longer "like any failed entry but a
  link").
- Unchanged and green: `AirAsync_LinkFails_...`, `AirAsync_LinkHangsToItsLimit_...`,
  `AirAsync_LinkOfThePairsUnitFails_...`, `AirAsync_EntryFailsAndNothingFits_...`.

## Local Verification

- Red run before the production change: 2 of 9 tests of `PodcastPlayoutTests` failed, the two
  new ones, both on assertions (8 plays instead of 9; one probe start instead of two).
- Green run after the fix: the playout tests, 115 of 115 passed.
- `scripts/verify.sh` (Release build with format verify and warnings as errors, `dotnet test`,
  `reuse lint`): all steps passed; tests 2463 total, 2457 passed, 0 failed, 6 skipped.

## Deviations from Assessment

None.

## Follow-ups

- Takes effect on the director board only after the director is published again.
