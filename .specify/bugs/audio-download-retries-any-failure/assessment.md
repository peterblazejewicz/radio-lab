# Bug Assessment: an audio download is tried again after any failure

- **Slug**: audio-download-retries-any-failure
- **Created**: 2026-12-26
- **Source**: pasted text (finding of the M7 work, M7 exit record section 5)
- **Verdict**: valid
- **Severity**: low

## Report (verbatim or summarized)

> An audio download is tried again after any failure; lab-radio §5.2 and FR-018 of `specs/002-first-bulletin/spec.md` name
> only transport errors and timeouts. Built in M0.

## Symptom

When the speech host answers an audio request with an error status, or with a file that is not a valid WAV, the director asks
a second time. Expected by lab-radio §5.2 and FR-018 of M1: one retry, on a transport error or a timeout only (constitution II asks
retries to follow §5.2).

## Reproduction

The present tests show it: `AudioDownloaderTests.Download_StatusOtherThan200_RetriesOnceThenFailsAsync` (500 and 404) and
`Download_WrongRiffSize_DeletesRetriesOnceThenFailsAsync` expect 2 requests; `Download_Redirect_SendsNothingToOtherAddressAsync` counts 2 refused redirects.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Speech/AudioDownloader.cs`, `DownloadAsync`: the loop runs again both when `TryFetchAsync` returns
  false (status, declared length, size or WAV check) and after a caught exception.
- The same `catch` takes an error of the local disk, which is no transport error either. While the body is copied to the file,
  a disk error arrives as `HttpRequestException` around an `IOException`, as a broken connection does (run on .NET 10): the
  type alone does not tell them apart.

## Root Cause Hypothesis

M0 wrote the loop to an edge case of its own specification ("cut short or its size does not match: ... one retry"). The rule of
lab-radio §5.2 is narrower, and the code was not aligned with it. Confidence: high (code and tests).

## Impact

Today: at most one extra request of the loop on loopback for each failed download, inside the branch budget; never a second
`speak`, never a wrong file on air. The file is stored by its content hash, so a bad file seldom changes on the second
request; a passing error status can.

After a strict fix, one refused reply costs more than an item: a news item drops; the date line or the attribution ends the whole
fresh bulletin (`continuity_failed`, then the last good bulletin); one English sentence makes all pairs of the programme
Japanese only; an ident without a stored copy skips the programme (`ident_unavailable`); a link or the sign-off is left
out.

## Proposed Remediation

**A, fix the code**: follow lab-radio §5.2. A reply that arrived in full and is refused (status, declared length, size, WAV
check) ends the download after one request, and so does an error of the local disk. A connection that fails or breaks,
a body that is cut short and a timeout get the one retry. To tell the two apart, the body is read to memory first and the file
is written after it.

**B, change the documents**: lab-radio §5.2 and FR-018 of M1 say "one retry after any failure". No code change; the edge case
of M0 and the counted case of M1 (SC-019, "a failed download is retried once") already say so. The rule for downloads then
differs from the one for `speak`, which has no retry after an error status.

**C, carry the bug**: the documents and the code keep disagreeing.

**Files likely to change** (A): `src/LabRadio.Director.Host/Speech/AudioDownloader.cs`; `tests/LabRadio.Tests/Director/AudioDownloaderTests.cs`,
`tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs`, `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`.
(B): `docs/ideas/lab-radio.md`, `specs/002-first-bulletin/spec.md`.

**Tests to add or update** (A):
- one request: status 500, 404 and a redirect, a declared length below the header, a wrong RIFF size, a local disk error (new);
- two requests: refused connection (no count today), a body cut short, a stalled body;
- `Download_BadFirstDownloadThenGoodOne_GivesFileAsync`, `HandleAsync_ItemDownloadFailsOnce_RetriesTheDownloadWithoutASecondSpeakAsync`,
  `HandleAsync_ItemSpeakOrDownloadFails_DropsTheItemAsync` and `HandleAsync_SecondDownloadFailsAfterRetry_IsFallbackEnglishFailedAsync` script
  an error status or a bad file: they need a body cut short instead.

## Risks & Considerations

- A: a passing error status of the speech host loses what the section "Impact" lists, where today it has a second chance.
- A: the edge case of M0 (a size that does not match gets one retry) and SC-019 of M1 stay wider than the code; expectations
  of tests of M0 to M2 change, and the M8 plan must list them.
- B: the higher document changes to match the code; the reason must be in its changelog.

## Open Questions

None.
