# Bug Assessment: a failed link does not make playout probe the sink

- **Slug**: link-failure-skips-probe
- **Created**: 2026-12-22
- **Source**: pasted text (fact-check of the M4 specification, 2026-12-22)
- **Verdict**: valid
- **Severity**: low

## Report (verbatim or summarized)

> M1 FR-029 says: "After a failed entry, playout MUST probe the sink before the next unit as at
> the start". The M3 playout code skips that probe after a failed link entry.

## Symptom

A link entry fails and the other entries of its unit play: playout starts the next unit with no
readiness probe. Expected: a probe before the next unit, as after any other failed entry.

## Reproduction

Automated, fake clock (no board):

1. Air `PlayoutRig.NewsAndPodcast` with a distant hard out.
2. Script the link to fail and every other play to pass.
3. No silence play (probe) comes between the episode and the sign-off.

## Suspected Code Paths

Points checked, all confirmed:

- `specs/002-first-bulletin/spec.md:552-554` — FR-029: probe before the next unit after a failed
  entry; with no unit that fits, `sink_unavailable`.
- `specs/004-podcast-full-programme/spec.md:496-502` — FR-021 narrows only the first-news-unit
  skip; FR-022 keeps the rest of the unit after a failed link. Neither removes the probe.
- `specs/005-mcp-station-controls/spec.md:53-54`, `:63-65`, `:499-502` — FR-029 stays for every
  failed entry, links included; no probe inside a unit.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs:495-503` (`PlayUnitAsync`) —
  `_needProbe` and `_sinkLost` are set only under `entry.Kind != EntryKind.Link`.
- `PlayoutService.cs:256` (`_needProbe` starts true), `:290` (the only probe point, before a
  unit), `:417-418` (a passed probe clears both flags). No other code requests a probe.

## Root Cause Hypothesis

M3 (`4e58e74`) exempted links from the failed-entry path as a whole: the unit skip (required by
FR-022) and the probe request (not exempted by any requirement). Confidence: high.

## Proposed Remediation

**Preferred**: in `PlayUnitAsync`, set `_needProbe = true` for every failed entry, links
included; keep the unit skip, the `unit_incomplete` result and `_sinkLost = true` for other kinds
only. No probe is added inside a unit. Update the method's doc comment.

`_sinkLost` only selects the reason when no unit fits before a probe has run (`:406-413`):
`sink_unavailable` instead of `hard_out`. A link never forms a unit alone, so after a failed link
the unit either has a later failure, which sets `_sinkLost` itself, or a later played entry,
which shows that the sink works. Then `hard_out` is the true reason. A failed probe still gives
`sink_unavailable` (`lastFailed`), as FR-028 and FR-029 require.

**Alternatives**:
- Set both flags for a link: the literal reading of the last sentence of FR-029. After a played
  episode, a sign-off that does not fit would be recorded `sink_unavailable`, and
  `AirAsync_LinkHangsToItsLimit_PlaysTheEpisodeOnTheCountedTimelineAsync` (expects `hard_out`)
  would fail.
- Set both and clear `_sinkLost` on the next played entry: same records as the preferred fix for
  every running order that is built, with more state.

**Files likely to change**:
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`
- `tests/LabRadio.Tests/Playout/PodcastPlayoutTests.cs`

**Tests to add or update** (extend `PodcastPlayoutTests`; constitution "Test style" and "Test
timing"; each new test first shown to fail):
- Link fails, episode plays: one silence play between the episode and the sign-off, then the
  sign-off plays; no probe between link and episode.
- Link fails, episode plays, every later probe fails: probes repeat at the probe interval, then
  the sign-off is `skipped`, `sink_unavailable`.
- Correct the doc comment of `AirAsync_EpisodeFails_...` ("like any failed entry but a link").
- Stay green unchanged: `AirAsync_LinkFails_...`, `AirAsync_LinkHangsToItsLimit_...`,
  `AirAsync_LinkOfThePairsUnitFails_...`, and in `PlayoutServiceTests`
  `AirAsync_EntryFailsAndNothingFits_...`.

## Risks & Considerations

- Impact is small: because no probe runs inside a unit, a sink lost during a link still costs the
  next content entry of that unit, before and after the fix; that failure already requests the
  probe. The fix changes behaviour only when the rest of the unit played.
- The added probe takes the lead-in time, so a following unit with almost no spare time can
  become `hard_out`. The fit check after the probe keeps `hard_out_at`.
- Deploy: takes effect on the director board only after the director is published again.

## Open Questions

- None blocking. The preferred fix reads FR-029's `sink_unavailable` as the reason for a sink
  still in doubt; the first alternative applies if the sentence is meant literally for links too.
