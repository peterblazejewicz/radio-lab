# Bug Verification: a good episode is lost because the decoder does not know its part file

- **Slug**: part-file-not-decoded
- **Tested**: 2026-12-28
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: partially verified

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| New / updated tests, before the fix | the 8 changed test classes | 6 fail | `EpisodeArchiveTests` passed: its change keeps a behaviour; `SndfileEpisodeMeterTests` skipped: no libsndfile |
| New / updated tests, after the fix | the same | pass | the new decode test skipped again |
| Regression suite | `scripts/verify.sh` | pass | 5188 total, 0 failed, 15 skipped |
| Library on the director board | `sf_open` on both names | pass | table of the assessment |
| Director board, first show | a download after the update | pass | every frame that the header states is decoded; the segment is ready |
| Director board, second show | the same | not-run | |

## Residual Risks

- The decode test with zeros after the tag has run on no machine: it needs Linux with libsndfile.

## Recommendation

Keep the bug open until the second show has played.
