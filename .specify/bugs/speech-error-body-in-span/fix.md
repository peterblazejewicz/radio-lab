# Bug Fix: the body of a failed `speak` call reaches the trace

- **Slug**: speech-error-body-in-span
- **Fixed**: 2026-12-25
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

Both clients of the director build their agent with one shared step: agent telemetry outside, the replacement of the message of an A2A
error inside. The span of a failed call holds a fixed message.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/AgentCallTelemetryExtensions.cs` | added | `WithCallTelemetry`; the replacement moved from `WriterClient` |
| `src/LabRadio.Director.Host/Speech/SpeechClient.cs` | modified | uses the shared step; logs the code of an A2A error, which only the span showed before |
| `src/LabRadio.Director.Host/Writer/WriterClient.cs` | modified | uses the shared step |
| `tests/LabRadio.Tests/Telemetry/SpeechCallTraceTests.cs` | added test | one preparation through the director |
| `tests/LabRadio.Tests/Director/SpeechClientTests.cs` | modified | the code in the result and in the log |
| `tests/LabRadio.Tests/Conventions/AgentTelemetryScanTests.cs` | modified | the clean example is the new line |
| `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` | modified | a step whose error repeats the text and the token of the request |

## Tests Added or Updated

- `SpeechCallTraceTests.RunAsync_SpeechErrorRepeatsTheRequest_LeavesNoTextAndNoTokenAsync`: neither is in a span or a log line, and the
  span of the call holds the fixed message.
- `WriterCallTraceTests` covers the same for `write`; not changed.

## Local Verification

- With the replacement off: the span status held the text and the token.
- With it: the trace, scan and client test classes pass, 0 failed.

## Deviations from Assessment

None.

## Follow-ups

None. Known limit: the message of a `JsonException` (a reply with status 200 that does not parse) stays in the span; it names a position
and at most one invalid token, not the body.
