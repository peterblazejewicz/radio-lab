# Bug Verification: Select ages an item by a future publication date

- **Slug**: select-future-pubdate-age
- **Tested**: 2026-12-22
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

An item or an episode whose publication time is later than its fetch time is now aged and
ordered from its fetch time, in the news selection and in the episode choice. Stored records keep
the publisher's date. The full gate passes; no counted success-criterion expectation changed.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | items and episodes published after their fetch time, at the age boundary and in the order, on a fake `TimeProvider` | pass | before the fix the 4 new tests failed on assertions |
| New / updated tests | `dotnet test` filtered to the selection and episode-choice tests | pass | 4 of 4 new; fixtures with a publication time later than the fetch moved, expected values unchanged |
| Regression suite | `scripts/verify.sh` | pass | 2467 total, 2461 passed, 0 failed, 6 skipped |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` (in `scripts/verify.sh`) | pass | compliant |

## Output Excerpts

```text
  total: 2467
  failed: 0
verify: reuse lint: ok
```

## Residual Risks

- The rule is not yet stated in a specification; it goes into the M4 specification through
  `/speckit-clarify`, as a change to the age rule of the news selection and the episode choice.
- Not run on the director board; the board runs the fix after the next director deploy.

## Recommendation

Close the bug once the specification states the rule: verified by the automated reproduction and
the full gate.
