---

description: "Task list for M11 non-stop radio"
---

# Tasks: M11 Non-stop Radio

**Input**: Design documents from `specs/012-non-stop-radio/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md),
[contracts/](contracts/), [quickstart.md](quickstart.md)

## Rules

**Start condition**: the branch `feat/m11` exists (created by hand). The files of `specs/012-non-stop-radio/` are committed on it.
`git diff m10 -- src tests` is empty. That commit and the test counts of M10 are in the implement report.

**Tests**: MANDATORY (constitution III, test-first). A test task comes before the code task it covers; each test fails before its code,
and its red run is logged. A compile error for a member that the code task adds counts as red; the log names the member. A test that
passes when written is named as such in the log, and a mutant shows once that it can fail; the next build after a mutant runs with
`--no-incremental`. `dotnet test` needs no board, audio device or live model (FR-051). "Test style", "Test timing", "Literals and
constants" and "Comments" of the constitution apply. Tests of overlapping runs use the file store of checkpoints in a temporary folder,
never `CheckpointManager.CreateInMemory()` (research.md R1).

**Every task**: `cupid:guard` runs before the first edit; each MAF, MCP and .NET API is checked against the pinned package (AGENTS.md
A.3, A.6); no package, project, interface or hosted service that plan.md does not name; SPDX headers (L.4); time through
`TimeProvider`; one declaration per contract value ("Contract values" below), contract tests use literals; no requirement, criterion, task
or research id in code; under `src/` a period name only in a card file (FR-048); no lab value and no real feed item, episode or story in a
tracked file; `dotnet format LabRadio.slnx` before staging (A.7). A new wall-clock instant plus or minus a duration gets its row in the
allow-list of `Tests/Conventions/WallClockDeadlineScanTests.cs`, with the reason; one that goes changes the count there.

**Counted cases**: each case of a criterion has its own test or Theory row and is named in one task, by its number in the specification.
The maps are at the end.

**Changed expectations**: a changed expectation of an M0 to M10 test belongs to a row of plan.md "Changed expectations"; any other one
stops the task and is reported. A task also changes the classes that the map "Changed expectations" gives it and its text does not name.
The first task of a story lists in the implement report the single cases that the story changes. Set-up
that only follows a changed constructor is no changed expectation. No test is skipped between phases.

**(stop)**: the task needs a board or a reading by hand. It says what it waits for. A board is free when nothing named in quickstart.md §3
runs on it; no time of day is closed. Board addresses, units and accounts stay out of tracked files.

**Gate, review and commit**: the last three tasks of a phase are those of the constitution ("Delivery cadence", "Review gate for a
phase"). Nothing is pushed.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task); at most 3 workers
- **[Story]**: US1 (blocks by a timetable), US2 (no silence), US3 (news through the day), US4 (station surfaces), US5 (stories)

Short paths: `Director/` is `src/LabRadio.Director.Host/`, `AudioOutput/` is `src/LabRadio.AudioOutput.Host/`, `Shared/` is
`src/LabRadio.Shared/`, `Contracts/` is `src/LabRadio.Contracts/`, `Cards/` is `src/LabRadio.Shared/Personas/Cards/`, `Tests/` is
`tests/LabRadio.Tests/`, `SpeechTests/` is `tests/LabRadio.Speech.Host.Tests/`. `contracts/` in lower case is the folder of this feature.
A shorter path in a task continues the folder of the path before it.

---

## Phase 1: Setup and Foundational

**Purpose**: the first part of the Stock gate; record fields, locks and bounded log reads that every story needs. What airs does not
change. One commit.

- [x] T001 (stop) Stock gate, first part, by quickstart.md §2: `stock_hours` and the two stock keys read once on the director board, M10 build, and recorded in the implement report. Below 21 hours the M10 build gets 10 downloads a day and a target of at least 21 hours, with one restart while the board is free. It comes before T007, and its result holds no other task. SC-001: 1 of 1
- [x] T002 `docs/ideas/lab-radio.md`: the rows that the decisions of 2026-12-30 (spec.md "Clarifications") contradict, before code follows them: §3.3 "Segment fallback" (a missing ident), §3.7 "No silence" (pause, order of the fill, the rest of a cut episode), §9.2 "Stock" (its two times); version and changelog. Done in 4.2.0. The other sections follow in T144 (FR-012, FR-020, FR-021, FR-052, FR-054)

### Tests first

- [X] T003 [P] Contract tests, literal JSON, in `Tests/Contracts/HandoffRecordTests.cs` and `RunningOrderUnitsTests.cs`: every new field and value of contracts/records.md "Running order and fill order" and "As-run log", and `not_planned`; a new field that is unset is absent. A silence record has no entry index and must not count as the record that ends a block (`AsRunEntry.IsProgrammeLevel`). The case of the last enum members in `HandoffRecordTests.cs` (FR-014, FR-022)
- [X] T004 [P] SC-023, 6 of 6 and 3 of 3, in `Tests/Contracts/CompatibilityTests.cs`, literal files of the M10 build: a running order, an as-run log, an item store, an episode store with its archive, a fetch state and a pool of pairs are read; a news item, a pair and an episode that aired there count as aired (FR-014, FR-049)
- [X] T005 [P] Two writers at once, each on its own file: `Tests/Gate/GateResultLogTests.cs`, `Tests/News/PhraseIndexTests.cs` (no lost entry), `Tests/News/LastGoodBulletinStoreTests.cs` and `Tests/Director/AudioDownloaderTests.cs` (one id twice at once). In `Tests/Director/SpeechClientTests.cs`: two clients never have two calls open, and the budget of a call starts when its turn comes. The same in `Tests/Writer/WriterClientTests.cs`, for the writer host and for the translator; a call to one does not wait for the other (research.md R5) (FR-010)
- [X] T006 [P] New `Tests/Shared/Storage/JsonLinesTailTests.cs`: a torn line, an unfinished line, a line that cannot be read, a file that got shorter, and the count of complete reads. New `Tests/Playout/AsRunIndexTests.cs` and `Tests/Gate/GateResultIndexTests.cs`: each fact of data-model.md "As-run facts" from hand-written logs, equal to what `AsRunReader` and `GateResultLog` give today; whole records of 8 days; the ids of all programmes with a record (FR-024)

### Implementation

- [X] T007 `Contracts/AsRunEntry.cs`, `RunningOrder.cs`, `RunningOrderUnits.cs` and `SegmentResult.cs`: data-model.md "Records that change": `RunningOrderEntry.fill`, `RunningOrder.FillIndexBase`, `EntryKind.story`, `UnitKind.story`, `AsRunEntry.fill`, `AsRunEntry.seconds`, `AsRunEvent.silence`, `AsRunReason.paused`, `AsRunReason.nothing_fits`, `AsRunReason.not_running`, `SegmentReason.not_planned`. T003 passes
- [X] T008 [P] A lock for each shared file in `Director/Gate/GateResultLog.cs`, `Director/News/PhraseIndex.cs` and `LastGoodBulletin.cs`, one for each id in `Director/Speech/AudioDownloader.cs`, one for all calls in `Director/Speech/SpeechClient.cs`, one for each host in `Director/Writer/WriterClient.cs`, taken before the item budget starts. The clients and the downloader are built anew for each use, so their locks live in a singleton (`Director/DirectorApp.cs`). T005 passes (FR-010)
- [X] T009 New `Shared/Storage/JsonLinesTail.cs`: byte offset after the last whole line, line rules of research.md R7 (FR-024)
- [X] T010 New `Director/Playout/AsRunIndex.cs` in the place of `AsRunReader.cs`, and its callers: `Playout/AsRunLog.cs`, `MuteControl.cs`, `PlayoutService.cs`, `Podcast/EpisodeArchive.cs`, `EpisodeStock.cs`, `Source/ItemFilter.cs`, `StoryChoice.cs`, `Workflow/PairsExecutor.cs`, `PodcastCandidateExecutor.cs`, `Programme/PreparationRunner.cs`, `Station/`, `Display/DisplayStateBuilder.cs`. A running order whose records are older than 8 days gets no new record at a start. `Mcp/StationTools.cs` (`history`) reads the file itself until T117. The count of whole reads in `Tests/Playout/StartUpScanTests.cs` becomes 1. T004 and the first half of T006 pass (FR-014, FR-024, FR-049)
- [X] T011 New `Director/Gate/GateResultIndex.cs`, read by `Director/Station/GateDropRates.cs`; `ReadLatest` of `GateResultLog.cs` goes. T006 passes (FR-024)
- [X] T012 Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7); the only changed expectations are those of T003 (`HandoffRecordTests`) and T010 (`StartUpScanTests`)
- [X] T013 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the phase diff once against its tasks, the sections they cite and the constitution; each finding is fixed, recorded as a task in `specs/012-non-stop-radio/tasks.md`, or rejected with a one-line reason in the implement report; after a fix T012 runs again
- [X] T014 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete; staged by explicit path; message by AGENTS.md 8.7; `.githooks/pre-commit` runs; never pushed

**Checkpoint**: the user stories can start.

---

## Phase 2: User Story 1 - Blocks by a timetable, prepared while the radio plays (Priority: P1) 🎯 MVP

**Goal**: one workflow run for each block of a timetable, two at once beside the block on air, each with its own session, checkpoints and
recovery; pause and development runs; clean-up.

**Independent Test**: a broadcast day with a timetable, hand-written feeds and a fake clock; the director stops while one block is on air
and the next one is in preparation; the running orders and as-run records of every block are read.

Six steps, one commit at the end. The solution builds after every step; the whole test run is green after Steps 1, 5 and 6. In between,
the log names each red test with the later task that turns it green. A gap between blocks stays silent in this story, and this build does
not go to a board (plan.md "Implementation order").

### Step 1: timetable

- [X] T015 [P] [US1] New `Tests/Programme/TimetableTests.cs`: the blocks of a day with start, end and `last`; both days of a clock change, SC-002 2 of 2; a block that has no time on such a day is left out. SC-023, ids: those of a day sort in the order of air and none has the form of an earlier id, 0 exceptions (FR-002, FR-008)
- [X] T016 [P] [US1] SC-002 (1) to (14) in a new `Tests/Director/TimetableSettingsTests.cs`, (15) in `Tests/Source/FeedListSettingsTests.cs`, the start itself in `Tests/Startup/SettingsStartupTests.cs`: exit code 78, the key and never the value; an empty timetable starts and a missing one does not, 2 of 2. Beside them: two entries with the same index form, a gap in the indexes, an unknown field, an empty text together with entries; the values just inside each limit are valid. The new limits of `MinimumLength` and `Margin` in `ProgrammeSettingsTests.cs` and `DirectorSettingsTests.cs` (contracts/configuration.md) (FR-001, FR-006, FR-007, FR-050)
- [X] T017 [P] [US1] 16 cards in `Tests/Personas/PersonaCardsTests.cs`; the count of 16 in the four newsroom tests of plan.md "Changed expectations"; the skill of the new card on a test of T015 (FR-047)
- [X] T018 [US1] New `Director/Configuration/TimetableSettings.cs`, `Director/Programme/Timetable.cs` and `Block.cs`: data-model.md "Timetable and block": `Block.id`, `Block.broadcast day`, `Block.planned start`, `Block.end`, `Block.news`, `Block.pairs`, `Block.shows`, `Block.repeats`, `Block.last`; the id form in `ProgrammeIds.cs`; the limits in `ProgrammeSettings.cs` and `DirectorSettings.cs`; the reading of a local time moves from `ProgrammeSettings.cs` to `Shared/Configuration/SettingParser.cs`; a timetable in the configuration of the test hosts. T015 and T016 (1) to (14) pass (FR-001, FR-002, FR-006 to FR-008, FR-050)
- [X] T019 [P] [US1] `Director/Configuration/FeedListSettings.cs`: planned requests to a host with one fetch of a dated show for each news block. T016 (15) passes (FR-006)
- [X] T020 [P] [US1] `PersonaId.Timetable` in `Shared/Personas/PersonaId.cs` and new `Cards/timetable.json`, from the grounding and the role map: data-model.md "Persona state (M10, extended)" `Persona state.id`. Its reports come in T103. The constant of the name without a card leaves `Tests/Conventions/PeriodNameScanTests.cs`. T017 passes (FR-047)

### Step 2: choices of a block

- [X] T021 [P] [US1] SC-004, 7 of 7, in a new `Tests/Programme/ReservationsTests.cs`; (5) with an item, a pair and an episode, and an episode whose repeat is still to come is then free for fill only; (7) with two preparations held at the same moment. Beside them: a step that runs again takes the place of its own claims; a damaged choice file starts the choices again; a choice file without a checkpoint; a development run holds too (FR-011)
- [X] T022 [P] [US1] SC-003 (1), (4), (5) and (10) for planned episodes, in `Tests/Podcast/EpisodeChoiceTests.cs`: the turn with held episodes, the replay inside the show, the count of starts of data-model.md "Starts of an episode on a broadcast day". Beside them: failed twice, a show that never played, a named show (FR-003, FR-005)
- [X] T023 [P] [US1] SC-003 (2), (3) and (6) to (9) in `Tests/Workflow/PodcastCandidateExecutorTests.cs`: several episodes in one block; at most 2 requests in one preparation, also over a restart; the repeat without fill and dated shows; the counts of `Tests/Newsroom/RecordingReportTests.cs` with several episodes. SC-012 (6) in `Tests/Podcast/EpisodeArchiveTests.cs`: an episode that a coming repeat needs stays (FR-003, FR-004, FR-026)
- [X] T024 [P] [US1] A block without news and one without pairs: each branch gives its one result `not_planned` at once, in `Tests/Workflow/ProgrammeWorkflowTests.cs`, `NewsExecutorTests.cs` and `PairsExecutorTests.cs`; a held news item is not chosen, in `Tests/Source/ItemFilterTests.cs`, nor by the second run of `ProgrammeWorkflowTests.cs` and `ReplayPreparationTests.cs`. SC-003 (11) in `Tests/Pairs/PairRotationTests.cs`: the pairs of a repeat are others; a held pair counts as an airing now (FR-001, FR-004, FR-011)
- [X] T025 [P] [US1] `Tests/Workflow/RunningOrderExecutorTests.cs`: ident, news, pairs, episodes in this order, each episode with its link; the sign-off in the last block only; when the running order is written its entries take the place of the claims (FR-001, FR-011, FR-018)
- [X] T026 [US1] New `Director/Programme/Reservations.cs`, with its path in `Director/Storage/StateRootPaths.cs`: data-model.md "Reservations": `Choice file.block_id`, `Choice file.block`, `Choice file.items`, `Choice file.pairs`, `Choice file.episodes`, `Choice file.downloads`; one lock, no request inside it (research.md R4). T021 passes (FR-005, FR-011)
- [X] T027 [US1] `Director/Workflow/PrepareProgramme.cs` carries the block; `SelectExecutor.cs`, `NewsExecutor.cs`, `PairsExecutor.cs` and `Director/Source/ItemFilter.cs` choose and claim through `Reservations`; `not_planned`; the graph stays (research.md R8). T024 passes (FR-001, FR-009, FR-011)
- [X] T028 [US1] `Director/Podcast/EpisodeChoice.cs`, still without input and output, and `Director/Workflow/PodcastCandidateExecutor.cs`: data-model.md "Episodes of a block", the repeat, the time left. T022 and T023 pass but for the archive (FR-003 to FR-005)
- [X] T029 [US1] `Director/Podcast/EpisodeArchive.cs` removes under the lock of `Reservations` and keeps what a block holds or a coming repeat needs. SC-012 (6) passes (FR-026)
- [X] T030 [US1] `Director/Workflow/RunningOrderExecutor.cs`: several episodes, sign-off in the last block. T025 passes (FR-001, FR-018)

### Step 3: two preparations

- [X] T031 [P] [US1] `Tests/Programme/PreparationSchedulerTests.cs`: the start at planned start minus lead, also while a block plays; two places, the third block waits and starts in its order; `missed_slot` at its limit and one second before it; the next broadcast day; an empty timetable (FR-007, FR-010)
- [X] T032 [P] [US1] SC-005, 2 of 2, in `Tests/Programme/PreparationRunnerTests.cs`: one of two runs fails or is cancelled, and the other one has the running order and the checkpoints that it has alone. Beside them: the second start of a running id is refused; start limit and time limit for each block, with `PreparationCounterTests.cs`; in `Tests/Telemetry/ProgrammeTraceTests.cs` each run in a trace of its own. In `Tests/Programme/ResumeTests.cs`: unfinished runs in the order of air, two at a time; a folder of another build, or of a block that is gone from the timetable or has another end, part or show there, is deleted, and the changed block is prepared again. Ids and ends of blocks in `Tests/EndToEnd/WriterAcrossHostsTests.cs` and its fixture `Tests/Fixtures/running-orders/in-process-writer.json` (FR-008 to FR-010, FR-012, FR-013)
- [X] T033 [US1] `Director/Programme/PreparationScheduler.cs`, `PreparationRunner.cs` (set of the running ids, one activity for each run) and `CheckpointStore.cs` (research.md R1, R5). T031 and T032 pass (FR-009, FR-010, FR-012, FR-013)

### Step 4: playout from block to block

- [X] T034 [P] [US1] `Tests/Playout/PlayoutServiceTests.cs`, `PlayoutRestartTests.cs` and `StartUpScanTests.cs`: each block starts at its planned time with its own as-run records; at a restart the present block goes on by the rules of M5. SC-005, a director that was off during two whole blocks: 1 of 1. Beside it: `hard_out` for the open entries and `missed_slot` for a block without a running order; an earlier broadcast day only with a running order; an old running order of the M10 build gets no new record; after a change of the timetable a written running order airs up to the new end, and one of a block that is gone is closed (FR-012, FR-014)
- [X] T035 [P] [US1] SC-018, the build of Story 1, 2 of 2, in `Tests/Playout/MuteTests.cs`; in `MuteRestartTests.cs`, `MuteStateTests.cs` and `Tests/LanPage/PageMuteTests.cs`: the mute lasts over a restart and ends at `unmute`, at the end of the broadcast day or of a development run (FR-015)
- [X] T036 [P] [US1] SC-002 (16), the old slot setting, in `Tests/Director/ProgrammeSettingsTests.cs`; `Tests/Programme/ProgrammeClockTests.cs` without the slot; `Tests/Source/PodcastFetchScheduleTests.cs`: one fetch of each podcast feed before the first preparation of the day; `Tests/Station/CurrentProgrammeTests.cs`: page, display and `status` name the block on air (FR-002, FR-007)
- [X] T037 [US1] SC-005 in `Tests/Programme/KillAndResumeTests.cs`: 5 of 5 kills with one block on air and the next in preparation, 3 of 3 with two preparations at once, each at the step that the criterion names; one running order for each block, 0 duplicate records, 0 content entries played twice (FR-009, FR-012)
- [X] T038 [US1] New `Director/Programme/BroadcastControl.cs` (timetable or nothing; pause and development run in Step 5) and `Director/Playout/BlockPlayer.cs`; `PlayoutService.cs` is the loop over the day without a queue of ids (research.md R10); `ProgrammeGate.cs` and its tests go. T034 passes (FR-009, FR-012, FR-014)
- [X] T039 [US1] `Director/Playout/MuteControl.cs` follows the broadcast day, not a programme. T035 passes (FR-015)
- [X] T040 [US1] The other users of gate and slot: `Director/Podcast/EpisodeStock.cs` (until T068 only after the last block of the day), `Station/CurrentProgramme.cs`, `Station/StationStatus.cs`, `Display/DisplayStateBuilder.cs`, `Source/FeedSourceService.cs`, `Programme/ProgrammeClock.cs`; the slot leaves `Configuration/ProgrammeSettings.cs` and stops the start when it is still set. T036 and T037 pass (FR-002, FR-007, FR-053)

### Step 5: pause and development run

- [X] T041 [P] [US1] SC-026 (1) to (9) in a new `Tests/Programme/BroadcastControlTests.cs` and `ControlRoutesTests.cs`, replies as literal JSON of contracts/control-routes.md. Beside them: a repeated pause keeps `since`; a pause with an empty timetable has the state `paused`, after the resume `none`; a file that cannot be written gives 500 and changes nothing; a pause file that cannot be read holds the broadcast; no log line has a token (FR-054)
- [X] T042 [P] [US1] SC-006 (1) to (8) in `Tests/Programme/DevelopmentTriggerTests.cs`. Beside them: the reply with its blocks; the order of the checks 400, `off_air`, `busy`; no numbers near the end of the window; 1 and 6 blocks, 5 and 60 minutes, 120 minutes are valid; no extra fetch of a feed; a run file that cannot be read counts as none (FR-016)
- [X] T043 [US1] Pause and resume in `Director/Programme/BroadcastControl.cs` and new `ControlRoutes.cs`: data-model.md "What may air", `Broadcast.state`, `Pause.since`; playout, scheduler, resume of a preparation and stock ask before each new piece of work (research.md R6). T041 passes (FR-012, FR-054)
- [X] T044 [US1] `Director/Programme/DevelopmentTrigger.cs` and `BroadcastControl.cs`: data-model.md "What may air": `Development run.requested_at`, `Development run.minutes`, `Development run.feed_id`, `Development run.blocks`; the first two blocks are prepared at once; the time limit is the end of the block, and `missed_slot` does not apply. T042 passes (FR-016)

### Step 6: clean-up

- [X] T045 [P] [US1] SC-007 (1) to (6), the director, in a new `Tests/Programme/StateCleanupTests.cs` over 40 simulated days: 7 and 30 days with the file just inside and just outside; unfinished files stay; running orders of M1 to M10 go too. Beside them: without a readable pool of pairs no audio file is removed (FR-013)
- [X] T046 [P] [US1] SC-007 (3), the speech host, in `SpeechTests/Storage/AudioStoreTests.cs`: a use sets the write time; a file unused for 30 days goes; the same text is spoken again (FR-013)
- [X] T047 [US1] New `Director/Programme/StateCleanup.cs`, at start-up and after each broadcast day; each use of a speech file sets its write time (research.md R19). Until T055 the fixed phrases are the ident and the sign-off. T045 passes (FR-013)
- [X] T048 [P] [US1] `src/LabRadio.Speech.Host/Storage/AudioStore.cs` and `Program.cs`: last use and clean-up, GPL header, nothing of the director named. T046 passes (FR-013)
- [X] T049 [US1] Cards that this story makes untrue, against the code: `Cards/podcast_choice.json` (the timetable names its shows), `item_filter.json` (scheduled blocks, held items), `story_choice.json` (scheduled blocks), `playout.json`; their skill tests. `deploy/labradio.env.example`: the timetable keys, no slot, the comments on the new limits (FR-047, FR-050, FR-052)
- [X] T050 [US1] Delivery gate of User Story 1 with `scripts/verify.sh` (as T012); the changed expectations are rows of this story only
- [X] T051 [US1] Review gate of User Story 1, findings in `specs/012-non-stop-radio/tasks.md` (as T013); it also asks for each lock what it holds and for how long
- [X] T052 [US1] Commit of User Story 1 with a complete `THIRD-PARTY-NOTICES.md` (as T014)

**Checkpoint**: the MAF concept of the milestone runs in tests: overlapping runs with their own recovery.

---

## Phase 3: User Story 2 - No silence between the blocks (Priority: P2)

**Goal**: every gap in the window is closed with recorded material, or written down with its reason.

**Independent Test**: whole windows on a fake clock with one fault at a time; every gap between an `ended` and the next `started` record is
read.

Stories are not there yet: `FillChoice` knows episodes and pairs until Phase 8.

### Step 1: phrases and choice of the fill

- [X] T053 [P] [US2] New `Tests/Continuity/StationPhrasesTests.cs`: all fixed phrases are made in the background, at start-up and when one is missing; a link is given only when its file is there; asking for one never calls the speech host (FR-021)
- [X] T054 [P] [US2] New `Tests/Continuity/FillChoiceTests.cs`, from data-model.md "Fill": SC-010 (1), (2), (3), (5), (9) and (11), the choice of (6), and SC-003 (10) with fill. Beside them: a held episode; one that failed in two runs; the time that the sign-off keeps free; what may play before the ident (FR-005, FR-020, FR-021)
- [X] T055 [US2] New `Director/Continuity/StationPhrases.cs`; `Director/Programme/StateCleanup.cs` takes its list. T053 passes (FR-013, FR-021)
- [X] T056 [US2] New `Director/Continuity/FillChoice.cs`, without input and output but for the check of the file, so that the dry run can use it. T054 passes (FR-005, FR-020)

### Step 2: planned fill

- [X] T057 [US2] `Tests/Workflow/RunningOrderExecutorTests.cs` and `Tests/Playout/UnitFitTests.cs`: fill until no piece fits; its entries have the mark `fill`; the last block keeps the sign-off free; a block whose parts are all left out has a running order of ident and fill, and none, `content_omitted`, when no piece of fill is there either; without an ident a running order that lacks that entry; the free pairs of `Tests/Programme/PairsFailureCaseTests.cs`; planning by play limit, then by real length (research.md R9) (FR-002, FR-018, FR-019, FR-021)
- [X] T058 [US2] `Director/Workflow/RunningOrderExecutor.cs` and `Director/Playout/UnitFit.cs`. T057 passes, with the cases of `FailureCaseTests`, `BranchFaultTests`, `NewsRoutingTests` and `PairsFailureCaseTests` that now end with fill (FR-019)

### Step 3: playout without a gap

- [X] T059 [P] [US2] New `Tests/Playout/GapFillerTests.cs`: SC-010 (6), (7) and (8); after a skipped or failed entry; a failed block; a late block that starts after one piece; after a restart; after a resume (FR-054). In `Tests/Workflow/RunningOrderStoreTests.cs` the fill order: indexes from 100,000, one unit at a time, read again after a restart, never listed as a block (`RunningOrderStore.ProgrammeIds`) (FR-019 to FR-021, FR-054)
- [X] T060 [US2] Change of block in `Tests/Playout/PlayoutServiceTests.cs` and `HardOutTests.cs`: no lead-in and no probe unless an entry failed just before; at most 60 s early and never earlier; the ident opens each block, one with only fill and a late one again; a block with nothing to play has no ident, the last one ident and sign-off; the sign-off once, at most 60 s before the end, also after a failed last block, with the cases of `PairsPlayoutTests.cs`, `PodcastPlayoutTests.cs`, `M1RunningOrderTests.cs` and `M2RunningOrderTests.cs` (FR-017, FR-018)
- [X] T061 [US2] Missing ident in `Tests/Playout/PlayoutServiceTests.cs`: SC-010 (10) and (14); an ident that the running order lacks airs from the fill order once its file is there, and the news follows; what it kept off the air has the reason `ident_unavailable` (FR-018, FR-021)
- [X] T062 [P] [US2] The sink in `Tests/Playout/CrashRestartTests.cs`, `StartedRecordTests.cs`, `PodcastPlayoutTests.cs` and `PlayoutCueTests.cs`: the probe goes on to the end of the window whatever still fits; when the sink is back, units that fit, then fill, and the next block on time (FR-023)
- [X] T063 [P] [US2] New `Tests/Playout/SilenceRecorderTests.cs`: 10 s give no record and more than 10 s give one; one silence over several blocks is one record; one for each reason of contracts/records.md; a pause, and a director that was off, give one for each broadcast day, inside its window; an empty timetable gives none, and the wait before the first entry of a development run none of its own; a crash in a long episode starts it at the last touch of `playout/on-air`; the end of the window (FR-022)
- [X] T064 [US2] New `Director/Playout/GapFiller.cs`; the fill order in `Director/Workflow/RunningOrderStore.cs` and `Director/Storage/StateRootPaths.cs`: data-model.md "Records that change", `RunningOrder.programme_id` and `RunningOrderEntry.fill`. T059 passes (FR-019 to FR-021)
- [X] T065 [US2] `Director/Playout/BlockPlayer.cs`, `PlayoutService.cs` and `AsRunLog.cs` (a block-level record beside records of fill). T060 to T062 pass (FR-017, FR-018, FR-021, FR-023, FR-053)
- [X] T066 [US2] New `Director/Playout/SilenceRecorder.cs` and the touch of `playout/on-air` every 10 s: `AsRunEntry.seconds` of data-model.md "Records that change". T063 passes (FR-022). Before the first silence record is written: `PlayoutService.cs`, `AsRunLog.cs`, `Display/DisplayStateBuilder.cs` and `Station/CurrentProgramme.cs` take any record of a block as "has aired or ended", and `Podcast/EpisodeStock.cs` takes the time of the latest record as the end; a silence must count for neither, each with a test

### Step 4: stock in the broadcast

- [X] T067 [P] [US2] SC-012 (1) to (5) and (7) in `Tests/Podcast/EpisodeStockTests.cs`; no stock with an empty timetable or after a pause; downloads counted for each UTC day, those of the preparations included. 60 downloads a day are valid and 61 are not, in `Tests/Startup/ArchiveSettingsTests.cs` (FR-025, FR-054)
- [X] T068 [US2] `Director/Podcast/EpisodeStock.cs` and `Director/Configuration/ArchiveSettings.cs` (research.md R13). T067 passes (FR-025)

### Step 5: dry run

- [X] T069 [P] [US2] New `Tests/Programme/DryRunTests.cs`: the report of data-model.md "Dry run report" for a hand-written state root; SC-001, 0 requests and 0 changed files, write times included; exit codes 0 and 78. Beside them: a damaged episode store, an episode that states no length, the two parts of the gate just met and just missed (FR-027)
- [X] T070 [US2] New `Director/Programme/DryRun.cs`, started by `--dry-run` in `Director/Program.cs`: no hosted service, no HTTP client, no write check (research.md R14). T069 passes (FR-027)

### Step 6: whole windows and faults

- [X] T071 [US2] SC-008, 3 of 3 windows, in a new `Tests/EndToEnd/BroadcastDayTests.cs`: gaps, starts, ident, sign-off and requests; the two counts of repeated news follow in T090. SC-011: complete reads of each log, 3 of 3 (FR-017, FR-018, FR-022, FR-024)
- [X] T072 [US2] SC-009, 10 of 10 faults, in a new `Tests/EndToEnd/BroadcastFaultTests.cs`, (9) without the NHK part until T090. Beside them: a damaged running order in the state root, whose block is filled (FR-012, FR-019, FR-022, FR-023)
- [X] T073 [US2] Cards against the code: `Cards/continuity.json` (fill, recovery, pause; its limit on a missing opening line is untrue now), `recordings.json` (supply of fill, stock), `playout.json`; new skills with their tests. `deploy/labradio.env.example`: limits of margin and stock (FR-047, FR-052)
- [X] T074 [US2] Delivery gate of User Story 2 with `scripts/verify.sh` (as T012)
- [X] T075 [US2] Review gate of User Story 2, findings in `specs/012-non-stop-radio/tasks.md` (as T013)
- [X] T076 [US2] Commit of User Story 2 with a complete `THIRD-PARTY-NOTICES.md` (as T014)

**Checkpoint**: a useful stop; Stories 1 and 2 give a non-stop broadcast.

---

## Phase 4: Board, first part

Starts after T076 and after the review of the commits so far (`cupid:review`, the hook after implement), with a build from a clean
checkout. Phase 5 can go on beside it. A fault goes through the bug extension.

- [X] T077 (stop) [US2] Update of the director board by quickstart.md §3, the new speech host too: the timetable in the copy of the environment file, then the dry run, SC-001 2 of 2, 0 requests, 0 changed files; then copies for the rollback, the build, the start. It waits until the board is free and the archive holds 21 hours; on a miss the M10 build stays and goes on filling (FR-007, FR-027, FR-049)
- [X] T078 (stop) [US1] Pause, development run and resume by quickstart.md §4, after T077. SC-026, board part: 1 of 1 (FR-016, FR-054)
- [X] T079 (stop) [US2] Six short blocks with a restart by quickstart.md §5, after T078. SC-020: 6 of 6 blocks, 0 failed entries. SC-011: 3 of 3 starts with the logs of a simulated year, made by an untracked generator under `spikes/`, whose SHA-256 goes into the implement report and T154. A failed entry while speech is made needs a decision (plan.md "Risks") (FR-012, FR-017, FR-024)

**Checkpoint**: the radio plays all day on the board.

---

## Phase 5: User Story 3 - News through the day (Priority: P3)

**Goal**: up to four news blocks a day without a story twice, and the newest NHK bulletin when there is no new story.

**Independent Test**: four news blocks of one day from hand-written feeds on a fake clock; their stories and the request log of the NHK host.

### Tests first

- [X] T080 [P] [US3] SC-013 (1) and (2) in `Tests/Source/ItemFilterTests.cs`, (3) to (5) in `StoryChoiceTests.cs`, for headlines from Japanese too in `JapaneseHeadlinesTests.cs`; (3) also in `Tests/Workflow/SelectExecutorTests.cs`, with the calls that the writer got, and a news feed whose items were all dropped, which gives way to the next feed; an item that a time limit, a translator or the speech host lost may come again; a drop in a development run counts, also in `Tests/Workflow/ReplayPreparationTests.cs` (FR-028, FR-029)
- [X] T081 [P] [US3] SC-013 (8), (9) and (10) in `Tests/News/LastGoodBulletinTests.cs` and `Tests/Workflow/NewsRoutingTests.cs`; a bulletin with an item that another block holds does not air (FR-030)
- [X] T082 [P] [US3] SC-013 (6) and (7) in `Tests/Workflow/PodcastCandidateExecutorTests.cs`; a dated show in no block without news and not beside a bulletin with stories; its download counts among the 2, its length in the time left. Its place before the pairs, in `RunningOrderExecutorTests.cs` (FR-030)
- [X] T083 [P] [US3] SC-014, 4 of 4, in `Tests/Source/PodcastFetchScheduleTests.cs`; a lasting show once a day; the one fetch after a hold; no second request for the block that `last_fetch_for` names, also after a restart. An M10 state with `last_programme_day`, in `FetchStateStoreTests.cs`; its cases in `HostFetchFeedTests.cs` and `Tests/Contracts/CompatibilityTests.cs` (FR-031, FR-049)
- [X] T084 [P] [US3] SC-013 (11) in `Tests/Workflow/NewsExecutorTests.cs`, for a line of the bulletin and for the attribution of the headlines, with the log line, and in `Tests/Newsroom/NewsReportTests.cs` (FR-032)

### Implementation

- [X] T085 [US3] `Director/Source/StoryChoice.cs` leaves out the dropped ids of `GateResultIndex`, for headlines from Japanese too; `ItemFilter.cs` stays as T027 left it (research.md R15). T080 passes (FR-028, FR-029)
- [X] T086 [P] [US3] `Director/Workflow/LastGoodBulletinExecutor.cs`. T081 passes (FR-030)
- [X] T087 [US3] `Director/Workflow/PodcastCandidateExecutor.cs` takes the newest bulletin when the news result is omitted, and `RunningOrderExecutor.cs` puts it before the pairs (research.md R8). T082 passes (FR-030)
- [X] T088 [P] [US3] `Director/Source/FeedSourceService.cs`, `FetchEtiquette.cs` and `FetchStateStore.cs`: due times for each news block; `FeedFetchState.last_fetch_for` of data-model.md "Records that change". With no news block a dated show gets no fetch, as `FeedListSettings` counts it. T083 passes (FR-031)
- [X] T089 [P] [US3] `Director/Workflow/NewsExecutor.cs`: a spoken line airs when the phrase index cannot be written. T084 passes (FR-032)
- [X] T090 [US3] Four news blocks of one day in `Tests/EndToEnd/BroadcastDayTests.cs`: no story twice. The two counts of SC-008, 0 repeated news items and 0 repeated NHK bulletins, in its 3 windows; SC-009 (9) with no new NHK bulletin in `BroadcastFaultTests.cs` (FR-028, FR-030)
- [X] T091 [US3] Cards against the code: `Cards/story_choice.json` (each news block, memory of dropped items, the bulletin that aired), `podcast_choice.json` (the NHK bulletin), `feed_intake.json`; their skill tests (FR-047)
- [X] T092 [US3] Delivery gate of User Story 3 with `scripts/verify.sh` (as T012)
- [X] T093 [US3] Review gate of User Story 3, findings in `specs/012-non-stop-radio/tasks.md` (as T013)
- [X] T094 [US3] Commit of User Story 3 with a complete `THIRD-PARTY-NOTICES.md` (as T014)

**Checkpoint**: a useful stop.

---

## Phase 6: User Story 4 - The station surfaces follow the blocks (Priority: P4)

**Goal**: page, display and newsroom show the block on air and the day; an audio output agent of its own has mute and level.

**Independent Test**: a simulated day compared on three surfaces with the as-run log; on the board mute and unmute from the display, then
the agent stops.

One commit at the end. The old mute goes only in Step 7, so no state of the branch is without one.

### Step 1: one source for the three surfaces

- [X] T095 [US4] New `Tests/Station/StationDayTests.cs`: each row of data-model.md "State of a block" with its reason; before the first and after the last block; an empty timetable; a pause, also with an empty timetable; a development run; time filled and time silent, a silence that still lasts included; when playout has no block, a block of now that was skipped or is late stands before a block of the day that has aired or is ready (FR-033, FR-037)
- [X] T096 [US4] New `Director/Station/StationDay.cs` in the place of `CurrentProgramme.cs`: data-model.md "State of a block", `Block.state`. T095 passes (FR-033)

### Step 2: page and display

- [X] T097 [P] [US4] SC-015 (1) to (6), and (9) and (10) for the page, in `Tests/LanPage/PageStateTests.cs` and `AudioRouteTests.cs`: contracts/station-surfaces.md "LAN page"; the audio route serves the entries of the block on air only, fill included (FR-033)
- [X] T098 [P] [US4] SC-015 (7) and (8), and (9) and (10) for the display, in `Tests/Display/DisplayStateTests.cs`, `NextStartTests.cs` and `ScreenTests.cs`; the field `paused` as literal JSON in `Tests/Contracts/DisplayRecordTests.cs` (FR-034)
- [X] T099 [P] [US4] `Director/LanPage/PageRenderer.cs` and `LanPageRoutes.cs`. T097 passes (FR-033)
- [X] T100 [US4] `Contracts/DisplayState.cs`, `Director/Display/DisplayStateBuilder.cs` and `src/LabRadio.Display/Screen.cs`. T098 passes (FR-034)

### Step 3: newsroom

- [X] T101 [P] [US4] SC-016 in `Tests/Newsroom/PersonaStatesTests.cs`, `PlayoutReportTests.cs` and `NewsroomStreamTests.cs`: 16 of 16 personas in a recorded day, the block of every persona at 5 of 5 moments, the start of a preparation leaves the Programme Engineer unchanged 1 of 1, two clients 1 of 1, 0 fetched texts. The six fields in `NewsroomWireTests.cs` and in `Tests/Support/NewsroomChanges.cs`, with the classes that read it; the resets of data-model.md "Persona state (M10, extended)" in `NewsroomStatusTests.cs` (FR-035, FR-036)
- [X] T102 [P] [US4] SC-017: accepted requests of the LAN page, the newsroom page and the stream write 0 "refused" lines, and a refused one writes one, in `Tests/ServiceDefaults/ControlTokenAuthenticationTests.cs` and `Tests/Newsroom/NewsroomTrustTests.cs`; the ninth client reads that all places are taken, 1 of 1, in `PageScriptTests.cs`; the block of a persona on the page (FR-043)
- [X] T103 [US4] `Director/Newsroom/NewsroomStatus.cs` and `PersonaWork.cs`: data-model.md `Persona state.block`, a handle with the block id that the steps pass on (research.md R16), resets and counts of FR-036; the reports in `Director/Workflow/`, `Podcast/`, `Playout/`, `Speech/SpeechClient.cs` and `Programme/Timetable.cs` or its caller. T101 passes (FR-035, FR-036)
- [X] T104 [P] [US4] `src/LabRadio.ServiceDefaults/Authentication/ControlTokenAuthenticationHandler.cs` (the line moves to the challenge); `Director/Newsroom/Page/source.js`, `page.js` and `NewsroomPage.cs`. T102 passes (FR-035, FR-043)

### Step 4: status route

- [X] T105 [US4] The reply of contracts/control-routes.md "`GET /control/status`" as literal JSON, schema version 6, in `StatusContractTests.cs`, `StatusHealthTests.cs`, `StatusPlayoutTests.cs`, `StatusProgrammeTests.cs`, `StatusSegmentsTests.cs` and `ToolReplyLeakTests.cs`, which move from `Tests/Mcp/` to `Tests/Station/`. SC-017, the status route: 4 of 4 refusals (FR-037)
- [X] T106 [US4] `Director/Station/StationStatus.cs` with `StatusReply` from `Director/Mcp/`, the route in `Director/Programme/ControlRoutes.cs`; the path of the moved file in `Tests/Conventions/PeriodNameScanTests.cs`. T105 passes (FR-037)

### Step 5: audio output agent

- [X] T107 [US4] New project `AudioOutput/LabRadio.AudioOutput.Host.csproj` in `LabRadio.slnx` and in `Tests/LabRadio.Tests.csproj`; `ModelContextProtocol.Core` and the label in `Directory.Packages.props`; the licences are read in the packages, and `THIRD-PARTY-NOTICES.md` gets the rows of plan.md "New packages" (FR-038, FR-052)
- [X] T108 [P] [US4] Contract test on the wire in a new `Tests/AudioOutput/SpeakerToolsTests.cs`: SC-019 (2), (3) and (8), and the three error codes of contracts/audio-output-agent.md; the text `"50"` as a level; two calls at once; `state` while the sink command hangs; what the log says. `Tests/Conventions/SinkAccessScanTests.cs` names the classes of the agent (FR-038, FR-039)
- [X] T109 [P] [US4] SC-017 in a new `Tests/AudioOutput/AudioOutputTrustTests.cs`: the agent refuses 6 of 6 credentials; its token is refused on every route that needs a credential, 0 exceptions, in `Tests/Newsroom/RouteSweepTests.cs`, `Tests/WriterHost/WriterRoutesTests.cs` and `SpeechTests/Hosting/RouteSweepTests.cs`; 0 secrets in logs. New `AudioOutputSettingsTests.cs`: every key missing and invalid, a token that is missing or too short 2 of the 4 of SC-017, loopback when no address is given, `Kestrel:Endpoints` absent (FR-041, FR-050)
- [X] T110 [P] [US4] SC-019 (4) to (7) in a new `Tests/AudioOutput/SpeakerStateTests.cs`, a fake clock and a scripted sink: every row of the event table of data-model.md "Speaker state"; another default sink; the set time on both days of a clock change; a mute set at that very minute; a state file that cannot be read (FR-039, FR-040)
- [X] T111 [US4] What director and agent both need moves to `Shared/Configuration/` and stays declared once: the DST rule of `Director/Programme/ProgrammeClock.cs`, the reading of a time zone, the check of a node name of `DirectorSettings.cs`, the least length of a token. The tests of the director stay green (FR-040, FR-041)
- [X] T112 [US4] `AudioOutput/`: settings, token scheme, program and the four tools over stateless HTTP (research.md R17, R18). T109 passes for the agent; T108 waits for the sink commands of T113 (FR-038, FR-041, FR-050)
- [X] T113 [US4] `AudioOutput/`: sink commands with one limit for a whole call, the look every 2 s, the state file and the set time: data-model.md "Speaker state": `Speaker state.level`, `Speaker state.muted`, `Speaker state.connected`, `State file.muted_at`, `State file.level`; new `Contracts/SpeakerState.cs`. T108 and T110 pass (FR-038 to FR-040)
- [X] T157 [US4] A missing or invalid setting ends director, writer and speech host with exit code 78 and one line that names the key, as contracts/configuration.md says; today the web server reads the checked settings while the host is built, and each of the three ends with an unhandled exception. Tests with the real server, one for each host; `src/LabRadio.ServiceDefaults/Configuration/HostSettingsExtensions.cs` and `Director/DirectorApp.cs` (found while T112 was built)

### Step 6: display as its client

- [X] T114 [P] [US4] SC-019 (9) and the display without a button, 1 of 1, in a new `Tests/Display/SpeakerClientTests.cs`: the table of contracts/station-surfaces.md "Mute button"; the first connection fails; a call that hangs; the agent restarts; the director is lost and the button stays. In `DisplaySettingsTests.cs`: the address, and the token missing or equal to the control token, the other 2 of the 4 of SC-017 (FR-041, FR-042, FR-050)
- [X] T115 [US4] New `src/LabRadio.Display/SpeakerClient.cs`; `DisplaySettings.cs`, `Screen.cs`, `ScreenView.cs`, `Program.cs`; the touch leaves `DirectorClient.cs`. T114 passes (FR-042)

### Step 7: the old ways go

- [X] T116 [US4] SC-017, 3 of 3: `/mcp` and both mute routes of the director give 404, in `Tests/Newsroom/RouteSweepTests.cs`; the start with the two old keys set, in `Tests/Startup/SettingsStartupTests.cs`; a search finds no class of the director that changes a mute or a level (FR-037, FR-042)
- [X] T117 [US4] One change: `Director/Mcp/`, `Configuration/McpSettings.cs`, `Playout/MuteControl.cs`, `MuteStore.cs`, the sink commands of `PwPlayPlayer.cs` and `IAudioPlayer.cs`, the mute routes of `Display/DisplayRoutes.cs`, `SinkControlTimeout`, the mute fields of `Contracts/DisplayState.cs` and `DisplayMuteReply.cs`, the MCP package of the director; an old `playout/mute.json` is deleted. Tests: the rows FR-037 and FR-042 of plan.md; the rules for the sink move to T108 and T110. T116 passes (FR-037, FR-042, FR-053)
- [X] T118 [US4] SC-019, 3 of 3, in a new `Tests/EndToEnd/AudioOutputIsolationTests.cs`: running orders and as-run records of a window are the same with the agent, without it, with one that stops and with one that hangs; the director makes 0 changes of mute or level (FR-042)
- [X] T119 [P] [US4] New `deploy/systemd/labradio-audio-output.service` and `Tests/Deploy/AudioOutputUnitTests.cs`; the keys of agent and display in `deploy/labradio.env.example`, with the rule between the two time limits, and without the removed keys (FR-038, FR-050, FR-052)
- [X] T120 [US4] Cards against the code: `Cards/playout.json`, `as_run_record.json`, `timetable.json`; every card that names mute, `status` or a programme (FR-047)
- [X] T121 [US4] Delivery gate of User Story 4 with `scripts/verify.sh` (as T012)
- [X] T122 [US4] Review gate of User Story 4, findings in `specs/012-non-stop-radio/tasks.md` (as T013)
- [X] T123 [US4] Commit of User Story 4 with a complete `THIRD-PARTY-NOTICES.md` (as T014)

**Checkpoint**: a useful stop.

---

## Phase 7: Board, second part

Starts after T123, T079 and the review of the commits so far, with a build from a clean checkout.

- [X] T124 (stop) [US4] quickstart.md §6, steps 1 and 2: copies for the rollback; director, agent and display together, each with its environment file, never two programs that set the mute; processor time of the agent over 10 minutes, a record with no pass limit. It waits until the board is free (FR-038, FR-041, FR-050)
- [X] T125 (stop) [US4] quickstart.md §6, steps 3 and 4, after T124. All 11 rows of the table. SC-018: 6 of 6 (rows 1 to 6). SC-019: (1) (row 7); rows 1 and 8 to 11 show (4) to (7), (9) and the missing button again on the device (FR-039, FR-040, FR-042)
- [X] T126 (stop) [US4] quickstart.md §7, after T124. SC-017 on the board; 0 secrets and 0 "refused" lines of accepted requests in the logs of the day (FR-037, FR-041, FR-043)
- [X] T127 (stop) [US4] quickstart.md §8, with a development run of six short blocks, after T124. SC-015 and SC-016 beside the as-run log: 5 of 5 moments (FR-033 to FR-035)

---

## Phase 8: User Story 5 - Stories for children (Priority: P5)

**Goal**: recorded stories in Japanese join the fill.

**Independent Test**: an import from a fake host, then a simulated block with a gap that no episode fits.

T128 decides: when the terms forbid the use, T131 to T137 and T141 are closed as not applicable with the reason; T129 and T130 stay.
SC-010 then counts 11 cases, and SC-007 (5) the pair clips.

- [X] T128 (stop) [US5] The terms of the audio host read by hand, before any request to it: date, clauses and decision in `docs/research/lab-radio-research.md`. SC-021, terms: 1 of 1 (FR-044)

### Tests first

- [X] T129 [P] [US5] SC-021 (1) in `Tests/Import/ClipFetchPolicyTests.cs`: a redirect that robots.txt disallows gets no request, on every hop, for pair clips and for stories (FR-045)
- [X] T130 [US5] `src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs`: the check of each hop. T129 passes for pair clips (FR-045)
- [X] T131 [P] [US5] SC-021 (2), (3) and (4) in a new `Tests/Import/StoryImportTests.cs` against a fake host: a recording longer than 60 s is stored whole; two hosts, each with robots.txt and state of its own; the report names each story that was left out. The two new keys in `ImportSettingsTests.cs` (contracts/configuration.md) (FR-045, FR-050). The check of each hop holds for the requests of the stories too: `ClipFetchPolicy.cs` asks robots.txt by the kind of the request, so a new kind without it must fail a test
- [X] T132 [P] [US5] New `Tests/Stories/StoryStoreTests.cs`: a line with a missing field, a repeated id, a missing or damaged file. SC-010 (4), (12) and (13) in `Tests/Continuity/FillChoiceTests.cs`; SC-021 (5) and the announcement in `Tests/Playout/GapFillerTests.cs`; a story on page and display: title, credit, link, room speaker only; the clean-up keeps every story, SC-007 (5) (FR-020, FR-033, FR-034, FR-046)

### Implementation

- [X] T133 [US5] `src/LabRadio.Pairs.Import/`: the command `stories` in `Program.cs` and a new `StoryImport.cs`; the limit of `Audio/FfmpegLoudness.cs` as a parameter; hosts from the list in `Fetch/`; `Configuration/ImportSettings.cs`. T131 passes (FR-045)
- [X] T134 [US5] New `Contracts/StoryRecord.cs` and `Director/Stories/StoryStore.cs`: data-model.md "Story": `Story.id`, `Story.title`, `Story.title_en`, `Story.audio_key`, `Story.seconds`, `Story.source`, `Story.credit`, `Story.licence` (FR-045)
- [X] T135 [US5] Stories in `Director/Continuity/FillChoice.cs` and `StationPhrases.cs`, in `Director/Playout/`, `LanPage/PageRenderer.cs` and `Display/DisplayStateBuilder.cs`, in the dry run and in the clean-up, which never removes them. T132 passes (FR-013, FR-020, FR-046). In playout a story is content (kind, fit, folder of its audio); its gain is set where the entry is made (`Director/Workflow/RunningOrderExecutor.cs`)
- [X] T136 [US5] quickstart.md §9, step 2, on the workstation, after T128 and T133: the story list and the import run, raw output in the state root. SC-021: every stored story has all fields, 0 exceptions (FR-045) Before the first request: the live terms page read in a browser, and the declared release of each of the two items (review of Phase 3). Result 2026-12-31 and 2027-01-01: 31 of 31 stories, 0 exceptions: 25 of 6653 and the six chapters of 6553, each a story of its own (decided 2027-01-01)
- [X] T137 [US5] `Cards/recordings.json` with the stories and its skill test; the row of the stories in `THIRD-PARTY-NOTICES.md`; the two keys in `deploy/labradio.env.example`; 0 story files are tracked (FR-047, FR-051, FR-052)
- [X] T138 [US5] Delivery gate of User Story 5 with `scripts/verify.sh` (as T012)
- [X] T139 [US5] Review gate of User Story 5, findings in `specs/012-non-stop-radio/tasks.md` (as T013)
- [X] T140 [US5] Commit of User Story 5 with a complete `THIRD-PARTY-NOTICES.md` (as T014)
- [X] T141 (stop) [US5] quickstart.md §9, steps 3 and 4, on the director board with the build of T140 and copies for the rollback, after T124. SC-021 (6); 0 requests to the host (FR-046)

---

## Phase 9: Polish

Content of each document: plan.md "Documents to change". SC-025 counts the 9 documents of FR-052; each task gives the count that it
reaches.

- [X] T142 Milestone ids leave the comments of `src/` and `tests/`: first the pattern in `Tests/Conventions/CommentReferenceScanTests.cs`, with planted text, then the sweep; no behaviour changes (spec.md "Carried topics", `milestone-ids-in-comments`)
- [X] T158 The archive is nearly full and the fill of the block on air plays the aired episode that the archive would remove first: its file is protected until that block ends, so the next preparation finds no room and gives up its downloads (`Programme/Reservations.cs`, `Podcast/EpisodeArchive.cs`, `Workflow/PodcastCandidateExecutor.cs`, `Continuity/FillChoice.cs`). A red test first, then the smallest change; the listener hears a stored episode in place of a new one, no silence (FR-013, FR-020; found while the unstable tests of Phase 3 were repaired)
- [X] T159 One copy of the rules for the choice of an episode: the stock moves to the overload of `Podcast/EpisodeChoice.cs` that takes a block, and the overloads of `Choose` and `Fits` that take a `PrepareProgramme` go with their tests; no behaviour changes (review of Phase 3)
- [X] T160 `Playout/BlockPlayer.cs` in three files: `BlockAir` and `BlockOrders` get files of their own and only what each one uses, after the merges of Stories 3 to 5; no behaviour changes (review of Phase 3)
- [X] T161 The display asks the audio output agent for `state` twice a second: with an OTLP endpoint set, each answered question exports a server span. An answered `state` exports none, as the regular request of the display to the director already does (`Display/DisplayRoutes.cs`); a refused or failed one still does. `src/LabRadio.AudioOutput.Host/`, a test first (review of Story 4)
- [X] T162 [P] One helper of the tests in the place of `Support/DeniedFileCreation.cs`, `DeniedRead.cs` and `UnlistedFolder.cs`, with the denied right as an argument; no expectation changes (review of Story 4)
- [X] T163 [P] The tests of the preparation start after the background read of the pair pool at the start of the host (`Display/PairPoolWarmUp.cs`), so it never meets the pool file that a test writes or locks: one wait in `Support/ProgrammeRig.cs`; no expectation changes
- [X] T164 A story of more than 90 minutes is left out before the trim, which holds a whole recording in memory: a small file at a low bit rate could else take several GB of the workstation. `src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs`, `ImportApp.cs`, `Tests/Import/StoryImportTests.cs`; before T136 (security review of Phase 8)
- [X] T143 SC-022 by quickstart.md §10, step 1: a reviewer with fresh context compares the 16 cards with the grounding and the code, 0 false limits; `Tests/Conventions/PeriodNameScanTests.cs` finds 0 period names outside the card files (FR-047, FR-048)
- [X] T144 [P] `docs/ideas/lab-radio.md`: the sections of plan.md that T002 left; version and changelog. 1 of 9 (FR-052)
- [X] T145 [P] `docs/grounding/radio-lab-role-mapping.md` (with the held items at the Copytaster) and `docs/grounding/1940s-radio-newsroom.md` §6. 3 of 9 (FR-048, FR-052)
- [X] T146 [P] `docs/research/lab-radio-research.md`: overlapping runs, MCP client and tools, each marked as measured, read or inferred. 4 of 9 (FR-052)
- [X] T147 [P] `deploy/README.md`: a new section for M11 (timetable, dry run, pause, agent, update, rollback, that all tokens differ); the checks of the older sections read the status route and use the pause. Section 8 copies the pair clips before the pool that names them: the director is stopped for these steps, because its clean-up removes an audio file that no pool names and that was not used for 30 days. `deploy/labradio.env.example` is compared with contracts/configuration.md. 6 of 9 (FR-041, FR-052)
- [X] T148 [P] `README.md`; `THIRD-PARTY-NOTICES.md` is compared with the `.deps.json` files of a Release build. 8 of 9 (FR-052)
- [X] T149 `.specify/memory/constitution.md`: Purpose, the exception for `history` ends; Principle I, "From M11" becomes the build that brings the audio output agent, and the control token opens no MCP endpoint of the radio; a MAJOR version, because Principle I changes in no other way; only through `/speckit-constitution`, in a session of its own, after T123. 9 of 9 (FR-037, FR-052)
- [X] T150 SC-024: delivery gate of Polish with `scripts/verify.sh` (as T012; quickstart.md §1); the only changed expectations since M10 are the rows named in "Rules"; 0 real feed items, episodes or stories in tracked files (FR-051)
- [X] T151 Review gate of Polish, findings in `specs/012-non-stop-radio/tasks.md` (as T013)
- [X] T152 Commit of Polish with a complete `THIRD-PARTY-NOTICES.md` (as T014)

---

## Phase 10: Exit

Starts after T152, the board tasks and the review of the whole branch (`cupid:review`, the hook after implement).

- [X] T153 (stop) The memory left on the GPU board after the runs, read once for `docs/experiments/<UTC date>-m11-exit.md`; a record with no pass limit (SC-025)
- [X] T154 SC-025, the exit record `docs/experiments/<UTC date>-m11-exit.md` in its 4 parts: the redacted results of quickstart.md §1 to §10, the carried topics, the memory of T153, the process table (sessions against the plan of 8, range 6–11; late-task share; escaped defects) (FR-052)
- [X] T155 `docs/ideas/lab-radio.md` §8 (M11 row with its sessions) and §9.2 (Stock, Overlap, Full day), version and changelog; the M11 column in `docs/process-improvements.md`; the status in `README.md` (FR-052)
- [X] T156 Delivery gate, review gate and commit of `docs/experiments/<UTC date>-m11-exit.md` and the documents of T155 (as T012 to T014)

---

## Maps

### Contract values

Searched in `src/` on 2026-12-30. A value that a task needs and that is not here is searched for first.

| Value or check | Declaration |
|---|---|
| id form of a block | new, in `ProgrammeIds` |
| id form of a development block; "is a development id" | exists: `ProgrammeIds.Development`, `ProgrammeIds.IsDevelopment` |
| index of a list in the configuration | exists: `SettingParser.TryListIndex` |
| local time `HH:mm` | exists, private: `ProgrammeSettings.LocalTimeFormat`; moves in T018 |
| DST rule | exists, private: `ProgrammeClock.ToUtc`; moves in T111 |
| node name of a sink | exists, private: `DirectorSettings.IsNodeName`; moves in T111 |
| least length of a token | exists twice: `ControlTokenSetting.MinLength`, `LanPageSettings.MinTokenLength`; one in T111 |
| loopback base URL; bind addresses | exists: `SettingParser.TryLoopbackBaseUrl`, `BindAddressList` |
| loopback remote address; `started`, `busy`, `off_air` | exists: `DevelopmentTrigger.IsFromLoopback`, `.StartedOutcome`, `.BusyOutcome`, `.OffAirOutcome` |
| 20 requests a day to a host | exists: `FetchEtiquette.DailyRequestCap` |
| 5 starts of a preparation; 2 downloads in one | exists: `PreparationCounter.MaxStarts`, `PodcastCandidateExecutor.MaxDownloads` |
| most pairs of a piece; links of pairs and shows; "Repeat: " | exists: `PairSelection.MaxPairs`, `RunningOrderExecutor.PairsLink`, `.PodcastLink`, `.RepeatMark` |
| form of an audio id; valid stored WAV | exists: `SpeechEnvelopeCodec.IsValidId`, `StoredWav.TryReadSeconds` |
| exit code 78 | exists: `ExitCodes.ConfigurationError` |
| loudness and true peak of a recording | exists: `FfmpegLoudness.TargetLoudness`, `.TruePeakLimit` |
| program and name of the default sink | exists: `PwPlayPlayer.SinkControlProgram`, `.DefaultSink`; to the agent with T113 and T117 |
| values of contracts/configuration.md "Not settings" but the 2 downloads; first index 100,000; new reasons, states, routes and keys | new, one declaration each |

### Changed expectations (rows of plan.md, in order)

| Row | Tasks |
|---|---|
| `ProgrammeSettingsTests` | T016, T036 |
| `DirectorSettingsTests` | T016 (margin), T117 (time limit of the sink commands) |
| `ArchiveSettingsTests`; `FeedListSettingsTests` | T067; T016 |
| `ProgrammeClockTests`; `PreparationSchedulerTests`; `PreparationRunnerTests`; `PodcastFetchScheduleTests` | T036; T031; T032; T036, T083 |
| `ProgrammeGateTests` | T038 |
| `DevelopmentTriggerTests`; `ResumeTests`; `KillAndResumeTests` | T038 (no gate), T042; T032, T035, T037 (a later start), T042, T057 (planned pairs only); T037, T057 (repeat as fill) |
| `PlayoutServiceTests`; `PlayoutRestartTests`; `StartUpScanTests`; `HardOutTests`; `CrashRestartTests` | T034, T060, T061; T034; T010, T034; T060; T062 |
| `PairsPlayoutTests`, `M1RunningOrderTests`, `M2RunningOrderTests`; `PodcastPlayoutTests`; `PlayoutCueTests`, `StartedRecordTests` | T060; T060, T062; T062 |
| `FailureCaseTests`, `BranchFaultTests`; `NewsRoutingTests`; `LastGoodBulletinTests`; `RunningOrderExecutorTests`; `PodcastCandidateExecutorTests` | T058; T058, T081; T081; T025, T057, T082; T023, T082 |
| `FailureCaseTests`, `NewsExecutorTests`, `AsRunJoinTests`: the cases of Story 3 | T085; T086; T086 |
| `PairsFailureCaseTests`; `ProgrammeWorkflowTests`; `ReplayPreparationTests` | T057, T058; T024; T024, T030, T080 |
| `PlayoutReportTests` (a failed entry, an ident not played, an unreadable running order), `PersonaStatesTests` (the last record), `MuteTests` (two blocks), `BroadcastControlTests` (the next block), `DevelopmentTriggerTests` (three blocks) | T060, T061, T065 |
| `CrashRestartTests`, `KillAndResumeTests`, `StartUpScanTests`, `PlayoutRestartTests`, `PlayoutServiceTests`, `BroadcastControlTests`, `PreparationRunnerTests`, `PreparationSchedulerTests`, `AsRunJoinTests`, `PlayoutReportTests`, `PersonaStatesTests`, `RecordingReportTests`, `NewsroomWireTests`, `PageScriptTests`, `HistoryTests` (silence records) | T066 |
| `PreparationCounterTests` | T032 |
| `EpisodeChoiceTests`; `EpisodeStockTests`; `EpisodeArchiveTests` | T022; T040 (no gate), T067; T023 |
| `HostFetchFeedTests`, `CompatibilityTests` | T083 |
| `HandoffRecordTests` | T003 |
| `MuteTests`, `MuteAiredTests`, `MuteRestartTests`, `MutePlayoutRulesTests`, `MuteStateTests`, `PageMuteTests` | T035 (end of the mute), T117 (removed) |
| `MuteToolTests`, `DefaultSinkTests`, `DisplayMuteTests`, `PwPlayPlayerTests` | T117; their rules for the sink: T108, T110 |
| `MuteToolTests`, `DisplayMuteTests`, `DisplayStateTests`, `NextStartTests`, `DisplayLeakTests` (a mute of the day) | T035 |
| `NextStartTests`, `PageStateTests`, `PlayoutReportTests` (slot, gate); `PlayoutReportTests` (no ident) | T036, T038; T057 |
| `MuteRestartTests`, `DisplayStateTests`, `DisplayIsolationTests`, `StatusContractTests`, `SpeechReportTests` (set-up), `PlayoutReportTests` (end after the hard out) | T060, T065, T066 |
| `PlayoutCueTests` (a block that fails) | T038, T065 |
| `PlayoutServiceTests` (a block that fails), `PlayoutReportTests` and `StartedRecordTests` (a record that cannot be written), `DevelopmentTriggerTests` (starts of three blocks) | T060, T065 |
| `PlayoutServiceTests`, `FirstBulletinEndToEndTests`, `EpisodeStockTests` (a development run) | T042, T044 |
| `HistoryTests`, `HistoryErrorTests`, `McpToolListTests`, `McpTrustTests` | T117; for the agent: T108, T109 |
| The five `Status…Tests`, `ToolReplyLeakTests`; `ShowSurfacesTests` | T036 (names of the blocks), T105, T117 (mute); T036, T097, T105 |
| `CurrentProgrammeTests`; `PageStateTests`, `AudioRouteTests`; `DisplayStateTests`, `NextStartTests`, `ScreenTests`, `DisplayRecordTests`; `DirectorClientTests`, `DisplayIsolationTests` | T036, T095; T097; T098, T117; T098, T114, T117 |
| `PersonaCardsTests`; `PersonaStatesTests`, `PlayoutReportTests`, `NewsroomRequestTests` | T017; T017 (count), T101 |
| `FeedReportTests`, `NewsReportTests`, `RecordingReportTests`, `SpeechReportTests`, `NewsroomLeakTests`, `NewsroomStreamTests`, `NewsroomIsolationTests`, `NewsroomTrustTests` | T101 |
| `PreparationRunnerTests` (another run); `PersonaStatesTests` (start of a preparation, restart) | T103; T101 |
| `NewsroomRequestTests` (a refused token; `history`) | T102; T117 |
| `BroadcastControlTests`, `PreparationRunnerTests`, `ResumeTests`, `PlayoutReportTests` (mute) | T117 |
| `DryRunTests` (`HistoryMaxPageSize`) | T117 |
| `RecordingReportTests`; `NewsReportTests` | T023; T084 |
| `RouteSweepTests` | T116 |
| `SinkAccessScanTests` | T038, T064, T108, T117: with each class that joins or leaves |
| `AsRunJoinTests`, `FirstBulletinEndToEndTests`; `WriterAcrossHostsTests` | T034 (ids of blocks), T059 (joins with the fill order); T032 |
| `NewsroomStatusTests`, `NewsroomPageTests`, `PageScriptTests`, `NewsroomWireTests` | T017 (count), T101, T102 |
| `McpSettingsTests` | T117 |
| `SettingsStartupTests` | T016 (slot), T116 (the two old keys) |
| `ScreenViewTests`, `DisplayLeakTests`, `DisplayLimitTests` | T114, T117 |
| `ControlTokenAuthenticationTests` | T102 |
| `ProgrammeEndTests`, `AsRunLogTests` | T003, T065 |

### Requirements

| Requirement | Tasks |
|---|---|
| FR-001 (timetable) | T016, T018, T024, T025, T027, T030 |
| FR-002 (planned starts, whole units) | T015, T018, T036, T040, T057 |
| FR-003 (episodes of a block) | T022, T023, T028 |
| FR-004 (repeat) | T023, T024, T028 |
| FR-005 (two starts a day) | T022, T026, T028, T054, T056 |
| FR-006 (start-up check) | T016, T018, T019 |
| FR-007 (empty, missing, old slot) | T016, T018, T031, T036, T040, T077 |
| FR-008 (id) | T015, T018, T032 |
| FR-009 (one run for each block) | T027, T032, T033, T037, T038 |
| FR-010 (two preparations) | T005, T008, T031, T032, T033 |
| FR-011 (reservation) | T021, T024, T025, T026, T027 |
| FR-012 (restart) | T002, T032, T033, T034, T037, T038, T043, T072, T079 |
| FR-013 (clean-up) | T032, T033, T045, T046, T047, T048, T055, T135 |
| FR-014 (as-run log) | T003, T004, T010, T034, T038 |
| FR-015 (mute until Story 4) | T035, T039 |
| FR-016 (development run) | T042, T044, T078 |
| FR-017 (change of block) | T060, T065, T071, T079 |
| FR-018 (ident, sign-off) | T025, T030, T057, T060, T061, T065, T071 |
| FR-019 (planned and run-time fill) | T057, T058, T059, T064, T072 |
| FR-020 (order of the fill) | T002, T054, T056, T059, T064, T132, T135 |
| FR-021 (rules of the fill) | T002, T053, T054, T055, T057, T059, T061, T064, T065 |
| FR-022 (silence) | T003, T063, T066, T071, T072 |
| FR-023 (sink) | T062, T065, T072 |
| FR-024 (reads of the logs) | T006, T009, T010, T011, T071, T079 |
| FR-025 (stock) | T067, T068 |
| FR-026 (archive until the repeat) | T023, T029 |
| FR-027 (dry run) | T069, T070, T077 |
| FR-028 (new items) | T080, T085, T090 |
| FR-029 (dropped items) | T080, T085 |
| FR-030 (no new item) | T081, T082, T086, T087, T090 |
| FR-031 (fetches) | T083, T088 |
| FR-032 (phrase index) | T084, T089 |
| FR-033 (page) | T095, T096, T097, T099, T127, T132 |
| FR-034 (display) | T098, T100, T127, T132 |
| FR-035 (newsroom status) | T101, T103, T104, T127 |
| FR-036 (work, counts, resets) | T101, T103 |
| FR-037 (status route, end of MCP) | T095, T105, T106, T116, T117, T126, T149 |
| FR-038 (audio output agent) | T107, T108, T112, T113, T119, T124 |
| FR-039 (only its sink) | T108, T110, T113, T125 |
| FR-040 (length of a mute) | T110, T111, T113, T125 |
| FR-041 (its token) | T109, T111, T112, T114, T124, T126, T147 |
| FR-042 (button, isolation) | T114, T115, T116, T117, T118, T125 |
| FR-043 (refused line, 429) | T102, T104, T126 |
| FR-044 (terms) | T128 |
| FR-045 (import) | T129, T130, T131, T133, T134, T136 |
| FR-046 (stories as fill) | T132, T135, T141 |
| FR-047 (cards) | T017, T020, T049, T073, T091, T120, T137, T143 |
| FR-048 (period names, no time signal) | T143, T145 |
| FR-049 (M10 files) | T004, T010, T077, T083 |
| FR-050 (settings) | T016, T018, T049, T109, T112, T114, T119, T124, T131 |
| FR-051 (tests without a board) | T137, T150 |
| FR-052 (documents) | T002, T049, T073, T107, T119, T137, T144, T145, T146, T147, T148, T149, T154, T155 |
| FR-053 (replaced rules) | T040, T065, T117 |
| FR-054 (pause) | T002, T041, T043, T059, T067, T078 |

### Success criteria

| Criterion | Cases by task |
|---|---|
| SC-001 (Stock gate) | T001: 1; T077: 2; T069: 0 requests, 0 files |
| SC-002 (start-up check) | T016: 1–15, empty and missing; T036: 16; T015: clock change; other settings: T016, T109, T114, T131 |
| SC-003 (choice, repeat) | T022: 1, 4, 5, 10; T023: 2, 3, 6–9; T024: 11; T054: 10 with fill |
| SC-004 (reservation) | T021: 1–7 |
| SC-005 (Overlap gate) | T037: 5 and 3; T032: 2; T034: 1 |
| SC-006 (development run) | T042: 1–8 |
| SC-007 (clean-up) | T045: 1–6; T046: 3 in the speech host; T132: 5 for the stories |
| SC-008 (Full day, simulated) | T071: 3 windows; T090: the two counts of repeated news |
| SC-009 (faults) | T072: 1–10; T090: 9 with the NHK bulletin |
| SC-010 (fill) | T054: 1, 2, 3, 5, 9, 11 and the choice of 6; T059: 6, 7, 8; T061: 10, 14; T132: 4, 12, 13 (not without stories: 11 of 11) |
| SC-011 (logs) | T071: 3; T079: 3 on the board |
| SC-012 (stock) | T067: 1–5, 7; T023: 6 (code: T029) |
| SC-013 (news) | T080: 1–5; T082: 6, 7; T081: 8–10; T084: 11 |
| SC-014 (NHK fetches) | T083: 1–4 |
| SC-015 (page, display) | T097: 1–6, 9, 10; T098: 7–10; T127: beside each other on the board |
| SC-016 (newsroom) | T101: all; T127: 5 moments on the board |
| SC-017 (routes, credentials) | T109: 6, other routes, 2 of 4 starts, secrets; T105: 4; T116: 3; T114: 2 of 4 starts; T102: refused lines, ninth client; T126: board |
| SC-018 (mute) | T035: 2; T125: 1–6 |
| SC-019 (audio output agent) | T108: 2, 3, 8; T110: 4–7; T114: 9 and the missing button; T125: 1; T118: 3 and 0 changes |
| SC-020 (Full day, board) | T079 |
| SC-021 (stories) | T128: terms; T129: 1; T131: 2, 3, 4; T132: 5; T141: 6; T136: fields; T137: tracked files |
| SC-022 (cards) | T143 |
| SC-023 (records) | T004: 6 and 3; T015: ids |
| SC-024 (earlier tests) | T150 |
| SC-025 (documents, exit record) | T144 to T149: 9; T153 and T154: 4 parts |
| SC-026 (pause) | T041: 1–9; T078: board |

### Tests with no counted case (rows of plan.md, in order)

| Row | Task |
|---|---|
| index form, unknown field, empty text with entries | T016 |
| a block that has no time on the day of the clock change | T015 |
| choice file damaged, or without a checkpoint | T021 |
| a third block waits; second start of a running id | T031, T032 |
| checkpoint folder and running order after a change of the timetable | T032, T034 |
| a block with nothing to play | T060 |
| two writers at once | T005 |
| two calls at once to one host | T005 |
| tail read | T006 |
| pause file, development-run file | T041, T042 |
| no pool of pairs at the clean-up | T045 |
| damaged running order | T072 |
| crash in a long episode | T063 |
| dry run with a damaged store, with no stated length | T069 |
| state tool while the sink command hangs; two calls | T108 |
| set time on the days of the clock change | T110 |

## Dependencies & Execution Order

- Phase 1: T001 and T002 first; T003 to T006 side by side → T007 → T008 and T009 → T010 → T011 → T012 → T013 → T014.
- Phase 2 after T014, the steps in order. Step 1: T015 to T017 side by side → T018 → T019 and T020. Step 2: T021 to T025 side by side →
  T026 → T027 → T028 → T029 → T030. Step 3: T031 and T032 → T033. Step 4: T034 to T036 side by side, T037 → T038 → T039 → T040. Step 5: T041
  and T042 → T043 → T044. Step 6: T045 and T046 → T047 and T048 → T049 → T050 → T051 → T052.
- Phase 3 after T052, the steps in order; Step 4 and Step 5 need only Step 1 and can run beside Step 3. T071 and T072 after T066, T068 and
  T070.
- Phase 4 after T076: T077 → T078 → T079. It can wait for the 21 hours of the stock while Phases 5 and 6 go on.
- Phase 5 after T076: T080 to T084 side by side → T085 to T089 → T090 → T091. Phase 6 after T094: both change `NewsExecutor.cs` and
  `RunningOrderExecutor.cs`. The stories do not need each other, but they share files, so they run one after the other.
- Phase 6: T095 → T096, then Steps 2 to 4; Step 5 needs only T094 and can run beside Steps 1 to 4 (another project), but for T111. Then T114 →
  T115 → T116 → T117 → T118; T119 beside them; T120 last.
- Phase 7 after T123 and T079: T124 → T125, T126 and T127.
- Phase 8: T128, T129 and T130 at any time after T014. The rest after T076 and T128, one after the other with Phases 5 and 6. T141 after T140 and
  T124.
- Phase 9 after the last story: T142, T143 and T158 to T164, then T144 to T148 side by side; T149 after T123, in a session of its own; T150 → T151 → T152.
- Phase 10 after T152, T127 and T141: T153 → T154 → T155 → T156.
- All tests of `Tests/` are one assembly: a test compiles when the types of the others exist. Workers side by side join before the red run
  is logged; a setting key in `Support/` or `Fakes/` is always the constant (a scan test checks it).

## Parallel examples (at most 3 workers)

- Phase 1: T003 (records), T005 (locks), T006 (tail and indexes); then T004.
- US1: T015 (timetable), T016 (settings), T017 (cards); T021 (register), T022 (episode choice), T024 (branches), then T023 and T025; T041 (pause)
  and T042 (development run); T045 (director) and T046 (speech host).
- US2: T053 (phrases) and T054 (choice of the fill); T059 (gap filler), T062 (sink) and T063 (silence), then T060 and T061, which share
  files; T067 (stock) and T069 (dry run).
- US3: T080 (items), T082 (NHK) and T083 (fetches); then T081 and T084; then T086, T088 and T089.
- US4: T097 (page), T098 (display) and T101 (newsroom); then T102; T108 (tools), T109 (credentials) and T110 (state).
- US5: T129 (redirect), T131 (import) and T132 (store and fill).
- Polish: T144, T146 and T147; then T145 and T148.

## Implementation Strategy

MVP: Phases 1 and 2, the MAF concept of the milestone, in tests only. The first build that a listener can hear is Phase 3; Phases 1 to 4 give
a non-stop broadcast and are the first useful stop. Each later story is a commit of its own with a green gate and a stop of its own; the exit
needs Stories 1 to 4, and Story 5 as far as T128 allows. The largest risk, playout and preparation that change together, lies in Steps 3 and 4
of Phase 2 and Step 3 of Phase 3: T037, T071 and T072 are the tests that show it. The first cut is the extra NHK fetches (T083, T088). A
board gets a build only by T077, T124, T141 and by an update that fixes a bug.
