# Bug Verification: mute stays on after a programme that is refused without a run

- **Slug**: mute-stays-on-after-refused-programme
- **Tested**: 2026-12-24
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

A scheduled day that is refused without a run now ends the mute that its programme kept across a
restart, for all three reasons. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | mute of the programme kept across a restart, then the day refused: `missed_slot`, `preparation_failed`, `workflow_failed` | pass | the steps of the assessment, automated; before the fix 3 of 3 failed with mute still on |
| New / updated tests | `dotnet test` with `--filter-method "*RefusedWithMuteOn*"` | pass | 3 of 3 |
| Regression suite | `scripts/verify.sh` | pass | 3003 total, 2996 passed, 0 failed, 7 skipped |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` (in `scripts/verify.sh`) | pass | compliant |

## Output Excerpts

```text
Test run summary: Passed!
  total: 3003
  failed: 0
  succeeded: 2996
  skipped: 7
verify: reuse lint: ok
```

## Residual Risks

- No board run: the case needs a mute, a restart and a refused day together.

## Recommendation

Close the bug: verified by the automated reproduction and the full gate.
