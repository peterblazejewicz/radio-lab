# Bug Verification: playout skips the sink probe after a failed link

- **Slug**: link-failure-skips-probe
- **Tested**: 2026-12-22
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

A link that fails to play now makes playout probe the sink before the next unit, as for every
other failed entry; no probe runs inside a unit, and a later played entry still gives `hard_out`
when no unit fits. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | a failed podcast link followed by a played episode and the sign-off, with the fake player | pass | before the fix the 2 new tests failed on assertions (no probe before the sign-off) |
| New / updated tests | `dotnet test` filtered to the playout tests | pass | 115 of 115; 2 tests added |
| Regression suite | `scripts/verify.sh` | pass | 2463 total, 2457 passed, 0 failed, 6 skipped |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` (in `scripts/verify.sh`) | pass | compliant |

## Output Excerpts

```text
  total: 2463
  failed: 0
verify: reuse lint: ok
```

## Residual Risks

- Not run on the director board; the board runs the fix after the next director deploy.

## Recommendation

Close the bug: verified by the automated reproduction and the full gate.
