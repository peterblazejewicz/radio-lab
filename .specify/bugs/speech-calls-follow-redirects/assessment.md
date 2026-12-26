# Bug Assessment: calls to the speech host follow a redirect

- **Slug**: speech-calls-follow-redirects
- **Created**: 2026-12-25; updated 2026-12-26 against the code of M6
- **Source**: pasted text (finding of the M6 plan research, 2026-12-25)
- **Verdict**: valid
- **Severity**: low
- **Decided 2026-12-26**: fixed in M7, as work of its own. Replaces the decision of 2026-12-25 (not in M6).

## Report (verbatim or summarized)

> The A2A client follows a 307. The request body reached the other address; the token did not.

## Symptom

When the configured speech host answers with a redirect, the director sends the request to the address of the redirect.
Expected: the director talks to the configured address only (M0 FR-014 and FR-015, lab-radio §5.2).

## Reproduction

An A2A client over a default HTTP handler, a server that answers 307 with the address of a second server (loopback,
pinned packages, workstation): the second server got the body and no `Authorization` header, and its reply was accepted.
With automatic redirects off, the call ended as an A2A error and the second server got nothing. The director itself was
not run in this test; the tests of the fix run its own registration.

## Suspected Code Paths

- `src/LabRadio.Director.Host/DirectorApp.cs`, `AddDirector`: the clients `SpeechClient.HttpClientName` and
  `AudioDownloader.HttpClientName` keep the default primary handler, which follows redirects. The feed, enclosure and writer
  clients in the same file, and the clip client of the import, turn it off.
- Three callers use the two clients: `SpeechClient` (`speak`), `AudioDownloader` (the audio of a unit) and `SpeechReadiness`
  (the agent card, over the download client). A redirected card that ends in 200 counts as ready.

## Root Cause Hypothesis

The two clients were built in M0, before the rule on redirects was written for the fetch clients. Confidence: high (run and
code).

## Impact

Only a speech host that sends a redirect can cause it, and the project's speech host sends none. The body of `speak` leaves
only on 307 and 308; it is text to read: fixed phrases, headlines, news written by the model, pair sentences. The token
stays. A wrong reply would have to pass the envelope check; a wrong audio file only the check of its structure and length.

## Proposed Remediation

**Preferred**: `DirectorApp.ConfigureNoRedirect`, which the writer client uses, on both clients. A redirect is then an error
status like any other: `speak` fails after one request with no retry, a download gives no audio after its two attempts, and
the card is not ready after one request.

**Alternative**: check the address of the final response (rejected: the text has left by then).

**Files likely to change**: `src/LabRadio.Director.Host/DirectorApp.cs`; tests in `tests/LabRadio.Tests/Director/` and
`tests/LabRadio.Tests/Programme/`; `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` (a redirect as an answer).

**Tests to add or update**: a speech server that answers 307 on `speak`, on an audio download and on the agent card: 0 requests
at the second server. The second server counts requests without a token too, because a redirect drops the token. The tests use
the clients of the production registration.

## Risks & Considerations

- No behaviour changes for a speech host that sends no redirect.
- A redirect that someone puts in front of the speech host on purpose stops working; the base URL must name the final address.

## Open Questions

None.
