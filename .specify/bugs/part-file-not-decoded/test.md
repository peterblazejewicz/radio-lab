# Bug Verification: a good episode is lost because the decoder does not know its part file

- **Slug**: part-file-not-decoded
- **Tested**: 2026-12-28 and 2026-12-29
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| New / updated tests, before the fix | the 8 changed test classes | 6 fail | `EpisodeArchiveTests` passed: its change keeps a behaviour; `SndfileEpisodeMeterTests` skipped: no libsndfile |
| New / updated tests, after the fix | the same | pass | the new decode test skipped again |
| Regression suite | `scripts/verify.sh` | pass | 5188 total, 0 failed, 15 skipped |
| Library on the director board | `sf_open` on both names | pass | table of the assessment |
| Director board, first show | a download after the update | pass | every frame that the header states is decoded; the segment is ready |
| Decode tests on Linux with libsndfile, 2026-12-29 | `SndfileEpisodeMeterTests` | pass | 4 of 4, 0 skipped |
| Director board, second show | a download after the update; one whole play on 2026-12-29 | pass | the episode plays to its end |

## Residual Risks

- The decode tests need Linux with libsndfile: on Windows the gate skips them.

## Recommendation

Close the bug.
