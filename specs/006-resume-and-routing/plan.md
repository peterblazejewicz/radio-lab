# Implementation Plan: M5 Resume and routing

**Branch**: `feature/m5` | **Date**: 2026-12-24 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/006-resume-and-routing/spec.md`

## Summary

After a crash or a restart the director continues the day's programme. Playout writes a `started`
record before each entry; content that was cut gets the outcome `interrupted` at the next start and
does not play again, and a continuity phrase that was cut plays again (research.md R3–R5). One rule says when a programme has
ended, for mute, `status`, the page and playout (R2). The preparation, a MAF `Workflow`, writes a
checkpoint after each superstep through a project store with atomic files, and each later start of a
programme resumes from the newest one, up to five starts (R9–R12). Two direct edges replace the fan-in barrier,
whose released messages the pinned MAF version loses on a resume (R7). Each run gets a new workflow
object (R8). Every step may run more than once; new is only that the writer answers recorded requests from
the corpus on a resume (R15, R16). An exception in a live host ends the day with `workflow_failed`
(R13). Then, as the contingency cut, `AddSwitch` sends an omitted news result to a
last-good-bulletin loader with a budget of its own (R18). The podcast wording is verified only
(R23). The carried refactors and the seven rules of FR-022 follow
[refactor-map.md](refactor-map.md). Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json` (no prerelease); product target
`net10.0`.

**Primary Dependencies**: the M4 set, unchanged. `Microsoft.Agents.AI.Workflows` 1.29.0 gives the
checkpoint manager, the store base class, resume and `AddSwitch`; every API named in research.md is
checked against `microsoft/agent-framework` at `dotnet-1.29.0`. No new package.

**Storage**: files in the director state root: new `checkpoints/<programme_id>/`; new values in
`as-run/as-run.jsonl` ([contracts/state-root.md](contracts/state-root.md),
[contracts/as-run.md](contracts/as-run.md)). No database.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `FakeTimeProvider`; `PlayoutRig` with the
scripted player; `ProgrammeRig` with the fake speech, model and enclosure servers, started a second
time on a copy of the state root; one test that kills a child process (R20–R22).

**Target Platform**: linux-arm64 director board (PipeWire, systemd user unit); win-x64 or linux-x64
workstation for development and tests.

**Project Type**: the existing ASP.NET Core director host; no new project.

**Performance Goals**: none new. One flushed line more per entry before the player starts; four to
five small files per preparation.

**Constraints**: a kill at any moment loses at most the step under way (FR-007); at most five starts
per `programme_id`; `start_at` and `hard_out_at` do not move; `dotnet test` with no board, audio device,
network or live model (III); no real-time limit decides a test; the GPL speech host changes only by
the carried refactors (L.1–L.3).

**Scale/Scope**: one director, one scheduled programme per day plus development runs; M5 budget 2
sessions (range 2–3, lab-radio §8). Contingency cut: User Story 3, news routing (FR-016 to FR-018,
SC-006); refactor groups that do not fit are listed as carried in the exit record.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-24 after Phase 1 design (data model and contracts): every row passes; one new
Complexity Tracking row (V: own checkpoint store); five carried rows stay.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M5 teaches checkpoint and resume, then `AddSwitch`, on the pinned packages (R7–R12, R18); the result heard is a programme that goes on after a kill (SC-011) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | playout stays the only sink opener and the only as-run writer: `started` and `interrupted` go through `AsRunLog` (R3, R4); the runner records a skip only through that log (R13); checkpoints are host-private files of the director (R9); no endpoint, token or bind change; nothing new references the speech host |
| II. Code first, fail closed | pass | pass with one carried exception (Complexity Tracking) | every branch still emits one result; the join is the slots of the running-order step, and a missing result ends the run as `workflow_failed`, so nothing waits forever (R7); the loader emits one result on any error and has its own budget (R18); a damaged checkpoint or one of another build is never resumed, and an unreadable start count leaves one start (R12); the gate runs on replayed replies too (R15) |
| III. Test-first | pass | pass | contract tests first for the records, the checkpoint file and schema version 2; K5 (hard out and as-run) 16 cases on a fake clock and player; K4 (kill and resume) 5 runs; resume 22, records 12, steps run twice 5, routing 7, rules 9; board checks named (SC-011) |
| IV. Determinism, clocks, runtime safety | pass | pass with two carried exceptions | backstop and budgets on `TimeProvider`, set again per run (R12); no wall-clock deadline is added; `start_at` and `hard_out_at` come from the checkpoint and never move; the loader budget is a required key with no code default (contracts/configuration.md) |
| V. Simplicity, milestone discipline | pass | pass with one new and two carried exceptions | no project, no package, no setting beyond the spec's one; no marker or index file (R9, R11); one ended rule replaces three copies (R2); no resume inside an entry (spec "Not in M5") |
| VI. Content compliance, licence hygiene | pass | pass | an enclosure URL is spent by its first request, also over a resume (R16); fetch rules change by refactor only (refactor-map.md, batch 2); checkpoints hold feed text only in the untracked state root and leave with the programme's outcome |

## Project Structure

### Documentation (this feature)

```text
specs/006-resume-and-routing/
├── plan.md              # This file
├── research.md          # Phase 0
├── refactor-map.md      # Phase 0: carried refactors and FR-022
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: as-run.md, state-root.md, configuration.md, mcp-tools.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

Files of the user stories; those of the refactors are in [refactor-map.md](refactor-map.md).

```text
src/LabRadio.Contracts/
└── AsRunEntry.cs                    # + started, + interrupted; outcome nullable
src/LabRadio.Director.Host/
├── Playout/                         # AsRunReader (+ ended rule), AsRunLog (+ started),
│                                    # PlayoutService (started, interrupted, restart rules),
│                                    # MuteControl (uses the ended rule)
├── Programme/                       # new: CheckpointStore, BuildStamp; PreparationRunner (decision
│                                    # order, resume, exception record, deletion)
├── Workflow/                        # ProgrammeWorkflow (edges, build per run); NewsExecutor (resumed);
│                                    # US3: LastGoodBulletinExecutor (new), NewsExecutor (no fallback)
├── Writer/                          # ReplayChatClient (+ inner client), WriterAgent (+ resumed)
├── Station/CurrentProgramme.cs      # uses the ended rule
├── Mcp/                             # StationTools (schema version 2), HistoryPage (outcome nullable)
├── Storage/StateRootPaths.cs        # + checkpoints folder
├── Configuration/ProgrammeSettings.cs  # US3: + LastGoodBudget, lead rule
└── DirectorApp.cs                   # workflow factory instead of the singleton; the store

tests/LabRadio.Tests/
├── Playout/                         # ProgrammeEndTests, StartedRecordTests, CrashRestartTests (new)
├── Programme/                       # CheckpointStoreTests, KillAndResumeTests, ResumeTests (new)
├── Workflow/                        # NewsRoutingTests (new, US3); ProgrammeWorkflowTests (edges)
├── Mcp/, LanPage/, Contracts/       # schema version 2, page phase, M4 log
└── Support/                         # state-root copy; ProgrammeRig (second host); PlayoutRig (ended
                                     # and all records); TrackingTimeProvider (hold on a timer)

deploy/
├── labradio.env.example             # US3: the new key and the comment of the lead rule
├── systemd/*.service                # RestartSec=5 (R25)
└── README.md                        # M5: the key before the update, checkpoints/, rollback
```

**Structure Decision**: the folders of M1 to M4 stay. The checkpoint store is in `Programme/` beside
the start counter, because the preparation runner is its one caller; the as-run rules stay with
their one writer in `Playout/`. All tests stay in the Apache-2.0 test project.

## Implementation order (for /speckit-tasks)

1. **Foundational**: the ended rule and its three callers (R2; SC-002 cases 4–6), before any
   `started` record exists.
2. **US1, a crash on air does not end the programme (P1)**: record contract, `started` and `interrupted`
   writes, restart rules, readers, schema version 2 (R3–R6, R25); SC-001 (K5) but case 1, which needs
   the resume, and the other cases of SC-002.
3. **US2, an interrupted preparation continues (P2)**: two edges instead of the barrier and a
   workflow per run first, under the present tests (R7, R8); then the store and the build stamp (R9,
   R10); the runner's decision order, the finished run, the exception record and the deletion
   (R11–R14); the writer on the resume (R15); logs, trace, secret scan (R17); then the count of five
   starts, as a phase of its own (R12). SC-003 (K4), SC-004,
   SC-005, SC-001 case 1, the FR-023 cases of SC-010.
4. **US3, news routing (P3; contingency cut)**: only after SC-001 and SC-003 pass, and, decided
   2026-12-24, built after the refactors of step 6, so that the reviewed batches stay as they are. The three
   characterisation tests on the present graph first (R19), then the loader, its budget key and the
   switch (R18); SC-006. The key goes into `deploy/labradio.env.example` in the same phase.
5. **Podcast wording**: verify the mapping of R23 for SC-007 and SC-008; no code.
6. **Refactors**: the batches of [refactor-map.md](refactor-map.md), one commit per batch, in its
   order; SC-009, the FR-022 cases of SC-010.
7. **Polish**: `deploy/README.md`, quickstart §1–§3, the two M4 texts that name the encoder
   (refactor-map.md, last section).
8. **Board phase**: needs a committed build, so it is its own phase with its own gate: deploy, the
   three kills of SC-011 (quickstart §4, §5), the exit record with the process table (SC-012).

## Changed expectations of the M0 to M4 tests (SC-009)

Every other expectation stays. Where a test only reads its records or its workflow by another
member, no expectation changes (R8, R20).

| Test | Change | By |
|---|---|---|
| `Workflow/ProgrammeWorkflowTests` (the graph) | two direct edges, no fan-in edge; with US3 the switch, the loader and its fan-out | FR-008, FR-016 |
| `EndToEnd/AsRunJoinTests`, `Programme/PreparationRunnerTests` (the aired run), `Programme/DevelopmentTriggerTests` (records of an aired programme), `Programme/PreparationSchedulerTests` (the development run on air), `Playout/MuteToolTests` (records of the ident on air) | `started` and `ended` per played entry | FR-005 |
| `Mcp/HistoryErrorTests`, `McpTrustTests`, `StatusContractTests`, `ToolReplyLeakTests`; `Playout/MuteToolTests` | schema version 2 | FR-006 |
| `Workflow/NewsExecutorTests`, `News/LastGoodBulletinTests` (the news executor with a stored bulletin) | omitted from the news executor, fallback from the loader | FR-016 (US3) |
| `Programme/ResumeTests` (two tests of this milestone on a day without fresh news) | the loader is one executor and one step more: it is in the list of executors, and the resume is after step 3 | FR-016 (US3) |
| `Director/ProgrammeSettingsTests`, `Startup/SettingsStartupTests` (lead rule) | the loader's budget in the sum and the message | FR-017 (US3) |
| `Conventions/WallClockDeadlineScanTests` (findings per file) | only where a refactor moves a finding to another file; the sum stays | FR-021 |
| `Playout/PlayoutRestartTests`, `Playout/PairsPlayoutTests` (a restart inside a unit); `Playout/PlayoutShutdownTests`, `Playout/PlayoutServiceTests` (a stop during a continuity phrase); `Playout/PlayoutServiceTests` (an order found after its hard out); `Playout/MuteRestartTests` (a crash in the sign-off) | the unit goes on; the phrase has no `ended` record, so a test of `failed`, `shutdown` stops in a content entry; the rest of a unit that is not broken is `hard_out`; mute stays on until the sign-off has played again | FR-004 |
| `Programme/PreparationCounterTests` (the limit; an unreadable or incomplete count file) | five starts in place of two; the file counts as four, so one start is left | FR-008, FR-009 |
| inputs that a rule of FR-022 now refuses | [refactor-map.md](refactor-map.md), "Behaviour" | FR-022 |

## Exit checks of M5

| Check | How | Pass |
|---|---|---|
| Delivery gate | `scripts/verify.sh` (quickstart §1) | build, every test, `reuse lint`; SC-001 16, SC-002 12, SC-003 5, SC-004 22, SC-005 5, SC-006 7, SC-007 9, SC-008 15, SC-010 9 |
| Refactors | quickstart §1 and the test diff | 3 of 3 named, 7 of 7 groups, done or listed as carried; no changed expectation outside the table above; the encoder named in 2 of 2 M4 texts (SC-009) |
| Kill during a preparation, on the board | quickstart §4 | resumed once, aired to the sign-off (SC-011 part 1) |
| Kill during a content entry, on the board | quickstart §5 | the cut entry `interrupted`, at most one `started` record and one player start per content entry, one player at a time, aired to the sign-off (SC-011 part 2) |
| Kill during the ident, on the board | quickstart §5 | the ident plays again, whole; the rest as part 2, with 0 `interrupted` (SC-011 part 3) |
| Process table | quickstart §6 | 3 of 3 fields (SC-012) |

## Risks

- **Rollback to M4 on an air day**: an M4 build skips the lines with `started` or `interrupted`, so
  an entry that was cut has no record there and can play again that day. `deploy/README.md` says:
  roll back after the day's hard out.
- **The kill on the real system** (assumption): that the unit ends the old player before the
  restart, and that a killed linux-arm64 process leaves a readable newest checkpoint, is not
  verified; SC-011 checks both. A power loss is not tested: a file's rename is not flushed with its
  folder, so the newest checkpoint can be missing; the run then resumes one step earlier or starts
  from the beginning.
- **Changed settings between crash and resume**: the build stamp covers code, not configuration. The
  resumed run keeps the stored `start_at` and `hard_out_at`, while its programme-level record and
  the `missed_slot` check use the new clock settings. Change the slot settings only when no
  preparation is unfinished.
- **MAF package form**: the finished-run check reads two member names of the package's checkpoint
  JSON. A package update can change them; the pinning test fails then (R11).
- **A crash in the episode ends most of the day's air time**: the sign-off follows. Decided
  2026-12-24: content plays once, and nothing resumes inside an entry.
- **A phrase is heard twice**: cut near its end, or whole when the crash falls before its `ended`
  record; in a crash loop its beginning repeats every few seconds until the hard out. Decided
  2026-12-24: repetition of a phrase before a silent day.
- **Resume while the model server is down**: the news step waits for its health as in every run, so
  the last good bulletin airs although the corpus holds the replies. Decided 2026-12-24.
- **A deploy uses a start**: a graceful stop during a preparation counts, one of five. Deploy outside
  the time between the lead and the sign-off.
- **A crash that always comes in one step costs the day**: four repeats, then `preparation_failed`.
  Decided 2026-12-24: a fixed count, because the hard out can be hours after the slot and the page and
  the tools are down in the loop. A count of starts without progress is left for later.
- **Start-up with the new key missing** (US3): exit 78, no programme. The key goes into the board's
  environment file before the update.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| V: a checkpoint store of the project, although the MAF package has a file store (new in M5; R9) | A kill in the write must leave the checkpoint before it usable (FR-007), a failed write must not end the run, and the build is stored with the state (FR-011). Scope: one class on the package's store base class, over the present atomic write | The package's file store writes in place, keeps an index file that must agree with the folder, and its exception ends the run |
| IV/II: the clock-sync check runs only on Linux; other operating systems log "not checked" and continue (carried from M1) | Workstation runs need a host that starts on Windows; the rule protects board deploys (lab-radio §3.6). Scope: the start-up check only | Failing start-up off Linux blocks workstation runs; a Windows time-service probe adds code for a platform that never airs |
| V: `AsRunReason` keeps `news_omitted`, which no path writes (carried from M2) | Older as-run records carry it and must stay readable. Scope: one enum value | Removing it makes older lines unreadable, so those days lose their terminal state |
| V: `AsRunOutcome` keeps `muted`, which no path writes (carried from M1) | The M1 contract defines it. Scope: one enum value | Removing it changes the M1 contract for a value that no record holds |
| II: the enclosure GET has no explicit timeout shorter than its branch budget (carried from M3) | A shorter timeout cuts a normal download or adds nothing; the podcast budget ends it. Scope: the one enclosure GET | A separate setting adds no failure mode that the budget does not end |
| IV: the data-protection key ring rolls its keys on the framework's own clock (carried from M4) | Cookies must survive restarts, which needs the framework key ring; it has no time-provider option. Scope: key creation and expiry only | A custom key manager adds security code that the framework already provides |
