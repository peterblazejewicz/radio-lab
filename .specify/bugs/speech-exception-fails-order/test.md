# Bug Verification: speech exception outside the typed failures skips the whole programme

- **Slug**: speech-exception-fails-order
- **Tested**: 2026-12-22
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The symptom no longer reproduces in the automated equivalent of the reproduction: a speech reply
that is not JSON, and a local download fault, no longer end the build with
`running_order_failed`. Links are left out, and the ident and the sign-off fall back to the
phrase index. The full gate passes; the only changed expectations are the two pairs cases that
the assessment predicts (`english_failed` in place of `executor_failed`).

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | the fake speech step that answers HTTP 200 with a body that is not JSON, against the speech client and `RunningOrderExecutor` | pass | before the fix the 8 new tests failed on assertions (`JsonException`, `IOException`, `UnauthorizedAccessException` reached `running_order_failed`) |
| New / updated tests | `dotnet test` filtered to the new and the kept cancellation and budget cases | pass | 12 of 12 |
| Regression suite | `scripts/verify.sh` | pass | 2455 total, 2449 passed, 0 failed, 6 skipped |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` (in `scripts/verify.sh`) | pass | compliant |

## Output Excerpts

```text
Test run summary: Passed!
  total: 2455
  failed: 0
  succeeded: 2449
  skipped: 6
verify: reuse lint: ok
```

## Residual Risks

- Not reproduced on the director board: the trigger is a speech reply outside the A2A contract.
- The download-fault test holds the rendered WAV open with `FileShare.None`. The gate runs on the
  workstation; on Linux the result depends on the advisory locking of .NET.
- `InvalidOperationException` as `invalid_reply` also covers its subclasses; the error log keeps
  the exact type.

## Recommendation

Close the bug: verified by the automated reproduction and the full gate.
