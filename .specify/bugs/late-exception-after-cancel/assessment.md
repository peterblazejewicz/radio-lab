# Bug Assessment: a failure after the run token is cancelled still becomes a branch result

- **Slug**: late-exception-after-cancel
- **Created**: 2026-12-22
- **Source**: pasted text (internal convergence check of the M3 feature, 2026-12-22)
- **Verdict**: valid (against the letter of M3 FR-002 and SC-002; no effect on records or air)
- **Severity**: low

## Report (verbatim or summarized)

> A non-cancellation exception raised after the run token is cancelled still becomes a branch
> result. The branch executors (news, pairs, podcast candidate) always emit one `SegmentResult`;
> the preparation run token is cancelled at the backstop or on shutdown. When the work then
> throws, for example an `HttpRequestException` or `IOException` caused by the cancelled
> socket, the general handler makes a failed or omitted result of it.

## Symptom

With the run token cancelled, an exception that is not an `OperationCanceledException` reaches
the general handler of a branch executor and is returned as `executor_failed`, with an error
log and a result line. Expected (M3 FR-002): when the run's own token is cancelled, the branch
emits no result.

## Reproduction

Checked against the code at `df103c4`, without the board:

1. Create `PairsExecutor` (or `PodcastCandidateExecutor`) as the existing tests do, with a
   `FakeWorkflowContext` whose `ReadFailure` is `new IOException()`.
2. Call `HandleAsync` with a run token that is already cancelled.
3. The read throws `IOException`; `catch (Exception ex)` returns `omitted`, `executor_failed`,
   logs "Pairs executor failed (IOException)." and the result line. The OCE handler is skipped
   because the exception is not an `OperationCanceledException`.
4. `NewsExecutor` does the same when no last good bulletin is stored: `FallbackAsync` gets the
   cancelled token, but `AtomicFile.ReadJsonAsync` returns null for a missing file before it
   reads the token, so an `omitted` result comes back. With a stored bulletin the read observes
   the token and the executor throws, as intended.

How often this happens in a real run is unknown. The fetch sender, the audio downloader and the
speech client rethrow while the caller's token is cancelled, and `HttpClient` usually reports a
cancelled token as `TaskCanceledException`. The window is work that throws a non-cancellation
exception and does not observe the token itself. [NEEDS CLARIFICATION: no run log shows it.]

## Suspected Code Paths

- `src/LabRadio.Director.Host/Workflow/PairsExecutor.cs:89-93` — general handler without a run
  token filter.
- `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs:75-79` — the same.
- `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs:93-97` — the same; the fallback then runs
  with the cancelled token (`:101-103`).
- `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs:132-136` — sibling: the same
  shape turns a late failure into a yielded `running_order_failed` outcome.
- `src/LabRadio.Director.Host/Speech/SpeechClient.cs:103-111` — sibling: an
  `HttpRequestException` is retried, or on the second attempt returned as `Unavailable`,
  whether or not the caller's token is cancelled.
- The in-house pattern already exists: `SelectExecutor.cs:126` and `NewsExecutor.cs:259` use
  `catch (Exception ex) when (!cancellationToken.IsCancellationRequested)`, and
  `src/LabRadio.Shared/Fetch/EtiquetteSender.cs:118` and `AudioDownloader.cs:91` filter the same
  way.

Spec rules:

- `specs/004-podcast-full-programme/spec.md:359-364` (FR-002): "when the run's own token is
  cancelled it MUST NOT emit a result and the run ends with no `RunningOrder` (M1 rule)."
- `specs/004-podcast-full-programme/spec.md:304-305`: "branches do not turn that cancellation
  into a result (FR-002)."
- `specs/004-podcast-full-programme/spec.md:595-599` (SC-002): "1 of 1 run whose own token is
  cancelled stops with no `RunningOrder` and no branch result."
- `specs/002-first-bulletin/spec.md:499-502` (M1 FR-022) and `.specify/memory/constitution.md:57-59`
  limit the catch-all to exceptions not caused by the run's token.

## Root Cause Hypothesis

The general handlers filter `OperationCanceledException` by token, but not other exception
types. So an exception raised while the run token is cancelled is taken as a branch failure,
not as the run's cancellation. Confidence: high for the code path; the real-run trigger is rare.

**Observable effect: none on records, files or air.** `PreparationRunner.RunAsync` stops
watching the run when its end token cancels (`src/LabRadio.Director.Host/Programme/PreparationRunner.cs:217,232`).
A host stop records nothing (`:238`). A backstop records `preparation_timeout` unless a
`RunningOrder` was written (`:240-244`), and a late `omitted` result cannot write one. The last
good bulletin is written only on the ready path (`NewsExecutor.cs:235-263`), which is not reached.
The podcast part file is deleted in `finally` on both paths (`src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs:139-145`).
What differs: an error-level log and a "segment Omitted (ExecutorFailed)" line during a shutdown
or timeout, and a span that ends as a failure, not as a cancellation. The cause of the stop is
then harder to read in the logs.

## Proposed Remediation

**Preferred**: add `when (!cancellationToken.IsCancellationRequested)` to the general handler of
`PairsExecutor`, `PodcastCandidateExecutor` and `NewsExecutor` (the house pattern of
`SelectExecutor`). A late exception then propagates and the run ends as cancelled. The budget
handlers stay as they are. Apply the same filter to `RunningOrderExecutor`'s catch-all, and in
`SpeechClient` make the transport handler skip the retry and the `Unavailable` result when the
caller's token is cancelled. This fixes the pattern, not one instance.

**Alternatives**:
- In each executor, rethrow a late exception as
  `new OperationCanceledException(message, ex, cancellationToken)`, so the workflow sees a
  cancellation and not a failure. Trade-off: one more handler per executor; the observable
  outcome is the same.
- Record it as not a bug. Trade-off: SC-002 then needs a note that "no branch result" holds only
  for cancellation-type exceptions.

**Files likely to change**:
- `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs`
- `src/LabRadio.Director.Host/Workflow/PairsExecutor.cs`
- `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs`
- `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs`
- `src/LabRadio.Director.Host/Speech/SpeechClient.cs`
- `tests/LabRadio.Tests/Workflow/{News,Pairs,PodcastCandidate,RunningOrder}ExecutorTests.cs`
- `tests/LabRadio.Tests/Director/SpeechClientTests.cs`

**Tests to add or update** (MAF naming, Arrange/Act/Assert, a token cancelled before the call,
no real-time limit):
- Per branch executor, `HandleAsync_RunTokenCancelledThenOtherFailure_ThrowsWithoutResultAsync`:
  `ReadFailure = new IOException()`, run token cancelled; the call throws, and no result line is
  logged. For news, no last good bulletin is stored.
- `RunningOrderExecutor`: the same case throws and writes no `RunningOrder`.
- `SpeechClient`: an `HttpRequestException` with the caller's token cancelled reaches the caller
  after one request, with no retry.
- The existing `HandleAsync_RunTokenCancelledDuring…_ThrowsAsync` tests and the `executor_failed`
  tests with an uncancelled token stay green.

## Risks & Considerations

- After the change a late exception propagates as its own type (for example `IOException`);
  the workflow can report it as an executor failure event. The runner has stopped watching by
  then, so it changes no outcome, but the log shows an executor failure during a stop (see the
  alternative).
- The filter must not hide a real failure that comes before the cancellation; it reads the token
  when the handler runs, which is the same rule as the existing OCE handlers.

## Open Questions

- [NEEDS CLARIFICATION: let the late exception propagate as is (preferred, house pattern) or
  wrap it as an `OperationCanceledException`?]
- [NEEDS CLARIFICATION: fix now or record it for M4, given no observable effect on records or
  air?]
