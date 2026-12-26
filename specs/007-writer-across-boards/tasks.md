---

description: "Task list for M6 writer across boards"
---

# Tasks: M6 writer across boards

**Input**: Design documents from `specs/007-writer-across-boards/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md),
[contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first). The test tasks come before the implementing tasks they cover; each test is
written first and fails before its code, and its red run is logged before the implementing task starts. A compile error for a member
that the implementing task adds counts as red; the log names the member. A test that pins behaviour built earlier passes when
written; its task says so. `dotnet test` needs no board, audio device, model server or network. "Test style", "Test timing",
"Literals and constants" and "Comments" of the constitution apply.

**Rules for every task**: `cupid:guard` runs before the first edit; each MAF, A2A and .NET API is checked against the pinned package
(AGENTS.md A.3), and the vendored `agent-framework-builder-dotnet` skill is read before a MAF pattern is chosen (A.6); no new package;
SPDX headers (L.4); time through `TimeProvider`; one declaration per contract value; no requirement, criterion, task or research id in
code; no lab value in a tracked file; `dotnet format LabRadio.slnx` before staging (A.7). The writer host's agent is written from
[contracts/write.md](contracts/write.md) and the Apache-2.0 fake speech server; `src/LabRadio.Speech.Host/Agent/` is not read for it.

**Counted cases**: each case of SC-003 (2), SC-004 (8), SC-005 (6), SC-006 (3), SC-007 (32), SC-010 (5) and SC-013 (1 to 6, 8) has
its own test or Theory row and is named in one test task.

**Changed expectations**: a changed expectation of an M0 to M5 test belongs to a row of plan.md "Changed expectations"; any other one
stops the task and is reported. No test is skipped between phases.

**Board checks**: a task that starts with "Board check (stop)" needs the boards; its result goes into the exit record. The first
change on the GPU board, and each kind of change there, is decided separately before it is made.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task)
- **[Story]**: US1 (the news is written on the GPU board), US2 (a writer that is down costs only the fresh news), US3 (an
  interrupted preparation asks for nothing twice)

---

## Phase 1: Setup and Foundational (what the hosts share)

**Purpose**: the `write` contract and the rules that two or three hosts share, in use by the present hosts at once.

- [X] T001 Baseline: the specification files are committed before the first code edit; record that commit and the test counts of the bug-fix commit before it in the implement report (SC-011)
- [X] T002 [P] Contract tests of `write` in a new `tests/LabRadio.Tests/Contracts/WriteEnvelopeCodecTests.cs`, with literals for every wire value: the request and both replies as in contracts/write.md; the nine codes with their messages; the order of the checks; an invalid key echoed as null; a title that is empty, white space, 1000 and 1001 characters; `allow_recorded` missing and not a Boolean; an empty reply text is valid; a reply with both or none of `result` and `error`, with a wrong hash, an unknown `source` or code is refused; a lone surrogate gives an error and no exception; the three values of the health body (FR-002, FR-004, FR-005, FR-011)
- [X] T003 `src/LabRadio.Contracts/`: `EnvelopeHeader` (internal; field names, JSON options, key pattern, string reader, header parse with a neutral failure) used by `SpeechEnvelopeCodec`, whose public surface stays; `WriteEnvelope`, `WriteEnvelopeCodec`, `WritePayload`, `WriteResult`, `WriteError`, `WriteErrorCode`, `WriterHealthReply`, with the agent name, the routes and the title limit as constants. T002 passes; `SpeechEnvelopeCodecTests` and `CompatibilityTests` pass with no edit (research.md R3) (FR-002)
- [X] T004 [P] Tests of the base-URL rule: query, fragment, empty `?` and `#`, user information, in `tests/LabRadio.Tests/Shared/Configuration/`; SC-007, the 3 cases of the director's speech base URL in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs` (the "dropped" expectation changes) and the 3 of the speech host's public base URL in `tests/LabRadio.Speech.Host.Tests/`; each names the key and exits 78 (FR-018)
- [X] T005 One helper beside `SettingParser.BaseUrl` in `src/LabRadio.Shared/Configuration/SettingParser.cs`, used by `DirectorSettings`, the present `WriterSettings`, `SpeechSettings` and the inline check of `src/LabRadio.Pairs.Import` (message unchanged). T004 passes (research.md R9) (FR-018)
- [X] T006 [P] Move the bind-list reader, its address rule and the Kestrel step of the director to `src/LabRadio.ServiceDefaults/Configuration/` with the key as a parameter; `LabRadio:PublicBaseUrl` becomes a constant there, used by the speech host; the message of `HostSettings` no longer names a milestone. Pinned by `DirectorSettingsTests`, `BindAddressStartupTests` and `HostSettingsTests` with no changed expectation but that message (FR-006)
- [X] T007 [P] Test in `tests/LabRadio.Tests/ServiceDefaults/ControlTokenAuthenticationTests.cs`: a host with only `AddControlTokenAuthentication` has no data-protection provider registered; then the scheme is registered through `AddAuthenticationCore`, with the web encoders and `TimeProvider`. The token tests, the speech host's tests and the page sign-in tests pass with no edit (research.md R9)
- [X] T008 [P] Test in `tests/LabRadio.Tests/Telemetry/`: an agent built through the shared extension never captures text, also when the environment asks for it; then the extension in `src/LabRadio.ServiceDefaults/Telemetry/`, used by `SpeechClient`, the present `WriterAgent` and `src/LabRadio.Speech.Host/Program.cs`; a scan test finds no other `UseOpenTelemetry()` on an agent in `src/` (research.md R6) (FR-019)
- [X] T009 Delivery gate of Setup and Foundational: the steps of `scripts/verify.sh` pass (Release build with the format verify and 0 warnings, every test, `reuse lint`)
- [X] T010 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the diff once against its tasks, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T009 runs again
- [X] T011 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` complete; staged by explicit path; the hook runs; never pushed

---

## Phase 2: User Story 1 - The news is written on the GPU board (Priority: P1) 🎯 MVP

**Goal**: the writer host writes, the director calls it, the programme is that of M5.

**Independent Test**: director, writer host and fake model server in one process; the running order equals the one of M5 for the same
items and replies.

### Part A: the writer host (parallel to part B)

- [X] T012 [US1] Project `src/LabRadio.Writer.Host/` (web SDK, the references of plan.md, `InternalsVisibleTo LabRadio.Tests`), a row in `LabRadio.slnx`, a reference in the test project; SC-013 case 1: `GplIsolationTests` covers it with no edit (FR-001)
- [X] T013 [US1] First test, in `tests/LabRadio.Tests/WriterHost/`: the marks "origin" and "recorded" that a chat client sets reach the `AgentResponse` of the built agent with its telemetry wrapper; if they do not, stop and report (research.md R7)
- [X] T014 [US1] Copy the writer with its tests, as they are, to the new project: `WriterPrompt`, `writer-v2-title.txt`, `WriterInput` (from a title), `ReasoningCheck`, `ReplayCorpus`, `RecordingChatClient`, `ReplayChatClient`; the prompt's hash, the key and the record form are pinned by the moved tests; `.gitattributes` gets the new path. The director's copy goes in T028 (FR-003, FR-012)
- [X] T015 [US1] Settings tests: SC-007, the 13 missing settings, each invalid value and range, the 3 cases each of the public base URL and the model base URL; messages name the key and never the value; then `ModelSettings` and `WriterHostSettings` in `Configuration/` (contracts/configuration.md) (FR-017, FR-018)
- [X] T016 [US1] Service tests against `FakeModelServer` with a fake clock: the request equals the M5 one, SC-003 case 1 (instructions, message, seed, temperature, output limit, no history); one call at a time; the limit ends a call in the wait and in the model call, with one log line that says which, and records nothing; the caller's cancellation ends the model request and is not logged as an error; refused connection, broken connection, error status, unreadable reply, reasoning, each with its code; a recorded reply only when allowed; a recorded reply with reasoning is refused (data-model.md, outcome table) (FR-003, FR-005, FR-009, FR-012)
- [X] T017 [US1] `ModelFaultChatClient`, `ModelFaultException`, `WriterService`. T016 passes (research.md R4, R6, R7)
- [X] T018 [US1] Agent tests: envelope in and out over both run methods with the same reply; metadata that differs or is missing; more than one part; every typed error; no exception leaves the agent but the caller's cancellation; then `WriterAgent`; the metadata names are declared once for both operations (contracts/write.md) (FR-002, FR-005)
- [X] T019 [US1] Route tests over HTTP: SC-006 case 1 (every route, card and health included, refuses a missing and a wrong token, 0 model calls), case 3 (with no list it listens on loopback only; with a list also there); the card holds the configured public address; the health route gives `ready`, `unreachable`, its own timeout, and does not wait for a `write` call; then `ModelServerProbe`, the card, `WriterApp`, `Program.cs` with the prompt check and exit 78 (FR-006, FR-011, FR-017)
- [X] T020 [US1] Trace test of the writer host: one trace from the A2A server to the model request; SC-006 case 2: with the capture variable set in the host's configuration and with a model fault that has an error body, no span, log line, error or card holds the token, the key, the title, the prompt, the reply or the error body (the log may hold none of the first two; the others are not in spans) (FR-019)

### Part B: the director's side (parallel to part A)

- [X] T021 [P] [US1] `tests/LabRadio.Tests/Fakes/FakeWriterServer.cs` after `FakeSpeechServer`, with the script members of `FakeModelServer` that the rigs use, the health body and a request log of titles and `allow_recorded` (research.md R10)
- [X] T022 [P] [US1] Settings tests: SC-007, the 4 moved keys refused with a message that names the writer host, and the 3 cases of the writer base URL; then the smaller `WriterClientSettings`. Traps: the present classes still read the moved values, so this part works on new classes and T027 switches (FR-017, FR-018)
- [X] T023 [US1] `WriterClient` tests: the call goes to the configured address with the token, the key form and the metadata; one retry with the same key after no answer, a timeout, `model_unreachable` and `model_timeout`, and then `allow_recorded` true; no retry after the others; the item budget; a reply with another key; a redirect is not followed (0 requests at the other address); the message of an A2A error is not logged; one log line per item with prompt hash, model file, origin and "recorded", and no text (SC-013 case 3) (FR-004, FR-007, FR-008, FR-010)
- [X] T024 [US1] `WriterClient`, and one registration of a primary handler without redirects that other clients can use later. T023 passes (research.md R5)
- [X] T025 [US1] `WriterReadiness` tests and class: `ready`, `not_ready` (401, 500, unreadable body), `unreachable`, the model server's value, the wait with its interval and its end on the fake clock; a refused token does not end the wait early; `not_used` lets it pass (FR-011, FR-016)

### Part C: the switch

- [X] T026 [US1] Joined tests: SC-003 case 2 (the running order equals that of M5 for the same items and replies), director, writer host and fake model server in one process; one trace over both hosts; SC-013 case 4 (0 requests to the card and to any other address) and case 6 (a corpus file of M5 on the director is unchanged after a preparation) (FR-007, FR-015, FR-019)
- [X] T027 [US1] `NewsExecutor`, `DirectorApp`, `StartupChecks`, `StationStatus` (its present two fields, fed by `WriterReadiness`), `StateRootPaths` use the new classes; `allow_recorded` is sent in a resumed run; the rigs and `TestSettings` move to `FakeWriterServer`, `ReplaySeed` to the writer host. T026 passes; the resume tests of M5 pass (FR-007, FR-012)
- [X] T028 [US1] Remove the writer of the director: the classes and tests that moved, the four settings, the `Microsoft.Extensions.AI.OpenAI` reference, the old `.gitattributes` line; `THIRD-PARTY-NOTICES.md` names the new project. SC-013 case 2: a scan finds no prompt, model client or model server key in the director but the four refused names (FR-001)
- [X] T029 [US1] Delivery gate of US1 (as T009)
- [X] T030 [US1] Review gate of US1 (as T010)
- [X] T031 [US1] Commit of US1 (as T011)

---

## Phase 3: User Story 2 - A writer that is down costs only the fresh news (Priority: P2)

**Goal**: each failure has its defined result, and `status` says which host is down.

**Independent Test**: the eight cases on fakes, with the news results, the drops and the workflow errors counted.

- [X] T032 [P] [US2] SC-004, 8 cases through the whole workflow in a new `tests/LabRadio.Tests/Workflow/WriterFailureTests.cs`: (1) host down before the first item: `writer_unavailable`, last good bulletin; (2) host lost after two items: two items air; (3) model server down behind a healthy host: as (1); (4) a call that times out; (5) a wrong token; (6) a typed error; (7) an unreadable reply; (8) reasoning; each with one news result per consumer and 0 workflow errors. A case that passes when written is named as such in the log, and a mutant shows that it can fail (FR-010, FR-011)
- [X] T033 [P] [US2] SC-010, 5 cases in `tests/LabRadio.Tests/Mcp/`: both ready; model server down; writer host down (`unknown`); refused token (`not_ready`); schema version 3 on every tool and error reply; also `not_used`; one health request per status (FR-016)
- [X] T034 [US2] `StatusReply`, `StationStatus`, `StationTools.SchemaVersion`; what T032 finds missing. T032 and T033 pass (FR-016)
- [X] T035 [US2] Delivery gate of US2 (as T009)
- [X] T036 [US2] Review gate of US2 (as T010)
- [X] T037 [US2] Commit of US2 (as T011)

---

## Phase 4: User Story 3 - An interrupted preparation asks for nothing twice (Priority: P3)

**Goal**: no recorded request reaches the model server again.

**Independent Test**: kill, resume, count the requests at the fake model server.

- [X] T038 [US3] SC-005, 6 cases with both hosts in one process: (1) a preparation killed in the news step sends 0 recorded requests again, and the running order is that of an uninterrupted run; (2) the same after a restart of the writer host on the same state root; (3) at most 2 model calls per item: a lost reply is answered from the record on the retry, a call ended by the host's limit records nothing and the retry asks the model; (4) a corpus that cannot be written: the text is used, `recorded` false, one error line; (5) `replay` mode with a record; (6) without one: `replay_miss`, the item drops, 0 model calls. Also: a cut last line is skipped and counted; two calls at once give one model call at a time over HTTP (SC-013 case 5) (FR-008, FR-012 to FR-014)
- [X] T039 [US3] What T038 finds missing in `RecordingChatClient` and the service: a failed append is caught, the caller's cancellation is not (FR-013)
- [X] T040 [US3] Delivery gate of US3 (as T009)
- [X] T041 [US3] Review gate of US3 (as T010)
- [X] T042 [US3] Commit of US3 (as T011)

---

## Phase 5: Polish

- [X] T043 [P] SC-013 case 8: a test in `tests/LabRadio.Tests/Deploy/` that the unit file has the restart rules of the other units, the dynamic user, the state directory and no address or account; then `deploy/systemd/labradio-writer.service` (research.md R11) (FR-020)
- [X] T044 [P] `deploy/labradio.env.example`: the part of the writer host, the smaller part of the director; `deploy/README.md`: M6 section with publish, install, settings, the relations of the limits, the order of the update (writer host, speech host, director, model server's address), rollback, board checks; the model server section names the new keys; the comment on the bind address in the example file names no milestone (FR-009, FR-020)
- [X] T045 [P] `README.md` status and project list; `docs/ideas/lab-radio.md` agrees with what is built (SC-012)
- [X] T046 Publish check: `dotnet publish src/LabRadio.Writer.Host -c Release -r linux-arm64 --self-contained` holds no speech assembly, no GPL package and no absolute path; quickstart §2 runs on the workstation
- [X] T047 Delivery gate of Polish (as T009)
- [X] T048 Review gate of Polish (as T010)
- [X] T049 Commit of Polish (as T011)

---

## Phase 6: Boards and exit record

- [X] T050 Board check (stop): quickstart §3, the writer host as a service on the GPU board; SC-001, second run
- [X] T051 Board check (stop): quickstart §4, SC-002 and the dropped call
- [X] T052 Board check (stop): quickstart §5, the update of the director board; SC-008, SC-009 part 1
- [X] T053 Board check (stop): quickstart §6, SC-009 part 2
- [X] T054 Board check (stop): quickstart §7, the model server on loopback; SC-013 case 7
- [X] T055 Exit record `docs/experiments/<UTC date>-m6-exit.md` and the M6 column of `docs/process-improvements.md`; carried bugs and topics with slug, severity and reason (SC-012)
- [X] T056 Commit of the exit record (as T011)

---

## Dependencies & Execution Order

- Phase 1: T002 → T003; T004 → T005; T006, T007, T008 are independent of each other; T005 and T006 share the settings files of
  the director and the speech host, so one worker does T004 to T006. T009 to T011 last.
- Phase 2: part A (T012 to T020, in order) and part B (T021 to T025) in parallel after T011; part C after both.
- Phase 3 after T031; T032 and T033 in parallel. Phase 4 after T031; it shares files with phase 3 only in the rigs, so the two can
  be written in parallel worktrees, and are committed one after the other.
- Phase 5 after T042. Phase 6 after T049 and the branch review.

## Implementation Strategy

MVP: phases 1 and 2, the same programme with the writer behind A2A. Phases 3 and 4 prove the failures and the resume. If time runs
out, the writer host runs on the director board and T054 drops.

## Phase 7: Convergence

- [X] T057 Put the `idempotency_key` of a `write` request on the span of the writer agent and in a log scope, so that every log line of the call carries it; test first in `tests/LabRadio.Tests/WriterHost/WriterTraceTests.cs` per FR-022 (partial)
- [X] T058 Name user information in the comment of `LabRadio__Import__ClipHost` in `deploy/labradio.env.example`, as the import refuses it per T005 (unrequested: the rule is kept)
- [X] T059 Delivery gate, review gate and commit of phase 7 (as T009 to T011); before phase 6 (plan: delivery cadence)

## Phase 8: Convergence

- [X] T060 Correct the known limit in `docs/experiments/2026-12-26-m6-exit.md` section 6 per SC-012 (contradicts): the message of a JSON parse error stays in the span of the director's call to the writer or the speech host, not in that of the model call, whose errors have a fixed message
