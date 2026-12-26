# Bug Verification: calls to the speech host follow a redirect

- **Slug**: speech-calls-follow-redirects
- **Tested**: 2026-12-26
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The symptom was reproduced on the director's own clients before the fix and is gone after it. No regression was found.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (before the fix) | the three redirect tests on the unchanged product code | fail, 3 of 3 | the other address was reached by all three callers |
| Reproduction (post-fix) | the same tests: a speech server that answers 307, a second server that counts every request, loopback | pass, 3 of 3 | 0 requests at the second server |
| New / updated tests | the classes of the two clients, the readiness check, the writer client and the call traces | pass | 80 of 80 |
| Regression suite | every test of both test projects, Release | pass | 3487 tests, 0 failed, 10 skipped or not run, as before the fix |
| Lint / type-check | Release build with the format check and warnings as errors; `reuse lint` | pass | 0 warnings |

## Output Excerpts

```text
before: Total: 3, Errors: 0, Failed: 3   (Expected: NotReady, Actual: Ready)
after:  Total: 3487, Failed: 0
```

## Residual Risks

- Not tried on a board: the project's speech host sends no redirect, so a board check would show nothing.

## Recommendation

Close the bug: verified by its reproduction.
