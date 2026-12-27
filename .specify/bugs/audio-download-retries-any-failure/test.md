# Bug Verification: an audio download is tried again after any failure

- **Slug**: audio-download-retries-any-failure
- **Tested**: 2026-12-26
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The documents and the code now say the same: one retry after any failure of a download. The code did not change.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | the two tests of the assessment: a refused status, a wrong RIFF size | pass | 2 requests, which is now the documented rule |
| New / updated tests | none | not-run | no code change |
| Regression suite | `AudioDownloaderTests`, `NewsExecutorTests`, `PairsExecutorTests`, Release | pass | 17, 32 and 35 tests, 0 failed |
| Other documents | search for the retry rule in `docs/` and `specs/` | pass | no other text limits the retry of a download |
| Lint / type-check | Release build of the test project; `reuse lint` | pass | 0 errors |

## Residual Risks

- None new: the behaviour is that of M0 to M7.

## Recommendation

Close the bug.
