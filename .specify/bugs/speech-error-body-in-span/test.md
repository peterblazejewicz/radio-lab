# Bug Verification: the body of a failed `speak` call reaches the trace

- **Slug**: speech-error-body-in-span
- **Tested**: 2026-12-25
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

An error body that repeats the text and the token of the request reaches no span and no log line. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | one preparation through the director; the speech host answers the item with an error that repeats the request | pass | with the replacement off, the span status held both; the console program of the assessment uses the packages only, so it does not show the fix |
| New / updated tests | `SpeechCallTraceTests`, `SpeechClientTests`, `AgentTelemetryScanTests` | pass | 0 failed |
| Regression suite | every test of `LabRadio.slnx`, Release, in parallel processes | pass | 3462 total, 0 failed, 3 skipped, 7 explicit not run |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` | pass | 0 warnings; compliant |

## Residual Risks

- Not run on the director board.
- The message of a `JsonException` stays in the span (see the fix report).

## Recommendation

Close the bug: verified by the reproduction through the director and the full gate.
