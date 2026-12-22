# Bug Fix: a failure after the run token is cancelled still becomes a branch result

- **Slug**: late-exception-after-cancel
- **Fixed**: 2026-12-22
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The preferred remediation is applied: the general handlers on the run-token path now filter on the
run token.

- `NewsExecutor`, `PairsExecutor`, `PodcastCandidateExecutor` and `RunningOrderExecutor`: the
  general handler runs only while the run token is not cancelled, so a later exception propagates
  and no result or outcome is emitted. The budget handlers are unchanged.
- `SpeechClient.SpeakAsync`: the transport handler neither retries nor returns `Unavailable` when
  the caller's token is cancelled. The catch-all after it already had the same filter.
- `RunningOrderExecutor.TryRenderAsync`: a render fault no longer counts as "not rendered" once
  the token is cancelled, so the phrase index is not tried and no `ident_unavailable` outcome
  comes from a cancelled run.

Decided 2026-12-22 on the two open questions of the assessment:

1. Fix now, not deferred.
2. A late non-cancellation exception propagates as is (the house pattern of `SelectExecutor`); it
   is not wrapped as an `OperationCanceledException`.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs` | modified | filter on the general handler; the rethrow handler before it became dead and is removed |
| `src/LabRadio.Director.Host/Workflow/PairsExecutor.cs` | modified | filter on the general handler |
| `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs` | modified | filter on the general handler |
| `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` | modified | filter on the general handler (dead rethrow handler removed) and in `TryRenderAsync`; class summary |
| `src/LabRadio.Director.Host/Speech/SpeechClient.cs` | modified | transport handler filtered on the caller's token; return summary |
| `tests/LabRadio.Tests/Director/SpeechClientTests.cs` | modified | one test and a test `HttpClient` |
| `tests/LabRadio.Tests/Workflow/{News,Pairs,PodcastCandidate}ExecutorTests.cs` | modified | one test each |
| `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` | modified | two tests and a test handler |

## Diff Highlights (optional)

```csharp
catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
```

```csharp
catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
```

## Tests Added or Updated

- `HandleAsync_RunTokenCancelledThenOtherFailure_ThrowsWithoutResultAsync` in the news, pairs,
  podcast candidate and running-order executor tests: a state read throws `IOException` with the
  run token already cancelled; the call throws it and no result is logged or yielded. News has no
  stored bulletin.
- `RunningOrderExecutorTests.HandleAsync_RunTokenCancelledThenRenderFails_ThrowsWithoutResultAsync`:
  the ident render throws `IOException` after the run token is cancelled; no outcome, no running
  order.
- `SpeechClientTests.SpeakAsync_TransportFaultAfterCallerCancelled_ReachesCallerWithoutRetryAsync`:
  an `HttpRequestException` with the caller's token cancelled reaches the caller after exactly
  one request.
- Unchanged and green: the `RunTokenCancelledDuring…` tests and the `executor_failed` and
  `running_order_failed` tests with an uncancelled token.

## Local Verification

- Red run logged before the production change: 6 of 6 new tests failed on assertions. The first
  form of the client test used a message handler and failed only on the exception type (see
  Deviations); its final form was run again against the old transport filter and failed 1 of 1
  with no exception thrown.
- Green run after the fix: 30 of 30 passed (the 6 new tests and the cancellation, budget and
  failure tests around them).
- `scripts/verify.sh` (Release build with format verify and warnings as errors, `dotnet test`,
  `reuse lint`): all steps passed; tests 2461 total, 2455 passed, 0 failed, 6 skipped.

## Deviations from Assessment

- The client case is narrower than the assessment says. Once its token is cancelled, the send of
  `HttpClient` reports a handler's `HttpRequestException` as `TaskCanceledException`, which the
  old code already let through without a retry. The test therefore replaces the client's send to
  deliver the `HttpRequestException` itself; the filter covers a fault that is not converted.
- `TryRenderAsync` (added by the previous speech fix, after the assessment) had the same shape and
  got the same filter, with one added test.
- The rethrow handlers for a run-token cancellation in `NewsExecutor` and `RunningOrderExecutor`
  are removed: with the filter they changed nothing, except that in the running order a run token
  and a budget cancelled together used to yield `running_order_failed`. That case now propagates,
  as a cancelled run must.

## Follow-ups

Other places of a similar shape, not changed:

- `SpeechClient`, the `A2AException` handler: returns an error result whether or not the caller's
  token is cancelled. Typed handler, not named by the assessment.
- `WriterAgent`, the `HttpRequestException` and `ClientResultException` handlers: the last attempt
  can return a failed reply under a cancelled run token. Typed handlers.
- `RunningOrderExecutor`, the phrase-index update after a good render: logs a warning and keeps
  the entry, also under a cancelled token. It emits no outcome; the next awaited call observes the
  token.
- `PreparationRunner` (development run) and `PreparationScheduler`: outermost handlers of
  background loops that only log. They emit no result and must contain every failure.
