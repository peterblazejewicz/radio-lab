# Bug Verification: the `speak` parser throws on, or misreads, some malformed JSON

- **Slug**: speak-parser-malformed-json
- **Tested**: 2026-12-25
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

None of the inputs of the assessment throws or is misread now. The full gate passes.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | the console program of the assessment against the fixed contracts assembly | pass | no exception; the reply without a code is refused |
| Reproduction over HTTP (post-fix) | `POST /speech/message:send` with metadata `op` `"\ud800"`, in-process server | pass | 200 with `invalid_envelope`, detail `metadata`; 500 before |
| New / updated tests | `SpeechEnvelopeCodecTests`, `SpeechHostHttpTests` | pass | 53 of 53, 20 of 20 |
| Regression suite | every test of `LabRadio.slnx`, Release, in parallel processes | pass | 3260 total, 0 failed, 3 skipped, 5 explicit not run |
| Lint / type-check | Release build with the format verify and warnings as errors; `reuse lint` | pass | 0 warnings; compliant |

## Residual Risks

- Not run on the director board.

## Recommendation

Close the bug: verified by the reproduction and the full gate.
