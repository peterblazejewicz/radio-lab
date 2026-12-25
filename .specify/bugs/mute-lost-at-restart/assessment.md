# Bug Assessment: mute is lost at a restart when an earlier programme has aired

- **Slug**: mute-lost-at-restart
- **Created**: 2026-12-24
- **Source**: pasted text (finding of the M5 convergence check, 2026-12-24)
- **Verdict**: valid
- **Severity**: medium

## Report (verbatim or summarized)

> Playout adopts every running order without a programme-level record at start-up, so also each
> programme that aired normally on an earlier day. It names each one as the holder of the programme
> gate before it applies the ended rule. Mute control ends mute for any other holder. So mute is lost
> at each restart once one earlier programme has aired.

## Symptom

A programme is muted and the director restarts while it is on air. The programme goes on, but mute is
off: the mute file is deleted and the sink is unmuted before the next entry. Expected: mute stays on
until `unmute` or the end of its programme (M4 FR-011, FR-014).

## Reproduction

On the finished build, with the real playout, gate and mute control, a fake clock and a scripted
player (temporary script, not committed):

1. The state root holds the running order and the as-run records of an earlier programme that ended.
2. Today's programme has a running order, entries up to a cut entry 4, and a mute file that names it.
3. Start playout.

| State root | Mute at the first play | Mute file | Sink commands |
|---|---|---|---|
| today's programme only | on | present | mute, mute, mute |
| one earlier ended programme beside it | off | deleted | mute, unmute |

## Suspected Code Paths

- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`, `StartAsync`: adopts each running order
  whose programme has no programme-level record. A programme that aired whole has none, and no code
  deletes running orders.
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`, `AirAsync`: calls `ProgrammeGate.Hold` as its
  first step; the ended rule (`AsRunReader.HasEnded`) comes later and returns.
- `src/LabRadio.Director.Host/Playout/MuteControl.cs`, `AfterGateChangeAsync`: another holder ends mute
  at once. Its rule is right: the holder is meant to be the programme in progress.
- `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`: each test has one programme in its state root, so
  none shows the fault.

## Root Cause Hypothesis

A programme that has ended is named as the programme in progress for a moment. The programme in
progress is by M4 FR-011 the one from the start of its preparation to its end, so playout must not name
an ended one. Confidence: high (reproduction and code). The lines are the same in M4.

## Proposed Remediation

**Preferred**: `AirAsync` reads the running order and the records first and returns for a programme that
had ended before this call, without `Hold`. The same for a running order that cannot be read whose
programme already has a record: nothing airs and nothing is written. In every other case it calls
`Hold` before it writes a record, so the release that follows still sends its notice and a mute that
belongs to the adopted programme ends with it, also when the `interrupted` record or the skip records of
this call end the programme.

**Alternatives**:
- The scan in `StartAsync` leaves ended programmes out: the start of the host then waits for one read of
  the running order and the as-run log per earlier programme, more each day.
- Mute control tests whether the new holder has ended before it ends mute: the gate still names a wrong
  programme, which `status` and the page read too.

**Files likely to change**:
- `src/LabRadio.Director.Host/Playout/PlayoutService.cs`
- `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`

**Tests to add or update**:
- A restart on air with mute on and an earlier programme that ended: mute stays on, the mute file stays,
  no unmute command runs, and the rest of the programme is recorded `muted` or as M4 records it.
- The same with an earlier running order that cannot be read and has records.
- A mute that belongs to an adopted programme ends when this start ends it: by an `interrupted` record of
  its last entry, by skip records after its hard out, and by `running_order_unreadable`.

## Risks & Considerations

- A `Hold` that is dropped in a case that ends the programme leaves its own mute on: the third test group
  covers each such case.
- The programme is not the holder while its running order is read; `status` shows it as waiting to air
  from the stored files in that time.
- One log read less per ended programme at start-up.

## Open Questions

- None.
