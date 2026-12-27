---

description: "Task list for M8 touch display with readings"
---

# Tasks: M8 touch display with readings

**Input**: Design documents from `specs/009-touch-display/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md),
[contracts/](contracts/), [quickstart.md](quickstart.md)

## Rules

**Start condition**: the files of `specs/009-touch-display/` are committed before T001; that commit and the test counts of the branch
are in the implement report.

**Tests**: MANDATORY (constitution III, test-first). A test task comes before the code task it covers; each test fails before its code,
and its red run is logged. A compile error for a member that the code task adds counts as red; the log names the member. A counted case
that passes when written is named as such in the log, and a mutant shows once that it can fail. `dotnet test` needs no board, display,
audio device or live model (FR-025). "Test style", "Test timing", "Literals and constants" and "Comments" of the constitution apply.

**Every task**: `cupid:guard` runs before the first edit; each library API is checked against the pinned package (AGENTS.md A.3); no
package, project or interface that plan.md does not name; SPDX headers (L.4); time through `TimeProvider`; one declaration per contract
value, contract tests use literals; no requirement, criterion, task or research id in code; no lab value and no pool sentence in a
tracked file; an item gets its notices row in the task that adds it (L.7); `dotnet format LabRadio.slnx` before staging (A.7).

**Counted cases**: each case of a criterion has its own test or Theory row and is named in one task; the cases of SC-011 (touch) are
numbered 1 to 19 in the order of the specification. The maps are at the end.

**Changed expectations**: a changed expectation of an M0 to M7 test belongs to a row of plan.md "Changed expectations"; any other one
stops the task and is reported. No test is skipped between phases.

**(stop)**: the task needs the board or hands at the display. It says who waits for what and starts only after that. No board work
from the preparation lead to the sign-off of the daily programme, except T078, whose check is that programme. The GPU board does not change.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task); at most 3 workers
- **[Story]**: US1 (checked readings), US2 (the display follows the programme), US3 (a touch mutes), US4 (the radio does not notice)

---

## Phase 1: Setup and Foundational

**Purpose**: packages, the display project with its settings and exit codes, the shared records and the data files. One commit.

- [X] T001 Build telemetry off, before any package of this feature is restored: test first in a new `tests/LabRadio.Tests/Conventions/BuildTelemetryTests.cs` (the target `AvaloniaStats` in `Directory.Build.targets` exists and is empty), then the target (plan.md "Build telemetry")
- [X] T002 New project `src/LabRadio.Display/LabRadio.Display.csproj` in `LabRadio.slnx` with references to `LabRadio.Contracts` and `LabRadio.Shared` only and a `Program.cs` that only ends with 0, so that the test project can reference it; `Avalonia.LinuxFramebuffer` and `Avalonia.HarfBuzz` in `Directory.Packages.props`; `THIRD-PARTY-NOTICES.md` rows for both, their transitive packages, Skia, and the system libraries (plan.md "New packages") (FR-013)
- [X] T003 `DotNetG2P.MeCab` in `Directory.Packages.props` and, alone, in `src/LabRadio.Pairs.Import/LabRadio.Pairs.Import.csproj`; `THIRD-PARTY-NOTICES.md`: rows for the package, `DotNetG2P` and the dictionary with its three holders; the two candidate rows go (research.md R5) (FR-001)
- [X] T004 `Avalonia.Headless` in `tests/LabRadio.Tests/LabRadio.Tests.csproj` with the reference to the display project; the font subset "LabRadio Test Glyphs" and its README in `tests/LabRadio.Tests/Fixtures/fonts/`, with `LICENSES/OFL-1.1.txt`, `REUSE.toml`, a binary line in `.gitattributes` and notices rows for the package, the font Inter that it brings, and the subset (research.md R13; AGENTS.md L.6)
- [X] T005 Shared values, tests first in `tests/LabRadio.Tests/Shared/Configuration/SettingParserTests.cs` for the one new check, a loopback base URL (contracts/configuration.md). In `src/LabRadio.Shared/`: that check in `SettingParser`; the key and the length check of the control token, whose literals move from `HostSettings`; `HostSettings.ControlTokenKey` stays and refers to the shared constant, so its users do not change; the station name, used by `src/LabRadio.Director.Host/LanPage/PageRenderer.cs`; 69 in `Hosting/ExitCodes.cs` (`ImportApp.SourceStopped` has the same number and another meaning)
- [X] T006 [P] Tests in new `tests/LabRadio.Tests/Display/DisplaySettingsTests.cs` and `DisplayDevicesTests.cs`: SC-013, 12 cases (each of the 6 keys missing and invalid: 78, the key named, the value not shown); both ends of each range are valid; SC-017 (8) no screen and (9) no touch panel at the start give 69, and so does a well-formed output or link that is not found; the search runs on a folder tree in a temporary folder (research.md R9) (FR-021, FR-023)
- [X] T007 `DisplaySettings.cs`, `DisplayDevices.cs` (the search only) and the start-up in `Program.cs` of `src/LabRadio.Display/`; until T045 the program ends after the search; log on standard output in UTC, no OTLP. T006 passes (contracts/configuration.md) (FR-021, FR-023, FR-024)
- [X] T008 [P] Wire tests with literal JSON: the field `readings` in `tests/LabRadio.Tests/Contracts/PairRecordTests.cs` (last field, absent when null, `reading` absent when a part has none; contracts/readings-record.md); the state on air and idle, the mute reply and the three routes in a new `tests/LabRadio.Tests/Contracts/DisplayRecordTests.cs` (contracts/display-routes.md) (FR-002, FR-008, FR-009)
- [X] T009 [P] `src/LabRadio.Contracts/`: new `ReadingPart.cs`, `CueEvent.cs`, `DisplayState.cs` (with `DisplayPhase`), `DisplayEntry.cs`, `DisplayMuteReply.cs`; `PairRecord.cs` extended. Rules: data-model.md `ReadingPart.TextOf`, `ReadingPart.Reading`, `PairRecord.Readings`, `CueEvent.StartedAt`, `DisplayState.Phase`, `DisplayState.Cue`, `DisplayState.Entry`, `DisplayEntry.Kind`, `DisplayEntry.Text`, `DisplayEntry.English`, `DisplayEntry.Credit`. T008 passes (FR-002, FR-008, FR-009)
- [X] T010 [P] Data files, tests first: the format of both asset manifests in `tests/LabRadio.Tests/Deploy/AssetManifestFormatTests.cs` (set-up row of plan.md) and the SHA-256 of the judge prompt in a new `tests/LabRadio.Tests/Import/JudgePromptTests.cs`. Then `deploy/readings-assets.json`, `tar.gz` in `tools/fetch-assets.cs`, `src/LabRadio.Pairs.Import/Readings/judge-prompt.txt` embedded, its `eol=lf` line in `.gitattributes` (research.md R3, R5). One run of the tool places the dictionary in an untracked folder with every hash right (FR-001, FR-005)
- [X] T011 Delivery gate of Setup and Foundational: the steps of `scripts/verify.sh` pass (Release build with the format verify and 0 warnings, every test, `reuse lint`)
- [X] T012 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the phase diff once against its tasks, the sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; after a fix T011 runs again
- [X] T013 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete; staged by explicit path; the hook runs; never pushed

**Checkpoint**: User Story 1 starts, beside Phase 2.

---

## Phase 2: Early board check

**Purpose**: picture and touch without a desktop, before the screen is built. It changes no tracked file, so it has no commit; the
redacted results go into the exit record (T079).

- [X] T014 Spike under `spikes/`, untracked: a minimal window on the display project with one Japanese sentence of its own and one button, which logs each touch, ends with 69 on a loss and has a unit of its own, published for `linux-arm64`, self-contained and not single-file; and a timer that reads a pool with readings, written by the spike, with `JsonLines.Read` (quickstart.md §2)
- [X] T015 (stop) Quickstart.md §2, steps 1 to 7, on the director board. It starts when the board is free; the operator is then at the display (look, touch, unplug, plug in, ruler). A miss in step 1 or 2 stops T042 to T045 and every later task of the screen and goes to a decision; a miss in step 4 or 5 goes to a decision before T063, T064, T066 and T067, in step 6 before T049 (FR-013, FR-021)
- [X] T016 (stop) Quickstart.md §2, step 8: a read of the pool with warm code takes at most 150 ms; the first read of a process is recorded. It starts when the board is free; no hands are needed. A miss goes to a decision before T036 starts (FR-011, FR-017)

---

## Phase 3: User Story 1 - Every Japanese sentence has checked readings (Priority: P1) 🎯 MVP

**Goal**: the command `readings` gives each kanji word of the pool a checked reading or a recorded reason.

**Independent Test**: the command on a small pool with a fake analyser and a fake judge; then again, with no request.

### Look at the closed table

- [X] T081 [US1] Before T019: the judge of the gate record and the local model of FR-005 each look once at the 44 rows of contracts/readings-table.md, each row with an example sentence; the sentences and the answers stay in the state root. A row that one of them doubts is removed or narrowed; a row that FR-004 names goes to a decision first; no reading is added. The contract, with its counts, and the implement report get the result (SC-005) (FR-004)

### Tests first

- [X] T017 [US1] Set-up: `src/LabRadio.Pairs.Import/Readings/ReadingSettings.cs` with the key constants only; the keys and a fake of the analyser's `ITokenizer` in `tests/LabRadio.Tests/Support/ImportRig.cs`; the route `/v1/models` in `tests/LabRadio.Tests/Fakes/FakeModelServer.cs`. The present tests of both stay green
- [X] T018 [P] [US1] SC-004, 16 cases with their expected parts as literals, in a new `tests/LabRadio.Tests/Import/ReadingAlignmentTests.cs`; beside them 𠮟, a kanji outside the basic plane, as one character (research.md R1) (FR-002, FR-003)
- [X] T019 [P] [US1] SC-005 in a new `tests/LabRadio.Tests/Import/SentenceWordsTests.cs`: one case per row of contracts/readings-table.md (44 before T081) and 3 words of each class outside the table; 何か月 and 何か国 are no 何 read alone; one case outside each condition of a row, those of T081 too; a number word that the analyser gives whole keeps its reading for the judge, but 十分, 人気, 一月 and 何分 are held back; 月 before あたり, ごと and ぶん is held back. The rows are those that stay after T081 (FR-004)
- [X] T020 [P] [US1] SC-006, 8 cases, in a new `tests/LabRadio.Tests/Import/ReadingJudgeTests.cs`; the cases that only the command shows are in `ReadingsRunTests.cs`. Beside them: a sentence with a space; a sentence that the table alone reads makes no request; an answer that is invalid once and valid the second time; a wrong model name 78; no server 75; a server that refuses the connection after the first sentence: 75, and the records not yet done unchanged; a pool line that does not parse 78, file unchanged (contracts/readings-record.md, contracts/configuration.md) (FR-005, FR-006)
- [X] T021 [P] [US1] SC-007: (1), (3) and (5) in `tests/LabRadio.Tests/Contracts/CompatibilityTests.cs`, where (3) gets a log with an `interrupted` record beside the two present logs; (2) by the present `Playout/M1RunningOrderTests.cs` and `M2RunningOrderTests.cs` and a new literal order with an episode; (4) in `tests/LabRadio.Tests/Pairs/PairSelectionTests.cs`, (6) in `tests/LabRadio.Tests/Import/PoolStoreTests.cs` with an equal sentence and an equal sentence with another recording; a changed sentence loses its readings. (FR-007, FR-008)
- [X] T022 [P] [US1] Command tests in a new `tests/LabRadio.Tests/Import/ReadingsRunTests.cs`: each key missing and invalid 78 with the key and no value; an unknown argument 78; the pool is written before the log; the literal log record with each reason, `no_reading` for a word with 𠮟 that the analyser does not read too; the notice has the bytes of `COPYING`; 0 clip requests and every other field equal; a second run makes 0 requests; no sentence text on the console (contracts/configuration.md, contracts/readings-record.md) (FR-001, FR-005 to FR-007)

### Implementation

- [X] T023 [US1] `src/LabRadio.Pairs.Import/Readings/SentenceWords.cs`: the words of a sentence, the two classes and the closed table. T019 passes (contracts/readings-table.md) (FR-003, FR-004)
- [X] T024 [P] [US1] `src/LabRadio.Pairs.Import/Readings/ReadingAlignment.cs`. T018 passes (research.md R1) (FR-002, FR-003)
- [X] T025 [P] [US1] `src/LabRadio.Pairs.Import/Readings/ReadingJudge.cs`: request, valid answer, rejection, one more try, model check; the time-out on `TimeProvider`, no redirect, no proxy (research.md R3) (FR-005)
- [X] T026 [P] [US1] `src/LabRadio.Pairs.Import/Pool/PoolStore.cs` keeps the readings of an equal sentence for one run. T021 passes (research.md R4) (FR-007)
- [X] T027 [US1] The checks of `ReadingSettings.cs`, `ReadingsRun.cs` and `ReadingsApp.cs` in `src/LabRadio.Pairs.Import/Readings/`, the record in `ImportLog.cs` with its corrected doc comment, the notice path in `ImportPaths.cs`, the argument in `Program.cs`. Exit 130 exists: `ImportApp.Interrupted`; 75 is new, `ImportApp.RobotsUnreachable` has another meaning. T020 and T022 pass (research.md R4) (FR-001, FR-006, FR-007)
- [X] T028 [US1] Pin before the pool run, in the implement report by SHA-256: the sample rule of SC-003, with the rule for a repeat and for fewer than 20 sentences left, and the judge prompt (quickstart.md §3, step 5)
- [X] T029 [US1] SC-002: quickstart.md §3, steps 1 to 4 and 6, on a copy of the import state root with the live model on the workstation. (FR-001 to FR-007)
- [X] T030 [US1] SC-003: quickstart.md §3, step 5: 20 sentences with a shown reading, judged as in the gate record; at most 2 wrong, and 0 of the 9 known mistakes shown. After the pass, step 7: pool, notice and log go back into the import state root. A fault in table or alignment is fixed here with a test that holds the word and its context, raises `versions.rules`, and T029 and T030 run again; a table row is only removed or narrowed, and a row that FR-004 names goes to a decision first (FR-004, FR-005)
- [X] T031 [US1] Delivery gate of US1 (as T011)
- [X] T032 [US1] Review gate of US1 (as T012)
- [X] T033 [US1] Commit of US1 (as T013)

**Checkpoint**: the pool has its readings; the radio does not read them yet.

---

## Phase 4: User Story 2 - The display follows the programme (Priority: P1)

**Goal**: the entry on air is on the screen, a pair with its readings, in step with the sound.

**Independent Test**: a programme with a scripted player on the fake clock; the state after each entry and the drawn screen.

### Tests and code of the director

- [X] T034 [US2] SC-009, cases (1) to (8) and (11), in a new `tests/LabRadio.Tests/Playout/PlayoutCueTests.cs`: the cue of `PlayoutService` is read while the player holds; its start time is the `at` of the `started` record (data-model.md "Cue") (FR-012)
- [X] T035 [US2] `RecordStartedAsync` in `src/LabRadio.Director.Host/Playout/AsRunLog.cs` returns its time; new `PlayoutCue.cs`; `PlayoutService.cs` sets, ends and clears the cue; `PlayoutService.State` does not change. T034 passes (research.md R6; data-model.md `PlayoutCue.Ended`) (FR-009, FR-012)
- [X] T036 [P] [US2] New `tests/LabRadio.Tests/Display/DisplayStateTests.cs`, literal bodies of `GET /control/display`: SC-010 (1) to (9) and (15) to (17); SC-009 (9), the first request in the middle of an entry; SC-008 for the state route, 3 of 9; a failure gives 500, no body and one error line with the type. The pool is read once per cue, also when it is missing and with requests at once; parts that do not join give no readings; the start of the host calls `Find` once, and a missing pool or a read that takes long does not hold the start (contracts/display-routes.md; research.md R6) (FR-007, FR-009 to FR-011, FR-014)
- [X] T037 [P] [US2] New `tests/LabRadio.Tests/Display/NextStartTests.cs`: SC-010 (10) to (13) and (18); the next start on a day of a clock change; a development run does not count (data-model.md "Display state") (FR-016)
- [X] T038 [US2] `Find` in `src/LabRadio.Director.Host/Pairs/PairPool.cs`, called once in the background at the start of the host; the property for `can_mute` in `Playout/MuteControl.cs`, used by `MuteAsync` too; the state and its route in a new folder `src/LabRadio.Director.Host/Display/`, mapped in `DirectorApp.cs` with the token, then loopback by `DevelopmentTrigger.IsFromLoopback`. T036 and T037 pass (research.md R6, R7; data-model.md `DisplayState.CanMute`, `DisplayState.NextStartLocal`, `DisplayState.Cue`, `DisplayState.Entry`, `DisplayEntry.Text`, `DisplayEntry.Japanese`, `DisplayEntry.English`, `DisplayEntry.Credit`) (FR-009 to FR-011, FR-016)

### Tests and code of the display

- [X] T039 [P] [US2] New `tests/LabRadio.Tests/Display/DirectorClientTests.cs` with a fake handler and the fake clock: SC-017 (5), every 250 ms, one request at a time, and every 5 s while the connection is lost; SC-009 (10), the director is lost and returns; the token only in the header. 401, 403, 429, 500 and a body that cannot be read count as no answer; the reason is logged once per loss, without token and text (FR-010, FR-013, FR-016)
- [X] T040 [P] [US2] New `tests/LabRadio.Tests/Display/ScreenTests.cs`: each condition of the table in data-model.md "Display program" without button and message; SC-017 (1), the lost connection after the time-out, also when each reply is a refusal, an error status or not readable; the one log line per loss of this case is tested in T039 (FR-014 to FR-016)
- [X] T041 [US2] `DirectorClient.cs` and `Screen.cs` in `src/LabRadio.Display/`: a plain `HttpClient`, no redirect, no proxy, the time-out on `TimeProvider`; the screen is a pure function. T039 and T040 pass (research.md R8) (FR-013 to FR-016)
- [X] T042 [US2] The headless session in a new `tests/LabRadio.Tests/Support/HeadlessScreen.cs`; new `tests/LabRadio.Tests/Display/ScreenViewTests.cs`: SC-018 but the size of the button, 8 of 10 at two scales; a text is drawn whole, every rectangle inside its control; no break inside a part with a reading; an equal state draws no frame; one line per drawn entry with id, index and time, no text; no font with Japanese ends start-up with 78 and one line (research.md R8, R10, R13) (FR-014, FR-015, FR-017, FR-020, FR-023)
- [X] T043 [US2] SC-010 (14) in a new `tests/LabRadio.Tests/Display/LongTextTests.cs`: a text of 2,000 characters is whole in the reply and cut at its end with "…" on the screen, at the least size; one of 600 is whole on the screen; a Japanese sentence that is too long is not cut inside a part with a reading (research.md R11) (FR-015)
- [X] T044 [US2] `src/LabRadio.Display/ReadingText.cs`: the one control for every text (research.md R10). It cuts a text that does not fit at the least size at its end with "…". T043 passes (FR-014, FR-015, FR-020)
- [X] T045 [US2] `DisplayApp.cs` and `ScreenView.cs` in `src/LabRadio.Display/`; `Program.cs` asks for the font, starts the output with a forced probe and the client loop, and logs each drawn entry. T042 passes (research.md R8 to R10; contracts/configuration.md, log) (FR-013, FR-014, FR-016, FR-017, FR-020)
- [X] T046 [US2] Delivery gate of US2 (as T011)
- [X] T047 [US2] Review gate of US2 (as T012)
- [X] T048 [US2] Commit of US2 (as T013)

**Checkpoint**: the useful stop of plan.md; the bound, the quiet log, the loss of a device and the unit file (Phase 6) are still needed
before it runs on a board.

---

## Phase 5: User Story 3 - A touch mutes the room speaker (Priority: P2)

**Goal**: one button that mutes and unmutes, and always shows the state that the director reports.

**Independent Test**: touch with a fake sink and read the sink; mute over MCP and read the button.

### The check of the default sink first

- [X] T049 [US3] `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs` answers `inspect` with a settable sink name, `DirectorTestHost.SinkName` when none is given, apart from the counted sink commands. New `tests/LabRadio.Tests/Playout/DefaultSinkTests.cs`: SC-011 (14) to (18); `inspect` with an exit code, without a node name, without an id, that does not start, that hangs; a sink whose name begins with that of playout. The three FR-026 rows of plan.md "Changed expectations" change here. A failed check logs one warning line, without a sink name, before the error line of M4, in two forms: another default sink, and one that cannot be read; `tests/LabRadio.Tests/Support/PlayoutRig.cs` gives the player the logger of the rig for it; a failed `set-mute` logs the error line only (FR-026)
- [X] T050 [US3] `SetSinkMuteAsync` in `src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs` checks the default sink and sets the mute by its id, inside the one time-out. It writes the warning line, and its doc comment says so; `IAudioPlayer` and `MuteControl` do not change. T049 passes (research.md R12) (FR-026)

### Routes and button

- [X] T051 [P] [US3] New `tests/LabRadio.Tests/Display/DisplayMuteTests.cs`: SC-011 (1) to (6) and (9) to (13) over the routes and the state, (13) with its warning line; each outcome with its status and body; SC-008 for mute and unmute, 6 of 9, with sink, mute state and as-run log unchanged; one information line per touch (contracts/display-routes.md) (FR-010, FR-018, FR-019)
- [X] T052 [P] [US3] SC-008, search in a new `tests/LabRadio.Tests/Display/DisplayLeakTests.cs`: the three routes with marked texts; 0 secrets and 0 entry texts in log lines, scopes, spans, URLs and process arguments, as in `QuestionLeakTests` (FR-010, FR-024)
- [X] T053 [US3] The two mute routes in `src/LabRadio.Director.Host/Display/` through `MuteControl.MuteAsync` and `UnmuteAsync` (data-model.md `DisplayMuteReply.Outcome`, `DisplayMuteReply.Muted`). T051 and T052 pass (FR-010, FR-018)
- [X] T054 [P] [US3] More cases in `tests/LabRadio.Tests/Display/DirectorClientTests.cs` and `ScreenTests.cs`: SC-011 (7) no reply, (8) a second touch and (19) each of `already_muted`, `not_muted` and `nothing_to_mute`: the reported state, no message; SC-017 (2), a change over MCP on the button within 1 s; the lost connection wins over message and button, with `Muted` true too; a state that left before the reply of a touch does not change the button; when the button shows; the message for 5 s. The log line of a touch, and SC-008 for the display client: 0 secrets and 0 entry texts in its log lines and URLs (contracts/configuration.md) (FR-010, FR-016, FR-018, FR-019, FR-024)
- [X] T055 [P] [US3] More cases in `tests/LabRadio.Tests/Display/ScreenViewTests.cs`: SC-018, the size of the button at two scales, the last 2 of 10; the contrast of button and message; a touch on the button starts one call, a touch beside it none (FR-018, FR-020)
- [X] T056 [US3] The touch in `DirectorClient.cs`, button and message in `Screen.cs` and `ScreenView.cs` of `src/LabRadio.Display/`, and the log line of a touch. T054 and T055 pass (data-model.md "Display program") (FR-018 to FR-020, FR-024)
- [X] T057 [US3] Delivery gate of US3 (as T011)
- [X] T058 [US3] Review gate of US3 (as T012)
- [X] T059 [US3] Commit of US3 (as T013)

---

## Phase 6: User Story 4 - The radio does not notice the display (Priority: P2)

**Goal**: no display, request or lost device reaches the programme, and the display comes back by itself.

**Independent Test**: the same programme without a display, with one that stops and with a slow one gives the same files.

- [X] T060 [P] [US4] SC-012, 3 cases in a new `tests/LabRadio.Tests/Display/DisplayIsolationTests.cs`: running order and as-run log are equal byte for byte to those without a display (FR-022)
- [X] T061 [P] [US4] New `tests/LabRadio.Tests/Display/DisplayLimitTests.cs`: SC-017 (3), the request above the bound gets 429, `/control/ask` is not limited and the programme airs on; SC-017 (4), state requests give 0 spans and 0 lines, a refused one keeps its span. The set-up change of `tests/LabRadio.Tests/Questions/QuestionLimitTests.cs` (plan.md) goes here (FR-022, FR-024)
- [X] T062 [P] [US4] New `tests/LabRadio.Tests/Licensing/AnalyserIsolationTests.cs`: SC-017 (6), the display project has no key of the state root and no path of it; SC-017 (7), no radio host and not the display has the analyser in its resolved packages (as `GplIsolationTests`) and none names the dictionary (FR-001, FR-013)
- [X] T063 [P] [US4] Loss while the program runs, in a new `tests/LabRadio.Tests/Display/DeviceLossTests.cs`: the screen or the panel goes away; a frame that is not drawn within 5 s, on the fake clock; an error of the library: one error line and 69 each (research.md R9) (FR-021)
- [X] T064 [P] [US4] New `tests/LabRadio.Tests/Deploy/DisplayUnitTests.cs`, as `WriterUnitTests`: restart rules, 78, 143, its own environment file, no order after the director (FR-013, FR-021)
- [X] T065 [P] [US4] The concurrency policy of the three routes and the two category filters in `src/LabRadio.Director.Host/DirectorApp.cs`; the state handler in `Display/` clears the recorded flag of its span. T060 and T061 pass (research.md R7) (FR-022, FR-024)
- [X] T066 [P] [US4] The watch in `src/LabRadio.Display/DisplayDevices.cs` and the exits in `Program.cs`; the limit of a drawn frame and the errors of the library in `ScreenView.cs` and `DisplayApp.cs`; the end of the process is the one that T015 found not to hang. T063 passes (research.md R9) (FR-021)
- [X] T067 [P] [US4] `deploy/systemd/labradio-display.service`. T064 passes (research.md R9) (FR-013, FR-021)
- [X] T082 [US4] The idle screen shows the next start in local time: `NextStartLocal` in `DisplayState.cs`, `Display/DisplayStateBuilder.cs` with `ProgrammeClock`, `Screen.cs`; the expected values of T036, T037, T039, T040 and T042 change (Clarifications 2026-12-27) (FR-016)
- [X] T068 [US4] Delivery gate of US4 (as T011)
- [X] T069 [US4] Review gate of US4 (as T012)
- [X] T070 [US4] Commit of US4 (as T013)

---

## Phase 7: Polish

SC-016 has 9 parts: the 6 documents here, the 3 parts of the exit record in T079. Content: plan.md "Documents to change".

- [X] T071 [P] SC-016, `docs/ideas/lab-radio.md`: the sections that FR-027 names, with version and changelog (FR-027)
- [X] T072 [P] SC-016, `deploy/README.md` (new section 14; section 10, the default sink) and `deploy/labradio.env.example` (a block for each of the two programs), with placeholders only; section 14 has the publish, the copy and the execute bit of the display program (FR-007, FR-023, FR-026)
- [X] T073 [P] SC-016, `README.md` (status), `docs/research/lab-radio-research.md` §5.6 (the notice of the dictionary) and `THIRD-PARTY-NOTICES.md` (every row of plan.md "New packages" is there, no candidate row is left) (FR-027)
- [X] T074 SC-015: delivery gate of Polish (as T011; quickstart.md §1); the only changed expectations since M7 are the rows of plan.md (FR-025)
- [X] T075 Review gate of Polish (as T012)
- [X] T076 Commit of Polish (as T013)

---

## Phase 8: Board and exit record

It needs the committed build of T076 and follows the convergence and the review of the whole branch.

- [X] T077 (stop) Quickstart.md §4 on the director board: the builds, environment files and pool are kept for a rollback; pool and notice, the director build, then the display unit. It starts when the board is free; the operator then looks at the idle screen; no touch is needed (FR-007, FR-013)
- [X] T078 (stop) SC-014: quickstart.md §5, one full daily programme. It starts when the board is free and the operator is at the display (watch, two touches, unplug and plug in, reboot). The entries that start during the stop or the replug of this check are left out of the 500 ms and listed (FR-014, FR-017 to FR-019, FR-021, FR-026)
- [X] T079 SC-016, exit record `docs/experiments/<UTC date>-m8-exit.md` in its 3 parts: the redacted results of T015, T016, T081, T029, T030, T074, T077 and T078; the carried bugs and topics (slug, severity, reason); the process table (sessions against the plan of 3, range 2–3; late-task share; escaped defects). Also the M8 column of `docs/process-improvements.md` and the range of the exit records in `README.md`
- [X] T080 Delivery gate, review gate and commit of the exit record (as T011 to T013)

---

## Maps

### Requirements

| Requirement | Tasks |
|---|---|
| FR-001 (import command, analyser) | T003, T010, T022, T027, T029, T062 |
| FR-002 (parts) | T008, T009, T018, T024, T029 |
| FR-003 (alignment) | T018, T023, T024, T029 |
| FR-004 (closed table) | T081, T019, T023, T029, T030 |
| FR-005 (judge) | T010, T020, T022, T025, T029, T030 |
| FR-006 (log, resume) | T020, T022, T027, T029 |
| FR-007 (state root, notice, credit) | T021, T022, T026, T027, T029, T036, T072, T077 |
| FR-008 (optional field, compatibility) | T008, T009, T021 |
| FR-009 (state reply) | T008, T009, T035, T036, T038 |
| FR-010 (trust of the routes) | T036, T038, T039, T051 to T054 |
| FR-011 (content) | T016, T036, T038 |
| FR-012 (cue) | T034, T035 |
| FR-013 (own program, 250 ms) | T002, T015, T039, T041, T045, T062, T064, T067, T077 |
| FR-014 (pair on the screen) | T036, T040 to T042, T044, T045, T078 |
| FR-015 (other entries, whole text) | T040 to T044 |
| FR-016 (idle, lost connection) | T037 to T041, T045, T054, T082 |
| FR-017 (500 ms, drawn line) | T016, T036, T038, T042, T045, T078 |
| FR-018 (button) | T051, T053 to T056, T078 |
| FR-019 (touch, message) | T051, T054, T056, T078 |
| FR-020 (sizes, contrast) | T042, T044, T045, T055, T056 |
| FR-021 (lost devices) | T006, T007, T015, T063, T064, T066, T067, T078 |
| FR-022 (isolation, bound) | T060, T061, T065 |
| FR-023 (settings of the display) | T006, T007, T042, T072 |
| FR-024 (logs, traces) | T007, T052, T054, T056, T061, T065 |
| FR-025 (tests need no hardware) | T074 |
| FR-026 (check of the default sink) | T049, T050, T072, T078 |
| FR-027 (documents) | T071, T073 |

### Success criteria

SC-001 (readings gate) passed at entry.

| Criterion | Cases by task |
|---|---|
| SC-002 (import) | T029 |
| SC-003 (shown readings) | T030 |
| SC-004 (alignment) | T018 |
| SC-005 (rules) | T081: the look at the rows; T019 |
| SC-006 (judge) | T020 |
| SC-007 (records) | T021 |
| SC-008 (trust) | T036: 3; T051: 6; T052 and T054: the search |
| SC-009 (cue) | T034: 1–8, 11; T036: 9; T039: 10 |
| SC-010 (content) | T036: 1–9, 15–17; T037: 10–13, 18; T043: 14 |
| SC-011 (touch) | T051: 1–6, 9–13; T054: 7, 8, 19; T049: 14–18 |
| SC-012 (isolation) | T060 |
| SC-013 (settings) | T006 |
| SC-014 (full programme) | T078 |
| SC-015 (earlier tests) | T074 |
| SC-016 (documents, exit record) | T071: 1; T072: 2; T073: 3; T079: the 3 parts |
| SC-017 (limits, clauses) | T006: 8, 9; T039: 5; T040: 1, its log line in T039; T054: 2; T061: 3, 4; T062: 6, 7 |
| SC-018 (screen) | T042: 8; T055: 2 |

### Tests with no counted case (rows of plan.md, in order)

| Row | Task |
|---|---|
| no font with Japanese | T042 |
| the lost connection wins | T054 |
| a state that left before the reply of a touch | T054 |
| ends of the ranges; not found gives 69 | T006 |
| a loss while the program runs | T063 |
| no analyser in the packages; the telemetry target | T062; T001, because the target comes before the first restore |
| the text of the closed table | T019 |
| a space; no request for the table alone | T020 |
| a kanji outside the basic plane | T018, T022 |
| the log line of a touch | T054 |
| invalid once; wrong model; no server; server lost in the run; bad pool line | T020 |
| a changed sentence in the normal import | T021 |
| one pool read per cue; parts that do not join | T036 |
| the pool read at the start of the host | T036 |
| clock change; development run | T037 |
| 2,000 and 600 characters | T043 |
| the forms of `inspect` | T049 |
| drawn whole; no break; no frame | T042 |
| the unit file | T064 |
| both manifests; the judge prompt | T010 |

## Dependencies & Execution Order

- Phase 1: T001 to T005 in order, one worker (they share the package file and the notices). Then T006 → T007, T008 → T009 and T010 side
  by side.
- Phase 2 after T007 and T009, and only T014 before the board. It runs beside Phase 3. T036 waits for T016; T042, T049, T063, T064, T066
  and T067 wait for T015.
- Phase 3 after T013: T017 first, and T081 beside it; T081 before T019. T018, T019 and T021 side by
  side, then T020 and T022. T023 → T024, because it declares the word type;
  T025 and T026 beside them; T027 after T023 to T026; T028 → T029 → T030.
- Phase 4 after T013 and Phase 2; it does not need Phase 3, but its commit follows T033. The director (T034 → T035, then T036 and T037,
  then T038) and the display (T039 and T040, then T041) share no file. T042 → T043 → T044 → T045 after T041; T043 also after T038.
- Phase 5 after T048: T049 → T050 first. T051 and T052 → T053 beside T054 and T055 → T056.
- Phase 6 after T059, because T065 and T066 edit files of Phases 4 and 5.
- Phase 7 after T070. Phase 8 after T076.
- All tests are one assembly: a test compiles when the types of the others exist. Workers side by side use wire names as literals and
  join before the red run is logged; a setting key in `Support/` or `Fakes/` is always the constant (a scan test checks it).

## Parallel examples (at most 3 workers)

- Phase 1: T006 (settings, devices), T008 (records), T010 (data files).
- US1: T081 (look at the table) beside T017; then T018 (alignment), T019 (table), T021 (records); then T020 and T022; then T024, T025, T026. Phase 2 can take one of the three
  places.
- US2: T036 (state), T037 (next start), T039 (client); T040 (screen) when one is free.
- US3: T051 (mute routes), T052 (leak search), T054 (client and screen); T055 when one is free.
- US4: T060, T061, T062; then T063 and T064; then T065, T066, T067. Polish: T071, T072, T073.

## Implementation Strategy

MVP: phases 1 and 3, a pool with checked readings, which needs no board. The first result in the room is User Story 2; plan.md names it
as a useful stop, with mute still over MCP, and T061 to T067 are then needed before the board. Each phase is a commit of its own with a
green gate. A cut of scope is decided separately.

## Phase 9: Convergence

- [X] T083 Add ちかく and のち to the words that make 月 a count of months in `src/LabRadio.Pairs.Import/Readings/SentenceWords.cs`, test first in `tests/LabRadio.Tests/Import/SentenceWordsTests.cs`; no sentence of the pool has 月 before one of them, so the version of the rules stays 1, per FR-004 (contradicts)
- [X] T084 Wait for the work that a release of the programme gate starts before `GetDisplay_ProgrammeInPreparation_GivesTheMuteStateAsync` ends, in `tests/LabRadio.Tests/Display/DisplayStateTests.cs`, per SC-015 (partial)
- [X] T085 Correct quickstart.md §3 (the dictionary in a folder of its own, the measured time of the run) and have its sentence on the idle screen in §6 checked, with a fact-check, per T072 (contradicts)
- [X] T086 State the result of the early board check in the assumptions of spec.md, and in research.md R9 which replug between two looks is seen, with a fact-check, per FR-021 (contradicts)
