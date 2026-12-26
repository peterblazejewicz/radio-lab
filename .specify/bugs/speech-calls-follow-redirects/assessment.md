# Bug Assessment: calls to the speech host follow a redirect

- **Slug**: speech-calls-follow-redirects
- **Created**: 2026-12-25
- **Source**: pasted text (finding of the M6 plan research, 2026-12-25)
- **Verdict**: valid
- **Severity**: low
- **Decided 2026-12-25**: not fixed in M6; carried to the next milestone

## Report (verbatim or summarized)

> The A2A client follows a 307. The request body reached the other address; the token did not.

## Symptom

When the configured speech host answers a `speak` call with a redirect, the director sends the same request, with the
text to read, to the address of the redirect. Expected: the director talks to the configured address only (M0 FR-014).

## Reproduction

An A2A client over a default HTTP handler, a server that answers 307 with the address of a second server (loopback,
pinned packages, workstation): the second server got the body and no `Authorization` header, and its reply was accepted.
With automatic redirects off, the call ended as an A2A error and the second server got nothing. The director itself was
not run in this test.

## Suspected Code Paths

- `src/LabRadio.Director.Host/DirectorApp.cs`, `AddDirector`: the clients of `SpeechClient` and of `AudioDownloader` keep the
  default primary handler, which follows redirects. The feed and enclosure clients in the same file, and the clip client of
  the import, turn it off.

## Root Cause Hypothesis

The two clients were built in M0, before the rule on redirects was written for the fetch clients. Confidence: high (run and
code).

## Impact

Only a speech host that sends a redirect can cause it, and the project's speech host sends none. The text is a public
headline or a fixed phrase, and the token stays. A wrong answer would have to pass the envelope check and the check of the
stored audio.

## Proposed Remediation

**Preferred**: a primary handler with `AllowAutoRedirect = false` for both clients, the same registration that the writer client gets in M6. A redirect then
counts as a failed call, as every other error status.

**Files likely to change**: `src/LabRadio.Director.Host/DirectorApp.cs`; tests in `tests/LabRadio.Tests/Director/`.

**Tests to add or update**: a speech server that answers `speak`, and one that answers an audio download, with 307: 0 requests at
the second server; the call fails once with no retry. The tests run the director's own clients.

## Risks and Alternatives

- **Alternative**: check the address of the final response (rejected: the text has left by then).
- No behaviour changes for a speech host that sends no redirect.
