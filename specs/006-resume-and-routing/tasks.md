---

description: "Task list for M5 resume and routing"
---

# Tasks: M5 resume and routing

**Input**: Design documents from `specs/006-resume-and-routing/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md),
[refactor-map.md](refactor-map.md)

**Tests**: MANDATORY (constitution III, test-first). In each phase, and in US2 in each part, the
test tasks come before the implementing tasks they cover; each test is written first and fails
before its code, and its red run is logged in the implement report before the implementing task
starts. A compile error for a member that the implementing task adds counts as red; the log names
the member. A test that pins behaviour built earlier passes when written; its task says so.
`dotnet test` needs no board, audio device, model server or network. Test style follows the
constitution "Test style": `public sealed` classes, `Subject_Condition_Expected` names with the
`Async` suffix where a method returns `Task` or `ValueTask`, and `// Arrange`, `// Act`,
`// Assert` comments. "Test timing": no real-time limit decides a pass; a wait ends on its
condition or on a signal of the code under test or of a fake; time inside the code under test
comes from a fake `TimeProvider`.

**Rules for every task**: `cupid:guard` runs before the first edit (`.specify/extensions.yml`);
check each MAF and .NET API against the pinned package (`Microsoft.Agents.AI.Workflows` 1.29.0;
AGENTS.md A.3) and read the vendored `agent-framework-builder-dotnet` skill before a MAF pattern is
chosen (A.6); no new project and no new package (research.md R1); SPDX headers on every source file:
Apache-2.0, GPL-3.0-or-later in the speech host and its tests (L.4); every time value through
`TimeProvider`; "Literals and constants": search `src/` first and reuse, one declaration per
contract value in production code, literals in contract tests, production members in test support,
exact integer expected values; "Comments": behaviour in own words, no requirement, criterion, task,
batch or research id, no planning or rule document; a doc comment that describes replaced behaviour
changes with the code; no lab value in a tracked file (AGENTS.md 3, 4, 9); fixtures hand-written
(6.4, L.6, 10); `dotnet format LabRadio.slnx` before staging (A.7).

**Citations**: `data-model.md` `Entity.field` names the data-model.md heading in PascalCase:
`AsRunEntry`, `StoredCheckpoint`, `BuildStamp`, `Preparation.starts`; "Programme ended", "States of
one entry", "What a run carries", "How a run ends" and "News result" are cited by their quoted names.
`refactor-map.md` prefixes: `C`, `SH`, `SD`, `D`, `I`, `S`, `T`, `TS`.

**Counted cases**: each counted case of SC-001 (16), SC-002 (12), SC-003 (5), SC-004 (22), SC-005
(5), SC-006 (7) and SC-010 (9) has its own test (a test method or a Theory row) and is named in
exactly one test task as "SC-0nn case n (label)". The cases of SC-010 are the nine rows of
refactor-map.md "Tests of SC-010", in order. SC-007 (9) and SC-008 (15) are built (T002).

**Changed expectations**: a changed expectation of an M0 to M4 test is made in the task that changes
the behaviour, red first, and belongs to a row of plan.md "Changed expectations". Any other changed
expectation stops the task and is reported.

**Board and workstation checks**: a task whose description starts with "Board check (stop)" needs
the director board; "Workstation check (stop)" needs the workstation. `/speckit-implement` stops at
it until its result is in the M5 exit record `docs/experiments/<UTC date>-m5-exit.md`. Neither is
part of `dotnet test` (constitution III).

**Contingency cut** (lab-radio §8 "Budget"): tasks marked **(cut)** drop when T056 records the cut:
US3 (T057 to T065), and with them the loader's budget key in T114 and T123. Everything else stays.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task)
- **[Story]**: US1 (a crash on air does not end the programme), US2 (an interrupted preparation continues), US3
  (news routing)

## Path Conventions

- Projects: `src/LabRadio.Contracts/`, `src/LabRadio.Shared/`, `src/LabRadio.ServiceDefaults/`,
  `src/LabRadio.Director.Host/`, `src/LabRadio.Pairs.Import/`, `src/LabRadio.Speech.Host/`; tests in
  `tests/LabRadio.Tests/` and `tests/LabRadio.Speech.Host.Tests/`

---

## Phase 1: Setup and Foundational (the "programme has ended" rule)

**Purpose**: the baseline, the built podcast wording, and the one ended rule with its three callers,
before any `started` record exists (plan.md "Implementation order" steps 1 and 5; research.md R2).

**⚠️ CRITICAL**: no user story work can begin until this phase is complete

- [X] T001 Baseline: the specification files of this feature are committed before the first code edit; that commit is `<spec-commit>` of quickstart.md §1. On it run `bash scripts/verify.sh`; record the commit and the passed-test count in the implement report; T116 and T118 compare against both (SC-009)
- [X] T002 [P] Podcast wording, verify only, no code: run `dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Source.EpisodeStoreTests" --filter-class "LabRadio.Tests.Podcast.EpisodeChoiceTests" --filter-class "LabRadio.Tests.Workflow.PodcastCandidateExecutorTests"`; pass: every test named in the two tables of research.md R23 exists and passes, SC-007 9 of 9 and SC-008 15 of 15; record the names and the result in the implement report for the exit record; a missing test is reported, not added here (FR-019, FR-020)
- [X] T003 [P] SC-002 case 4 (an `ended` record per entry ends the programme), case 5 (a programme-level record ends it) and case 6 (an unreadable running order counts as not ended) in a new `tests/LabRadio.Tests/Playout/ProgrammeEndTests.cs` on the pure rule: (4) also not ended with one entry missing; (5) with the order and with a null order; (6) a null order with a record for every index is not ended. Outside the count, in `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`: a mute file and a damaged running order leave mute on after `StartUpAsync` (passes when written; it pins the `JsonException` catch that stays) (data-model.md "Programme ended"; research.md R2) (FR-001)
- [X] T004 The rule in `src/LabRadio.Director.Host/Playout/AsRunReader.cs`: one pure static method over the records of one programme and its `RunningOrder?`; true for a record with a null entry index; else true when an order is given and each of its entries has a record with `Event` = `Ended`. Trap: test the event, not "any record of the index" as the three copies do today; no stored flag. T003 passes (data-model.md "Programme ended") (FR-001)
- [X] T005 [P] Callers for mute, `status` and the page: `MuteControl.HasEndedAsync` in `src/LabRadio.Director.Host/Playout/MuteControl.cs` keeps its two reads and its `JsonException` catch, passes a null order then, and calls the rule of T004; `CurrentProgrammeResolver.CurrentAsync` in `src/LabRadio.Director.Host/Station/CurrentProgramme.cs` calls it in place of its `recorded` set (the skip reason and the gate holder still come first); the doc comments of `StatusPhase.WaitingToAir` and `StatusPhase.Ended` say "ended record". Runs under the present `Playout/Mute*` and `Station/*` tests, no expectation changes (depends on T004) (FR-001)
- [X] T006 [P] Caller in playout: `PlayoutService.AirAsync` in `src/LabRadio.Director.Host/Playout/PlayoutService.cs` replaces its programme-level test by the rule of T004, after the order and the records are read and before the hard-out branch. Trap: an unreadable order still gets its `running_order_unreadable` record before this point. Runs under the present `Playout/*` tests, no expectation changes (depends on T004) (FR-001)
- [X] T007 Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T008 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the Setup and Foundational diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T007 runs again (constitution "Review gate for a phase")
- [X] T009 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: one ended rule, three callers; SC-002 3 of 12, SC-007 9 of 9, SC-008 15 of 15

---

## Phase 2: User Story 1 - A crash on air does not end the programme (Priority: P1) 🎯 MVP

**Goal**: `started` and `interrupted` records, the restart rules of playout, the readers and schema
version 2 (FR-002 to FR-006; research.md R3 to R6, R20).

**Independent Test**: `PlayoutRig` on a fake clock and a scripted player: a first session is held in
a play, a second one starts on a copy of the state root (quickstart.md §2, US1 rows).

### Test support and tests for User Story 1 (write first, must fail) ⚠️

- [X] T010 [US1] Test support: a new `tests/LabRadio.Tests/Support/StateRootCopy.cs` copies a state root to a fresh temporary folder without `*.part` and `*.tmp` files; in `tests/LabRadio.Tests/Support/PlayoutRig.cs` `Records()` returns the `ended` records only, one new member returns all records, and a restart can start on a copy that its rig owns and deletes. Trap: the present `Restart(now)` on the same root stays, its tests rely on it. The suite stays green (research.md R20, R21) (FR-005)
- [X] T011 [P] [US1] Record contract: in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs` the `started` and the `interrupted` line of contracts/as-run.md round-trip as literals (`outcome` and `reason` null on `started`, `reason` null on `interrupted`), and the outcome text row `interrupted` is added; in `tests/LabRadio.Tests/Playout/AsRunLogTests.cs` `RecordStartedAsync` writes one line with the fields of its entry and the clock's time, and closes a torn last line first (contracts/as-run.md; data-model.md "AsRunEntry") (depends on T010) (FR-002, FR-005)
- [X] T012 [P] [US1] SC-002 case 7 (only a `started` record: no programme-level record), case 8 (an interrupted news item, pair and episode are not aired) and case 10 (an unwritable `started` record: the entry does not play) in a new `tests/LabRadio.Tests/Playout/StartedRecordTests.cs`: (7) the next start after the hard out writes one `ended` record per entry and no programme-level record, and `RecordProgrammeSkipAsync` returns false; (8) `AiredItemIds`, `PlayedItemIds`, `PairAirings` and `AiredEpisodeIds` hold none of them; (10) with a folder at the path of the as-run log only the sink probe plays, `PlayoutState` is idle and the next start on a writable log plays the entry. Outside the count: while the play of an entry with a lead-in is held, its `started` line is on storage; a skipped entry and the probe have none (research.md R3, R22) (depends on T010) (FR-002, FR-005, FR-006)
- [X] T013 [P] [US1] SC-002 case 1 (mute), case 2 (`status`) and case 3 (the page): a programme whose last entry has only a `started` record has not ended: (1) `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`: mute stays on after start-up and ends at the gate release after `AirAsync`; (2) `tests/LabRadio.Tests/Mcp/StatusProgrammeTests.cs`: `phase` is `waiting_to_air`, not `ended`; (3) `tests/LabRadio.Tests/LanPage/PageStateTests.cs`: `data-state` is `current` with the `programme_id` (the page renders no phase, so this test passes when written). Trap for (2) and (3): write the state after the host has started; a playout that adopts the order writes `interrupted` and ends the programme. Outside the count, one `started`-only row for the pure rule in `tests/LabRadio.Tests/Playout/ProgrammeEndTests.cs` (research.md R22) (depends on T010) (FR-001, FR-006)
- [X] T014 [P] [US1] SC-002 case 9 (`history` returns a `started` and an `interrupted` record), case 11 (an M4 log gives the same answers) and case 12 (schema version 2): (9) `tests/LabRadio.Tests/Mcp/HistoryTests.cs`, the literal records of contracts/mcp-tools.md, `outcome` null on `started`, the page size counting records; (11) `tests/LabRadio.Tests/Contracts/CompatibilityTests.cs`, a hand-written M4 log with an aired and a skipped programme: the aired items, pairs and episodes, the terminal programmes and the ended rule answer as in M4; (12) `tests/LabRadio.Tests/Mcp/McpTrustTests.cs`, a Theory over the four tools and an error reply with the literal `"schema_version":2` (contracts/as-run.md "Compatibility"; research.md R6, R22) (depends on T010) (FR-006)
- [X] T015 [P] [US1] SC-001 case 2 (crash in a later entry of a unit), case 3 (in the first entry of a unit), case 4 (in the ident), case 5 (in a link), case 6 (in the last entry) and case 7 (between the `started` record and the player start) in a new `tests/LabRadio.Tests/Playout/CrashRestartTests.cs`, one method per case. The first session plays for real to a play of `ScriptedResult.Held`; the second starts on a copy (T010); case 7 writes its records through `AsRunLog` with no player call. One assert helper checks the counts of SC-001 in every case over both sessions: at most one `started` record per entry, none for a skipped entry, 0 interrupted entries played again, one `ended` record per entry, 0 entries that end after `hard_out_at` (`interrupted` excepted). Expected skips: data-model.md "States of one entry", restart table; case 5 goes on with the episode (`PlayoutRig.NewsAndPodcast`), case 6 ends with no sound (research.md R4, R20) (depends on T010) (FR-002, FR-003, FR-004)
- [X] T016 [US1] SC-001 case 8 (between the end of the player and the `ended` record), case 9 (two crashes in one programme), case 10 (a crash, the next start after the hard out) and case 11 (a crash in the gap after a link that played) in `tests/LabRadio.Tests/Playout/CrashRestartTests.cs` with the helper of T015: (8) records through `AsRunLog`; (9) the third session starts on a copy of the second root; (10) the `interrupted` record is written although the hard out has passed; (11) the copy is taken when the timer of the gap exists; the episode plays, the link does not (research.md R20) (depends on T015) (FR-003, FR-004)
- [X] T017 [P] [US1] Restart rows outside the count in `tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs`, one per row of research.md R5 that no counted case separates: open content behind a played link as the last content that fits airs after the first probe (`SomeUnitFits`); a unit whose open entries fit airs although the whole unit no longer fits; an interrupted link with a played episode counts as played, so the sign-off airs (`EarlierReason`); an order found after its hard out gives `hard_out` with only links recorded, `unit_incomplete` with another entry recorded, `ident_unavailable` after an interrupted ident (`SkipUnrecordedAsync`) (depends on T010) (FR-004)

### Implementation for User Story 1

- [X] T018 [US1] `src/LabRadio.Contracts/AsRunEntry.cs`: `AsRunEvent.Started`, `AsRunOutcome.Interrupted` (last member) and a nullable `Outcome`; the doc comments state when `outcome` and `reason` are null and what `at` means per event. In the same task, so that the solution compiles, `HistoryRecord.Outcome` in `src/LabRadio.Director.Host/Mcp/HistoryPage.cs` becomes nullable. No path writes an `ended` line without an outcome (data-model.md `AsRunEntry.event`, `AsRunEntry.outcome`, `AsRunEntry.reason`, `AsRunEntry.at`; research.md R6) (FR-005, FR-006)
- [X] T019 [US1] `src/LabRadio.Director.Host/Playout/AsRunLog.cs`: `RecordStartedAsync(order, entry)` beside `RecordEntryAsync`, same lock, same append; the private append takes the event in place of its fixed `Ended`; the class comment no longer says one `ended` line per call. `RecordProgrammeSkipAsync` does not change: it refuses when any record exists. T011 passes (research.md R3) (depends on T018) (FR-002, FR-005)
- [X] T020 [US1] The `started` write in `ProgrammeAir.PlayUnitAsync`, `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: after `BeforeEntryAsync` and the lead-in decision, before `Publish(PlayoutState.Airing(entry))` and outside the `try` of the player call; not cancellable; it sets `_anyRecord`. Trap: a failed write must propagate before the player call, so the entry does not play and the state stays idle; `AirContainedAsync` logs it. With it the changed expectations of plan.md row FR-005 (a played entry has a `started` and an `ended` record; `Outcome` is asserted on `ended` records): the complete-day check of `tests/LabRadio.Tests/EndToEnd/AsRunJoinTests.cs`; in `tests/LabRadio.Tests/Programme/` `PreparationRunnerTests.RunAsync_WrittenOutcome_IsAiredByPlayoutAsync`, `DevelopmentTriggerTests.PostPrepare_BeforeTheScheduledRun_LeavesTheDaysProgrammeToAirAsync` and `PreparationSchedulerTests.ExecuteAsync_DueDuringDevelopmentRun_WaitsUntilItEndsAsync`; the records of the ident on air in `tests/LabRadio.Tests/Playout/MuteToolTests.cs` (research.md R3) (depends on T006, T019) (FR-002, FR-005)
- [X] T021 [US1] The `interrupted` writes at the top of `PlayoutService.AirAsync`: after the order and the records are read and before the ended rule, one `ended` record with `AsRunOutcome.Interrupted`, no reason and the time of the write for each entry with a `started` and no `ended` record; not cancellable; the new records join the list that the rest of `AirAsync` uses. Trap: also after the hard out, and before the wait for `start_at`; with no readable order nothing is written, because the entries are unknown (research.md R4) (depends on T020) (FR-003)
- [X] T022 [US1] The restart rules in `PlayoutService`: every row of the table in research.md R5, with one helper on `ProgrammeAir` for "every recorded entry of this unit is a link": `_earlier` from `ended` records only, `SkipReason`, the fit check and `PlayUnitAsync` of `RunAsync` on the entries without a record, `SomeUnitFits`, `EarlierReason`, and `SkipUnrecordedAsync`. Trap: `Resolve` keeps the whole unit, because `_firstNews` is compared by reference. T012, T013, T015 to T017 pass (data-model.md "States of one entry") (depends on T021) (FR-004)
- [X] T023 [US1] Schema version: `StationTools.SchemaVersion` in `src/LabRadio.Director.Host/Mcp/StationTools.cs` becomes 2 (the one constant of every tool and error reply) and the literal in the doc comment of `src/LabRadio.Director.Host/Mcp/ToolErrors.cs` follows. With it the changed literals of plan.md row FR-006: `HistoryErrorTests`, `McpTrustTests`, `StatusContractTests` and `ToolReplyLeakTests` in `tests/LabRadio.Tests/Mcp/`, `MuteToolTests` in `tests/LabRadio.Tests/Playout/`. T014 passes (contracts/mcp-tools.md) (depends on T020, same `MuteToolTests.cs`) (FR-006)
- [X] T024 [US1] Delivery gate of US1: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T025 [US1] Review gate of US1: the `phase-reviewer` agent reviews the US1 diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T024 runs again (constitution "Review gate for a phase")
- [X] T026 [US1] Commit of US1: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-001 10 of the 11 cases of the first rule (case 1 needs the resume of US2, T041); SC-002 12 of 12

---

## Phase 2b: User Story 1 - The programme goes on after a cut entry (Priority: P1)

**Goal**: after a crash or a stop of the host the programme goes on: a cut continuity phrase plays
again, cut content does not, later units and the sign-off air (FR-002 to FR-005, FR-025; research.md
R4, R5, R25). It replaces the part of T015 to T017, T021 and T022 that ends the day after a cut
ident and skips the units behind a cut entry.

**Independent Test**: as Phase 2, SC-001 cases 2 to 16.

### Tests (write first, must fail) ⚠️

- [X] T131 [US1] SC-001 cases 2 to 16, in place of the cases of T015 and T016, in `tests/LabRadio.Tests/Playout/CrashRestartTests.cs`, one method per case, a crash in (2) the first news item: the later items air; (3) the date line, (4) the ident, (5) a link, (6) the sign-off: the phrase plays again and the programme goes on; (7), (8), (9), (10), (11) as in T015 and T016 by the new rules; (12) a crash in the gap between the two sentences of a pair: the English one airs; (13) in a Japanese sentence: its English one is `unit_incomplete`, the later pairs of the same unit air; (14) in the only episode of a programme with no other content: the sign-off airs; a stop of the host (15) in the ident: no `ended` record, it plays again; (16) in a news item: `failed`, `shutdown`, not played again, the later items air. The one assert helper checks the counts of SC-001 in every case over all sessions: at most one `started` record per content entry, none for a skipped entry, 0 content entries played twice, one `ended` record per entry, none ended after `hard_out_at`, and the sign-off `played` when the next start is before the hard out (contracts/as-run.md; research.md R5, R20) (FR-002, FR-003, FR-004)
- [X] T132 [P] [US1] Rows of research.md R5 outside the count in `PlayoutRestartTests.cs`, `PlayoutShutdownTests.cs`, `PairsPlayoutTests.cs` and `PlayoutServiceTests.cs` of `tests/LabRadio.Tests/Playout/`: a cut ident that no longer fits with any content unit is `interrupted`, every other entry `hard_out`, and no programme-level record is written; the same with a sink that stays lost, `sink_unavailable`; a cut attribution plays again and the date line does not; a first news item that the player failed still skips the later items (M1 FR-029); an order found after its hard out with only a `started` ident gives `interrupted` and `ident_unavailable`; a stop during a continuity phrase writes no `ended` record. The changed expectations are those of plan.md row FR-004, no other (FR-004)

### Implementation

- [X] T133 [US1] Records in `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: the `interrupted` writes at the top of `AirAsync` for content entries only; a stop of the host writes `failed`, `shutdown` for content only; every write of `skipped` gives an open entry with a `started` record `interrupted` and no reason; `_anyRecord` counts a `started` record. One declaration decides which kinds are content. Trap: with `_anyRecord` false the rest of a programme with a cut ident becomes a programme-level skip that the log refuses, and the programme never ends (data-model.md "States of one entry"; research.md R4, R5) (depends on T131, T132) (FR-002, FR-003, FR-004)
- [X] T134 [US1] Units in the same file: the other rows of the table in research.md R5: a unit is broken only by an entry, a link left out, that ended with another outcome than `played` and was not cut; after a cut Japanese sentence only its English one is left out; a cut item does not skip the later news units; cut content counts for the sign-off. Trap: all pairs are one unit. T131 and T132 pass (depends on T133) (FR-004)
- [X] T135 [P] [US1] `RestartSec=5` in `deploy/systemd/labradio-director.service` and `deploy/systemd/labradio-speech.service`; `deploy/README.md` names the delay beside the exit code 78 and says that an installed unit is replaced and the service manager reloads its units (research.md R25) (FR-025)
- [X] T136 [US1] Delivery gate of Phase 2b: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T137 [US1] Review gate of Phase 2b: the `phase-reviewer` agent reviews the diff of Phase 2b once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T136 runs again (constitution "Review gate for a phase")
- [X] T138 [US1] Commit of Phase 2b: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-001 15 of 16 (case 1 needs the resume of US2, T041); SC-002 12 of 12

---

## Phase 3: User Story 2 - An interrupted preparation continues (Priority: P2)

**Goal**: checkpoints per superstep, one resume per programme (five starts from Phase 3b), the finished run, the exception
record, the writer on the resume, the deletion and the log lines (FR-007 to FR-015, FR-023;
research.md R7 to R17, R21, R22).

**Independent Test**: two `ProgrammeRig` hosts, the second on a copy of the state root at the kill
(quickstart.md §2, US2 rows).

### Part A: graph and workflow per run (under the present tests)

- [X] T027 [US2] Graph without the barrier in `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs`: `AddFanInBarrierEdge([pairs, podcast], runningOrder)` becomes `AddEdge(pairs, runningOrder)` and `AddEdge(podcast, runningOrder)`; the class comment follows; `RunningOrderExecutor` does not change. First the changed expectation of plan.md row FR-008 in `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs` (`Build_Graph_FansOutFromNewsAndFansInToTheRunningOrderAsync`: two `Direct` edges, no `FanIn`), red. Every other test of the class and of `tests/LabRadio.Tests/Programme/BranchFaultTests.cs` passes with its expectations; only names and comments there that say "barrier" are reworded (research.md R7) (FR-008)
- [X] T028 [US2] One workflow object per run: `ProgrammeWorkflow.Build(services, resumed)`; `AddPreparation` in `src/LabRadio.Director.Host/DirectorApp.cs` registers a delegate from `resumed` to `Build` in place of the singleton `Workflow`; `src/LabRadio.Director.Host/Programme/PreparationRunner.cs` calls it per run, inside the run's activity, so that `workflow.build` is a child of `prepare_programme`. `resumed` is false everywhere until T043 and reaches the news executor in T048; until then `Build` discards it in one line that T048 removes, because an unused parameter can fail the build. Tests change construction only: `Workflow/ProgrammeWorkflowTests`, `Programme/BranchFaultTests` and `Programme/FailureCaseTests` call `Build`; `Programme/PreparationRunnerTests` and `Programme/PreparationCounterTests` register the delegate for their own workflow. The first run is `Telemetry/ProgrammeTraceTests`: it verifies the inference of research.md R8; when a root span appears, stop and report (research.md R8) (depends on T027) (FR-008)

### Part B: checkpoint store and build stamp

- [X] T029 [P] [US2] Store tests in a new `tests/LabRadio.Tests/Programme/CheckpointStoreTests.cs`: a file has the literal path and members of contracts/state-root.md (six-digit sequence, id of letters and digits, `build`, `checkpoint`); the index lists oldest first, and is empty with no folder; the next sequence is the highest of the folder plus one, also after left files; a `*.tmp` file beside older files is not listed and the newest whole file is read; with a file at the folder path a write gives one log line, returns its `CheckpointInfo` and throws nothing; a file that is no JSON or has no `build`, `checkpoint` or `queuedMessages` throws `JsonException`. One path row in `tests/LabRadio.Tests/Storage/StateRootPathsTests.cs`: `checkpoints/<programme_id>` (research.md R9, R21) (depends on T028) (FR-007, FR-011)
- [X] T030 [US2] Package form and stamp, in `tests/LabRadio.Tests/Programme/CheckpointStoreTests.cs`, on real runs of the programme workflow: the checkpoint after the last superstep has `stepNumber` and an empty `runnerData.queuedMessages` and reads as finished; an earlier one has a queued message and does not; an empty list under a receiver is no message; every assembly of this repository that the checkpoints of one run name is in the build stamp (research.md R10, R11) (depends on T029) (FR-008, FR-011)
- [X] T031 [US2] Process kill in `tests/LabRadio.Tests/Programme/CheckpointStoreTests.cs`: a `[Fact(Explicit = true)]` test writes checkpoints through the store in a loop to a folder from an environment variable, in the pattern of `EndToEnd/ReplaySeedTests.SeedAsync_EnvironmentStateRoot_WritesItemsAndCorpusAsync`; a normal test starts the test program again with only that test, waits on "several files are there", kills the process, waits for its exit and reads the newest checkpoint through a new store. Verify the command line of the test program first (research.md R21 marks it as an assumption). No real-time limit decides the result (research.md R21) (depends on T030) (FR-007)
- [X] T032 [P] [US2] `src/LabRadio.Director.Host/Storage/StateRootPaths.cs`: the `checkpoints` folder and the folder of one programme; a new `src/LabRadio.Director.Host/Programme/BuildStamp.cs`: one string of the module version ids of the director host, the contracts, the shared project and the MAF Workflows assembly. Trap: not the informational version, it is equal for two builds (data-model.md "BuildStamp"; research.md R10) (FR-011)
- [X] T033 [US2] A new `src/LabRadio.Director.Host/Programme/CheckpointStore.cs`, `JsonCheckpointStore` over `AtomicFile`, and its registration in `src/LabRadio.Director.Host/DirectorApp.cs`: create, retrieve and index as contracts/state-root.md and research.md R9 state (`withParent` ignored, no index file); a read of the newest file of a programme gives `StoredCheckpoint` or null. Traps: a write failure is contained in the store, because a store that throws ends the run; a log line names the exception type, never content. T029 to T031 pass (data-model.md `StoredCheckpoint.info`, `StoredCheckpoint.build`, `StoredCheckpoint.step`, `StoredCheckpoint.finished`) (depends on T032) (FR-007, FR-011, FR-014)

### Part C: test support for a kill

- [X] T034 [P] [US2] `tests/LabRadio.Tests/Support/TrackingTimeProvider.cs`: a hold on the next timer of a given due time: it signals that the timer was made and blocks the caller until it is released. Trap: the present waits (`WaitForTimerAsync`, `AdvanceTimerAsync`) still see a held timer (research.md R21) (FR-008)
- [X] T035 [P] [US2] `tests/LabRadio.Tests/Support/ProgrammeRig.cs`: a second host on a copy of the first one's state root (T010), with a `TrackingTimeProvider` of its own at the same time, the same configuration values and the same fake servers, through the `DirectorTestHost.StartAsync` overload that takes the values. Trap: the second rig does not dispose the shared servers. A helper reads the executor activities of a run, for "no completed step runs again" (research.md R21) (FR-008)

### Part D: the runner

- [X] T036 [P] [US2] SC-003 case 1 (kill in the news step), case 2 (just after the checkpoint of the news step), case 3 (in the pairs executor), case 4 (in the podcast download) and case 5 (in the running-order build) in a new `tests/LabRadio.Tests/Programme/KillAndResumeTests.cs`: each step is held as in the table of research.md R21, and a held budget gets a value that no other timer has; then `PrepareScheduledAsync` runs on the second host. One assert helper: an outcome arrives; one `RunningOrder` with the entries of an uninterrupted run on its own root (case 4: except the podcast unit, which is the next eligible episode or none); one result per slot, 0 duplicate records, one latest `GateResult` per item; the log line of a resume; no executor whose superstep has a checkpoint runs again, from the executor activities, not from request counts (depends on T033, T034, T035) (FR-007, FR-008, FR-013)
- [X] T037 [P] [US2] SC-004 case 1 (a `RunningOrder` exists), case 2 (a programme-level record exists), case 3 (`missed_slot`), case 4 (`preparation_failed` after a used resume), case 5 (a kill right after the count) and case 14 (a finished run gives `workflow_failed` with no wait) in a new `tests/LabRadio.Tests/Programme/ResumeTests.cs`, each state made as in research.md R22 beside a real checkpoint: (1, 2) no run and no new record; (3) also with a finished checkpoint; (4) `starts` 2 after a resume that was killed; (5) `starts` 2 and a checkpoint of the first run; (14) `starts` 1, the workflow run to its end without the runner, `starts` unchanged, the clock not moved (depends on T033, T035); cases 4 and 5 are replaced by T139 (FR-008, FR-009)
- [X] T038 [US2] SC-004 case 6 (the backstop is set again: `preparation_timeout`), case 7 (`start_at` and `hard_out_at` do not move), case 8 (a branch that runs again starts its budget again), case 12 (the speech readiness of the checkpoint is used) and case 13 (a SIGTERM during the preparation resumes) in `tests/LabRadio.Tests/Programme/ResumeTests.cs`: (6, 8) the resumed branch hangs and the clock of the second host moves past the limit; (7) the second host starts after `start_at`; (12) killed with speech down, resumed with speech up, the news reason stays `speech_unavailable`; (13) `DirectorTestHost.StopAsync`, then a host on a copy: resumed, `starts` 2 (research.md R22) (depends on T037) (FR-008, FR-010)
- [X] T039 [US2] SC-004 case 9 (start from the beginning with no checkpoint), case 10 (with a damaged one), case 11 (with one of another build) and case 15 (a checkpoint that cannot be written) in `tests/LabRadio.Tests/Programme/ResumeTests.cs`: (9 to 11) `starts` 2, `select` runs again, the outcome is the `RunningOrder` of an uninterrupted run; (10) also a file that parses and that the package refuses to restore; (15) a file at the path of the programme's checkpoint folder: logged, the same `RunningOrder` as with checkpoints (research.md R12, R22) (depends on T038) (FR-007, FR-011)
- [X] T040 [P] [US2] SC-010 case 8 (the preparation throws while the host runs on) and case 9 (the host stops during the preparation) in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: (8) a scheduled day whose start count cannot be written (a folder at its path), so the runner throws before the run is open: one record `skipped`, `workflow_failed`, written before the gate is released, and a mute of that programme ends; a development row beside it; (9) no such record (passes when written) (research.md R13) (depends on T028) (FR-023)
- [X] T041 [P] [US2] SC-001 case 1 (a resume that is ready after `start_at`) in `tests/LabRadio.Tests/Playout/CrashRestartTests.cs`: runner and playout of one second host (T035); the resumed run writes its order after `start_at`, playout airs when ready, and the helper of T015 holds (research.md R20) (depends on T016, T035) (FR-008, FR-010)
- [X] T042 [US2] Checkpoints in every run: `RunAsync` in `src/LabRadio.Director.Host/Programme/PreparationRunner.cs` opens the run with `CheckpointManager.CreateJson(store)` and the `programme_id` as the session id, scheduled and development runs alike. Its public signature stays, tests call it. Check the overloads against the package (research.md R9) (depends on T033) (FR-007, FR-015)
- [X] T043 [US2] Decision order and resume in `PreparationRunner.PrepareScheduledAsync`: the seven rows of research.md R12, the first match wins; `RunAsync` stays the one run path (activity, gate, backstop, event loop, outcome), only how the run is opened differs. Traps: rows 1 to 3 come before the checkpoint is read; the count is written before the run is opened (rows 4, 6, 7), not in row 5; `ResumeStreamingAsync` does not release its workflow when the restore throws, so the start from the beginning takes a new object; a refusal is any exception except the cancellation; the speech readiness check runs only for a start from the beginning; `resumed` is true in rows 6 and 7. The resume writes one log line with the `programme_id` and the step number (T036 asserts it). T036 to T039 and T041 pass (data-model.md `Preparation.starts`, "What a run carries"; research.md R11, R12) (depends on T042) (FR-008, FR-009, FR-010, FR-011)
- [X] T044 [US2] Exception record: one private method in `PreparationRunner` wraps the scheduled and the development preparation: an exception that is neither the host stop nor the caller's cancellation gives one log line and a programme-level `workflow_failed` record before the gate is released. Trap: when that record cannot be written the exception propagates as today; `PreparationSchedulerTests.ExecuteAsync_OneDayFails_LogsAndSchedulesTheNextDayAsync` and `DevelopmentTriggerTests.PostPrepare_RunFailsInTheBackground_LogsAndFreesTheGateAsync` pin it and stay. T040 passes (data-model.md "How a run ends"; research.md R13) (depends on T043) (FR-023)

### Part E: the writer on the resume

- [X] T045 [P] [US2] Writer tests: in `tests/LabRadio.Tests/Writer/ReplayChatClientTests.cs` a recorded key never reaches the inner client, an unrecorded one does, and with no inner client the miss still throws; in `tests/LabRadio.Tests/Writer/WriterAgentTests.cs`, `live` mode: resumed, a recorded request sends nothing and adds no corpus line, an unrecorded one sends one request and adds one line; not resumed, a recorded request is sent as today; a recorded reasoning reply is rejected as today (research.md R15) (depends on T028) (FR-012)
- [X] T046 [US2] SC-005 case 1 (0 more model calls for recorded requests), case 2 (0 more renders and downloads of stored audio), case 3 (the same pairs in the same order), case 4 (at most one request per enclosure URL, a kill during the download included) and case 5 (the same `RunningOrder` entries) in `tests/LabRadio.Tests/Programme/ResumeTests.cs`: each step runs twice for one `programme_id`. (1) also the model server's health is asked again before the first item; (2) counts audio requests and stored files, not A2A calls, because a repeated `speak` still sends one call; (2 to 5) pin behaviour built in M1 to M3 and pass once T043 is done (research.md R16) (depends on T039) (FR-012, FR-013)
- [X] T047 [P] [US2] `src/LabRadio.Director.Host/Writer/ReplayChatClient.cs`: an optional inner client answers a request with no record; `src/LabRadio.Director.Host/Writer/WriterAgent.cs`: in `live` mode a second chain, corpus first and then the recording client, chosen by a `resumed` argument of `WriteAsync`. Traps: time limits, the reasoning check and the retry are the same path; a reply from the corpus is not recorded again; `replay` mode does not change. T045 passes (data-model.md "What a run carries", writer row; research.md R15) (FR-012)
- [X] T048 [US2] `resumed` to the writer: `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs` passes it as an extra factory argument, `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs` hands it to `WriteAsync`; the health wait does not change. Trap: `ActivatorUtilities` cannot resolve a `bool`, so `ProgrammeRig.Create<NewsExecutor>(id)` in `tests/LabRadio.Tests/Support/ProgrammeRig.cs` supplies it for `NewsExecutorTests`, `LastGoodBulletinTests`, `GateResultLogTests` and `ReplayChatClientTests` (support only, no expectation). T046 passes (research.md R8, R15) (depends on T043, T047) (FR-012)

### Part F: deletion, logs, trace and secrets

- [X] T049 [US2] SC-004 case 16 (a killed development run is not resumed and its leftovers are deleted) and case 18 (checkpoints are deleted) in `tests/LabRadio.Tests/Programme/ResumeTests.cs`: (16) the next development run takes the same id with an empty folder; (18) no folder after a written order and after each programme-level record (skip, error event, backstop, `missed_slot`, `preparation_failed`, finished run, exception); at start-up every folder goes except that of the scheduled programme of the present or the next local day with no order, no programme-level record and a start left; a graceful stop deletes nothing; a deletion that fails is logged and stops neither the start nor the run (contracts/state-root.md "Who deletes it"; research.md R14) (depends on T046) (FR-014, FR-015)
- [X] T050 [US2] SC-004 case 17 (no configured secret in a checkpoint), case 19 (one log line per resume and per refusal) and case 20 (the resumed run is one trace of its own with the same `programme_id`) in `tests/LabRadio.Tests/Programme/ResumeTests.cs`: (17) a recognisable value in every configured secret, a scan of every checkpoint file of a run (passes when written); (19) a Theory over the eight refusal reasons of research.md R17 as literals and one resume, each line with the `programme_id`; (20) one root `prepare_programme` for the resumed run (passes when written), read with the activity listener of `Telemetry/ProgrammeTraceTests` (depends on T049) (FR-014, FR-015)
- [X] T051 [US2] Deletion in `src/LabRadio.Director.Host/Programme/PreparationRunner.cs`: the folder of the id after its order or programme-level record is written, on every path that writes one, before the first start of an id (scheduled or development) and before a run from the beginning; in `StartAsync` every folder that can no longer resume. Traps: a host stop deletes nothing; a failed deletion is contained and logged; a file can sit at the folder path (T039 case 15). T049 passes (data-model.md "How a run ends"; research.md R14) (depends on T044) (FR-014, FR-015)
- [X] T052 [US2] Refusal lines in `PreparationRunner`: one line per refusal with the `programme_id` and its reason (`running_order_exists`, `programme_ended`, `missed_slot`, `preparation_failed`, `workflow_failed`, `no_checkpoint`, `checkpoint_damaged` with the exception type, `other_build`), one declaration each; never checkpoint content. Trap: search first, three of the reasons are present as-run reasons (`exists: AsRunReason`; the other five are `new`). T050 passes (research.md R17) (depends on T051) (FR-015)
- [X] T053 [US2] Delivery gate of US2: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T054 [US2] Review gate of US2: the `phase-reviewer` agent reviews the US2 diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T053 runs again (constitution "Review gate for a phase")
- [X] T055 [US2] Commit of US2: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected, no checkpoint file); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-001 16 of 16, SC-003 5 of 5, SC-004 18 of 22 (4, 5, 21 and 22 by Phase 3b), SC-005 5 of 5, SC-010 2 of 9

---

## Phase 3b: User Story 2 - Up to five starts of one preparation (Priority: P2)

**Goal**: a preparation that is interrupted more than once goes on: at most five starts per
`programme_id` in place of two (FR-008, FR-009, FR-012; research.md R12). It replaces the limit that
T037 (cases 4 and 5) and T043 built.

**Independent Test**: as Phase 3, SC-004 cases 4, 5, 21 and 22.

### Tests (write first, must fail) ⚠️

- [X] T139 [US2] SC-004 case 4 (count 4: the run starts and the count is 5; count 5: `preparation_failed`, no run), case 5 (a kill right after the count uses a start), case 21 (two kills in one preparation, once twice in the news step and once in the news step and then in the podcast download, there with the podcast exception of SC-003: one `RunningOrder`, no step with a checkpoint runs again, the request counts of FR-012, no duplicate record) and case 22 (a count file that cannot be parsed, and one without `starts`: one run, then the count is 5; one that cannot be read: the count is 4) in `tests/LabRadio.Tests/Programme/ResumeTests.cs`, `KillAndResumeTests.cs` and `PreparationCounterTests.cs`; the start-up deletion keeps the checkpoints at count 4 and deletes them at 5. The changed expectations are those of the former limit, no other (FR-008, FR-009, FR-012, FR-014)

### Implementation

- [X] T140 [US2] `MaxStarts` = 5 in `src/LabRadio.Director.Host/Programme/PreparationCounter.cs`; a file that cannot be read (`IOException`, `UnauthorizedAccessException`) or parsed gives one less than the maximum, and its log line says so; the doc comments of the class and of `src/LabRadio.Director.Host/Programme/PreparationRunner.cs` follow. Traps: `StartAsync` of the runner reads the same count for the deletion; a count that cannot be written still ends the day `workflow_failed` (SC-010 case 8). T139 passes (depends on T139) (FR-008, FR-009)
- [X] T141 [US2] Delivery gate of Phase 3b: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T142 [US2] Review gate of Phase 3b: the `phase-reviewer` agent reviews the diff of Phase 3b once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T141 runs again (constitution "Review gate for a phase")
- [X] T143 [US2] Commit of Phase 3b: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-004 22 of 22

---

## Phase 4: User Story 3 - News routing with a switch (Priority: P3) (cut)

**Goal**: the news executor emits ready or omitted; a switch sends an omitted result through the
last-good-bulletin loader (FR-016 to FR-018; research.md R18, R19). The whole phase is the
contingency cut.

**Independent Test**: the programme workflow on fixed fakes; three characterisation tests that do
not change with the switch (quickstart.md §2, US3 row).

- [X] T056 [US3] Contingency-cut decision (stop): only after T055 with SC-001 16 of 16 and SC-003 5 of 5; compare the sessions used with the M5 plan of 2 (range 2–3, lab-radio §8 "Budget"); the project decides keep or cut; record the decision and its UTC date in the implement report for T126; on a cut mark T057 to T065 not needed
- [X] T057 [US3] (cut) SC-006 case 1 (a ready day), case 2 (a fallback day) and case 3 (an omitted day) in a new `tests/LabRadio.Tests/Workflow/NewsRoutingTests.cs`: characterisation tests on the present graph, green before any other edit of this phase and unchanged by it: the whole `RunningOrder` and segment summary as expected values on fixed fakes; exactly one news result at each of the three consumers, counted from the executor events and the messages of the run (research.md R19) (FR-016, FR-018)
- [X] T058 [US3] (cut) SC-006 case 4 (an error in the loader), case 5 (a kill in the loader step, then a resume) and case 6 (the loader's budget ends) in `tests/LabRadio.Tests/Workflow/NewsRoutingTests.cs`: (4, 6) one omitted result per consumer with the reason of the news failure and one log line; (5) held on the loader's budget timer (T034), resumed on the second host (T035): one result per consumer; the run's own cancellation gives no result (research.md R18, R21) (depends on T057) (FR-016, FR-017)
- [X] T059 [P] [US3] (cut) SC-006 case 7 (a lead that does not cover the loader's budget stops start-up) in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs`: a lead equal to news + loader + the larger branch + running order: exit 78, the message names every key of the rule; outside the count the key missing, `00:00:00` and `00:01:01` are refused, `00:00:01` and `00:01:00` accepted (contracts/configuration.md) (FR-017)
- [X] T060 [US3] (cut) The budget: `LastGoodBudget` with its key and range in `src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs`, the lead rule and its message with the new term; `ValidConfig` in `tests/LabRadio.Tests/Support/DirectorTestHost.cs` through the production constant (`00:00:10`; its lead of 15 min leaves under 1 min); the key line and the comment of the lead rule in `deploy/labradio.env.example`. With it the changed expectations of plan.md row FR-017: the lead rows of `ProgrammeSettingsTests`, and the same rule in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs` (`Start_PreparationLeadAboveBudgetSum_StartsAsync`). T059 passes (contracts/configuration.md; research.md R18) (depends on T059) (FR-017)
- [X] T061 [US3] (cut) A new `src/LabRadio.Director.Host/Workflow/LastGoodBulletinExecutor.cs`, id `last-good-bulletin`, over `LastGoodBulletinStore.ResolveAsync` with the reason of the omitted result it gets: the budget on `TimeProvider` is the first statement and is checked after the read; its end or any error gives omitted with that reason and one log line; the run's cancellation propagates; the log line "fresh news failed" moves here (data-model.md "News result"; research.md R18) (depends on T060) (FR-017)
- [X] T062 [US3] (cut) The switch in `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs` as in research.md R18; `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs` loses its two calls of the fallback function and emits ready or omitted (it keeps the store for the write of a ready bulletin). With it the changed expectations of plan.md row FR-016, omitted from the news executor and fallback from the loader: four tests of `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs` that store a bulletin, the two `HandleAsync_*` fallback tests of `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`, the graph test of `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs`. Trap: the edges of the two branches to `RunningOrderExecutor` do not change. T057 stays green unchanged, T058 passes (data-model.md "News result") (depends on T061) (FR-016, FR-018)
- [X] T063 [US3] (cut) Delivery gate of US3: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T064 [US3] (cut) Review gate of US3: the `phase-reviewer` agent reviews the US3 diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T063 runs again (constitution "Review gate for a phase")
- [X] T065 [US3] (cut) Commit of US3: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-006 7 of 7, or the cut recorded

---

## Phase 5: Refactor batch 1 (settings parsers; rules 1, 2, 3, 6)

**Purpose**: refactor-map.md "Batch 1". Owner, callers and the inputs that change are in its table.

- [X] T066 [P] SC-010 case 1 (whole number: `+64`, `-0`) in a new `tests/LabRadio.Tests/Shared/Configuration/SettingParserTests.cs`, and one row in `tests/LabRadio.Tests/Director/McpSettingsTests.cs`: start-up names the key, exit 78. The two duration tests of `tests/LabRadio.Tests/ServiceDefaults/HostSettingsTests.cs` move to the new class with their expectations (FR-021, FR-022)
- [X] T067 [P] SC-010 case 2 (list index: `LabRadio:Director:BindAddresses:00`) and case 3 (a speech host base URL with the path `/radio`): `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs` for both; `EnclosureHosts:00` in `tests/LabRadio.Tests/Source/FeedListSettingsTests.cs`; the public base URL in `tests/LabRadio.Speech.Host.Tests/Configuration/SpeechSettingsTests.cs`; each names the key, exit 78 (FR-022)
- [X] T068 [P] SC-010 case 6 (an existing import state root without write permission) in `tests/LabRadio.Tests/Import/ImportSettingsTests.cs`: the key named, exit 78; the test removes the permission and restores it also when it fails (FR-022)
- [X] T069 New `src/LabRadio.Shared/Configuration/SettingParser.cs` and `src/LabRadio.Shared/Hosting/ExitCodes.cs` with the members of the batch table; project references: `src/LabRadio.ServiceDefaults/` and `src/LabRadio.Speech.Host/` add `src/LabRadio.Shared/`, which references neither; the OpenTelemetry row of `THIRD-PARTY-NOTICES.md` reads "both hosts (shared service defaults)". Trap: a second Apache-2.0 reference of the speech host is allowed, the reverse is not (AGENTS.md L.2) (depends on T066) (FR-021, FR-022)
- [X] T070 Director callers: the settings classes under `src/LabRadio.Director.Host/Configuration/`, `src/LabRadio.Director.Host/Source/ItemIds.cs` (trims first) and `PageRenderer.Link` in `src/LabRadio.Director.Host/LanPage/PageRenderer.cs`; `DirectorSettings.ReadDuration` and the `TryHttps` and `TryInt` copies go. Trap: message texts that a test pins stay; the model server's base URL may keep a path (depends on T067, T069) (FR-021, FR-022)
- [X] T071 Other callers: `src/LabRadio.ServiceDefaults/Configuration/HostSettings.cs`, `src/LabRadio.ServiceDefaults/Hosting/StartupExit.cs`, `src/LabRadio.Speech.Host/Configuration/SpeechSettings.cs`, `src/LabRadio.Pairs.Import/Configuration/ImportSettings.cs`, `src/LabRadio.Pairs.Import/ImportApp.cs`; then `HostSettings.TryParseDuration`, `HostSettings.DurationForm` and `SpeechSettings.Folder` go, and `src/LabRadio.Pairs.Import/LabRadio.Pairs.Import.csproj` drops its reference to the service defaults, so the import has no telemetry package. T066 to T068 pass (depends on T068, T070) (FR-021, FR-022)
- [X] T072 Delivery gate of refactor batch 1: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7), with no open edit of another batch
- [X] T073 Review gate of refactor batch 1: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T072 runs again (constitution "Review gate for a phase")
- [X] T074 Commit of refactor batch 1: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-010 6 of 9; 1 of 7 groups

---

## Phase 6: Refactor batch 2 (fetch rules, with F2 feed fetch by use; rule 7)

**Purpose**: refactor-map.md "Batch 2" and row F2.

- [X] T075 SC-010 case 7 (an exception type derived from `OperationCanceledException`) in `tests/LabRadio.Tests/Shared/Fetch/EtiquetteSenderTests.cs` (kind `Timeout`; also `HttpRequestException` and `IOException` are `Transport`, a refusal is `Rule`, `Failure` keeps its text) and `tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs` (the enclosure host is not held) (FR-022)
- [X] T076 Shared members in `src/LabRadio.Shared/Fetch/`: those of the batch table on `RobotsPolicy`, `RobotsCache`, `StopReasons`, `RetryAfter` and `UserAgent`; `FetchFailureKind` and `FetchExchange.FailureKind`, set by `EtiquetteSender` in its exception path (depends on T075) (FR-021, FR-022)
- [X] T077 Director callers and F2: `src/LabRadio.Director.Host/Source/FetchStateStore.cs` (`FetchState.New`, `.ForDay`, `.IsRobotsReadDue`), `FetchEtiquette.cs`, `FetchEtiquetteRegistry.cs` in the same folder, `src/LabRadio.Director.Host/Station/FetchHealth.cs`; the two feed overloads become `FetchNewsFeedAsync` and `FetchPodcastFeedAsync`, called by `FeedSourceService.cs` and the tests that call `FetchFeedAsync`. Trap: what each kind gives per caller is in "Rule 7 in full"; the array of sender codes goes. The moved findings change their counts in `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs`, not their sum (depends on T076) (FR-021, FR-022)
- [X] T078 Import callers: `src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs` (`HttpStatusFailure` public, the name suffixes go) and `src/LabRadio.Pairs.Import/ImportRun.cs`; its counts in `WallClockDeadlineScanTests.cs` follow. The import's check of the robots.txt age alone is another rule and stays. T075 passes (depends on T077, same scan test) (FR-021, FR-022)
- [X] T079 Delivery gate of refactor batch 2: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7), with no open edit of another batch
- [X] T080 Review gate of refactor batch 2: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T079 runs again (constitution "Review gate for a phase")
- [X] T081 Commit of refactor batch 2: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-010 7 of 9; 2 of 7 groups, 1 of 3 named refactors

---

## Phase 7: Refactor batch 3 (stored audio; rule 4)

**Purpose**: refactor-map.md "Batch 3"; needs the reference of T069 and the `ImportRun.cs` of T078.

- [X] T082 SC-010 case 4 (the right RIFF size with an empty `data` part) in a new `tests/LabRadio.Tests/Contracts/StoredWavTests.cs` (invalid; also no `WAVE` mark; a wrong `data` length; a `LIST` part before `data` is valid; the test of `AudioDownloaderTests` that reads a file with a delete handle open moves here) and in `tests/LabRadio.Tests/Director/AudioDownloaderTests.cs` (the stored copy is deleted and fetched again) (FR-022)
- [X] T083 New `src/LabRadio.Contracts/StoredWav.cs` with the five points of "Rule 4 in full", and `PartExtension`, `WavFile`, `PoolPath` in `src/LabRadio.Shared/Storage/StateRootLayout.cs` (depends on T082) (FR-021, FR-022)
- [X] T084 [P] Director callers under `src/LabRadio.Director.Host/`: `Speech/AudioDownloader.cs` (the trim of the audio route goes, the floor becomes `StoredWav.HeaderLength`), `Storage/StateRootPaths.cs` (`ValidAudioFile`), `News/LastGoodBulletin.cs`, `News/PhraseIndex.cs`, `Pairs/PairPool.cs` (its id check stays, its logged counts do not change), `Source/EpisodeStore.cs`, `Playout/SilenceWav.cs` (depends on T083) (FR-021, FR-022)
- [X] T085 [P] Speech host and import: `src/LabRadio.Speech.Host/Storage/AudioStore.cs` (still deletes; its folder constant stays), `src/LabRadio.Speech.Host/Synthesis/KokoroSynthesiser.cs`, `src/LabRadio.Speech.Host/Synthesis/OutputCheck.cs`, `Support/FakeSynthesiser.cs` and `Synthesis/OutputCheckTests.cs` in `tests/LabRadio.Speech.Host.Tests/`, `src/LabRadio.Pairs.Import/ImportPaths.cs`, `src/LabRadio.Pairs.Import/ImportRun.cs`. The import keeps `WavHeader` for its source files (depends on T083) (FR-021, FR-022)
- [X] T086 Delivery gate of refactor batch 3: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7), with no open edit of another batch
- [X] T087 Review gate of refactor batch 3: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T086 runs again (constitution "Review gate for a phase")
- [X] T088 Commit of refactor batch 3: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected, no WAV file); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-010 8 of 9; 3 of 7 groups

---

## Phase 8: Refactor batch 5 (secrets and addresses)

**Purpose**: refactor-map.md "Batch 5"; built before batch 4 by its "Order and overlap". It holds no
FR-022 rule: it runs under the present tests that its table names, no new test.

- [X] T089 New `src/LabRadio.ServiceDefaults/Authentication/SecretCompare.cs` and a public `ControlTokenAuthenticationHandler.BearerScheme` in the same folder (its private prefix is built from it), used by the handler and `src/LabRadio.Director.Host/DirectorApp.cs`. Trap: `ModelServerHealth.BearerScheme` is another key and stays (FR-021)
- [X] T090 Director callers: `SameSecret` in `src/LabRadio.Director.Host/Configuration/LanPageSettings.cs` (keeps its null case), `SignInAsync` in `src/LabRadio.Director.Host/LanPage/LanPageRoutes.cs`; `DirectorSettings.Unmapped` (new) in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs`, used there and by `src/LabRadio.Director.Host/LanPage/SignInLimiter.cs`. The compare of a stored token hash in `LanPageAuthentication.cs` stays (depends on T089) (FR-021)
- [X] T091 Delivery gate of refactor batch 5: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7), with no open edit of another batch
- [X] T092 Review gate of refactor batch 5: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T091 runs again (constitution "Review gate for a phase")
- [X] T093 Commit of refactor batch 5: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: 4 of 7 groups

---

## Phase 9: Refactor batch 4 (records and names, with F3 reply builder and F5 sink outcome; rule 5)

**Purpose**: refactor-map.md "Batch 4" and rows F3 and F5; built alone, after batches 3 and 5.

- [X] T094 SC-010 case 5 (a unit of only a link) in a new `tests/LabRadio.Tests/Workflow/RunningOrderStoreTests.cs` (`JsonException`; also a unit that a `programme` entry decides) and `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` (playout records `running_order_unreadable`) (FR-022)
- [X] T095 Contract members in `src/LabRadio.Contracts/`: `RecordJson.NameOf`, `PairRecord.RefId`, `AsRunEntry.IsProgrammeLevel` with `[JsonIgnore]` (search first: T004 may have added it) and a new `RunningOrderUnits.cs`. Trap: the as-run line and the `history` record get no new field (depends on T094) (FR-021, FR-022)
- [X] T096 [P] Kind of a unit: `src/LabRadio.Director.Host/Workflow/RunningOrderStore.cs` checks each unit after the read; `src/LabRadio.Director.Host/Playout/PlayoutService.cs` drops its `Is…` tests of a unit; `src/LabRadio.Director.Host/LanPage/PageRenderer.cs` takes `data-kind` from the kind. The programme-level tests and the enum names in these files follow. T094 passes (depends on T095) (FR-021, FR-022)
- [X] T097 [P] The other callers of `NameOf`, `RefId` and `IsProgrammeLevel` under `src/LabRadio.Director.Host/`: `Speech/SpeechClient.cs`, `Startup/StartupChecks.cs`, `Workflow/PairsExecutor.cs`, `Pairs/PairSelection.cs`, `LanPage/LanPageRoutes.cs`, `Playout/AsRunReader.cs`, `Programme/PreparationRunner.cs`, `Station/CurrentProgramme.cs`; and `src/LabRadio.Pairs.Import/ImportRun.cs`, `src/LabRadio.Pairs.Import/Pool/PairCredit.cs` (depends on T095) (FR-021)
- [X] T098 [P] F3 and F5: a new `src/LabRadio.Director.Host/Mcp/ToolReply.cs` replaces `ToolErrors.Result`; `MuteControl.SinkControlFailed` in `src/LabRadio.Director.Host/Playout/MuteControl.cs` is the outcome of both failed sink commands, `MuteChange.Outcome` becomes non-null, `ToolErrors.SinkControlFailed` refers to it, and `src/LabRadio.Director.Host/Mcp/StationTools.cs` tests the outcome in place of null; `MuteControl` also takes `IsProgrammeLevel`. Pinned by `MuteToolTests` and `StatusContractTests`, unchanged (depends on T095) (FR-021)
- [X] T099 Delivery gate of refactor batch 4: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7), with no open edit of another batch
- [X] T100 Review gate of refactor batch 4: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T099 runs again (constitution "Review gate for a phase")
- [X] T101 Commit of refactor batch 4: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-010 9 of 9; 5 of 7 groups, 3 of 3 named refactors

---

## Phase 10: Refactor batch 6 (test support with an existing declaration)

**Purpose**: refactor-map.md "Batch 6". No FR-022 rule: it runs under the present tests, no
expectation changes.

- [X] T102 `PairsLink(int count)` and `PodcastLink(string showTitle, string publisher)` in `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` become internal static; then the support files of the batch table in `tests/LabRadio.Tests/Fakes/` (`FakeSpeechServer`, `FakeFeedServer`, `FakeClipServer`, `TestClips`) and `tests/LabRadio.Tests/Support/` (`ImportRig`, `PairPoolSeed`, `LanPageRig`, `StateSeed`) use the production members; `FakeSpeechServer.BuildWav` goes. Trap: only support files change; a literal in a contract test stays (FR-021)
- [X] T103 [P] The same in `tests/LabRadio.Speech.Host.Tests/Support/`: `SpeechCalls`, `TestAssets`, `SpeechHostFactory`; `LICENSE` in `TestAssets` stays a local constant (FR-021)
- [X] T104 Delivery gate of refactor batch 6: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T105 Review gate of refactor batch 6: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T104 runs again (constitution "Review gate for a phase")
- [X] T106 Commit of refactor batch 6: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: 6 of 7 groups

---

## Phase 11: Refactor batch 7 (test support without a usable declaration)

**Purpose**: refactor-map.md "Batch 7". No FR-022 rule: it runs under the present tests and the one
literal of T107.

- [X] T107 The literal `data-state` in one test of `tests/LabRadio.Tests/LanPage/PageStateTests.cs`, read from the page text and not through `LanPageRig.State`; it passes when written and pins the value before T108 moves it (FR-021)
- [X] T108 Production members of the batch table: `src/LabRadio.ServiceDefaults/Configuration/HostSettings.cs`, `src/LabRadio.Contracts/SpeechEnvelope.cs` (`SpeechAgent.AgentName` goes; its three users in `src/LabRadio.Speech.Host/` follow), `src/LabRadio.Pairs.Import/Pool/PoolStore.cs`, `src/LabRadio.Pairs.Import/ImportLog.cs`, `src/LabRadio.Pairs.Import/ImportRun.cs`, and under `src/LabRadio.Director.Host/` `Configuration/FeedListSettings.cs`, `Workflow/PairsExecutor.cs`, `LanPage/PageRenderer.cs` (depends on T107) (FR-021)
- [X] T109 Support files of the batch table use them: in `tests/LabRadio.Tests/` `Support/HostTestConfig`, `Support/DirectorTestHost`, `Support/LanPageRig`, `Support/ProgrammeRig`, `Support/ImportRig`, `Support/StationRig` (signature kept), `Fakes/McpTestClient`, `Fakes/FakeSpeechServer`, `Fakes/TestClips`; `tests/LabRadio.Speech.Host.Tests/Support/SpeechHostFactory.cs` (depends on T108) (FR-021)
- [X] T110 Delivery gate of refactor batch 7: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T111 Review gate of refactor batch 7: the `phase-reviewer` agent reviews the batch diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and refactor-map.md sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T110 runs again (constitution "Review gate for a phase")
- [X] T112 Commit of refactor batch 7: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: 7 of 7 groups

---

## Phase 12: Polish

**Purpose**: deploy documents, the corrected M4 texts, SC-009 and the full validation (plan.md
"Implementation order" step 7).

- [X] T113 [P] The two M4 texts of refactor-map.md, last section: `specs/005-mcp-station-controls/research.md` R11, "Rendering" bullet, and T088 of `specs/005-mcp-station-controls/tasks.md` name the range-limited encoder of `PageRenderer` and its ranges in place of `HtmlEncoder.Default`; pass: 2 of 2 and no other line of the two files changes (SC-009) (FR-021)
- [X] T114 [P] `deploy/README.md`, a new M5 section: the loader's budget key in the environment file and the lead rule checked with its value before the update (not under the cut); the settings that M5 refuses (contracts/configuration.md "Changed checks"), to check in every host's environment file before the update; `checkpoints/`: who writes and deletes it, and that it may be deleted while the director is stopped; deploy outside the time between the lead and the sign-off, because a stop uses one of the five starts; change the slot settings only with no unfinished preparation; roll back to M4 only after the day's hard out (plan.md "Risks"; contracts/state-root.md) (FR-008, FR-014, FR-017)
- [X] T115 [P] Compare `specs/006-resume-and-routing/contracts/*.md`, data-model.md and the filters of quickstart.md §2 with the code constants, file forms and test class names; list any drift in the implement report for a Spec Kit amendment (AGENTS.md A.1); edit no specification file (FR-024)
- [X] T116 [P] SC-009, test diff: `git diff <spec-commit>..HEAD -- tests/`: each changed expectation of an M0 to M4 test belongs to a row of plan.md "Changed expectations" or to an input of refactor-map.md "Behaviour"; list the changed tests with their requirement in the implement report; pass: 0 others; 3 of 3 named refactors and 7 of 7 groups done or listed as carried (FR-021, FR-024)
- [X] T117 [P] Licences: `THIRD-PARTY-NOTICES.md` has no new package row and the changed OpenTelemetry row of T069 (research.md R1); `REUSE.toml` covers every new file; no checkpoint, WAV or state-root file is tracked (`git ls-files | grep -E "\.wav$|(^|/)checkpoints/"` prints nothing) (AGENTS.md L.7)
- [X] T118 Full validation, quickstart.md §1 and §2: `bash scripts/verify.sh` passes with no board, audio device, model server or network; the passed count is that of T001 plus the new tests; each filter of §2 runs at least one test; the counted totals hold: SC-001 16, SC-002 12, SC-003 5, SC-004 22, SC-005 5, SC-006 7 (absent under the cut), SC-007 9, SC-008 15, SC-010 9 (SC-009)
- [X] T119 Workstation check (stop), optional by quickstart.md §3: the director with replays only, its process ended while a checkpoint exists and no running order does, then started again; pass: one resume line, one `RunningOrder`, no checkpoint folder left, a second `prepare_programme` with the same `programme_id` and no `Select` step; when not run, the implement report says so (FR-008, FR-015)
- [X] T120 Delivery gate of Polish: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T121 Review gate of Polish: the `phase-reviewer` agent reviews the Polish diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T120 runs again (constitution "Review gate for a phase")
- [X] T122 Commit of Polish: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-009 holds; the committed build is ready for the board

---

## Phase 13: Exit (board checks and the M5 exit record)

**Purpose**: the deploy of the committed build, the three kills of SC-011, the exit record and the
process table (plan.md "Exit checks of M5"; quickstart.md §4 to §6; research.md R24).

**Record rules**: machines by role or class only (AGENTS.md 3.1, 3.5, 3.6); each measured value marked
"Internal lab measurement" (5.3); times in UTC (2.3); no address, hostname, port, account, path,
token, feed text or private project name (rules 3 to 7); no raw log or sample file (5.8).

- [X] T123 Board check (stop): deploy by `deploy/README.md` §3, §4 and its M5 section: publish from the commit of T122; the environment files checked against the changed checks; the loader's budget key added (not under the cut); outside the time between the lead and the sign-off; pass: both units start with no error line; record in the exit record (FR-017, FR-022)
- [X] T124 Board check (stop): SC-011 part 1 (kill during a preparation), quickstart.md §4: a scheduled programme of the day; pass: every row of the §4 table: restarted by the unit, 1 resume line, `starts` 2, no checkpoint folder left, aired to the sign-off with the passes of §5 and 0 `interrupted` (research.md R24) (depends on T123) (FR-007, FR-008)
- [X] T125 Board check (stop): SC-011 parts 2 and 3 (kill during a content entry; kill during the ident), quickstart.md §5: two programmes, each a scheduled programme or a development run; pass: every row of the §5 table: at most one `started` record and one player start per content entry, the cut content entry `interrupted`, the cut ident played again, whole, the sign-off `played`, both units with the restart delay, no skipped entry with a `started` line, at most one player at a time also between the kill and the restart (research.md R24) (depends on T123) (FR-002, FR-003, FR-004)
- [X] T126 M5 exit record `docs/experiments/<UTC date>-m5-exit.md` (redacted, AGENTS.md 5.8), the content of quickstart.md §6: the counted totals of T118; SC-007 and SC-008 (T002); SC-009 (T113, T116); T119 run or not; the deploy (T123); SC-011 (T124, T125) with the kill times in UTC and the entry index; the contingency-cut decision (T056); the topics of the M4 review that stay open (spec.md "Assumptions"); each with its pass threshold (depends on T124, T125) (FR-021)
- [X] T127 SC-012: the M5 column of the process table in `docs/process-improvements.md` §3: the sessions used against the plan of 2 (range 2–3), the late-task share (its base is the first commit of this file) and the escaped defects; pass: 3 of 3 fields; the session count sets no pass limit (depends on T126)
- [X] T128 Delivery gate of Exit: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T129 Review gate of Exit: the `phase-reviewer` agent reviews the Exit diff once, against its tasks in `specs/006-resume-and-routing/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T128 runs again (constitution "Review gate for a phase")
- [X] T130 Commit of Exit: the exit record and the process table; stage by explicit path (`git status --short` shows nothing unexpected; no board file, log, sample or token); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-011 3 of 3; SC-012 3 of 3

---

## Dependencies & Execution Order

- Phase 1 blocks everything: the ended rule (T004) exists before any `started` record (T020).
- US1 needs Phase 1; Phase 2b needs Phase 2. US2 needs US1 for SC-001 case 1 (T041) and `StateRootCopy` (T010).
- Phase 3b needs the commit of US2 (T055).
- US3 needs the decision T056 and, decided 2026-12-24, the commits of the refactor batches: its phase
  runs after batch 7, so that the reviewed batches stay as they are.
- The refactor batches run after Phase 3b, in the order 1, 2, 3, 5, 4, 6, 7: batch 3 needs 1 and
  2, batch 5 needs 1, batch 4 needs 3 and 5, batches 6 and 7 need all before them (refactor-map.md
  "Order and overlap"). Under time pressure a batch is carried whole and listed in T126.
- Polish needs every batch that runs; Exit needs the commit T122.
- Within a phase: support, then tests with a logged red run, then code; then delivery gate, review
  gate, delivery gate again, commit, once per phase.
- US2 by part: A (graph), B (store), C (support), D (runner), E (writer), F (deletion, logs). A code
  task names the tests that it turns green.

## Parallel Work (up to six workers)

Workers share one working tree: a compile error of one stops the test run of all, so a contract
member (T018, T033, T069, T076, T083, T095) lands before its callers start. Gate, review and commit
tasks run alone.

| Phase | Groups that run side by side | Files with one worker at a time |
|---|---|---|
| 1 | T002; T003 → T004; then T005, T006 | none after T004 |
| US1, tests (after T010) | T011; T012; T013; T014; T015 → T016; T017 | `CrashRestartTests.cs` |
| US1, Phase 2b | T131, T132 → T133 → T134, one worker for the code; T135 beside them | `PlayoutService.cs` |
| US1, code | T018 → T019 → T020 → T021 → T022, one worker; T023 beside T021 and T022 | `PlayoutService.cs`, `MuteToolTests.cs` |
| US2, after T028 | store tests T029 → T030 → T031; store T032 → T033; T034; T035; exception tests T040; writer T045 → T047 | `CheckpointStoreTests.cs`, `DirectorApp.cs` (T028, T033) |
| US2, after T033 to T035 | T036; `ResumeTests` T037 → T038 → T039 → T046 → T049 → T050; T041; runner T042 → T043 → T044 → T051 → T052; T048 after T043 and T047 | `ResumeTests.cs`, `PreparationRunner.cs`, `ProgrammeWorkflow.cs` (T027, T028, T048), `ProgrammeRig.cs` (T035, T048) |
| US2, Phase 3b | T139 → T140, one worker | `ResumeTests.cs`, `PreparationCounter.cs` |
| US3 | T057 → T058; T059 → T060 → T061 → T062 | `NewsRoutingTests.cs`, `ProgrammeWorkflow.cs` |
| Batches 1 and 2 | T066, T067, T068, then T069 → T070 → T071; beside them T075 → T076 → T077 → T078 | `WallClockDeadlineScanTests.cs` (batch 2) |
| Batches 3 and 5 | T082 → T083, then T084, T085; beside them T089 → T090 | none shared |
| Batch 4 | T094 → T095, then T096, T097, T098 | none shared |
| Batches 6 and 7 | T102 beside T103; T107 → T108 → T109 | `FakeSpeechServer`, `ImportRig`, `LanPageRig`, `SpeechHostFactory` (6 before 7) |
| Polish | T113, T114, T115, T116, T117 | none shared |

Batches built side by side still gate and commit one after the other, with no open edit of the other
batch in the working tree.

## Implementation Strategy

1. **MVP**: Phases 1, 2 and 2b. Stop and validate: SC-001 15 of 16, SC-002 12 of 12.
2. **US2**: the graph change first, alone, so that a failure there is not mixed with the store; then
   the store, the runner, the writer, the deletion and the logs. Stop and validate SC-003.
3. **Refactors**: one batch, one commit; a batch that does not fit is carried, never half done.
4. **US3**: only when T056 keeps it, after the batches; the characterisation tests are green before
   the switch.
5. **Polish, then Exit**: the committed build goes to the board; the exit record closes M5.

Commits, each after `scripts/verify.sh` and the phase review: T009, T026, T138, T055, T143,
T074, T081, T088, T093, T101, T106, T112, T065 (unless cut), T122, T130. Never pushed.

## Traceability

| Requirement | Tasks |
|---|---|
| FR-001 (ended rule) | T003, T004, T005, T006, T013 |
| FR-002, FR-003 (`started`, `interrupted`) | T011, T012, T015, T016, T019, T020, T021, T125, T131, T133 |
| FR-004 (restart rules) | T015, T016, T017, T022, T125, T131, T132, T133, T134 |
| FR-005, FR-006 (records, readers, version 2) | T010, T011, T012, T013, T014, T018, T019, T020, T023, T131, T133 |
| FR-007 (checkpoint per superstep) | T029, T031, T033, T036, T039, T042, T124 |
| FR-008, FR-009 (up to five starts, checks before each) | T027, T028, T030, T034, T035, T036, T037, T038, T041, T043, T114, T119, T124, T139, T140 |
| FR-010 (backstop, times, readiness) | T038, T041, T043 |
| FR-011 (no usable checkpoint, build) | T029, T030, T032, T033, T039, T043 |
| FR-012, FR-013 (steps run again, no duplicate) | T036, T045, T046, T047, T048, T139 |
| FR-014, FR-015 (secrets, deletion, logs, trace) | T033, T042, T049, T050, T051, T052, T114, T119, T139 |
| FR-016, FR-017, FR-018 (news routing, cut) | T057, T058, T059, T060, T061, T062, T114, T123 |
| FR-019, FR-020 (podcast wording) | T002 |
| FR-021 (carried refactors) | T066, T069 to T071, T076 to T078, T083 to T085, T089, T090, T095 to T098, T102, T103, T107 to T109, T113, T116, T126 |
| FR-022 (one rule per check) | T066 to T071, T075 to T078, T082 to T085, T094 to T096, T123 |
| FR-023 (exception record) | T040, T044 |
| FR-024 (changed earlier requirements) | T115, T116; the changes themselves in T020, T023, T027, T060, T062, T133, T134 |
| FR-025 (restart delay) | T125, T135 |

| Decision | Tasks | Decision | Tasks |
|---|---|---|---|
| R1 | T117 | R13 | T040, T044 |
| R2 | T003, T004 | R14 | T049, T051 |
| R3 | T012, T019, T020 | R15 | T045, T047, T048 |
| R4 | T015, T021, T131, T133 | R16 | T046 |
| R5 | T017, T022, T131 to T134 | R17 | T050, T052 |
| R6 | T014, T018 | R18 | T058, T060, T061, T062 |
| R7 | T027 | R19 | T057 |
| R8 | T028, T048 | R20 | T010, T015, T016, T041, T131 |
| R9 | T029, T033, T042 | R21 | T010, T029, T031, T034, T035, T036, T058, T139 |
| R10 | T030, T032 | R22 | T012, T013, T014, T037, T038, T039, T139 |
| R11 | T030, T043 | R23 | T002 |
| R12 | T039, T043, T139, T140 | R24 | T124, T125 |
| R25 | T125, T135 | | |

| `data-model.md` | Implemented in |
|---|---|
| `AsRunEntry.event`, `AsRunEntry.outcome`, `AsRunEntry.reason`, `AsRunEntry.at` | T018, T019 |
| "Programme ended"; "States of one entry" | T004; T022, T133, T134 |
| `StoredCheckpoint.info`, `.build`, `.step`, `.finished`; `BuildStamp` | T033; T032 |
| `Preparation.starts`; "What a run carries"; "How a run ends" | T043, T140; T043, T047; T044, T051 |
| "News result" (cut) | T061, T062 |

| Counted case | Tasks |
|---|---|
| SC-001 | 1 T041; 2–16 T131 (16) |
| SC-002 | 1–3 T013; 4–6 T003; 7, 8, 10 T012; 9, 11, 12 T014 (12) |
| SC-003 | 1–5 T036 (5) |
| SC-004 | 1–3, 14 T037; 4, 5, 21, 22 T139; 6–8, 12, 13 T038; 9–11, 15 T039; 16, 18 T049; 17, 19, 20 T050 (22) |
| SC-005 | 1–5 T046 (5) |
| SC-006 (cut) | 1–3 T057; 4–6 T058; 7 T059 (7) |
| SC-007, SC-008 | T002 (9, 15; built) |
| SC-009 | T001, T113, T116, T118 |
| SC-010 | 1 T066; 2, 3 T067; 4 T082; 5 T094; 6 T068; 7 T075; 8, 9 T040 (9) |
| SC-011, SC-012 | T124, T125 (3); T127 (3 fields) |

## Notes

- `cupid:review` runs after implement (`.specify/extensions.yml`).
- Each contract value, format or check that a task adds is `new` or `exists: Type.Member` in the
  implement report, after a search of `src/`; the refactor batches take theirs from refactor-map.md.

## Phase 14: Convergence

- [X] T144 Keep mute at a restart when an earlier programme has ended: `src/LabRadio.Director.Host/Playout/PlayoutService.cs` tests for an ended programme before it takes the programme gate, as `.specify/bugs/mute-lost-at-restart/assessment.md` says, with its tests in `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`, per FR-001 and M4 FR-014 (contradicts)
- [X] T145 Add a playout test of a running order that cannot be read and has a `started` record: no programme-level record, no player start, mute stays on, per FR-005 and its edge case (partial)
- [X] T146 Assert the phase `WaitingToAir` for the programme whose last entry has only its `started` record in `tests/LabRadio.Tests/LanPage/PageStateTests.cs`, so that the test fails when the programme counts as ended, per SC-002 case 3 (partial)
- [X] T147 Correct the last row of "What a restart does" in `specs/006-resume-and-routing/data-model.md`: the ident entry itself is recorded `hard_out`, per plan: data model (contradicts)
- [X] T148 Say "existing, writable folder" for `LabRadio__Import__StateRoot` in `deploy/labradio.env.example`, per FR-022 rule 6 (partial)
- [X] T149 Remove the sentence on the missing leading slash from the comment of `SpeechEnvelope.AudioRoutePrefix` in `src/LabRadio.Contracts/SpeechEnvelope.cs`, per refactor-map.md batch 3 (contradicts)
- [X] T150 Use `TextLicence.CcBy` in `tests/LabRadio.Tests/Support/PairPoolSeed.cs` and `tests/LabRadio.Tests/Support/LanPageRig.cs` and `ProgrammeWorkflow.SelectId` in `tests/LabRadio.Tests/Support/TestSelect.cs`, with their rows in refactor-map.md batch 6, per Constitution "Literals and constants" (contradicts)
- [X] T151 Give `FakeSpeechServer.ClosedPortUrl` in `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` a port that the system never gives to a server, and use it in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs`, so that no other test server can answer there and fail the gate, per plan: delivery gate (partial)
