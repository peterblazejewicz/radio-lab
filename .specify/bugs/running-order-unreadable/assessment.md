# Bug Assessment: unreadable running-order file leaves no as-run record

- **Slug**: running-order-unreadable
- **Created**: 2026-12-17
- **Source**: pasted text (decision of 2026-12-17; first raised as a note of the M1 implement review)
- **Verdict**: valid
- **Severity**: medium

## Report (verbatim or summarized)

> When playout cannot read `running-orders/<programme_id>.json` (missing, does not parse, or a
> missing required field), `PlayoutService.AirAsync` only logs and returns. No as-run record says
> why the programme did not air, and no reason in the closed list of FR-048 fits. The spec
> (FR-028, FR-041, FR-048) and `contracts/state-root.md` say nothing on this case.
> Decided 2026-12-17: playout writes a programme-level skip record with a new reason (for example
> `running_order_unreadable`), fixed before M2 starts. Expected: one programme-level `skipped`
> record with the new reason, the programme becomes terminal, nothing airs; the reason is added
> to the closed reason list in the spec, the contracts and the shared contracts project.

## Symptom

A running order that playout cannot read gives a silent programme with no as-run record, so the
as-run log cannot tell a silent day from a day that was never prepared. Expected: one
programme-level `skipped` record with a new reason, which makes the programme terminal.

## Reproduction

Two paths, both checked against the code at `e0cbd89`:

1. **File does not parse, or a required field is missing** (covered today by
   `PlayoutServiceTests.StartAsync_IncompleteRunningOrder_AirsNothingAndFreesTheGateAsync`):
   1. Write a running order, then remove `start_at` from the JSON file.
   2. Start playout; the start-up scan adopts the programme (it has no programme-level record).
   3. `AtomicFile.ReadJsonAsync` throws `JsonException`; `AirContainedAsync` logs
      "Playout of programme … failed." The test asserts `Assert.Empty(rig.Records())`.
   4. The programme is not terminal, so every later start-up adopts it again and logs the same
      error.
2. **File missing**: `ReadJsonAsync` returns null; `AirAsync` logs "No running order for the
   programme; nothing airs." and returns. Reachable only if the file disappears between
   `PreparationRunner` enqueueing the programme (after the atomic write) and playout reading it;
   the start-up scan lists only files that exist.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Playout/PlayoutService.cs:95-100` — the null branch returns with a
  warning and no record.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs:193-203` (`AirContainedAsync`) — the
  `JsonException` from the read lands in the general catch: an error log, no record.
- `src/LabRadio.Director.Host/Storage/AtomicFile.cs:53-70` — null for a missing file;
  `JsonException` for a parse failure and, through `StateJson.EnsureComplete`
  (`StateJson.cs:66,108`), for a missing required field.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs:136-151` (`StartAsync`) — adopts every
  running-order file without a programme-level record; this repeats the failure on each start.
- `src/LabRadio.Contracts/AsRunEntry.cs:51-` (`AsRunReason`) — the closed list has no fitting
  value.

## Root Cause Hypothesis

The specification defines what "unreadable" means for state files (FR-041) and lists every
programme-level skip reason (FR-048), but gives no outcome for an unreadable running order at
air time; the code follows the documents and only logs. Confidence: high.

## Proposed Remediation

**Preferred**: add `AsRunReason.RunningOrderUnreadable` (`running_order_unreadable`) to the
shared contracts enum. In `PlayoutService.AirAsync`, read the running order inside a narrow
handler: a null result or a `JsonException` records a programme-level skip through
`AsRunLog.RecordProgrammeSkipAsync(programmeId, <scheduled_at>, RunningOrderUnreadable, …)`,
logs a warning with the programme id, and returns. `RecordProgrammeSkipAsync` already writes
nothing when the programme has a record, so a programme that was partly aired does not get a
second programme-level record. Other exceptions (I/O errors, cancellation) keep today's path,
so a transient read error does not end the programme for good. The record makes the programme
terminal, so the start-up scan no longer adopts it again.

**Alternatives**:
- Rename the bad file to `<id>.json.bad-<time>` as the item store does (FR-041), with or without
  the record. Trade-off: one more file operation and a second rule to test; the record alone
  already stops the re-adoption.
- Reuse `running_order_failed`. Trade-off: no new enum value, but that reason means "could not be
  written" during preparation, so the as-run log would mix two causes.

**Files likely to change**:
- `src/LabRadio.Contracts/AsRunEntry.cs` (enum value and its summary)
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`
- `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` (the incomplete-order test now expects
  the record; a new test for a file that does not parse and for the null path through `AirAsync`;
  a test that a second start-up adopts nothing)
- `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs` (the wire-name row
  `running_order_unreadable`)
- `specs/002-first-bulletin/spec.md` (FR-048 closed list; the playout rule that gives the outcome)
- `specs/002-first-bulletin/data-model.md` (closed reason list; lifecycle transition
  "running order written → skipped")
- `specs/002-first-bulletin/contracts/state-root.md` (the running-order file: what unreadable
  means at air time)

**Tests to add or update**:
- Start-up scan, running order without `start_at`: one programme-level `skipped` record with
  `running_order_unreadable`, nothing plays, the gate is free (updates the existing test).
- Start-up scan, file that is not JSON: same record.
- `AirAsync` with no running-order file: same record.
- After the record, a second `StartAsync` adopts nothing and writes no second record.
- Contract test: the enum value serializes as `"running_order_unreadable"`.

## Risks & Considerations

- **`scheduled_at` is unknown.** The data model says a record's `scheduled_at` is the programme's
  `start_at`, which is inside the file that cannot be read. See Open Questions.
- **M2 changes the running order.** M2 adds pair entries; a running order written by the M1 build
  and adopted by an M2 build must still read, or it now ends as `running_order_unreadable`. That
  is visible, which is the point of this fix, but the M2 plan has to keep old files readable or
  accept the skip.
- **A transient I/O error is not counted as unreadable** in the preferred fix; if it were, one
  read error would end a programme for good.
- **Compatibility:** a new enum value in the shared contracts is additive. Older readers of the
  as-run log do not exist outside the director host.
- **Observability:** the warning log stays; the as-run record is the new durable evidence.

## Open Questions

- [NEEDS CLARIFICATION: `scheduled_at` of the record. Recommended: the time playout tried to read
  the file (as `at`), stated in the data model as the value when `start_at` is unknown.
  Alternative: the slot time of the programme's day from the programme clock, which needs a new
  dependency in playout and does not apply to development ids.]
- [NEEDS CLARIFICATION: should the bad file also be renamed `.bad-<time>` like the item store?
  Recommended: no; the terminal record is enough.]
