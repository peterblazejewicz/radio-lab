# Bug Fix: calls to the speech host follow a redirect

- **Slug**: speech-calls-follow-redirects
- **Fixed**: 2026-12-26
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The two clients of the director that talk to the speech host follow no redirect. A redirect is an error status like any other, and
no request reaches another address.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/DirectorApp.cs` | modified | `ConfigureNoRedirect` on the `speak` client and on the download client, as on the writer client |
| `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` | modified | `RedirectTo`: every route answers 307 after the token check; `Redirects` counts the answers |
| `tests/LabRadio.Tests/Director/SpeechClientTests.cs` | added test | the `speak` call |
| `tests/LabRadio.Tests/Director/AudioDownloaderTests.cs` | added test | the audio download |
| `tests/LabRadio.Tests/Programme/SpeechReadinessTests.cs` | added test | the agent card |

## Tests Added or Updated

- `SpeechClientTests.SpeakAsync_Redirect_SendsNothingToOtherAddressAsync`: one request, then an A2A error; nothing at the other address
- `AudioDownloaderTests.Download_Redirect_SendsNothingToOtherAddressAsync`: two attempts, no audio; nothing at the other address
- `SpeechReadinessTests.CheckAsync_Redirect_SendsNothingToOtherAddressAsync`: one request, not ready; nothing at the other address

All three take the client from the director's own registration.

## Local Verification

- Before the fix: 3 of 3 failed. The other address answered the `speak` call and the download, and a redirected card was ready.
- After the fix: 3 of 3 pass; the classes of both clients, of the readiness check, of the writer client and of the call traces: 80 of 80.

## Deviations from Assessment

None.

## Follow-ups

- The telemetry exporter would follow a redirect if the environment selected OTLP over HTTP/protobuf, because the hosts register an
  HTTP client factory. No tracked file selects it. Not changed here.
- The download is retried once after any failed attempt, a redirect or another error status included. The first-bulletin
  specification (FR-018) names only a transport error or a timeout. The difference is older than this fix. Not changed here.
