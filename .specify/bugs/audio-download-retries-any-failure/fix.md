# Bug Fix: an audio download is tried again after any failure

- **Slug**: audio-download-retries-any-failure
- **Fixed**: 2026-12-26
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

Decided 2026-12-26: option B of the assessment. The two documents now say what the code does: one retry after any failure of
an audio download. The code does not change.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `docs/ideas/lab-radio.md` | modified | §5.2, the rule for the download; version 2.9.26 with the reason |
| `specs/002-first-bulletin/spec.md` | modified | FR-018, the same rule |

## Tests Added or Updated

None. The present tests already pin the rule: `AudioDownloaderTests` for a refused status, a wrong size, a body cut short and a
stalled body, `NewsExecutorTests` and `PairsExecutorTests` for its use.

## Local Verification

- The retry rules of the other documents: the edge case of `specs/001-skeleton-speech-agent/spec.md` and SC-019 of
  `specs/002-first-bulletin/spec.md` agree with the new text. The rule of lab-radio §3.5 for the writer and `speak` calls stays.

## Deviations from Assessment

None.

## Follow-ups

- This settles the open point that `../speech-calls-follow-redirects/fix.md` names on FR-018.
- No test counts the two requests for a refused connection and for a declared length below the header.
