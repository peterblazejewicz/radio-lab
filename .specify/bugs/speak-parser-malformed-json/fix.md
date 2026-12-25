# Bug Fix: the `speak` parser throws on, or misreads, some malformed JSON

- **Slug**: speak-parser-malformed-json
- **Fixed**: 2026-12-25
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

Both parse methods of `SpeechEnvelopeCodec` turn a lone surrogate into the typed error or the refusal that they promise, and a reply
error needs its code. The speech agent does the same for its metadata check.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Contracts/SpeechEnvelopeCodec.cs` | modified | the catch clauses of `WriteEnvelopeCodec` |
| `src/LabRadio.Contracts/SpeechError.cs` | modified | `JsonRequired` on `Code` |
| `src/LabRadio.Speech.Host/Agent/SpeechAgent.cs` | modified | an unreadable metadata string does not agree |
| `tests/LabRadio.Tests/Contracts/SpeechEnvelopeCodecTests.cs` | added tests | four; no present test changed |
| `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostHttpTests.cs` | added test | two rows, sent as raw HTTP |

## Tests Added or Updated

- `TryParseRequest_EscapedLoneSurrogateInName_ReturnsInvalidEnvelope`
- `TryParseRequest_UnescapedLoneSurrogate_ReturnsInvalidEnvelope`
- `TryParseReply_UnescapedLoneSurrogate_IsRefused`
- `TryParseReply_ErrorWithoutCode_IsRefused`
- `Speak_MetadataNotThatOfTheEnvelope_GivesInvalidEnvelopeAsync`

## Local Verification

- `SpeechEnvelopeCodecTests` before the fix: 4 of 53 failed, each with the exception or the result of the assessment.
- After the fix: 53 of 53 passed.
- `SpeechHostHttpTests` before the change of the agent: 1 of 20 failed (500 in place of 200); after: 20 of 20 passed.

## Deviations from Assessment

The first assessment said that no other reader has the fault. The review of the fix found the metadata check of the speech agent; the
assessment was corrected and the check fixed here.

## Follow-ups

- The metadata check of the M6 writer host gets the same test before its commit.
