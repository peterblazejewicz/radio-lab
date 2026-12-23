# Bug Fix: speech exception outside the typed failures skips the whole programme

- **Slug**: speech-exception-fails-order
- **Fixed**: 2026-12-22
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The preferred remediation is applied: two narrow handlers.

- `SpeechClient.SpeakAsync` now turns any other exception into `SpeechCallStatus.Error`, with no
  retry, while the caller's token is not cancelled. A reply that does not parse or is not a
  valid A2A reply (`JsonException`, `NotSupportedException`, `InvalidOperationException`) gets
  `Detail` `invalid_reply`; any other exception gets its type name. The failure is logged at
  error level with the exception type only. A cancellation of the caller's token still
  propagates.
- `RunningOrderExecutor.ContinuityAsync` now treats a non-cancellation exception of the render
  and its download (director-local I/O included) as "not rendered" and goes on to the
  phrase-index lookup: a link is left out when it is not in the index, the ident comes from the
  index or gives `ident_unavailable`, and the sign-off comes from the index or is left out. A
  failed phrase-index update after a good render logs a warning and keeps the rendered entry.
  An `OperationCanceledException` still propagates, so the budget overrun and the run-token
  behaviour do not change.

Decided 2026-12-22 on the two open questions of the assessment:

1. A failed phrase-index update after a good render keeps the rendered entry (warning, the entry
   airs).
2. `Detail` of the new error result: the fixed code `invalid_reply` for a reply that does not
   parse or is not a valid A2A reply; the exception type name for any other exception. The
   existing `InvalidReplyDetail` constant is reused.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Speech/SpeechClient.cs` | modified | catch-all after the transport handler, filtered on the caller's token; `invalid_reply` or type name; error log |
| `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` | modified | `TryRenderAsync` around the render; guarded `PhraseIndex.UpdateAsync` |
| `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` | modified | step `SpeechStep.NotJson`: HTTP 200 with a body that is not JSON |
| `tests/LabRadio.Tests/Director/SpeechClientTests.cs` | modified | one test added |
| `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` | modified | seven tests added |
| `tests/LabRadio.Tests/Programme/BranchFaultTests.cs` | modified | one test renamed, expected reason `english_failed` (see Deviations) |
| `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs` | modified | expected reason `english_failed` (see Deviations) |

## Diff Highlights (optional)

```csharp
catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
{
    string detail = ex is JsonException or NotSupportedException or InvalidOperationException ? InvalidReplyDetail : ex.GetType().Name;
    this._logger.LogError("Speech call failed ({Failure}); counted as a failed speak.", ex.GetType().Name);
    return new SpeechCallResult(SpeechCallStatus.Error, Detail: detail);
}
```

```csharp
catch (Exception ex) when (ex is not OperationCanceledException)
{
    logger.LogWarning("Rendering of \"{Text}\" failed ({Failure}); the phrase index is tried.", text, ex.GetType().Name);
    return null;
}
```

## Tests Added or Updated

- `SpeechClientTests.SpeakAsync_ReplyNotJson_GivesErrorAfterOneCallAsync`: status `Error`,
  `Detail` `invalid_reply`, exactly one request.
- `RunningOrderExecutorTests.HandleAsync_PairsLinkSpeakThrows_WritesThePairsUnitWithoutTheLinkAsync`
- `RunningOrderExecutorTests.HandleAsync_PodcastLinkSpeakThrows_WritesThePodcastUnitWithoutTheLinkAsync`
- `RunningOrderExecutorTests.HandleAsync_IdentSpeakThrowsWithPhrase_TakesIdentFromThePhraseIndexAsync`
- `RunningOrderExecutorTests.HandleAsync_IdentSpeakThrowsWithoutPhrase_SkipsIdentUnavailableAsync`
- `RunningOrderExecutorTests.HandleAsync_SignOffSpeakThrows_WritesTheRunningOrderWithoutItAsync`
- `RunningOrderExecutorTests.HandleAsync_IdentDownloadThrowsWithPhrase_TakesIdentFromThePhraseIndexAsync`:
  the local copy of the rendered ident is held open without sharing, so the download throws an
  `IOException` outside its guarded attempt; the ident comes from the phrase index.
- `RunningOrderExecutorTests.HandleAsync_PhraseIndexUpdateFails_KeepsTheRenderedEntriesAsync`:
  the phrase-index path is a folder, so the update throws; the rendered ident and sign-off stay
  in the running order.
- `BranchFaultTests.Run_PairsSpeechThrows_PairsEnglishFailedAndTheBarrierReleasesAsync`: renamed
  from `..._PairsExecutorFailedAndTheBarrierReleasesAsync`; an `InvalidOperationException` in the
  speech client's HTTP pipeline now gives pairs `fallback`, `english_failed`.
- `PairsFailureCaseTests.RunAsync_ExceptionOnFirstEnglishSpeak_EndsWithOnePairsResultAndARunningOrderAsync`:
  the expected pairs line is now `Pairs segment Fallback (EnglishFailed).`
- Unchanged and green: `SpeakAsync_CancelledCallerToken_ReachesCallerWithoutRetryAsync`,
  `SpeakAsync_ServerException_IsNotRetriedAsync`, `HandleAsync_BudgetOverrun_SkipsRunningOrderFailedAsync`,
  `HandleAsync_RunTokenCancelledDuringIdentDownload_ThrowsAndWritesNothingAsync`.

## Local Verification

- Red run logged before the fix (fake step added first, production code unchanged): 8 of 8 new
  tests failed on assertions. The client test failed on the `JsonException` that reached the
  caller; the executor tests failed on `running_order_failed`, logged as `JsonException`
  (unreadable reply), `IOException` (download) and `UnauthorizedAccessException` (index update).
- Green run after the fix: 12 of 12 passed (the 8 new tests and the 4 cancellation and budget
  tests above).
- `scripts/verify.sh` (Release build with format verify and warnings as errors, `dotnet test`,
  `reuse lint`): all steps passed after the two programme-level tests were updated (see
  Deviations); tests 2455 total, 2449 passed, 0 failed, 6 skipped. The first gate run, before
  that update, failed on those two tests only.

## Deviations from Assessment

- Two programme-level tests outside the assessment's file list were changed. Both put an
  `InvalidOperationException` in the speech client's HTTP pipeline and expected pairs
  `executor_failed`; the first gate run failed on them. The `SpeechClient` handler now turns that
  exception into a failed speak, so the pairs segment gives `english_failed`. The assessment
  names this effect ("pairs also stop losing the whole segment"). The pairs executor's own
  catch-all keeps its coverage in `PairsExecutorTests` (failure before and after the choice) and
  in `BranchFaultTests.Run_PairsInternalCancellation_PairsExecutorFailedAndTheBarrierReleasesAsync`.
- One test added beyond the assessment list:
  `HandleAsync_IdentDownloadThrowsWithPhrase_TakesIdentFromThePhraseIndexAsync`. With the
  `SpeechClient` handler in place, an unreadable reply no longer throws, so the "speak throws"
  executor tests no longer reach the `ContinuityAsync` handler; this test covers that handler
  through a director-local I/O fault of the download.
- The phrase-index update test is named
  `HandleAsync_PhraseIndexUpdateFails_KeepsTheRenderedEntriesAsync` (not in the assessment list;
  added for the decision on the first open question).

## Follow-ups

- Out of scope, tracked in `late-exception-after-cancel`: the `SpeechClient` retry of an
  `HttpRequestException` while the caller's token is cancelled, and run-token filters on the
  branch executors' handlers. Not changed here.
- `InvalidOperationException` as `invalid_reply` also covers its subclasses (for example
  `ObjectDisposedException`); the error-level log keeps the exact type visible.
