# Bug Verification: a late exception after cancellation becomes a branch result

- **Slug**: late-exception-after-cancel
- **Tested**: 2026-12-22
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

With the run token cancelled, a following non-cancellation failure in a branch executor, the
running-order build or a continuity render now propagates and yields no branch result and no
running order; the speech client no longer retries a transport fault after the caller cancelled.
Failures before the cancellation keep their results. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | a read failure (`IOException`) with the run token already cancelled, per branch executor and for the running-order build | pass | before the fix the new tests failed on assertions: a result line was logged or `running_order_failed` was yielded |
| New / updated tests | `dotnet test` filtered to the executor and speech-client classes | pass | 30 of 30; 6 tests added |
| Regression suite | `scripts/verify.sh` | pass | 2461 total, 2455 passed, 0 failed, 6 skipped |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` (in `scripts/verify.sh`) | pass | compliant |

## Output Excerpts

```text
Test run summary: Passed!
  total: 2461
  failed: 0
  succeeded: 2455
  skipped: 6
verify: reuse lint: ok
```

## Residual Risks

- The kept red log holds the final form of the speech-client case only (1 of 1 failed against
  the old filter); the red run of the other five cases is reported in the fix report.
- The speech-client case replaces `HttpClient.SendAsync`, because a real `HttpClient` already
  turns a send-stage fault after a cancellation into a cancellation.
- No board run: the case occurs only at a backstop timeout or a host stop.

## Recommendation

Close the bug: verified by the automated reproduction and the full gate. The sites listed as
follow-ups in the fix report have the same shape and no observable effect today.
