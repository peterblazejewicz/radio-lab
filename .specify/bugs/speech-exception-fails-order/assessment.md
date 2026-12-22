# Bug Assessment: speech exception outside the typed failures skips the whole programme

- **Slug**: speech-exception-fails-order
- **Created**: 2026-12-22
- **Source**: pasted text (internal convergence check of the M3 feature, 2026-12-22)
- **Verdict**: valid
- **Severity**: medium

## Report (verbatim or summarized)

> A speech exception that is not a typed failure fails the whole running order instead of
> dropping the link. `RunningOrderExecutor` renders the ident, the links and the sign-off with
> ordinary `speak` calls; when the speech client throws something other than its typed failure
> results, the exception reaches the executor's catch-all and the programme is skipped.

## Symptom

An exception from a `speak` call or its download, other than the types that `SpeechClient`
turns into a result, ends the build with `running_order_failed`, and nothing airs that day.
Expected: a link that is not rendered is left out (M3 FR-017); the ident and the sign-off fall
back to the phrase index (M1 FR-025), and only a missing ident skips the programme
(`ident_unavailable`).

## Reproduction

Checked against the code at `df103c4`:

1. Prepare a programme with pairs ready and the speech host ready.
2. Make the `speak` call of the pairs link fail with an exception that `SpeechClient.SpeakAsync`
   does not catch. Pinned-package behaviour, checked in the package code: A2A 1.0.0-preview4
   `A2AHttpJsonClient` rethrows a `JsonException` of an HTTP 200 body that does not parse;
   `Microsoft.Agents.AI.A2A` 1.29.0-rc1 `A2AAgent.RunAsync` throws `NotSupportedException` for a
   reply with no message or task payload and `InvalidOperationException` for a context id
   mismatch. None of these is wrapped as `A2AException`.
3. The exception passes `SpeechRendering.RenderAsync` and `WithLinkAsync` unchanged and lands in
   the catch-all of `BuildAsync`: the log says "Running order failed (JsonException).", the
   outcome is `skipped`, `running_order_failed`, and no `RunningOrder` is written.
4. The same happens for the ident and the sign-off: the phrase-index lookup after a failed
   render is never reached.

The test speech server has no step that gives such a reply: `SpeechStep.Crash` becomes HTTP 500,
which is an `A2AException` and is already a result. [NEEDS CLARIFICATION: not run on the board;
the trigger is a reply outside the A2A contract, so its frequency is unknown.]

## Suspected Code Paths

- `src/LabRadio.Director.Host/Speech/SpeechClient.cs:99-111` — catches `A2AException`,
  `HttpRequestException` and an `OperationCanceledException` not from the caller's token only.
  The method summary (`:73`) says "transport faults and agent failures are results, not
  exceptions", and `SpeechCallStatus.Error` (`:26`) includes "an unreadable reply".
- `src/LabRadio.Director.Host/Speech/AudioDownloader.cs:65-76` — `Directory.CreateDirectory`, the
  RIFF check of an existing copy and its `File.Delete` are outside the guarded attempt
  (`:81-95`), so an `IOException` or `UnauthorizedAccessException` there escapes.
- `src/LabRadio.Director.Host/News/PhraseIndex.cs:47-55` — `UpdateAsync` after a successful render
  can throw an I/O exception; the rendered phrase is then lost with the programme.
- `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs:162-180` (`ContinuityAsync`) — no
  handler between the render and the phrase-index fallback.
- `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs:103,113,116,118` — ident, pairs
  link, podcast link and sign-off all go through `ContinuityAsync`.
- `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs:132-136` — the catch-all that turns
  the exception into `running_order_failed`.

Spec rules that the behaviour breaks:

- `specs/004-podcast-full-programme/spec.md:481-482` (FR-017): "A link that cannot be rendered
  and is not in the phrase index MUST be left out: its unit airs without it (a silent gap)."
  Also the edge case at `:323-324`.
- `specs/002-first-bulletin/spec.md:512-518` (FR-025): ident and sign-off "with `speak` (or from
  the phrase index)"; "A missing sign-off is left out."
- `specs/002-first-bulletin/spec.md:370-374`: speech host down, ident and sign-off come from the
  phrase index.

FR-027 (`specs/002-first-bulletin/spec.md:521-522`, catch every exception, `running_order_failed`)
is the last-resort rule for the build. It does not make a link failure a programme failure,
because FR-017 and FR-025 give a link, ident or sign-off failure its own outcome.

## Root Cause Hypothesis

`SpeechClient.SpeakAsync` turns only three exception types into results, though its contract
and `SpeechCallStatus.Error` promise a result for an unreadable reply. `RunningOrderExecutor`
relies on that contract and has no handler around a continuity render. Any other exception
therefore goes past the phrase-index fallback and the link drop rule to the catch-all of FR-027.
For the ident the result is still conservative (nothing airs without an ident). But it skips
the phrase-index fallback and gives the wrong reason (`running_order_failed`, not
`ident_unavailable`). For a link or the sign-off it skips a programme that the spec says airs.
Confidence: high (code path and package behaviour read; not reproduced by a test).

## Proposed Remediation

**Preferred**: two narrow handlers.

1. In `SpeechClient.SpeakAsync`, after the transport handler, catch any other exception while
   the caller's token is not cancelled, and return `SpeechCallStatus.Error` with the exception
   type name as `Detail`, with no retry. Calls and the budget behave as before. This makes the
   method match its own contract for every caller: news items (M1 FR-018, an item whose `speak`
   fails drops) and pairs also stop losing the whole segment to such an exception.
2. In `RunningOrderExecutor.ContinuityAsync`, catch a non-cancellation exception of the render
   (download I/O included), log the type, and continue to the phrase-index lookup. An
   `OperationCanceledException` still propagates, so the budget overrun and the run-token rules
   of FR-027 do not change. A failed `PhraseIndex.UpdateAsync` after a good render logs a
   warning and keeps the rendered entry (see Open Questions).

**Alternatives**:
- Only the `ContinuityAsync` handler. Trade-off: smaller change, but news and pairs keep
  turning such an exception into `executor_failed` for the whole segment.
- Only the `SpeechClient` handler. Trade-off: fixes the reply cases, but the director-local I/O
  of the download and the index update can still skip the programme.

**Files likely to change**:
- `src/LabRadio.Director.Host/Speech/SpeechClient.cs`
- `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs`
- `tests/LabRadio.Tests/Director/SpeechClientTests.cs`
- `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`
- `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` (a scripted step that answers HTTP 200 with a
  body that is not A2A JSON)

**Tests to add or update** (MAF naming, Arrange/Act/Assert, no real-time limit; fake
`TimeProvider`):
- `SpeakAsync_ReplyNotJson_GivesErrorAfterOneCallAsync`: `Error`, one request.
- `SpeakAsync_CancelledCallerToken_ReachesCallerWithoutRetryAsync` and
  `SpeakAsync_ServerException_IsNotRetriedAsync` stay green.
- `HandleAsync_PairsLinkSpeakThrows_WritesThePairsUnitWithoutTheLinkAsync`; the same for the
  podcast link.
- `HandleAsync_IdentSpeakThrowsWithPhrase_TakesIdentFromThePhraseIndexAsync` and
  `HandleAsync_IdentSpeakThrowsWithoutPhrase_SkipsIdentUnavailableAsync`.
- `HandleAsync_SignOffSpeakThrows_WritesTheRunningOrderWithoutItAsync`.
- `HandleAsync_BudgetOverrun_SkipsRunningOrderFailedAsync` and
  `HandleAsync_RunTokenCancelledDuringIdentDownload_ThrowsAndWritesNothingAsync` stay green.

## Risks & Considerations

- A broad handler in `SpeechClient` can hide a programming error in the director as a speech
  error. The log line with the exception type and the `Detail` keep it visible; an error-level
  log is better than a warning here.
- The handler must not catch an `OperationCanceledException` from the caller's token, or the
  run-token rule (M3 FR-002) breaks.
- No contract or record change: the as-run reasons stay as they are; only which reason a case
  gets changes.

## Open Questions

- [NEEDS CLARIFICATION: should a failed phrase-index update after a good render keep the
  rendered entry? Recommended: yes, the WAV is valid and the index is only the fallback store.]
- [NEEDS CLARIFICATION: `Detail` of the new error result: the exception type name (as the
  transport path does) or a fixed code such as `invalid_reply`. Recommended: `invalid_reply`
  for a reply that does not parse, the type name otherwise.]
