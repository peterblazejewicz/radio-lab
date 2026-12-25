# Bug Verification: mute is lost at a restart when an earlier programme has aired

- **Slug**: mute-lost-at-restart
- **Tested**: 2026-12-24
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

Mute stays on for the programme in progress across a restart, with an earlier ended programme in the
state root and with an earlier unreadable running order that has a record. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | programme on air with mute on, host stop, new start, one earlier programme in the state root | pass | the steps of the assessment, automated; before the fix 2 of 2 failed with mute off |
| New / updated tests | `dotnet test` with `--filter-class "LabRadio.Tests.Playout.MuteRestartTests"` | pass | 21 of 21 |
| Regression suite | `scripts/verify.sh` | pass | 3112 total, 3105 passed, 0 failed, 7 skipped |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` (in `scripts/verify.sh`) | pass | compliant |

## Output Excerpts

```text
Test run summary: Passed!
  total: 3112
  failed: 0
  succeeded: 3105
  skipped: 7
verify: reuse lint: ok
```

## Residual Risks

- The first full gate failed in one test of a speech host that is down: a test helper gave out a port
  that another test server could get. The helper is corrected in a commit of its own.
- The follow-up of `fix.md`: a programme left open by a failed as-run write.
- No board run with mute on across a restart.

## Recommendation

Close the bug: verified by the automated reproduction and the full gate.
