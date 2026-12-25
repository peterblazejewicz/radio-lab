# Bug Assessment: the restart gap grows with each earlier programme

- **Slug**: slow-restart-with-long-history
- **Created**: 2026-12-25
- **Source**: pasted text (finding of the M5 branch review, 2026-12-25)
- **Verdict**: valid
- **Severity**: medium
- **Decided 2026-12-25**: not fixed in M5; carried to the next milestone

## Report (verbatim or summarized)

> After a crash on air, playout re-reads the whole as-run log once per earlier programme before it
> reaches the one that was cut. The silent gap grows with programmes times log lines, and M5 adds a
> `started` line for each entry.

## Symptom

A programme that a crash cut goes on only after playout has handled every earlier running order, each
with one read of the whole as-run log. Expected: the gap after a restart does not grow noticeably with
the number of days that the station has aired.

## Reproduction

With the real playout service, stores and mute control, a fake clock and a scripted player (temporary
test, not committed): a state root with earlier programmes that ended, 22 entries each, and today's
programme; time from the start of the service to the first player call. Internal lab measurement,
workstation, three runs each:

| Earlier programmes | Records per entry | Log lines | Start to first player call | One read of the log |
|---|---|---|---|---|
| 0 | 2 | 0 | 0.02 s | 0 ms |
| 30 | 2 | 1,320 | 0.2 s | 5–6 ms |
| 90 | 2 | 3,960 | 1.6 s | 16–19 ms |
| 180 | 2 | 7,920 | 9.9–11.4 s | 51–73 ms |
| 365 | 2 | 16,060 | 26.0–26.5 s | 70–76 ms |
| 365 | 1 (as before M5) | 8,030 | 12.5–21.4 s | 32–54 ms |

The director board was not measured with this test. It parses JSON about three times slower than the
workstation (Internal lab measurement, another JSON library), so the estimate is 5 s after 90
programmes and more than a minute after 365.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`, `StartAsync`: adopts every running order
  without a programme-level record, so each programme that aired normally. Nothing deletes running
  orders.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`, `ExecuteAsync`: handles them one by one in
  ordinal order, so today's programme comes last of the scheduled ones.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`, `AirAsync`: calls `AsRunReader.RecordsOf`
  before the ended rule.
- `src/LabRadio.Director.Host/Playout/AsRunReader.cs`, `RecordsOf`: parses the whole file and keeps the
  lines of one programme.

Every other reader of the log reads it once per action, not once per programme.

## Root Cause Hypothesis

The start-up scan costs programmes times log lines, and both grow by one programme each day. The loop was
built in M1; M5 writes two records per entry instead of one, which about doubles the cost. The
programme gate stays held for the whole scan, so an interrupted preparation waits for it too.
Confidence: high (measurement and code).

## Proposed Remediation

**Preferred**: `ExecuteAsync` reads the log once before it handles the adopted programmes, groups the
records by programme id, and gives each adopted programme its own records. `AirAsync` takes the records
as an argument; a programme from the channel gets them from `RecordsOf` as now. The second read in
`AirAsync`, after the records of cut content are written, stays: only a programme that had not ended
reaches it. The work stays in the background, so the start of the host does not wait.

**Alternatives**:
- The same single read in `StartAsync`, which already reads the log for the programme-level records: no
  extra read, but the records are held from the start of the host until the scan ends. The choice between
  the two is made with the fix.
- Air the newest programme first: the order of the records changes, and the preparation still waits.
- Keep a list of ended programmes in a file: a second source of the same fact, which the plan rejects.
- Delete old running orders: a retention rule, which the specification does not have.

**Files likely to change**:
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`
- `tests/LabRadio.Tests/Playout/` (one test of the start-up scan) and `tests/LabRadio.Tests/Support/PlayoutRig.cs`

**Tests to add or update**:
- The number of reads of the as-run log from the start to the first player call is the same with one and
  with several earlier programmes that ended. The reader logs one line per read of a log with a damaged
  line, so a count of these lines measures the reads, without a time limit.
- Records of several programmes with interleaved ids, a log written before M5, and two unfinished
  programmes in a row give the same records as now.
- The existing restart, mute and hard-out tests stay unchanged and pass.

## Risks & Considerations

- The records are read once and used later. Playout handles one programme at a time, and no preparation
  runs while the programme gate is held, so no other writer changes the records of an adopted programme
  in between. The records are dropped when the scan ends.
- Three reads stay fresh: the one after the records of cut content, the check before a programme-level
  record, and the one of a programme that comes from the channel.
- A failed read of the log must still release the gate.
- One read of each earlier running order stays, because the ended rule needs it.
- `AirAsync` is called by tests; the changed signature touches them.

## Open Questions

- Where the single read of the log is made, in `ExecuteAsync` or in `StartAsync`: decided with the fix.
