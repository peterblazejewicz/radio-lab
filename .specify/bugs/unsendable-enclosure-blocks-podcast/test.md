# Bug Verification: an enclosure URL that is never sent keeps its episode chosen

- **Slug**: unsendable-enclosure-blocks-podcast
- **Tested**: 2026-12-23
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The bug no longer reproduces: with a newest episode whose URL is never sent, the podcast airs the
older eligible episode. The full test suite shows no regression.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | the assessment's reproduction (throwaway test, not committed) on a clean build of the fixed sources | pass | all cases, see below |
| New / updated tests | `dotnet test --project tests/LabRadio.Tests/LabRadio.Tests.csproj --filter-class` for `EpisodeChoiceTests`, `EpisodeStoreTests`, `EnclosureDownloadTests`, `PodcastCandidateExecutorTests` | pass | 115 of 115; the 10 new cases are among them |
| Regression suite | `dotnet test LabRadio.slnx -c Release --no-build` | pass | 2815 total, 2809 passed, 0 failed, 6 skipped |
| Lint / type-check | `dotnet build LabRadio.slnx -c Release` (format verify, warnings as errors); `reuse lint` | pass | 0 warnings, 0 errors; REUSE compliant |
| Director board | none | not-run | the fix is not deployed |

The build, the regression suite and `reuse lint` are the three steps of `scripts/verify.sh`, run as
single commands.

## Output Excerpts

| Case | Before the fix | After the fix |
|---|---|---|
| Newest URL names a port | `download_failed`, 3 of 3 runs, 0 requests | older episode ready, 3 of 3; the item is skipped and logged |
| Newest URL has user info | the same | the same as the row above |
| Host of the newest stored episode no longer configured | `download_failed`, 2 of 2 runs | older episode ready, 2 of 2; the newest is not marked requested |
| The feed corrects the URL later | the bad URL stays, `download_failed` | the corrected URL is stored; ready |
| Control: newest URL is good | newest episode ready, 3 of 3 | unchanged |
| Control: newest URL answers 404 | marked requested | unchanged |
| Only episode has a bad URL | `download_failed` | `no_episode` |

The download's own tests are unchanged and pass: no request is sent to an `http` URL, a URL with user
info, another port or another host, as the first URL or as a redirect.

## Residual Risks

- The fix takes effect on the director board only after the director is published again. Whether its
  store holds such a URL was not checked.
- The enclosure server and the clock are fakes; no real feed was read.
- 6 tests are skipped. Three of them are the `SndfileEpisodeMeterTests`, which measure an episode file;
  the fix does not change that code.

## Recommendation

Close the bug: the reproduction and the full suite pass on the fixed code. M3 FR-009 and FR-010 still
need the new rule in their wording, through the M5 specification.
