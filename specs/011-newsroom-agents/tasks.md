---

description: "Task list for M10 agents"
---

# Tasks: M10 agents

**Input**: Design documents from `specs/011-newsroom-agents/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md),
[contracts/](contracts/), [quickstart.md](quickstart.md)

## Rules

**Start condition**: the branch `feature/m10` exists (created by hand). The files of `specs/011-newsroom-agents/`, `AGENTS.md` 1.21.0 and
`docs/ideas/lab-radio.md` 4.0.1 are committed on it. `git diff m9 -- src tests` is empty. That commit and the test counts are in the
implement report.

**Tests**: MANDATORY (constitution III, test-first). A test task comes before the code task it covers; each test fails before its code,
and its red run is logged. A compile error for a member that the code task adds counts as red; the log names the member. A test that
passes when written is named as such in the log, and a mutant shows once that it can fail; the next build after a mutant runs with
`--no-incremental`. `dotnet test` needs no board, audio device or live model. "Test style", "Test timing", "Literals and constants" and
"Comments" of the constitution apply.

**Every task**: `cupid:guard` runs before the first edit; each MAF, AG-UI and .NET API is checked against the pinned package (AGENTS.md
A.3, A.6); no package, project, interface or hosted service that plan.md does not name; SPDX headers, also in scripts and styles (L.4);
time through `TimeProvider`; one declaration per contract value, contract tests use literals; no requirement, criterion, task or research
id in code; under `src/` a period name only in a card file; no lab value and no real feed item in a tracked file; `dotnet format LabRadio.slnx` before
staging (A.7).

**Counted cases**: each case of a criterion has its own test or Theory row and is named in one task, by its number in the specification.
The maps are at the end.

**Changed expectations**: a changed expectation of an M0 to M9 test belongs to a row of plan.md "Changed expectations"; any other one
stops the task and is reported. No test is skipped between phases.

**(stop)**: the task needs a board. It says what it waits for and starts only after that. A board is free when
nothing named in quickstart.md §4 runs on it; no time of day is closed.

**Gate, review and commit**: the last three tasks of a phase are those of the constitution ("Delivery cadence", "Review gate for a
phase"). Nothing is pushed.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task); at most 3 workers
- **[Story]**: US1 (cards), US2 (selection by persona), US3 (question stub removed), US4 (newsroom status)

Short paths: `Director/` is `src/LabRadio.Director.Host/`, `Tests/` is `tests/LabRadio.Tests/`, `SpeechTests/` is
`tests/LabRadio.Speech.Host.Tests/`. `tests/Shared/` is a new folder beside the two projects, not `Tests/Shared/`.

---

## Phase 1: Setup and Foundational

**Purpose**: the selections of the M9 code are recorded before any change to the step. No file under `src/` changes. One commit.

- [X] T001 Twenty hand-written inputs in `Tests/Fixtures/selections/*.json`, one for each row of the map "Recorded selections" below, in the form of data-model.md "Recorded selection"; the copy rule in `Tests/LabRadio.Tests.csproj`; a new `Tests/Workflow/RecordedSelectionTests.cs` that writes the stores, the fetch state and the as-run records of each file into a state root, runs `SelectExecutor` as `Tests/Support/TestSelect.cs` builds it, there with a logger as a parameter, and compares feed id, ids of the items in order, ids of the headlines in order and log line. The number of files is asserted (FR-012, FR-032)
- [X] T002 The results of the M9 code go into the 20 files, and each is checked by hand against data-model.md "Selection". Mutants of `Director/Workflow/SelectExecutor.cs`, one for each rule of the map: at least one input fails for each; the file is restored, `git diff m9 -- src` is empty. SC-004, the recorded side (FR-010, FR-012)
- [X] T003 Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T004 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the phase diff once against its tasks, the sections they cite and the constitution; each finding is fixed, recorded as a task in `specs/011-newsroom-agents/tasks.md`, or rejected with a one-line reason in the implement report; after a fix T003 runs again
- [X] T005 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete; staged by explicit path; message by AGENTS.md 8.7; `.githooks/pre-commit` runs; never pushed. This commit comes before every commit that changes `Director/Workflow/SelectExecutor.cs`

**Checkpoint**: the user stories can start.

---

## Phase 2: User Story 1 - Each persona has a card (Priority: P1) 🎯 MVP

**Goal**: 15 card files, each skill tied to code that a test runs; the agent cards of the hosts take their skills from them.

**Independent Test**: the card check over the 15 files and over broken copies; the agent cards of the three hosts.

### Tests first

- [X] T006 [P] [US1] New `Tests/Personas/PersonaCardsTests.cs`: 15 of 15 cards load with every field of contracts/persona-cards.md "Fields", in the order of the numbers; the statement on the reading of names is on the card of `pronunciation`, 1 of 1. The five faults of FR-005 that the loader finds, each in a broken copy and with the card in the message: missing card, second card for one persona (by `id`, by `number`), missing field, card without a skill, limit without a mark. Beside them: an unknown persona id; `id` and file name differ; `number` and `id` differ; a period limit without a source; a callable skill that is no operation. SC-001, 5 of the 7 faults (FR-001 to FR-005, FR-008)
- [X] T007 [P] [US1] New `tests/Shared/SkillTests.cs` (Apache-2.0): the attribute with the skill name and the type of the component, and the check over the cards of one test project (research.md R2; contracts/persona-cards.md "Checks"); compiled as a link in `Tests/LabRadio.Tests.csproj` and `SpeechTests/LabRadio.Speech.Host.Tests.csproj`: the cards with the host `speech` there, all others here. New `Tests/Personas/SkillCheckTests.cs` with broken copies, card and skill in the message: a component that does not exist, a skill without a test. Beside them: a test with another type, a skipped test. SC-001, the other 2 of the 7 faults (FR-005)
- [X] T008 [P] [US1] SC-003, 3 of 3: the skills of the agent card, with id, name and description of the card files, for both roles in `Tests/WriterHost/WriterRoutesTests.cs` and for the speech host in `SpeechTests/Hosting/SpeechHostHttpTests.cs`; name, version, interface, tags and media types as before. In each host: callable skills that are not its operations end the start with exit code 78 (contracts/persona-cards.md "Agent cards of the hosts") (FR-003, FR-006, FR-007)
- [X] T009 [P] [US1] SC-001, the start: a missing and an invalid card each end the start of the director with exit code 78 and one line that names each faulty card and field, 2 of 2, in `Tests/Startup/StartupChecksTests.cs`; one fault each for the writer host in `Tests/WriterHost/WriterStartupTests.cs` and for the speech host in a new `SpeechTests/Hosting/CardStartupTests.cs` (FR-008)

### Implementation

- [X] T010 [US1] New `src/LabRadio.Shared/Personas/PersonaId.cs`, `PersonaCard.cs` and `PersonaCards.cs`; the files under `Cards/` are embedded by `src/LabRadio.Shared/LabRadio.Shared.csproj`. Rules: data-model.md "Persona card" (`PersonaId`), contracts/persona-cards.md "Fields" and "Checks". The fault cases of T006 pass (FR-001 to FR-004, FR-008)
- [X] T011 [P] [US1] Cards of the news desks in `src/LabRadio.Shared/Personas/Cards/`: `feed_intake.json`, `item_filter.json`, `news_writing.json`, `bulletin.json`, `story_choice.json`, `japanese_headlines.json`, `translation.json`, `translation_check.json`. Texts from `docs/grounding/1940s-radio-newsroom.md` and `docs/grounding/radio-lab-role-mapping.md`; ids, kinds, hosts, skills and components from contracts/persona-cards.md. The three components marked "new" there are `SelectExecutor` until T031 (FR-001 to FR-004)
- [X] T012 [P] [US1] The other cards in `src/LabRadio.Shared/Personas/Cards/`, as T011: `continuity.json`, `pronunciation.json`, `recordings.json`, `voice.json`, `playout.json`, `as_run_record.json`, `podcast_choice.json`. T006 passes (FR-001 to FR-004)
- [X] T013 [US1] The attribute of T007 on a present test that runs the component, for each of the 20 skills: 18 in `Tests/`, `check_phonemes` in `SpeechTests/FrontEnd/WordCheckTests.cs` and `speak` in `SpeechTests/Hosting/SpeechHostHttpTests.cs`; a new test where no present one runs it. T007 passes (FR-005)
- [X] T014 [P] [US1] `src/LabRadio.Writer.Host/Agent/WriterCard.cs` and `WriterApp.cs`: the skills from the cards, the check of the cards and of the operations before the host serves. The cases of T008 and T009 for this host pass (FR-006 to FR-008)
- [X] T015 [P] [US1] `src/LabRadio.Speech.Host/Hosting/AgentCardFactory.cs` and `Program.cs`: as T014, for the speech host (FR-006 to FR-008)
- [X] T016 [P] [US1] `Director/Startup/StartupChecks.cs` and `Director/DirectorApp.cs`: the cards are loaded and checked at the start. The cases of T009 for this host pass (FR-006, FR-008)
- [X] T017 [US1] SC-001 and SC-002 by quickstart.md §2, over the files of `src/LabRadio.Shared/Personas/Cards/`: a script outside the radio's code reads 15 of 15; a reviewer with fresh context compares name, responsibility and kind of each card with the grounding and the role map, and every limit with the grounding and the code. Pass: 15 of 15 cards agree, 0 wrong marks, 0 period limits without a source, 0 limits that no code enforces and that do not say so, 0 facts about the lab. An error in the grounding goes to T079 (FR-002, FR-004, FR-006)
- [X] T018 [US1] Delivery gate of User Story 1 with `scripts/verify.sh` (as T003). SC-003, the contract tests of the envelopes, 1 of 1: `Tests/Contracts/SpeechEnvelopeCodecTests.cs` and `WriteEnvelopeCodecTests.cs` pass, and `git diff m9` shows no change in them (FR-007)
- [X] T019 [US1] Review gate of User Story 1, findings in `specs/011-newsroom-agents/tasks.md` (as T004); it also asks for each attribute whether its test really runs the component
- [X] T020 [US1] Commit of User Story 1 with a complete `THIRD-PARTY-NOTICES.md` (as T005)

**Checkpoint**: a useful stop; 15 personas have a card.

---

## Phase 3: User Story 2 - Three personas choose the stories (Priority: P2)

**Goal**: three classes with typed values between them; the same bulletin.

**Independent Test**: the 20 recorded selections of Phase 1, with no changed file.

### Tests first

- [X] T021 [P] [US2] New `Tests/Source/ItemFilterTests.cs`, with neither the other two parts nor a workflow: the rules of data-model.md "Selection" for `ItemFilter`, both ends of the age limit, a repeated id among the headlines. SC-005, part 1 of 3 (FR-009, FR-011)
- [X] T022 [P] [US2] New `Tests/Source/JapaneseHeadlinesTests.cs`, as T021, for `JapaneseHeadlines`: an allowed section, one that is not allowed, a link without a section; the items are unchanged. SC-005, part 2 of 3 (FR-009, FR-011)
- [X] T023 [P] [US2] New `Tests/Source/StoryChoiceTests.cs`, as T021, for `StoryChoice`: the use of a feed, the order, the limit of 8, the fill-up, the same story by number and by name, 47 and 49 hours after it aired. SC-005, part 3 of 3 (FR-009, FR-011)
- [X] T024 [P] [US2] SC-005, the failures, 3 of 3, in `Tests/Workflow/SelectExecutorTests.cs`: a failure in the work on the headlines leaves the English stories; a failure of `ItemFilter` or of `StoryChoice` in the work on the English stories gives an empty selection. Beside them: a failing store of the first news feed; `Tests/Workflow/SelectFeedChoiceTests.cs`, the test of a Japanese store that cannot be opened, holds the file, because a folder at its path counts as a missing store and the test does not reach the failure (FR-011)
- [X] T025 [P] [US2] SC-006: 5 of 5 stop-and-resume runs in `Tests/Programme/KillAndResumeTests.cs`: a new one stopped in the selection step, and the present ones stopped in the news step, in the pairs step, in the podcast download and in the running order build; each ends with one running order, 0 duplicate records and 0 content entries played twice. In `Tests/Contracts/CompatibilityTests.cs`: a running order, an as-run log and an item store of the M9 build, literal JSON, 3 of 3 (FR-010, FR-031)

### Implementation

- [X] T026 [P] [US2] New `Director/Source/ItemFilter.cs`: data-model.md `Selection.usable items of a news feed` and `Selection.usable Japanese headlines`; the wire rules move here from `SelectExecutor.cs`. T021 passes (FR-009, FR-011)
- [X] T027 [P] [US2] New `Director/Source/JapaneseHeadlines.cs`: data-model.md `Selection.Japanese headlines`; the section rule moves here. T022 passes (FR-009, FR-011)
- [X] T028 [P] [US2] New `Director/Source/StoryChoice.cs`: data-model.md `Selection.choice`; order, limit and same-story rule move here with their two constants, each declared once. T023 passes (FR-009, FR-011)
- [X] T029 [US2] `Director/Workflow/SelectExecutor.cs` keeps the window state, the loop over the news feeds, the two catches and the log line (research.md R4); `Director/DirectorApp.cs` registers the three classes; `Tests/Support/TestSelect.cs` builds them. T024 and T025 pass (FR-009 to FR-011, FR-031)
- [X] T030 [US2] SC-004, 20 of 20: `Tests/Workflow/RecordedSelectionTests.cs` passes, and `git diff` shows no change in `Tests/Fixtures/selections/` since T005 (FR-010, FR-012)
- [X] T031 [US2] `item_filter.json`, `story_choice.json` and `japanese_headlines.json` in `src/LabRadio.Shared/Personas/Cards/` name `ItemFilter`, `StoryChoice` and `JapaneseHeadlines`; the attributes move to the tests of T021 to T023; the limits of the three cards are compared with the new code (as T017) (FR-003 to FR-005)
- [X] T032 [US2] Delivery gate of User Story 2 with `scripts/verify.sh` (as T003)
- [X] T033 [US2] Review gate of User Story 2, findings in `specs/011-newsroom-agents/tasks.md` (as T004)
- [X] T034 [US2] Commit of User Story 2 with a complete `THIRD-PARTY-NOTICES.md` (as T005)

**Checkpoint**: a useful stop; each persona of the selection has its own class.

---

## Phase 4: User Story 3 - The question stub is gone (Priority: P3)

**Goal**: four MCP tools, no question route, no question settings.

**Independent Test**: the tool list, the removed route and tools, a start without and with the old settings.

### Tests first

- [X] T035 [P] [US3] SC-007 (1), (2) and (6) in `Tests/Mcp/McpToolListTests.cs`: exactly four tools; a call of `pending_questions` and of `answer` gets the error of an unknown tool, with the control token; a search finds 0 uses of the stub in `src/`, `deploy/labradio.env.example` and `README.md` (`pending_questions`, the route, the settings and the types; `answer` alone is an ordinary word) (FR-013)
- [X] T036 [P] [US3] SC-007 (3) in `Tests/Mcp/McpTrustTests.cs`: `POST /control/ask` with the control token gets 404. (4) and (5) in `Tests/Startup/SettingsStartupTests.cs`: the director starts without the two question settings, and with a valid and an invalid value in them (FR-013, FR-014)

### Implementation

- [X] T037 [US3] One change. Product: `Director/Questions/`, `Director/Mcp/QuestionTools.cs`, `Director/Configuration/QuestionSettings.cs`, five codes of `Director/Mcp/ToolErrors.cs` and their lines in `Director/DirectorApp.cs` go. Tests: the rows FR-013 of plan.md "Changed expectations" and `Tests/Support/`: `QuestionRig.cs` and `QuestionTestWorkflows.cs` go, `DirectorTestHost.cs` and `DirectorTestServices.cs` lose the settings and the sweeper, `FailingClock.cs` gets values of its own; it and `ThrowingLoggerProvider.cs` stay for User Story 4 (research.md R5) (FR-013, FR-014, FR-034)
- [X] T038 [US3] The two question keys leave `deploy/labradio.env.example`; `README.md` names four tools. T035 and T036 pass (FR-013, FR-033)
- [X] T039 [US3] Delivery gate of User Story 3 with `scripts/verify.sh` (as T003)
- [X] T040 [US3] Review gate of User Story 3, findings in `specs/011-newsroom-agents/tasks.md` (as T004)
- [X] T041 [US3] Commit of User Story 3 with a complete `THIRD-PARTY-NOTICES.md` (as T005)

**Checkpoint**: the MCP server has its final tools of M10.

---

## Phase 5: User Story 4 - See which persona works now (Priority: P4)

**Goal**: a page and a stream for outside agents that show the state of the 15 personas.

**Independent Test**: a programme from recorded answers on a fake clock with two clients; what both received is compared with the work and
searched for fetched text.

Six steps, in the order of plan.md "Implementation order". One commit at the end.

### Step 1: the custom agent on the wire

- [X] T042 [US4] `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` in `Directory.Packages.props` and `Director/LabRadio.Director.Host.csproj`, with the version of plan.md "New packages"; the licences are read in the packages, and `THIRD-PARTY-NOTICES.md` gets the rows of the director, those of the transitive packages and of the `Microsoft.Extensions.*` family included. The build has 0 warnings, no audit finding and no `<NoWarn>`; the present tests pass (research.md R11) (FR-015, FR-033)
- [X] T043 [US4] Contract test on the wire, literal JSON, in a new `Tests/Newsroom/NewsroomWireTests.cs`: `RUN_STARTED`, then `STATE_SNAPSHOT` with the 15 personas in the order of their numbers and exactly the five fields, `started_at` null while `waiting`; every event is read, so one of a wrong shape fails the test; no `STATE_DELTA`; another method gets 405 (contracts/newsroom-status.md) (FR-015, FR-016, FR-021)
- [X] T044 [US4] New `Director/Newsroom/NewsroomStatusAgent.cs`, an `AIAgent` with the name `labradio.newsroom`, and `NewsroomRoutes.cs` with `POST /newsroom`, mapped in `Director/DirectorApp.cs` behind the sign-in of the LAN page until T050, with fixed states; no session store (research.md R7). T043 passes (FR-015, FR-016)

### Step 2: credentials and requests

- [X] T045 [P] [US4] SC-011, the setting, 4 of 4, in a new `Tests/Director/ReadOnlyTokenSettingsTests.cs` and in `Tests/Startup/SettingsStartupTests.cs`: missing, too short, equal to the control token, equal to the page token; exit code 78, the key and never the value (contracts/configuration.md) (FR-024)
- [X] T046 [P] [US4] SC-011, the stream, in a new `Tests/Newsroom/NewsroomTrustTests.cs`: the cookie and the read-only token are accepted, 2 of 2; no credential, a wrong token, the control token, the page token, an expired cookie and a correct token in the URL get 401 and no redirect, 6 of 6; the sign-in form refuses the read-only token. Beside them: a ninth stream gets 429, and a request without a valid credential takes no place (FR-022, FR-023, FR-025)
- [X] T047 [P] [US4] SC-011, the routes: the read-only token is refused on every other route that needs a credential, 0 exceptions, from `EndpointDataSource`: director in a new `Tests/Newsroom/RouteSweepTests.cs`, with 1 AG-UI route in its list; both roles of the writer host in `Tests/WriterHost/WriterRoutesTests.cs`; speech host in a new `SpeechTests/Hosting/RouteSweepTests.cs` (FR-015, FR-023)
- [X] T048 [P] [US4] SC-011, what a client sends, in a new `Tests/Newsroom/NewsroomRequestTests.cs`: messages, tools, a state and the id of another client's run change nothing, 1 of 1; 0 secrets and 0 texts of a client in logs, traces and files. Beside it: 413, 400 and 415, also in the environment `Development`; a marker in `tracestate`, in the query, in an unknown role and in a refused request (research.md R8); and one `history` call over MCP with a marker as `continuation`, which is in no log attribute, scope or span: the removed question tests were the only ones that searched them for an argument of a tool (FR-024, FR-026)
- [X] T049 [US4] New `Director/Configuration/ReadOnlyTokenSettings.cs`, registered in `Director/DirectorApp.cs`; it uses `MinTokenLength` of `LanPageSettings.cs`, which is private today; the key in `deploy/labradio.env.example` with a placeholder and in the configuration of the test hosts. T045 passes (FR-024)
- [X] T050 [US4] New `Director/Newsroom/ReadOnlyTokenAuthentication.cs`; in `NewsroomRoutes.cs` and `Director/DirectorApp.cs` the policy for the two credentials, the limit of 8 places (data-model.md "Stream"), the body limit, `ThrowOnBadRequest` false, the request span that is not exported, and `Microsoft.AspNetCore.Http` logged from Warning on, in place of `Microsoft.AspNetCore.Http.Result` (research.md R8, R9); the row FR-026 of plan.md "Changed expectations" in `Tests/Display/DisplayLimitTests.cs`. T046 to T048 pass (FR-022, FR-023, FR-025, FR-026)

### Step 3: the status alone

- [X] T051 [US4] New `Tests/Newsroom/NewsroomStatusTests.cs`, on a fake clock: each step of data-model.md "Piece of work", each transition, "Reset". SC-008, the order of the ends, 2 of 2: a failed piece, then a later one that succeeds; a failed piece, then one that ran at the same time and succeeds. Beside them: undo restores state, start time and count; undo after another piece began; a piece that spans a reset; the first piece of `feed_intake` after a reset; a fault inside the status is logged once by its type and does not reach the caller (FR-016 to FR-020, FR-029)
- [X] T052 [US4] New `Director/Newsroom/NewsroomStatus.cs` and `PersonaWork.cs`, a singleton with no timer: data-model.md `Persona state.id`, `Persona state.name`, `Persona state.state`, `Persona state.started_at`, `Persona state.count`, "Piece of work" and "Reset". The agent of T044 reads it. T051 passes (FR-016 to FR-020, FR-029)

### Step 4: the reports of the 15 personas

Pieces, counts, failures and what is no failure: data-model.md "Work of each persona", by `id`; points in the code: research.md R6. A
report changes no result, no record and no log line of the class that makes it.

- [X] T053 [US4] New `Tests/Support/NewsroomRig.cs` (a director with recorded answers, a fake clock and every state change kept) and `Tests/Newsroom/PersonaStatesTests.cs`: SC-008, 15 of 15 personas go from `waiting` to `working` to `done` with start time and count; 3 of 3: the next preparation resets the other 14 and keeps `feed_intake`, its next read begins a new count, after a restart 15 of 15 are `waiting` (FR-017 to FR-020)
- [X] T054 [P] [US4] New `Tests/Newsroom/FeedReportTests.cs` for `feed_intake`, `item_filter`, `japanese_headlines` and `story_choice`: SC-008, fault 1 (a feed that cannot be read). Beside it: a feed that is not due and one whose host stopped report nothing; a read that ends at the daily cap; several feeds at the same time; no Japanese feed: `japanese_headlines` stays `waiting` (FR-018, FR-019)
- [X] T055 [P] [US4] New `Tests/Newsroom/NewsReportTests.cs` for `news_writing`, `bulletin`, `translation`, `translation_check` and the last good bulletin of `story_choice`: SC-008, faults 3 and 13 (the writer host, a translator does not answer); no failure, 3 of 4: a dropped item, a call whose retry succeeds, a bulletin that the time limit ends with one item done. Beside them: the writer host is not ready, with stories and without, and `bulletin` stays `waiting`; no item done at the time limit; an unreadable last good bulletin; one that cannot be stored makes no persona `failed` (FR-018, FR-019)
- [X] T056 [P] [US4] New `Tests/Newsroom/SpeechReportTests.cs` for `pronunciation` and `voice`: SC-008, faults 7 and 9 (a word without phonemes, no answer of the speech host) and a preparation cut at its time limit during a `speak` call. In each case the other one of the two has its former state, start time and count. Beside them: a `speak` call cut by a time limit; audio that cannot be fetched: `voice` is `failed`, `pronunciation` is `done` and keeps its count (FR-018, FR-019)
- [X] T057 [P] [US4] New `Tests/Newsroom/RecordingReportTests.cs` for `recordings` and `podcast_choice`: SC-008, faults 8 and 15 (a failed download, an error in the choice of the episode). Beside them: an episode from the archive, a removal, the stock, a look of the stock that does nothing, a damaged episode file (FR-018, FR-019)
- [X] T058 [P] [US4] New `Tests/Newsroom/PlayoutReportTests.cs` for `continuity`, `playout` and `as_run_record`: SC-008, fault 10 (no audio sink); no failure, 1 of 4: an entry left out because of the hard out. Beside them: the entries after an ident that was left out for the hard out; an entry that did not play; a programme whose time had passed at a restart (FR-018, FR-019)
- [X] T059 [US4] `Director/Programme/PreparationRunner.cs`: the reset, and `voice` when the speech host does not answer; `Director/Speech/SpeechClient.cs` and `Director/Workflow/SpeechRendering.cs` with its callers: `pronunciation` and `voice`, the error code of the reply in `SpeechCallResult`. Counts: data-model.md `Persona state.count`. T056 passes (FR-018 to FR-020)
- [X] T060 [P] [US4] `Director/Source/FetchEtiquette.cs`, `FetchEtiquetteRegistry.cs`, `FeedSourceService.cs` and `Director/Workflow/SelectExecutor.cs`. T054 passes (FR-018, FR-019)
- [X] T061 [P] [US4] `Director/Writer/WriterClient.cs`, `Director/Workflow/NewsExecutor.cs`, `LastGoodBulletinExecutor.cs` and `Director/News/LastGoodBulletin.cs`. T055 passes (FR-018, FR-019)
- [X] T062 [P] [US4] `Director/Workflow/PairsExecutor.cs`, `PodcastCandidateExecutor.cs`, `Director/Podcast/EpisodeArchive.cs` and `EnclosureDownload.cs`. T057 passes (FR-018, FR-019)
- [X] T063 [US4] After T059 to T062: `Director/Workflow/RunningOrderExecutor.cs`, `Director/Playout/PlayoutService.cs` (it keeps the reason of the ident) and `AsRunLog.cs`. T053 and T058 pass (FR-018 to FR-020)

### Step 5: streams beside a programme

- [X] T064 [P] [US4] SC-009 in a new `Tests/Newsroom/NewsroomStreamTests.cs`: 5 of 5 recorded programmes with two clients, the same changes in the same order; a third client that joins in the middle first gets the state of that moment, 5 of 5; 1 minute without a change on the fake clock gives 6 snapshots, 6 of 6. Beside them: the repeat while a change waits sends no older state after a newer one; on the wire, a second `STATE_SNAPSHOT` with the five fields follows a change, in `Tests/Newsroom/NewsroomWireTests.cs` (FR-021)
- [X] T065 [P] [US4] SC-010 in a new `Tests/Newsroom/NewsroomLeakTests.cs`: every title, lead, headline, episode title, name of a show, credit, link and sentence of the recorded runs holds a marker; 0 markers and 0 other fields in every stream. The search is a helper of `Tests/Support/NewsroomRig.cs`, which the streams of T053 to T058, T064 and T066 call too (FR-016)
- [X] T066 [P] [US4] SC-012 (1) to (8) in a new `Tests/Newsroom/NewsroomIsolationTests.cs`; (3) and (6) over a real socket; (6) with an infinite stop limit of the host, so that a stream that is not cut holds the test and cannot pass at the end of the limit; running order and as-run records are compared with those of a run without a client. Beside them: the agent throws: one log line with the type, `RUN_ERROR`, the place is free (FR-025, FR-029)
- [X] T067 [US4] `Director/Newsroom/NewsroomStatus.cs`, `NewsroomStatusAgent.cs` and `NewsroomRoutes.cs`: data-model.md `Stream.waiting changes`, `Stream.repeat` and `Stream.end`; subscribe and publish under one lock, the cut of a slow client and at the stop, the two log lines (research.md R7; contracts/newsroom-status.md "Ends", "Log and trace"). T064 to T066 pass (FR-021, FR-025, FR-026, FR-029)

### Step 6: the page

- [X] T068 [US4] `Jint` in `Directory.Packages.props` and `Tests/LabRadio.Tests.csproj`, with its rows in `THIRD-PARTY-NOTICES.md`; then the tests of the scripts in a new `Tests/Newsroom/PageScriptTests.cs` with a fake `fetch`, clock and page elements (research.md R10). `source.js`: the stream ends; `RUN_ERROR`; silence of 29,999 ms and of 30,000 ms; no answer; 401; an event cut in two parts; the next try after 5 s. `page.js`: state, start time and count are shown; a loss marks the states as old, new states take the mark away (FR-027, FR-028, FR-033)
- [X] T069 [US4] New `Tests/Newsroom/NewsroomPageTests.cs`: the four routes of contracts/newsroom-status.md "Page" with their credentials and the headers of `/page`; 15 cards with skills, limits, marks and the statement for a limit that no code enforces; texts are encoded; no inline script or style and no other address; the link on `/page`, with the row FR-027 of plan.md "Changed expectations" in `Tests/LanPage/PageEncodingTests.cs` (FR-006, FR-027, FR-028)
- [X] T070 [US4] New `Director/Newsroom/Page/source.js`, `page.js` and `page.css`, embedded by `Director/LabRadio.Director.Host.csproj`; `page.js` knows `source.js` only through one function with two callbacks. T068 passes (FR-027, FR-028)
- [X] T071 [US4] New `Director/Newsroom/NewsroomPage.cs`; the page routes in `NewsroomRoutes.cs`; the link in `Director/LanPage/PageRenderer.cs`. T069 passes (FR-006, FR-027, FR-028)
- [X] T072 [US4] SC-013 (1) to (7) and the development preparation, by quickstart.md §3, in a browser on the workstation with a Release build; raw output in the state root, the result in the implement report. A fault gets a failing test in `Tests/Newsroom/` first, where a test can show it (FR-027, FR-028)
- [X] T073 [US4] Delivery gate of User Story 4 with `scripts/verify.sh` (as T003)
- [X] T074 [US4] Review gate of User Story 4, findings in `specs/011-newsroom-agents/tasks.md` (as T004)
- [X] T075 [US4] Commit of User Story 4 with a complete `THIRD-PARTY-NOTICES.md` (as T005)

**Checkpoint**: the main MAF concept of M10 can be seen on the workstation.

---

## Phase 6: Polish

Content of each document: plan.md "Documents to change". SC-017 counts the 8 documents of FR-033; each task gives the count that it reaches.

- [X] T076 [P] SC-015 in a new `Tests/Conventions/PeriodNameScanTests.cs`: the names of the card files and "Programme Planner", as words and as an identifier, are in 0 files under `src/` outside the card files; planted text shows that the scan finds both forms. The exempt ordinary uses are listed one by one, `translator` as the instance role among them (FR-030)
- [X] T077 [P] `docs/ideas/lab-radio.md`: §3.5, §3.8, §5.1, §5.2, §5.3, §7.1, K2 in §9.2 and §12, with version and changelog; the results in §8 and §9.2 follow in T090. 1 of 8 (FR-033, FR-034)
- [X] T078 [P] `docs/grounding/radio-lab-role-mapping.md`: "Today" with the three classes, the cards, the status page and four tools; version. 2 of 8 (FR-033)
- [X] T079 [P] `docs/grounding/1940s-radio-newsroom.md`: only the errors that T017 or T031 found, each with its source; without one, the implement report says so. 3 of 8 (FR-033)
- [X] T080 [P] `docs/research/lab-radio-research.md` §10.1: the findings on AG-UI, dated, each marked as measured, read or inferred. 4 of 8 (FR-033)
- [X] T081 [P] `deploy/README.md`: §13 says that M10 removed the questions; new section 16 with update, token, page, stream, log lines and rollback. `deploy/labradio.env.example` is compared with contracts/configuration.md. 6 of 8 (FR-024, FR-033)
- [X] T082 [P] `README.md`: tools and status of the milestones; `THIRD-PARTY-NOTICES.md` is compared with plan.md "New packages". 8 of 8 (FR-033)
- [X] T083 SC-016: delivery gate of Polish with `scripts/verify.sh` (as T003; quickstart.md §1); the only changed expectations since M9 are the rows of plan.md; 0 real feed items, headlines or episodes in tracked files (FR-032)
- [X] T084 Review gate of Polish, findings in `specs/011-newsroom-agents/tasks.md` (as T004)
- [X] T085 Commit of Polish with a complete `THIRD-PARTY-NOTICES.md` (as T005)

---

## Phase 7: Board and exit record

Starts after T085 and after the review of the whole branch (`cupid:review`, the hook after implement), with the build of the last commit.

- [X] T086 (stop) quickstart.md §4, steps 1 to 5, on both boards: copies for the rollback, the new token before the build, the two old question lines deleted after it, the M10 build of the director, both writer hosts and the speech host, published from a clean checkout. It waits until both boards are free. Pass: the units are active, 4 tools, 404 on the removed route, 3 of 3 agent cards (FR-007, FR-013, FR-024, FR-031)
- [X] T087 (stop) SC-014 by quickstart.md §5, steps 1 to 4, on the director board with one development run: 5 of 5 moments, 10 of 10 changes within 1 s, the sign-off, 0 titles. It waits for T086 and a free board (FR-016, FR-019, FR-021, FR-027)
- [X] T088 (stop) quickstart.md §5, step 5, after T087: how long a client that vanishes without closing keeps its place; a record with no pass limit (research.md R7) (FR-025)
- [X] T089 SC-017, the exit record `docs/experiments/<UTC date>-m10-exit.md` in its 3 parts: the redacted results of quickstart.md §1 to §5, the carried topics (slug, severity, reason), the process table (sessions against the plan of 3, range 2–4; late-task share; escaped defects) (FR-033)
- [X] T090 `docs/ideas/lab-radio.md` §8 (M10 row with its sessions) and §9.2 (M10 exit), version and changelog; the M10 column in `docs/process-improvements.md`; the status in `README.md` (FR-033)
- [X] T091 Delivery gate, review gate and commit of `docs/experiments/<UTC date>-m10-exit.md` and the documents of T090 (as T003 to T005)

---

## Maps

### Recorded selections (T001)

| # | Input | Rule of SC-004 |
|---|---|---|
| 1 | more than 8 usable items | the limit, newest first |
| 2 | one id twice in the store | a repeat |
| 3 | items on both sides of the age limit | an item over the age limit |
| 4 | an aired item, scheduled run | left out |
| 5 | an aired item, development run | kept, after the others |
| 6 | a lead with the dateline of a wire service | wire copy by dateline |
| 7 | a title with the bracketed credit of a wire service | wire copy by bracketed credit |
| 8 | a bracketed credit of the feed itself | the feed's own credit |
| 9 | the first source is stopped | a stopped first source |
| 10 | the second source is disabled, scheduled run | not used |
| 11 | the second source is disabled, development run | used |
| 12 | no source has a usable item | an empty selection |
| 13 | fewer than 8 stories, more headlines than places | headlines fill up to 8 |
| 14 | 8 stories and headlines | no room for headlines |
| 15 | the second source is chosen, headlines are stored | no headline |
| 16 | a section that is not allowed, and a link without a section | both left out |
| 17 | a headline with a number of a chosen story | the same story by number |
| 18 | a headline with a name of a chosen story | the same story by name |
| 19 | stories that aired 47 and 49 hours ago | the first keeps its headline out, the second does not |
| 20 | the Japanese store cannot be read | the English stories stay |

### Requirements

| Requirement | Tasks |
|---|---|
| FR-001 (15 cards) | T006, T010, T011, T012 |
| FR-002 (content of a card) | T006, T010, T011, T012, T017 |
| FR-003 (skill) | T006, T008, T010, T011, T012, T031 |
| FR-004 (limit) | T006, T010, T011, T012, T017, T031 |
| FR-005 (skill check) | T006, T007, T013, T031 |
| FR-006 (one source of the texts) | T008, T014, T015, T016, T017, T069, T071 |
| FR-007 (agent cards) | T008, T014, T015, T018, T086 |
| FR-008 (start stops) | T006, T009, T010, T014, T015, T016 |
| FR-009 (three parts) | T021, T022, T023, T026, T027, T028, T029 |
| FR-010 (nothing on air changes) | T002, T025, T029, T030 |
| FR-011 (separate parts, failures) | T021, T022, T023, T024, T026, T027, T028, T029 |
| FR-012 (recorded selections) | T001, T002, T030 |
| FR-013 (stub removed) | T035, T036, T037, T038, T086 |
| FR-014 (old setting) | T036, T037 |
| FR-015 (one AG-UI route) | T042, T043, T044, T047 |
| FR-016 (content of the status) | T043, T044, T051, T052, T065, T087 |
| FR-017 (state, time, count) | T051, T052, T053 |
| FR-018 (rules of the states) | T051 to T063 |
| FR-019 (work and count) | T051 to T063, T087 |
| FR-020 (reset) | T051, T052, T053, T059, T063 |
| FR-021 (stream) | T043, T064, T067, T087 |
| FR-022 (two credentials) | T046, T050 |
| FR-023 (the token opens nothing else) | T046, T047, T050 |
| FR-024 (setting) | T045, T048, T049, T081, T086 |
| FR-025 (8 streams, slow client) | T046, T050, T066, T067, T088 |
| FR-026 (what a client sends) | T048, T050, T067 |
| FR-027 (page) | T068, T069, T070, T071, T072, T087 |
| FR-028 (replaceable data part) | T068, T069, T070, T071, T072 |
| FR-029 (isolation) | T051, T052, T066, T067 |
| FR-030 (period names) | T076 |
| FR-031 (old records) | T025, T029, T086 |
| FR-032 (tests without a board) | T001, T083 |
| FR-033 (documents) | T038, T042, T068, T077, T078, T079, T080, T081, T082, T089, T090 |
| FR-034 (end of M7) | T037, T077 |

### Success criteria

| Criterion | Cases by task |
|---|---|
| SC-001 (cards) | T006: 15 cards, 5 of 7 faults; T007: 2 of 7; T013: every skill; T009: 2 starts; T017: 15 files read, lab facts |
| SC-002 (truth of the cards) | T017; T031 for three cards |
| SC-003 (agent cards) | T008: 3; T018: 1 |
| SC-004 (selection) | T002: recorded; T030: 20 |
| SC-005 (separate parts) | T021, T022, T023: 1 each; T024: 3 |
| SC-006 (resume) | T025: 5 and 3 |
| SC-007 (stub removed) | T035: 1, 2, 6; T036: 3, 4, 5 |
| SC-008 (states) | T053: 15 and 3; faults, by persona: T054: 1; T055: 3, 13; T056: 7, 9 and the cut preparation; T057: 8, 15; T058: 10; no failure: T055: 3; T058: 1; T051: 2 |
| SC-009 (streams) | T064: 5, 5, 6 |
| SC-010 (no fetched text) | T065 |
| SC-011 (credentials) | T045: 4; T046: 2, 6, the form; T047: routes; T048: 1, secrets and texts |
| SC-012 (isolation) | T066: 1–8 |
| SC-013 (page) | T072: 1–7 |
| SC-014 (director board) | T087 |
| SC-015 (terms) | T076 |
| SC-016 (earlier tests) | T083 |
| SC-017 (documents, exit record) | T077 to T080: 1 each; T081, T082: 2 each; T089: 3 parts |

### Tests with no counted case (rows of plan.md, in order)

| Row | Task |
|---|---|
| unknown persona id; `id`, file name and `number`; period limit without a source; callable skill that is no operation | T006 |
| callable skills and operations of a host differ | T008 |
| repeated headline id; failing store of the first news feed | T021, T024 |
| undo; a piece that spans a reset; stopped feed, feed not due, daily cap | T051, T054 |
| writer host not ready; `speak` cut; audio not fetched; last good bulletin; damaged episode file; ident left out | T055, T056, T057, T058 |
| the repeat while a change waits | T064 |
| an event of a wrong shape | T043 |
| body too large, not JSON, wrong type; `tracestate` and query | T048 |
| the agent throws | T066 |
| `source.js`, `page.js` | T068 |

### Changed expectations (rows of plan.md, in order)

| Row | Task |
|---|---|
| `Questions/*` and the other question tests | T037 |
| `McpToolListTests` | T035, T037 |
| `McpTrustTests`, `SettingsStartupTests` | T036, T037, T045 |
| `DirectorStartTests`, `DisplayLimitTests` with `POST /control/ask` | T037 |
| `DisplayLimitTests.AddDirector_LogFilters_…` | T050 |
| `PageEncodingTests` | T069 |

## Dependencies & Execution Order

- Phase 1: T001 → T002 → T003 → T004 → T005. It blocks User Story 2; the other stories only share the branch with it.
- Phase 2 after T005: T006 to T009 side by side; T010 → T011 and T012 → T013; T014, T015 and T016 after T011 and T012; T017 after T016.
- Phase 3 after T020 (the cards of T031): T021 to T025 side by side; T026, T027 and T028 side by side; then T029 → T030 → T031.
- Phase 4 needs only T005 and can move. It shares `DirectorApp.cs`, `McpTrustTests.cs`, `SettingsStartupTests.cs` and the test hosts with
  Phases 2 and 5, so it does not run beside them. T035 and T036 → T037 → T038.
- Phase 5 after T034 and T041: the steps in order. Step 1: T042 → T043 → T044. Step 2: T045 to T048 side by side; T049 → T050. Step 3:
  T051 → T052. Step 4: T053 → T054 to T058 → T059 → T060, T061 and T062 side by side → T063. Step 5: T064 to T066 side by side → T067.
  Step 6: T068 → T069 → T070 → T071 → T072.
- Phase 6 after T075: T076 to T082 side by side; then T083 → T084 → T085.
- Phase 7 after T085 and the branch review: T086 → T087 → T088 → T089 → T090 → T091.
- All tests of `Tests/` are one assembly: a test compiles when the types of the others exist. Workers side by side join before the red run
  is logged.

## Parallel examples (at most 3 workers)

- US1: T006 (loader), T007 (skill check), T008 (agent cards); then T009; then T011 and T012 (card files); then T014, T015 and T016 (hosts).
- US2: T021, T022 and T023 (tests of the parts); then T024 and T025; then T026, T027 and T028 (the parts).
- US3: T035 and T036 (tests).
- US4: T045, T046 and T047, then T048; T054, T055 and T056, then T057 and T058; T060, T061 and T062; T064, T065 and T066.
- Polish: T077, T080 and T081; then T076, T078 and T079; then T082.

## Implementation Strategy

MVP: Phases 1 and 2, a card for each persona. Each phase is a commit of its own with a green gate, and a stop after each story is useful;
the exit needs all four. The selections are recorded first, because they cannot be recorded after the split. User Story 4 is the largest
part and holds the main MAF concept; its first task on the wire (T043) shows early whether the preview package behaves as in the test of
research.md R7. A board gets a build only by T086 and by an update that fixes a bug.

---

## Phase 8: Convergence

- [X] T092 Add a row to `THIRD-PARTY-NOTICES.md` for each shipped package that has none, with the licence read in the package: `Google.Protobuf`, `Microsoft.Agents.AI.Hosting.AspNetCore`, `Microsoft.Extensions.AI.Abstractions`, `Microsoft.Extensions.AI.Evaluation`, `Microsoft.Extensions.Compliance.Abstractions`, `Microsoft.Extensions.VectorData.Abstractions`, `Microsoft.ML.Tokenizers`, `OpenTelemetry.Api`, `OpenTelemetry.Api.ProviderBuilderExtensions`, `System.Diagnostics.DiagnosticSource`, `System.IO.Pipelines`, `System.Numerics.Tensors`, `System.Text.Encodings.Web`; name the platform packages of `com.github.csukuangfj.piper.phonemize` in its row; compare the table with the `.deps.json` files of a Release build; correct the topic `transitive-notices` in `docs/experiments/2026-12-30-m10-exit.md`, which names 4 packages, per Constitution "Commit gate" (partial)
- [X] T093 Report `news_writing` as failed in `Director/Workflow/NewsExecutor.cs` when the news budget ends during the wait for the writer host and there are stories; first a failing case in `Tests/Newsroom/NewsReportTests.cs` with a `HealthWait` less than one `CallTimeout` below the `NewsBudget`; result, reason and log lines of the step stay, per FR-018 (partial)
- [X] T094 Report `recordings` as failed in `Director/Workflow/PodcastCandidateExecutor.cs` when an episode cannot be downloaded because the measuring library is missing (`episode_unreadable`); first a failing case in `Tests/Newsroom/RecordingReportTests.cs`; name the case in the row `recordings` of `data-model.md`, per FR-018 and data-model.md "Work of each persona" (partial)
- [X] T095 Correct the limit on numbers in `news_writing.json` and `translation_check.json` of `src/LabRadio.Shared/Personas/Cards/`: only "one" with no magnitude or unit after it and no currency sign before it is not checked (`Director/Gate/NumberRule.cs`), per FR-002 and US1 (contradicts)
- [X] T096 Call the search for fetched text in the five report tests without it: the two `Preparation_…` tests, `FeedRead_AfterAPreparation_…` and `Restart_ProgrammeHasAired_…` in `Tests/Newsroom/PersonaStatesTests.cs`, and `Render_RetryGivesTheRecording_…` in `Tests/Newsroom/SpeechReportTests.cs`, per SC-010 (partial)
- [X] T097 The `phase-reviewer` agent reviews commit 2684285 (test support), which was written after the review of its phase; the result goes into section 5 of `docs/experiments/2026-12-30-m10-exit.md`, per Constitution "Review gate for a phase" (partial)

## Phase 9: Convergence

- [X] T098 Correct the limit on copied words in `src/LabRadio.Shared/Personas/Cards/news_writing.json`: the check leaves out every capitalised word that is not on the stop list, not only names (`Director/Gate/OverlapRule.cs`, `Director/Gate/NameRule.cs`), so a text that copies a title in title case airs; pin it in `Tests/Gate/` with a hand-written title in title case and the same one in sentence case; the check stays as it is (FR-010) and goes as a topic into section 6 of `docs/experiments/2026-12-30-m10-exit.md`, per SC-002 and FR-004 (partial)
- [X] T099 Keep the trace ids that a client sends in `traceparent` out of the log lines of `POST /newsroom`, accepted and refused, in `Director/Newsroom/NewsroomRoutes.cs`: today they are the `TraceId` and the `ParentId` of each exported line; first the two ids of the client in the search of `Search_AcceptedAndRefusedRequests_FindsNoTokenAndNoTextOfAClientAsync` (`Tests/Newsroom/NewsroomRequestTests.cs`), which leaves them out; then the row on `traceparent` in research.md R8, per FR-026 and SC-011 (partial)
- [X] T100 Correct the limits on numbers in `news_writing.json`, `translation_check.json` and `story_choice.json` of `src/LabRadio.Shared/Personas/Cards/`: both checks also let "one third" and "a quarter" pass, and a lone "one" in an English title does not count as a shared number; use a wording that gives examples and does not claim to be complete, and pin each example of a card in `Tests/Gate/` or `Tests/Source/`, per SC-002 and FR-004 (partial)
- [X] T101 Correct the number of changes of a programme in data-model.md "Stream", in research.md R7 and in the comment on the limit in `Director/Newsroom/NewsroomSubscription.cs`: an episode whose path `robots.txt` disallows gives two changes and is not counted as a download, so a preparation can make more than 1,024 (2,002 with 1,000 episodes, measured; a client that read got all of them), per data-model.md "Stream" (contradicts)
- [X] T102 Name in the row `playout` of data-model.md "Work of each persona" the case without a piece: a running order that cannot be read, of a programme that has records already (`Tests/Newsroom/PlayoutReportTests.cs` pins it), per FR-018 (partial)
- [X] T103 Name the section "Notes on the cards" (marks, kinds, short names of the sources, count) in `contracts/newsroom-status.md` "Page"; it stays, because the cards cite their sources by short names, per FR-027 (unrequested)
- [X] T104 Bring the exit record up to date after T098 to T103: section 5 (this convergence), section 7 and the M10 column of `docs/process-improvements.md` (late-task share, escaped defects), the test counts of SC-016, per SC-017 (partial)

## Phase 10: Convergence

- [X] T105 Report `recordings` as failed when the pool has pairs of the level but none has a valid clip: `PoolRead` of `Director/Pairs/PairPool.cs` tells it to `Director/Workflow/PairsExecutor.cs`; first a failing row in `Pairs_OneChoice_PassesOnTheChosenPairsAsync` (`Tests/Newsroom/RecordingReportTests.cs`), and one with a single damaged clip, which stays `done`; name both cases in the row `recordings` of data-model.md; the result, its reason `no_candidates` and the log lines stay, per FR-018 and data-model.md "Work of each persona" (partial)
- [X] T106 Report `bulletin` as failed when the phrase index cannot be written at the Japanese attribution, in `AddFromJapaneseAsync` of `Director/Workflow/NewsExecutor.cs`: today the headlines are lost and no persona fails; first a failing test in `Tests/Newsroom/NewsReportTests.cs`; `News_CheckCannotBeRecorded_PersonaThatChecksFailsAsync` stays as it is, and so does what airs, per FR-018 and data-model.md "Work of each persona" (partial)
- [X] T107 Name three built cases in data-model.md "Work of each persona": `story_choice`, a last good bulletin with an invalid recording or an entry over the segment limit is +0; `continuity`, a segment summary that cannot be written is no failure; `recordings`, no room in the archive starts no download and is no piece, in a preparation too; pin the last one for a preparation in `Tests/Newsroom/RecordingReportTests.cs`, per FR-018 (partial)
- [X] T108 Bring the exit record up to date after T105 to T107: section 5 (this convergence), section 7 and the M10 column of `docs/process-improvements.md` (late-task share, escaped defects), the test counts of SC-016, per SC-017 (partial)
