---

description: "Task list for M7 question"
---

# Tasks: M7 question

**Input**: Design documents from `specs/008-question/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md),
[contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first). The test tasks come before the implementing tasks they cover; each test is
written first and fails before its code, and its red run is logged before the implementing task starts. A compile error for a member
that the implementing task adds counts as red; the log names the member. A counted case that passes when written is named as such in
the log, and a mutant shows once that it can fail. `dotnet test` needs no board, audio device, model server or network (FR-016).
"Test style", "Test timing", "Literals and constants" and "Comments" of the constitution apply.

**Rules for every task**: `cupid:guard` runs before the first edit; each MAF, MCP and .NET API is checked against the pinned package
(AGENTS.md A.3), and the vendored `agent-framework-builder-dotnet` skill is read before a MAF pattern is chosen (A.6); no new package,
project or interface; SPDX headers (L.4); time through `TimeProvider`; one declaration per contract value, contract tests use literals;
no requirement, criterion, task or research id in code; no lab value in a tracked file; `dotnet format LabRadio.slnx` before staging
(A.7).

**Rules for question tests**: a test that asks a question in a director host opts in to the sweeper, so the host stop ends its
sessions: through `QuestionRig`, or through `ProgrammeRig` with the same opt-in when a preparation runs. Workflow tests and the test
with a throwing clock need no host. A test workflow that waits ends on the cancellation of its session. The fake clock moves at most
one sweep interval at a time; a case "before the sweep" uses a lifetime that is no multiple of the interval. A test ends on the end of
a session or a reply, never on a time. Spans are selected by trace or question id, because the recorder also gets those of parallel
tests.

**Counted cases**: each case of SC-001 (3 × 3), SC-002 (4), SC-003 (220 runs in 4 groups), SC-004 (13), SC-005 (6 and 1), SC-006 (7),
SC-007 (6) and SC-008 (6) has its own test or Theory row and is named in one test task.

**Changed expectations**: a changed expectation of an M0 to M6 test belongs to a row of plan.md "Changed expectations"; any other one
stops the task and is reported. No test is skipped between phases.

**Board checks**: a task that starts with "Board check (stop)" needs the director board and is decided separately before it runs. No
board work between the preparation lead and the sign-off of the daily programme. The GPU board does not change.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task)
- **[Story]**: US1 (a question is answered or expires), US2 (a wrong answer or caller changes nothing), US3 (the programme does not
  notice)

---

## Phase 1: Baseline and the carried bug

**Purpose**: a known start, then the bug fix `speech-calls-follow-redirects` as work of its own. It is bug work: no requirement of the
specification names it, and nothing in the later phases depends on it (research.md R9).

- [X] T001 Baseline: the specification files of `specs/008-question/` are committed before the first code edit; record that commit and the test counts of the branch before any code change in the implement report; `dotnet test` runs with no board, audio device or live model (SC-010, FR-016)
- [X] T002 Bug, `/speckit-bug-assess`: slug `speech-calls-follow-redirects`, the assessment is overwritten (decided 2026-12-26: fixed in M7, which replaces the decision of 2026-12-25). Correct `.specify/bugs/speech-calls-follow-redirects/assessment.md` against the present code: the callers that share the two clients (`speak`, the audio download, the speech readiness check), the number of requests of each, what leaves on which redirect status, the existing `DirectorApp.ConfigureNoRedirect`, the files and tests to change
- [X] T003 Bug, `/speckit-bug-fix` with the same slug: first a redirect answer (status 307) in `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` and red tests that run the production registration of `AddDirector`: a redirected `speak` call (`tests/LabRadio.Tests/Director/SpeechClientTests.cs`), audio download (`tests/LabRadio.Tests/Director/AudioDownloaderTests.cs`) and agent card (`tests/LabRadio.Tests/Programme/SpeechReadinessTests.cs`) send 0 requests to the other address, and a redirected card is not ready. The other address is a `FakeModelServer`, which counts a request without a token too, as in the redirect tests of `WriterClientTests` and `WriterReadinessTests`; the first server gets one request for `speak` and the card, two for the download. Then the fix in `src/LabRadio.Director.Host/DirectorApp.cs`: both client registrations use `ConfigureNoRedirect`. Record in `.specify/bugs/speech-calls-follow-redirects/`
- [X] T004 Bug, `/speckit-bug-test` with the same slug: verify the fix and write the report in `.specify/bugs/speech-calls-follow-redirects/`
- [X] T005 Delivery gate of the bug fix: the steps of `scripts/verify.sh` pass (Release build with the format verify and 0 warnings, every test, `reuse lint`)
- [X] T006 Review gate of the bug fix: the `phase-reviewer` agent reviews the diff once against its tasks, the documents they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; after a fix T005 runs again
- [X] T007 Commit of the bug fix alone: staged by explicit path; the hook runs; never pushed

---

## Phase 2: Foundational (records, settings, workflow)

**Purpose**: what every story needs. No story starts before T015.

- [X] T008 Settings tests: SC-007, 6 cases in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs` (each of the two keys missing, below and above its range: exit 78, the key named, the value not shown), and the four ends of the ranges are valid, in a new `tests/LabRadio.Tests/Director/QuestionSettingsTests.cs` (contracts/configuration.md) (FR-015)
- [X] T009 `src/LabRadio.Director.Host/Configuration/QuestionSettings.cs`, read with `SettingParser.ReadDuration` and registered in `DirectorApp.cs`; the two values in the valid configuration of `tests/LabRadio.Tests/Support/DirectorTestHost.cs` (the only list that tests use). T008 passes (FR-015)
- [X] T010 Workflow tests in a new `tests/LabRadio.Tests/Questions/QuestionWorkflowTests.cs`: the stub's text, choices and default as literals; one request, then the given answer as the only output; the span of the end executor carries `question_id` with the request id, and no span holds the choice; the workflow has no agent and no checkpoint (research.md R1) (FR-001, FR-002)
- [X] T011 `Question.cs` (data-model.md `Question.Text`, `Question.Choices`, `Question.Default`), `Answer.cs` (data-model.md `Answer.Choice`, `Answer.Expired`), `QuestionEndExecutor.cs` and `QuestionWorkflow.cs` in `src/LabRadio.Director.Host/Questions/`; `Func<Workflow>` for it registered in `DirectorApp.cs` so that it does not replace the one of the programme. T010 passes (FR-001, FR-002, FR-012)
- [X] T012 Test workflows in `tests/LabRadio.Tests/Support/`: one that waits before its request, one that fails before it, one that ends without a request, one that fails while its request is open (a start executor with an edge to the port and one to a second executor, which waits for a signal and throws), one whose end executor fails, one with a step before the output that waits for a signal, one whose port takes another response type (research.md R8). Each is run once in `tests/LabRadio.Tests/Questions/QuestionWorkflowTests.cs` and pins the MAF behaviour that the host relies on (research.md R2); these tests pass when written, so a mutant of the test workflow shows that each can fail
- [X] T013 Delivery gate of Foundational (as T005)
- [X] T014 Review gate of Foundational (as T006)
- [X] T015 Commit of Foundational (as T007)

---

## Phase 3: User Story 1 - A question is answered or expires (Priority: P1) 🎯 MVP

**Goal**: a question asked over the control route ends exactly once, with an answer over MCP or with its default.

**Independent Test**: ask, list, answer; ask, move the clock past the lifetime; ask, answer too late.

### Tests first

- [X] T016 [US1] `tests/LabRadio.Tests/Support/QuestionRig.cs`: the director on a fake clock with the sweeper opted in, a replaceable question workflow, log and span recorders; it asks and answers through `PendingQuestions`, and `McpTestClient` is only for the tool tests. The list of hosted services in `tests/LabRadio.Tests/Director/DirectorStartTests.cs` gets the sweeper. Then, in a new `tests/LabRadio.Tests/Questions/QuestionExpiryTests.cs`: SC-001, 3 cases × 3 runs, 9; SC-002, 4 cases (just before, exactly at, after with no sweep, and a step of the wall clock) (FR-005, FR-006, FR-007)
- [X] T017 [P] [US1] SC-003, 220 runs in a new `tests/LabRadio.Tests/Questions/QuestionRaceTests.cs`: 100 answer against the clock step and its sweep, 100 two different answers, 10 answer then sweep, 10 sweep then answer. The workflow has the waiting step before its output, so a second response always ends the session as `failed`. The log shows once that the tests fail with the check under the lock taken out (research.md R8) (FR-005)
- [X] T018 [P] [US1] Tool tests in a new `tests/LabRadio.Tests/Mcp/QuestionToolsTests.cs`: SC-008 (4) exact fields, oldest first, an empty list, and seconds left with a part of a second rounded up; SC-008 (5) not listed after its time; SC-004 (1) id never given, (4) id missing, null, a number, empty or very long, (5) `expired`, (7) `already_answered`, also after the lifetime, (8) no choice, (9) choice missing, null, a number, empty or very long, (11) the same choice again, also after the lifetime; after each error the open questions are unchanged. SC-008 (3): six tools with their marks and the description of `answer`, in `tests/LabRadio.Tests/Mcp/McpToolListTests.cs` (contracts/questions.md) (FR-009, FR-010, FR-017)
- [X] T019 [P] [US1] Route and trust tests: 202 with the id, SC-008 (6), in a new `tests/LabRadio.Tests/Questions/QuestionTriggerTests.cs`; SC-005: both tools (`tests/LabRadio.Tests/Mcp/McpTrustTests.cs`) and the route refuse a missing and a wrong token, 6, and the route refuses an address that is not loopback, 1 (FR-003, FR-009)
- [X] T020 [P] [US1] Observation tests in a new `tests/LabRadio.Tests/Telemetry/QuestionTraceTests.cs`: SC-008 (1) one line per ended question with id and end; SC-008 (2) the id on the span that asks, on the end executor's span and on the span that answers; the end executor's span is in the trace of the asking request, not in that of the answering one; the session span has ended after each end (FR-012)
- [X] T021 [P] [US1] Tests of the lock and the stop in a new `tests/LabRadio.Tests/Questions/PendingQuestionsTests.cs`: an `answer` call that is cancelled leaves the question open or closed, never half; the 65th closed question pushes out the first; the host stops with one open question and ends its session with no advance of the clock (FR-005, FR-008, FR-014)

### Implementation

- [X] T022 [US1] `src/LabRadio.Director.Host/Questions/PendingQuestions.cs`: ask, answer, list, sweep, stop, one private send, one watch task per session; its singleton in `DirectorApp.cs` (research.md R2, R3; data-model.md `Session entry.run`, `Session entry.session id`, `Session entry.request`, `Session entry.question`, `Session entry.asked at`, `Session entry.start`, `Session entry.end`, `Closed list.question id`, `Closed list.end`, states and reply table). Only what T016 to T021 test: the open and the closed questions, the watch with its line (an error event gives `failed`, which T017 needs), the end of all sessions at the stop. The limit, a failed start, a send that throws and the reply `question_failed` are T032; the 503 replies, the count and the lines of the stop are T039. Cancellation reaches only the wait for the lock. The stop releases the lock before it waits for the watch tasks, because each of them takes it; a watch that finds its entry gone writes no line. The watch reads nothing from the request that started it; its lines belong to the asking trace on purpose (FR-004 to FR-008, FR-010, FR-012, FR-014)
- [X] T023 [US1] `src/LabRadio.Director.Host/Questions/QuestionSweeper.cs`: `PeriodicTimer` on the injected clock, the loop ends on `ApplicationStopping`, then the stop, with a catch around it that logs the type only (research.md R4, R5); registered in `DirectorApp.cs`; left out by `tests/LabRadio.Tests/Support/DirectorTestServices.cs` unless a test opts in. T016, T017 and T021 pass (FR-007, FR-014)
- [X] T024 [US1] `src/LabRadio.Director.Host/Questions/QuestionTrigger.cs`: `POST /control/ask` after `DevelopmentTrigger`, mapped in `DirectorApp.cs`; the tag on the request span. T019 passes for the route (FR-003, FR-012)
- [X] T025 [US1] `src/LabRadio.Director.Host/Mcp/QuestionTools.cs` and four codes in `ToolErrors.cs` (`question_failed` is T032), with the shared helpers; `WithTools<QuestionTools>` in `DirectorApp.cs`; arguments of the type `JsonElement?`; the tag only for a known id (research.md R6). T018 to T020 pass (FR-009 to FR-012)
- [X] T026 [US1] Delivery gate of US1 (as T005)
- [X] T027 [US1] Review gate of US1 (as T006)
- [X] T028 [US1] Commit of US1 (as T007)

---

## Phase 4: User Story 2 - A wrong answer or caller changes nothing (Priority: P2)

**Goal**: every wrong call has its defined result, and nothing that a client sent leaves a trace.

**Independent Test**: each error once, then the open questions and all logs and spans are compared.

- [X] T029 [P] [US2] Limit and failed start in a new `tests/LabRadio.Tests/Questions/QuestionLimitTests.cs`: SC-004 (12) the ninth question gets 409 and `too_many_open`, no session and no error line; nine requests at once give one refusal; a place is free after an answered, an expired and a failed question; an expired question before its sweep holds its place; SC-004 (13) a session that fails, or ends, before its request gives 500 with no body, one error line with the type of the original exception or `none`, no open question and a free place (FR-003, FR-004)
- [X] T030 [P] [US2] Failed sessions and lost ids in a new `tests/LabRadio.Tests/Questions/QuestionFailureTests.cs`: SC-004 (6) `question_failed` at a send that throws and at the next call, with the error line and the release of the session at once, and `answered` or `expired` that becomes `failed` in the same entry; an open question whose session fails gives `failed`, one error line at once, `question_failed` for an answer and a free place; when its id has left the closed list, the error line and no new entry; SC-004 (2) an id that left the list, (3) an id from before a restart; SC-004 (10) `internal_error` on a clock that throws. After (2), (3), (10) and a later `question_failed` the open questions are unchanged. Each failure line holds the type of the original exception, not of its wrapper, and no text (FR-005, FR-008, FR-010, FR-011)
- [X] T031 [US2] SC-005, search in a new `tests/LabRadio.Tests/Questions/QuestionLeakTests.cs`: the runs of SC-004 and SC-005 with marked texts; 0 secrets, 0 sent texts, valid or not, and 0 unknown ids in all log lines, scopes, spans and replies; the search compares whole values and words (research.md R8) (FR-011)
- [X] T032 [US2] What T029 to T031 find missing in `PendingQuestions.cs`, `QuestionTrigger.cs` and `QuestionTools.cs`: failed sessions, the cancellation of a session whose send threw, the limit, the replies 409 and 500, the code `question_failed`. T029 to T031 pass (FR-003 to FR-005, FR-010, FR-011)
- [X] T033 [US2] Delivery gate of US2 (as T005)
- [X] T034 [US2] Review gate of US2 (as T006)
- [X] T035 [US2] Commit of US2 (as T007)

---

## Phase 5: User Story 3 - The programme does not notice (Priority: P3)

**Goal**: no question, failure or host stop reaches the programme.

**Independent Test**: the same preparation with and without a question gives the same running order.

- [X] T036 [P] [US3] Isolation in a new `tests/LabRadio.Tests/Questions/QuestionIsolationTests.cs`: SC-006 (1) the same `RunningOrder` with an open, with an answered and without a question; (2) a failed question gives 0 workflow errors in the preparation; (5) no new file in the state root; (6) accepted outside the on-air hours; (7) accepted while the programme gate is held (FR-013)
- [X] T037 [P] [US3] SC-006 (3) in a new `tests/LabRadio.Tests/Questions/QuestionSweepTests.cs`: a clock that throws once, for one question: one error line with its id and the type of the failure, no text of the exception, the other questions end, and the next sweep ends this one; also a send that throws in a sweep: one `failed` line and no sweep line, and the others end (contracts/questions.md, log) (FR-005, FR-007, FR-011)
- [X] T038 [P] [US3] Host stop in the new `tests/LabRadio.Tests/Questions/QuestionStopTests.cs` and `QuestionStopRaceTests.cs`: SC-006 (4) with an open question, a session that ended before and one that is still starting (503, no body, no error line), with no advance of the clock and one line with the number; also: the number 0; a request after the stop has begun gets 503 and starts no session; a session whose request appears after the stop has begun gets 503 and is counted once; an id that the stop ended is `unknown_question`; a session that ends during the stop gives no second line and no hang; a closed question whose session has not ended gets its line at the stop, once; a stop that fails gives one error line with the type only, and the host still stops (FR-012, FR-014)
- [X] T039 [US3] What T036 to T038 find missing in `PendingQuestions.cs`, `QuestionSweeper.cs` and `QuestionTrigger.cs`: the count and the lines of the stop, the 503 replies, the `try` per question with its own reading of the clock. T036 to T038 pass (FR-007, FR-012 to FR-014)
- [X] T040 [US3] Delivery gate of US3 (as T005)
- [X] T041 [US3] Review gate of US3 (as T006)
- [X] T042 [US3] Commit of US3 (as T007)

---

## Phase 6: Polish

- [X] T043 [P] `deploy/labradio.env.example`: the two settings with their start values; `deploy/README.md`: M7 section with the settings first, then the update of the director, the six tools, how to ask and answer, rollback (contracts/configuration.md, quickstart.md) (FR-015, SC-011)
- [X] T044 [P] `README.md`: the status and the list of the MCP tools; `docs/ideas/lab-radio.md`: §3.5 the control route that starts the stub question, §5.3 the start on the monotonic clock instead of `expires_at`, the time of asking, how a question ended with `failed` among it, and the 8 places; its version and date (FR-017, SC-011)
- [X] T045 Quickstart §2 on the workstation, 6 steps; the redacted result goes into the exit record
- [X] T046 Delivery gate of Polish (as T005); SC-010: the only changed expectations are the rows of plan.md
- [X] T047 Review gate of Polish (as T006)
- [X] T048 Commit of Polish (as T007)

---

## Phase 7: Board and exit record

- [X] T049 Board check (stop): quickstart §3, the two settings and then the update of the director board; the present build, unit file and environment file are kept for a rollback
- [X] T050 Board check (stop): quickstart §4, SC-009: one question answered over MCP, one expired, the next programme reaches its sign-off
- [X] T051 Exit record `docs/experiments/<UTC date>-m7-exit.md` with the results, the carried bugs and topics (slug, severity, reason) and the process table (sessions against the plan of 1, range 1–2; late-task share; escaped defects); the M7 column of `docs/process-improvements.md`; the range of the exit records in `README.md` (SC-011)
- [X] T052 Delivery gate, review gate and commit of the exit record (as T005 to T007)

---

## Dependencies & Execution Order

- Phase 1 in order. T002 to T007 share no file with the question work but `DirectorApp.cs`, and are committed before it is edited.
- Phase 2 after T007: one worker, T008 to T012 in order. All tests are one assembly, so a test waits until the types of the others exist.
- Phase 3 after T015: T016 first (the rig), then T017 to T021 written in parallel, then T022 → T023 → T024 → T025, which share
  `DirectorApp.cs` and `PendingQuestions`. The tests compile from T023 on, because the tool and route tests use wire names as
  literals; T018 to T020 pass in full only after T024 and T025.
- Phase 4 after T028: T029 and T030 in parallel, then T031, then T032.
- Phase 5 after T035: T036 to T038 in parallel, then T039. It shares `PendingQuestions.cs` with phase 4, so it does not run beside it.
- Phase 6 after T042: T043 and T044 in parallel. Phase 7 after T048, the convergence and the review of the whole branch.

## Parallel examples

- US1: T017 (race), T018 (tools), T019 and T020 (route, trust, traces), each in its own files, at most 3 at a time.
- US2: T029 (limit) and T030 (failures). US3: T036 (isolation), T037 (sweep), T038 (stop).

## Implementation Strategy

MVP: phases 1 to 3, a question that is answered or expires. Phases 4 and 5 prove the errors and the isolation; each is a commit of its
own. A cut of scope is decided separately.

## Phase 8: Convergence

- [X] T053 Search the logs and spans for an id that the host no longer knows, after the request spans have ended: from before a restart in `tests/LabRadio.Tests/Questions/QuestionLeakTests.cs`, pushed out of the list in `tests/LabRadio.Tests/Telemetry/QuestionTraceTests.cs`, per SC-005 (partial)
- [X] T054 Correct `specs/008-question/contracts/questions.md` and R2 of `research.md`: the log table has the line of a start that fails before it has a session; no log line of this project and no reply holds the text of an exception, a library can put it in its own log line or on a span, per plan: research R2 (contradicts)
- [X] T055 Keep the sweeps and the host running when the error line of a sweep cannot be written, in `src/LabRadio.Director.Host/Questions/QuestionSweeper.cs`, test first in `tests/LabRadio.Tests/Questions/QuestionSweepTests.cs`, per FR-007 and plan: research R4 (partial)
- [X] T056 Declare the check of the loopback address once, in `src/LabRadio.Director.Host/Programme/DevelopmentTrigger.cs`, and use it in `src/LabRadio.Director.Host/Questions/QuestionTrigger.cs`, per Constitution: Literals and constants (contradicts)
- [X] T057 Correct the update step of `deploy/README.md` section 13: copy only the director build, per spec Assumptions: only the director board changes, and plan (contradicts)

## Phase 9: Convergence

- [X] T058 Correct the states in `specs/008-question/data-model.md` and the watch in R2 of `specs/008-question/research.md`: an answered or expired question also becomes failed when its session gives its output and then fails in its release, per FR-005 (contradicts)
