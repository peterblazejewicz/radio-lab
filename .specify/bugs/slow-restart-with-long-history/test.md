# Bug Verification: the restart gap grows with each earlier programme

- **Slug**: slow-restart-with-long-history
- **Tested**: 2026-12-25
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The number of reads of the as-run log from the start to the first player call no longer depends on the
number of earlier programmes: 2 with one and with five. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | start of playout with one and with five earlier programmes that ended, reads of the log counted | pass | before the fix 4 and 8 reads, after it 2 and 2 |
| New / updated tests | `LabRadio.Tests.Playout.StartUpScanTests` | pass | 9 of 9 |
| Regression suite | every test of `LabRadio.slnx`, Release, in parallel processes | pass | 3121 total, 0 failed; 9 more than before the fix |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` | pass | 0 warnings; compliant |

## Residual Risks

- The times of the assessment were not measured again; the test counts reads, because no test may depend
  on a time limit.
- Not run on the director board.
- One read of each earlier running order stays, as the assessment accepts.

## Recommendation

Close the bug: verified by the automated reproduction and the full gate.
