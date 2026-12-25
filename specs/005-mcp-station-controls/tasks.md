---

description: "Task list for M4 MCP and station controls"
---

# Tasks: M4 MCP and station controls

**Input**: Design documents from `specs/005-mcp-station-controls/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first; MCP tools are a named contract from M4). In each
phase the test tasks come before the implementation tasks they cover; each test is written first
and fails before its code, and its red run is logged in the implement report before the
implementing task starts. `dotnet test` needs no board, audio device, model server, network or
real MCP client (plan.md "Constraints"). Test style follows the constitution "Test style":
`public sealed` classes, `Subject_Condition_Expected` names with the `Async` suffix where a method
returns `Task` or `ValueTask`, and `// Arrange`, `// Act`, `// Assert` comments. "Test timing": no
real-time limit decides a pass; a wait ends on its condition or on a signal from the code under
test (the fake player's end signal, a completed tool call, a written record); time inside the code
under test comes from a fake `TimeProvider`.

**Rules for every task**: `cupid:guard` runs before the first edit (`.specify/extensions.yml`);
check each MCP SDK, ASP.NET Core and MAF API against the pinned package (`ModelContextProtocol.*`
2.4.0, ASP.NET Core 10; AGENTS.md A.3); read the vendored `agent-framework-builder-dotnet` skill
before an MCP pattern or API is chosen and check it against the pinned packages (A.6); SPDX headers
on every source file, Apache-2.0 (L.4); no file in the speech host or its tests and no reference to
them (L.2); every time value through `TimeProvider` (constitution IV); "Literals and constants":
one constant per contract value in the type that owns it (the route `/mcp`, the four tool names,
`schema_version` 1, every error code and outcome of contracts/mcp-tools.md, the 7-day window, the
page routes, the cookie name, the CSP text, the Kokoro line, the audio key form, every new
configuration key), literals in contract tests, production constants in test support code, exact
integer expected values; "Comments": a comment states behaviour in its own words and cites no
requirement, criterion, task or research id and no planning or rule document; no lab value in a
tracked file (AGENTS.md 3, 4, 9); fixtures hand-written, no real contributor, feed text or token
(AGENTS.md 6.4, L.6, 10); `dotnet format LabRadio.slnx` before staging (A.7).

**Citations**: `data-model.md` `Entity.field` names the data-model.md heading in PascalCase:
`MuteState`, `ProgrammeGateHolder` ("ProgrammeGate holder"), `PlayoutState`, `SegmentSummary`,
`HistoryPage` ("HistoryPage and continuation"), and the settings types of "Settings" as
`LanPageSettings.Token`, `McpSettings.HistoryMaxPageSize`, `DirectorSettings.BindAddresses`;
"CurrentProgramme", "StatusReply", "SignInAttempts", "Sign-in cookie", "Playlist" and "Changed
readers and probes" are cited by their quoted names.

**Counted cases**: each counted case of SC-003 (26), SC-004 (19), SC-005 (26), SC-006 (11),
SC-007 (13), SC-008 (7), SC-009 (7) and SC-010 (9) has its own test (a test method or a Theory
row) and is named in exactly one test task as "SC-0nn case n (label)"; one task may hold several
cases of one criterion. A counted case that pins behaviour built in an earlier phase or milestone
passes when written; its behaviour had its own failing test there. SC-013 (4) is built (T003).

**Board and workstation checks**: a task whose description starts with "Board check (stop)" needs
the director board; "Workstation check (stop)" needs the workstation and a person at it.
`/speckit-implement` stops at it until its result is in the M4 exit record
`docs/experiments/<date>-m4-exit.md`. Neither is part of `dotnet test` (constitution III).

**Contingency cut** (spec Assumptions, lab-radio §8 "Budget"): tasks marked **(cut)** drop when
T093 records the cut: US4 (T094 to T102) and the audio step of T122. Everything else stays; the
exit record (T123) states the decision.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an open task)
- **[Story]**: US1 (mute over MCP), US2 (status and history), US3 (LAN page and sign-in), US4
  (audio playlist)

## Path Conventions

- Projects: `src/LabRadio.Director.Host/`, `src/LabRadio.Shared/` (no new project, research.md R1);
  tests in `tests/LabRadio.Tests/`

---

## Phase 1: Setup (package and baseline)

**Purpose**: the baseline of the M0–M3 suite, the one new package and the trace of the built
effective-time rule. No commit of its own: Setup is committed with Foundational.

- [X] T001 Baseline: on the branch head before any M4 code edit run `dotnet build LabRadio.slnx` and `dotnet test LabRadio.slnx`; record the passed-test count and the base commit in the implement report; T108 compares against both (SC-011)
- [X] T002 Package: `ModelContextProtocol.AspNetCore` 2.4.0 in its own labelled `ItemGroup` of `Directory.Packages.props`, a `<PackageReference>` in `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj` only, and in the same task the `THIRD-PARTY-NOTICES.md` row: `ModelContextProtocol`, `ModelContextProtocol.Core`, `ModelContextProtocol.AspNetCore` 2.4.0, Apache-2.0, director host (MCP server) (AGENTS.md L.7); the first Release build shows no downgrade error for `Microsoft.Extensions.AI.Abstractions`; `tests/LabRadio.Tests/Licensing/GplIsolationTests.cs` stays unchanged and green (research.md R1) (FR-001)
- [X] T003 Verify only, no code: run `dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Podcast.EpisodeChoiceTests" --filter-class "LabRadio.Tests.Workflow.SelectFilterTests"`; pass: SC-013 cases 1–4 (`Choose_PublishedAfterFirstRead_IsAgedFromTheFirstRead`, `HandleAsync_PublishedAfterFetch_IsAgedFromTheFetchAsync`, `Choose_PublishedAfterFirstRead_DoesNotBeatANewerEpisode`, `HandleAsync_PublishedAfterFetch_IsOrderedAsOfTheFetchAsync`) pass, 4 of 4; record the four names and the result in the implement report for the exit record (research.md R15) (FR-029)

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: the new settings and start-up checks, the bind list, the gate holder and phases, the
two probes, the shared readers, the fetch-state fields, the segment summary, the exit wait after a
kill, and the MCP endpoint with four tool shells behind the control token (plan.md
"Implementation order" step 1).

**⚠️ CRITICAL**: no user story work can begin until this phase is complete

### Test support (first) ⚠️

- [X] T004 [P] MCP test client in `tests/LabRadio.Tests/Fakes/McpTestClient.cs`: `HttpClientTransport` over the `DirectorTestHost` client (no socket), the bearer header through `HttpClientTransportOptions.AdditionalHeaders`, `McpClient.CreateAsync`, list tools, call a tool and return its `structuredContent` and `isError`; every reply and tool error passes one leak check: no IP literal, no host name of the test configuration, no rooted path or state-root path, no token, no exception type name or stack line; members checked against the 2.4.0 source (AGENTS.md A.3; research.md R2 "Test client") (FR-004)

### Tests for settings and the bind list (write first, must fail) ⚠️

- [X] T005 [P] SC-010 cases 1–5 (each new setting missing) in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs`: one Theory row per required key of contracts/configuration.md (`LabRadio:LanPage:Token`, `LabRadio:LanPage:CookieLifetime`, `LabRadio:LanPage:SignInAttempts`, `LabRadio:LanPage:SignInWindow`, `LabRadio:Mcp:HistoryMaxPageSize`, literals); each stops start-up with exit 78 and one line that names the key, never the value (FR-027)
- [X] T006 [P] SC-010 case 6 (invalid bind address), case 7 (LAN page token equal to the control token) and case 8 (no bind list, loopback only) in a new `tests/LabRadio.Tests/Startup/BindAddressStartupTests.cs`: (6) `LabRadio:Director:BindAddresses:0` = `0.0.0.0` stops start-up with exit 78 naming the key; (7) equal tokens stop start-up with exit 78 naming `LabRadio:LanPage:Token`; (8) with no list the configured Kestrel endpoints are the loopback address of `LabRadio:BindAddress` only (FR-003, FR-027)
- [X] T007 [P] Range rows outside the count: `Token` of 31 characters, `CookieLifetime` 23:59:59 and 400.00:00:01, `SignInAttempts` 0 and 101, `SignInWindow` 00:00:59 and 1.00:00:01 in a new `tests/LabRadio.Tests/Director/LanPageSettingsTests.cs`; `HistoryMaxPageSize` 0 and 1001 in a new `tests/LabRadio.Tests/Director/McpSettingsTests.cs`; a bind entry that is loopback, `::`, multicast `224.0.0.1`, a host name, a repeat, or indices 0 and 2 with no 1 in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs`; each stops start-up and names the key; the bounds and `192.0.2.10` are accepted; the speech host's `LabRadio:BindAddress` stays loopback only in `tests/LabRadio.Tests/ServiceDefaults/HostSettingsTests.cs` (contracts/configuration.md; research.md R3, R13) (FR-003, FR-027)

### Tests for the gate, probes, readers and state (write first, must fail) ⚠️

- [X] T008 [P] Gate holder in `tests/LabRadio.Tests/Programme/ProgrammeGateTests.cs`: `Current` is null when the gate is free; `Hold(programmeId, phase)` sets it; the phase moves `preparing` → `waiting_to_air` → `airing`; `Release()` clears it; phase texts as literals (research.md R4) (FR-005, FR-011)
- [X] T009 [P] Phases set by the runner and playout: in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs` the runner holds `preparing` from its start and `waiting_to_air` after `Enqueue`; in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` playout holds `waiting_to_air` at the start of `AirAsync` (also for a programme adopted at start-up) and `airing` at `start_at` on the fake clock (research.md R4) (FR-005, FR-011)
- [X] T010 [P] Speech health in `tests/LabRadio.Tests/Programme/SpeechReadinessTests.cs` with the fake speech server: `CheckAsync` gives `ready` on 200, `not_ready` on 503, `unreachable` on a transport error and on a hang past `LabRadio:Speech:DownloadTimeout` on the fake clock; `IsReadyAsync` keeps its results (research.md R6) (FR-006)
- [X] T011 [P] Model server probe in `tests/LabRadio.Tests/Writer/ModelServerHealthTests.cs` with `FakeModelServer`: `ProbeOnceAsync` gives `ready` on 200 and `unreachable` on 500, a transport error and a hang past `LabRadio:Writer:CallTimeout`; one request per call; `WaitHealthyAsync` keeps its results (research.md R6) (FR-006)
- [X] T012 [P] Readers: in `tests/LabRadio.Tests/Playout/AsRunLogTests.cs` `Records()` returns every record in file order, skips an unparsable line, and equals `RecordsOf` for one id; in `tests/LabRadio.Tests/Shared/Storage/JsonLinesTests.cs` the counted read returns the records and the count of skipped lines (2 for a file with 2 bad lines) (research.md R7, R9) (FR-007, FR-008)
- [X] T013 [P] Fetch-state fields: in `tests/LabRadio.Tests/Source/FetchStateStoreTests.cs` the literal host file of contracts/state-root.md "`source/hosts/<host>.json` (two optional fields)" round-trips and an M3 file without them reads both as null; in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs` a feed 200, 304 and 503, a transport error and the robots.txt request each write `last_request_at` (the fake clock's instant) and `last_outcome` (`"200"`, `"304"`, `"503"`, `transport_error`); in `tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs` an enclosure 200 and a refused redirect write `"200"` and `redirect_refused`; no exception type name is stored; no existing expectation changes (research.md R6) (FR-006)
- [X] T014 [P] Path rows in `tests/LabRadio.Tests/Storage/StateRootPathsTests.cs`: the literal relative paths `playout/mute.json`, `programmes/<programme_id>.segments.json` and `keys` (contracts/state-root.md) (FR-014, FR-020, FR-030)
- [X] T015 [P] Segment summary in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: the literal file of contracts/state-root.md round-trips through `SegmentSummaryStore`; a build writes `programmes/<programme_id>.segments.json` before `running-orders/<programme_id>.json` (the segment file exists when the running-order write starts); a news fallback carries `bulletin_built_at`, an omitted podcast its reason; the `RunningOrder` file is unchanged byte for byte against the M3 form (FR-030)
- [X] T016 [P] Exit wait in `tests/LabRadio.Tests/Shared/Processes/ProcessRunnerTests.cs`: a cancelled run of a long-running child throws `OperationCanceledException` only after the child has exited (`HasExited` true when the call ends); the shutdown path keeps its outcome (research.md R5 "Player end before the reply") (FR-010)

### Tests for the MCP endpoint (write first, must fail) ⚠️

- [X] T017 [P] SC-004 case 1 (no token) and case 2 (wrong token) in a new `tests/LabRadio.Tests/Mcp/McpTrustTests.cs`: `POST /mcp` gets 401 and no tool runs (0 tool log lines) (depends on T004) (FR-002)
- [X] T018 SC-004 case 18 (each tool call logged) in `tests/LabRadio.Tests/Mcp/McpTrustTests.cs`: a call of each of the four tools writes one line `MCP tool {Tool} ended: {Outcome}` whose outcome equals the reply's outcome or error code, with `programme_id` in the log scope when one applies (research.md R2 "Logs") (FR-004)
- [X] T019 [P] SC-005 case 1 (tool list) and case 2 (annotations) in a new `tests/LabRadio.Tests/Mcp/McpToolListTests.cs` through T004: the list is exactly `status`, `history`, `mute`, `unmute`; `status` and `history` have `readOnlyHint` true, `idempotentHint` true, `openWorldHint` false; `mute` and `unmute` `readOnlyHint` false, `destructiveHint` false, `idempotentHint` true, `openWorldHint` false (literals; contracts/mcp-tools.md) (FR-001)
- [X] T020 [P] SC-004 case 17 (trigger refuses a non-loopback remote address) in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: with `DirectorTestHost.RemoteAddress` = `192.0.2.1` the trigger is refused and no run starts; it pins M1 behaviour and passes when written (FR-003)

### Implementation for Foundational

- [X] T021 [P] `src/LabRadio.Director.Host/Configuration/LanPageSettings.cs`: key constants, ranges and `Populate` in the style of the existing settings (a failure names the key, never the value) (data-model.md `LanPageSettings.Token`, `LanPageSettings.CookieLifetime`, `LanPageSettings.SignInAttempts`, `LanPageSettings.SignInWindow`) (FR-027)
- [X] T022 [P] `src/LabRadio.Director.Host/Configuration/McpSettings.cs`: key constant and range of `HistoryMaxPageSize` (data-model.md `McpSettings.HistoryMaxPageSize`) (FR-027)
- [X] T023 Bind list and start-up checks: `BindAddresses` in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs` with the rules of research.md R3; in `src/LabRadio.Director.Host/DirectorApp.cs` `AddSettings` and `ValidateOnStart` for T021 and T022, one `Configure<KestrelServerOptions>` that listens on each listed address with `LabRadio:Port`, and the token-equality check by SHA-256 hashes in fixed time (data-model.md `DirectorSettings.BindAddresses`) so T005 to T007 pass (depends on T021, T022) (FR-003, FR-027)
- [X] T024 Test configuration in `tests/LabRadio.Tests/Support/DirectorTestHost.cs` (`ValidConfig`) through the production constants: a LAN page token of 32 characters unlike the control token, the start values of contracts/configuration.md for the other four keys; search `tests/` (`TestSettings.cs`, `HostTestConfig.cs`, the settings tests) for every other configuration that starts the director; the M0–M3 suite stays green (depends on T023)
- [X] T025 Gate holder: `Hold`, `Current` and the phase constants in `src/LabRadio.Director.Host/Programme/ProgrammeGate.cs`, `Release()` clears the holder; `src/LabRadio.Director.Host/Programme/PreparationRunner.cs` and `src/LabRadio.Director.Host/Playout/PlayoutService.cs` set their phases; the take and release calls of the scheduler, the trigger and playout stay (data-model.md `ProgrammeGateHolder.programme_id`, `ProgrammeGateHolder.phase`) so T008 and T009 pass (FR-005, FR-011)
- [X] T026 [P] `SpeechHealth` and `CheckAsync` in `src/LabRadio.Director.Host/Speech/SpeechReadiness.cs`, `IsReadyAsync` = `ready` ("Changed readers and probes") so T010 passes (FR-006)
- [X] T027 [P] `ProbeOnceAsync` in `src/LabRadio.Director.Host/Writer/ModelServerHealth.cs` with `LabRadio:Writer:CallTimeout`, no new timeout ("Changed readers and probes") so T011 passes (FR-006)
- [X] T028 [P] `Records()` in `src/LabRadio.Director.Host/Playout/AsRunReader.cs` (the private read made available) and the counted read in `src/LabRadio.Shared/Storage/JsonLines.cs` ("Changed readers and probes") so T012 passes (FR-007, FR-008)
- [X] T029 `LastRequestAt` and `LastOutcome` as optional `FetchState` parameters with default null in `src/LabRadio.Director.Host/Source/FetchStateStore.cs`, written by the provider in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` with each state write after a request; the outcome codes are the sender's existing failure constants plus `transport_error` ("Changed readers and probes"; contracts/state-root.md) so T013 passes (FR-006)
- [X] T030 [P] `Mute`, `Segments(programmeId)` and `Keys` in `src/LabRadio.Director.Host/Storage/StateRootPaths.cs`, folder and file names declared once, so T014 passes (FR-014, FR-020, FR-030)
- [X] T031 `src/LabRadio.Director.Host/Workflow/SegmentSummaryStore.cs` (the record and its atomic write and read; a missing file reads as null) and the write in `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` before the running order, and also on a `content_omitted` skip that writes no running order; `RunningOrder` unchanged (data-model.md `SegmentSummary.programme_id`, `SegmentSummary.segments[].kind`, `SegmentSummary.segments[].status`, `SegmentSummary.segments[].reason`, `SegmentSummary.segments[].bulletin_built_at`) so T015 passes (depends on T030) (FR-030)
- [X] T032 [P] Exit wait after the kill in `src/LabRadio.Shared/Processes/ProcessRunner.cs`, with no time bound ("Changed readers and probes") so T016 passes (FR-010)
- [X] T033 MCP endpoint: `src/LabRadio.Director.Host/Mcp/StationTools.cs` (`[McpServerToolType]`, four `[McpServerTool]` methods with the names and annotations of contracts/mcp-tools.md, each body replying `internal_error` until its story), `src/LabRadio.Director.Host/Mcp/ToolErrors.cs` (the closed code list and the error reply `{"schema_version":1,"error":"<code>"}`), `src/LabRadio.Director.Host/Mcp/ToolLog.cs` (the one log line); in `src/LabRadio.Director.Host/DirectorApp.cs` `AddMcpServer().WithHttpTransport(...)` stateless with the injected `TimeProvider`, `WithTools<StationTools>(RecordJson.Options)`, `MapMcp` at the route constant with `RequireAuthorization` of a control-token-only policy; every tool catches into a fixed code (research.md R2) so T017, T018 and T019 pass (depends on T002) (FR-001, FR-002, FR-004)
- [X] T034 Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T035 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the Setup and Foundational diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T034 runs again (constitution "Review gate for a phase")
- [X] T036 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` holds the row of T002 (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: start-up checks SC-010 8 of 8 (case 9 follows in US1); the MCP endpoint lists four tools behind the control
token; the gate knows its holder and phase

---

## Phase 3: User Story 1 - Mute and unmute the room speaker over MCP (Priority: P1) 🎯 MVP

**Goal**: `mute` and `unmute` run the sink-mute command on the default audio sink and reply after
it has ended; playout does not change; mute leaves the as-run log alone (each entry is recorded by
its M1 outcome, `played` also with mute on); mute is applied again before each entry, ends with its programme and survives a
restart (FR-010 to FR-016, FR-031; plan.md step 2; research.md R5).

**Independent Test**: an MCP test client with the control token against `DirectorTestHost`
(`PwPlayPlayer` over the fake process runner, so the `wpctl` arguments are checked), and
`PlayoutRig` with the scripted player (its sink-mute calls scripted), a fake `TimeProvider` and a
hand-written `RunningOrder`. Check the sink-mute calls, the player calls, the as-run log, the mute
file and the tool replies.

**Working tree**: it holds uncommitted partial US1 files of a superseded design
(`src/LabRadio.Director.Host/Playout/MuteControl.cs`, `src/LabRadio.Director.Host/Playout/MuteStore.cs`,
edits to `PlayoutService.cs`, `ProgrammeGate.cs`, `DirectorApp.cs`, `tests/LabRadio.Tests/Fakes/ScriptedAudioPlayer.cs`,
`tests/LabRadio.Tests/Support/PlayoutRig.cs`, `tests/LabRadio.Tests/Support/StateSeed.cs`,
`tests/LabRadio.Tests/Programme/ProgrammeGateTests.cs` and a new `tests/LabRadio.Tests/Support/ErrorLines.cs`).
The implementer starts from the committed code (T036) and keeps only what fits the model of
research.md R5: no cut token, no silent entry, no `cut` reply field, no `muted` playout state.

### Fakes and support (first) ⚠️

- [X] T037 [P] [US1] Fakes: in `tests/LabRadio.Tests/Fakes/ScriptedAudioPlayer.cs` a held play (it starts, sets a started signal, waits for the test's release, then advances the fake clock by the rest of its lead-in and seconds and returns true, so a test can call `mute` or `unmute` mid-entry) and the sink-mute member of `IAudioPlayer`: each call recorded with its value and fake time, a queued result (succeeds, fails); in `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs` the starts of `wpctl` recorded and scripted apart from the `pw-play` starts (exit code, a start failure, a hang until killed), so the starts and scripts of existing tests do not change
- [X] T038 [US1] Support in `tests/LabRadio.Tests/Support/PlayoutRig.cs`, `tests/LabRadio.Tests/Support/DirectorTestHost.cs` and `tests/LabRadio.Tests/Support/StateSeed.cs`: the mute control of the service reachable from a test; `LabRadio:Playback:SinkControlTimeout` in `ValidConfig` through the production constant (start value `00:00:05`); a hand-written running order airing on the fake clock; a restart over the same state root (depends on T037)

### Tests for User Story 1 (write first, must fail) ⚠️

- [X] T039 [P] [US1] SC-010 case 9 (sink-control timeout missing) as a row in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs`; outside the count: in a new `tests/LabRadio.Tests/Playout/MuteStateTests.cs` the rows of data-model.md `MuteState` "State transitions" not counted below; the literal file of contracts/state-root.md "`playout/mute.json`" round-trips; a missing file is off with `changed_at` null; `on` true with no `programme_id` is off with one error log line; a failed file write at `mute` keeps mute on and the sink muted and replies `state_not_saved`; in `tests/LabRadio.Tests/Playout/PwPlayPlayerTests.cs` the sink-mute call over the fake process runner starts `wpctl` with `set-mute`, `@DEFAULT_AUDIO_SINK@`, `1` or `0` (literals) and the cleared child environment of `pw-play`; exit 0 is true; a non-zero exit, a start failure and no exit within the timeout on the fake clock are false, the timed-out command killed and waited for, no log line from the player (the mute control logs the one error line); `NoAudioPlayer` starts no process and returns true; in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs` `LabRadio:Playback:SinkControlTimeout` missing, `00:00:00.999` and `00:00:30.001` stop start-up and name the key, the bounds pass (research.md R5, R13) (FR-010, FR-014, FR-015)
- [X] T040 [US1] SC-003 case 1 (mute during an entry), case 2 (unmute during an entry), case 13 (second mute), case 14 (unmute while off), case 15 (no programme in progress), case 16 (failed sink mute) and case 17 (failed sink unmute) in a new `tests/LabRadio.Tests/Playout/MuteToolTests.cs` through T004, with the entry's `pw-play` start hanging: (1) the `wpctl` start with `1` has ended when `mute` returns, the `pw-play` token is not cancelled, the reply has `outcome` `muted`; (2) the `wpctl` start with `0` has ended when `unmute` returns, and the entry ends normally with no new `pw-play` start; (13) a second `mute` gives `already_muted`, no `wpctl` start, no record and an unchanged file; (14) `unmute` while off gives `not_muted`, no start, no file; (15) with the gate free `mute` gives `nothing_to_mute`, no start, mute off, no file; (16) a `wpctl` exit 1 gives the error `sink_control_failed`, mute off, no file; (17) an `unmute` whose `wpctl` exits 1 gives `sink_control_failed`, mute on, the file kept; outcomes and codes as literals (contracts/mcp-tools.md) (depends on T038) (FR-010, FR-011, FR-013, FR-015)
- [X] T041 [P] [US1] SC-003 case 3 (playout unchanged), case 4 (whole entry played with mute on), case 5 (mute during an entry), case 6 (unmute during an entry), case 7 (failed entry), case 18 (re-apply before each entry) and case 26 (failed re-apply) in a new `tests/LabRadio.Tests/Playout/MuteTests.cs` on `PlayoutRig`: (3) one programme run with mute on from before air and one with mute off give equal player calls (paths, lead-ins, volumes, probe calls) at equal fake times and equal hard-out skips; (4) an entry that starts and ends with mute on gets one `ended` record `played`, reason null; (5) a held entry during which `mute` comes is `played`; (6) a held entry during which `unmute` comes is `played`; (7) a failed play with mute on is `failed`, `player_failed`; (18) with mute on, one sink-mute call precedes each entry's player call; (26) a sink-mute call that fails before an entry gives exactly one error log line, the entry plays, and it is `played` (depends on T038) (FR-012, FR-013)
- [X] T042 [P] [US1] SC-003 case 8 (ident played with mute on), case 9 (content units played with mute on and the sign-off) and case 10 (first news unit played with mute on) in a new `tests/LabRadio.Tests/Playout/MutePlayoutRulesTests.cs` on `PlayoutRig`: (8) with mute on through the ident, the ident is `played` and no record has `ident_unavailable`; (9) with mute on through every content unit, each is `played` and the sign-off plays; (10) with mute on through the first news unit, it is `played` and the later news units play (depends on T038) (FR-012, FR-031)
- [X] T043 [P] [US1] SC-003 case 11 (content played with mute on counts as aired) in a new `tests/LabRadio.Tests/Playout/MuteAiredTests.cs`: a news item, a pair and an episode played with mute on under a scheduled id are recorded `played` and are in `AiredItemIds`, `PairAirings` and `AiredEpisodeIds`, so `Select`, the pairs cooldown and podcast freshness read them as aired; ids as literals (lab-radio §3.5 "As-run log") (FR-031)
- [X] T044 [P] [US1] SC-003 case 20 (mute across a restart), case 21 (start-up off), case 22 (failed removal at `unmute`) and case 23 (unparsable mute file) in a new `tests/LabRadio.Tests/Playout/MuteRestartTests.cs`: (20) mute on, host stop while the programme holds the gate (its release in the `finally` sends no end), restart: the mute file is still there, mute on for the same programme, the first sink call of start-up is a mute before any player call, and an entry with a record gets no player call; (21) start-up with no file, and with the file of a programme that has a programme-level record or every entry recorded, makes one sink unmute call, mute off, no file; (22) with a removal that fails once, `unmute` replies `state_not_saved` with one error log line, and the file is gone after the next entry boundary; (23) a file that does not parse is off with exactly one error log line, and start-up unmutes the sink; outside the count: a failed sink mute at start-up gives one error log line and the next entry's re-apply mutes the sink (mute writes no as-run record, so a restart follows the M1 restart rules and their M1 tests) (FR-012, FR-014, FR-031)
- [X] T045 [US1] SC-003 case 12 (mute on from the preparation), case 19 (mute ends with its programme) and case 25 (failed unmute at the programme's end) in `tests/LabRadio.Tests/Playout/MuteTests.cs`: (12) `mute` during `preparing` runs the sink mute and writes no record; air starts at `start_at` with its probe and lead-in; each entry gets the record it gets without mute (`played`) and no programme-level record; (19) the programme's end makes one sink unmute call and removes the file, and the next programme's entries are `played`; (25) a sink unmute that fails at the programme's end gives one error log line and is called again at the next entry boundary, where it succeeds; outside the count: `mute` during `waiting_to_air`, the readiness probe and the lead-in runs the sink mute and leaves the player call running; a programme that the runner ends in preparation turns mute off at once and unmutes the sink before the next readiness probe; the gate held by another programme (an adopted programme after another) ends mute; a failed file removal at the programme's end is retried at the next entry boundary; the development trigger while muted gives `busy`; the M1 and M3 K5 theories of `tests/LabRadio.Tests/Playout/HardOutTests.cs` stay green (spec Edge Cases) (depends on T041) (FR-011, FR-012, FR-014)

### Implementation for User Story 1

- [X] T046 [P] [US1] `src/LabRadio.Director.Host/Playout/MuteStore.cs`: reads, writes and removes `playout/mute.json` through `AtomicFile`; the parse rules of contracts/state-root.md (data-model.md `MuteState.on`, `MuteState.programme_id`, `MuteState.changed_at`) so the file rows of T039 pass (FR-014)
- [X] T047 [US1] Sink command: `SinkControlTimeout` (key `LabRadio:Playback:SinkControlTimeout`, `00:00:01`–`00:00:30`, a failure names the key) in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs`; `SetSinkMuteAsync` in `src/LabRadio.Director.Host/Playout/IAudioPlayer.cs`; in `src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs` `wpctl set-mute @DEFAULT_AUDIO_SINK@ 1|0` (program and arguments one constant each) through its `IProcessRunner` with the `pw-play` child environment, bounded by the timeout on `TimeProvider`, true only on exit 0; `NoAudioPlayer` true with no process; the timeout passed in `src/LabRadio.Director.Host/DirectorApp.cs` ("Changed readers and probes"; research.md R5 "Sink command") so the player and settings rows of T039 pass (FR-010)
- [X] T048 [US1] `src/LabRadio.Director.Host/Playout/MuteControl.cs` and the end notice in `src/LabRadio.Director.Host/Programme/ProgrammeGate.cs` (`MuteControl` takes the gate and registers the notice; the notice acts only on an ended programme, never on the release of a host stop): state and the two retry flags under one `SemaphoreSlim` that also serialises every sink command; `MuteAsync` (the gate holder read under it; the command, then the file) and `UnmuteAsync` (the command, then the removal) with the outcomes and codes of contracts/mcp-tools.md, a failed command changing nothing; `BeforeEntryAsync` (re-apply while on, the pending retries, one error log line per failure); the start-up apply; the pending work after a gate release; the gate calls the notice that `MuteControl` registers when its holder is released or replaced, outside its own lock; the only code that turns mute on (data-model.md `MuteState.on`, `MuteState.programme_id`, `MuteState.changed_at`; research.md R4, R5) (depends on T046, T047) (FR-010, FR-011, FR-013, FR-014, FR-015)
- [X] T049 [US1] Playout in `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: `StartAsync` runs the start-up apply before playout goes on; `ProgrammeAir` awaits `BeforeEntryAsync` before each entry and each readiness probe and records each entry by its M1 outcome, mute on or off (`played` for a play that returned true; failed and skipped as in M1; no `muted` outcome); the pending mute work (sink unmute, file removal) runs right after each gate release, playout's and the preparation runner's alike, as queued work under the mute lock that the runner's release does not wait for (research.md R5 "End of mute's programme"); `Resolve`, `EarlierReason` and `SkipUnrecordedAsync` do not change; the player calls, the probe, the lead-in, the fit check, the hard out and the as-run records do not read the mute state (research.md R5) so T040 to T045 pass (depends on T025, T048) (FR-011, FR-012, FR-013, FR-014, FR-031)
- [X] T050 [US1] `mute` and `unmute` bodies in `src/LabRadio.Director.Host/Mcp/StationTools.cs`: the reply of contracts/mcp-tools.md with `schema_version` 1, `sink_control_failed` and `state_not_saved` as tool errors, one `ToolLog` line with `programme_id`; `MuteControl` and `MuteStore` registered in `src/LabRadio.Director.Host/DirectorApp.cs` (depends on T049) (FR-010, FR-015)
- [X] T051 [US1] Delivery gate of User Story 1: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T052 [US1] Review gate of User Story 1: the `phase-reviewer` agent reviews the User Story 1 diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T051 runs again (constitution "Review gate for a phase")
- [X] T053 [US1] Commit of User Story 1: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected, no file of the superseded design that T046 to T050 did not keep); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-003 cases 1–23, 25 and 26 (25 of 26) in `dotnet test`; case 24 follows in US3
(page part) and US4 (audio part)

---

## Phase 4: User Story 2 - Watch the station over MCP (Priority: P2)

**Goal**: `status` in one versioned reply (programme and phase, segments, playout, mute, health,
drop rates) and `history` with filters and a validated continuation (FR-005 to FR-009; plan.md
step 3; research.md R6 to R9).

**Independent Test**: an MCP test client against `DirectorTestHost` with a hand-written state root
(running orders, segment files, as-run log, host files, `GateResult` JSONL), the fake speech and
model servers; check the replies against contracts/mcp-tools.md and the stored records.

### Tests for User Story 2 (write first, must fail) ⚠️

- [X] T054 [P] [US2] SC-005 case 3 (status schema) in a new `tests/LabRadio.Tests/Mcp/StatusContractTests.cs`: every field name and nesting of the `status` example of contracts/mcp-tools.md pinned by literals, `schema_version` 1, string enums in snake_case, UTC times with `+00:00`; the error shape `{"schema_version":1,"error":"<code>"}` (FR-005)
- [X] T055 [P] [US2] Resolver outside the count in a new `tests/LabRadio.Tests/Station/CurrentProgrammeTests.cs`: the order of research.md R8: the gate holder with a running order is current, also past 00:00 UTC; else the running order of `D` or `D.<n>` with no programme-level record and the latest `start_at`; else `before_first_programme`, `skipped_day` with its reason, `in_preparation`, `next_programme`, with the slot from `ProgrammeClock` (FR-005, FR-021, FR-023)
- [X] T056 [US2] SC-005 cases 4–9 (programme phases) in a new `tests/LabRadio.Tests/Mcp/StatusProgrammeTests.cs`: one test each for `not_prepared`, `preparing`, `waiting_to_air`, `airing`, `ended` and `skipped` with `skip_reason`, with `programme_id`, `development`, `start_at` and `hard_out_at` (literals) (FR-005)
- [X] T057 [P] [US2] SC-005 cases 10–12 (the three playout states) and case 13 (mute state) in a new `tests/LabRadio.Tests/Mcp/StatusPlayoutTests.cs`: `idle`, `probing`, `airing` with `entry_index`, `kind` and `unit`, and `airing` unchanged with mute on; mute `on`, `programme_id` and its UTC `changed_at`, `changed_at` null with no change since start-up and no file (FR-005)
- [X] T058 [P] [US2] SC-005 cases 14–16 (speech ready, not ready, unreachable), cases 17–18 (model server ready, unreachable) and case 19 (stopped feed) in a new `tests/LabRadio.Tests/Mcp/StatusHealthTests.cs`: the two probes with their configured timeouts on the fake clock; a feed host file with `stop_reason` `http_403` gives `stopped` true and the reason (FR-006)
- [X] T059 [P] [US2] Fetch health outside the count in a new `tests/LabRadio.Tests/Station/FetchHealthTests.cs`: per feed `feed_id`, role, `enabled`, `last_request_at`, `last_outcome`, `backoff_until`, `requests_today` (0 when `request_day` is another UTC day) against `daily_cap` 20; enclosure hosts by `feed_id` and index; no host name in the result (research.md R6) (FR-004, FR-006)
- [X] T060 [P] [US2] SC-005 case 20 (7-day window per feed and rule), case 21 (repeat row once) and case 22 (unparsable line counted) in a new `tests/LabRadio.Tests/Station/GateDropRatesTests.cs`: rows over 9 days give drops and `items_checked` of the last 7 only, a row at exactly 7 days included; a repeat (`programme_id`, `item_id`) counts once; one bad line gives `unparsable_lines` 1; exact counts (FR-007)
- [X] T061 [P] [US2] SC-005 case 23 (segment summary read), case 24 (no summary) and case 25 (`content_omitted` summary) in a new `tests/LabRadio.Tests/Mcp/StatusSegmentsTests.cs`: (23) a running-order build through `ProgrammeRig` writes the summary before the `RunningOrder`, and `status` shows each segment's status and reason from it; (24) a programme with no summary file has `segments` null; (25) a build where every segment is omitted writes no `RunningOrder` but a summary, and `status` of that skipped programme shows each segment `omitted` with its reason (FR-005, FR-030)
- [X] T062 [US2] SC-005 case 26 (no leak in replies) in a new `tests/LabRadio.Tests/Mcp/ToolReplyLeakTests.cs`: a reader that throws (the message holds a path and a host name) gives `internal_error` and none of that text; one run of every reply form of SC-005 and SC-006 (each phase, each history error code) passes the leak check of T004, which every other SC-005 and SC-006 test also applies (FR-004)
- [X] T063 [P] [US2] SC-006 cases 1–6 and 11 in a new `tests/LabRadio.Tests/Mcp/HistoryTests.cs`: (1) a `programme_id` filter; (2) a UTC range, `from` included and `to` excluded; (3) no filter; (4) log order as stored; (5) `development` true for a `<day>.<n>` id; (6) `page_size` 2 over 5 records gives 2 and a continuation that returns the next 2, then 1 with `continuation` null; (11) each reply equals `AsRunReader.Records()` with the same filter (FR-008, FR-009)
- [X] T064 [P] [US2] SC-006 cases 7–10 (fixed error codes) in a new `tests/LabRadio.Tests/Mcp/HistoryErrorTests.cs`: (7) `programme_id` with `from` gives `invalid_filter`; (8) `to` before `from` gives `invalid_range` (one bound alone and an unparsable bound too, outside the count); (9) `page_size` over the maximum gives `invalid_page_size` (0 too); (10) a continuation that does not decode gives `invalid_continuation` (another version, a negative offset and another filter's fingerprint too); no records in any error (FR-009)

### Implementation for User Story 2

- [X] T065 [P] [US2] `src/LabRadio.Director.Host/Playout/PlayoutState.cs` and its publication in `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: one immutable value replaced at each change, `idle`, `probing` or `airing`, not changed by mute (data-model.md `PlayoutState.state`, `PlayoutState.entry_index`, `PlayoutState.kind`, `PlayoutState.unit`) (FR-005)
- [X] T066 [US2] `src/LabRadio.Director.Host/Station/CurrentProgramme.cs`: the resolver of research.md R8 for `status` and the page (data-model.md "CurrentProgramme") so T055 passes (depends on T025, T031) (FR-005, FR-021, FR-023)
- [X] T067 [P] [US2] `src/LabRadio.Director.Host/Station/GateDropRates.cs` and a counted `ReadLatest` in `src/LabRadio.Director.Host/Gate/GateResultLog.cs`: dedupe over the whole file, then the window `now - 7 days <= at <= now` (policy constant), per `feed_id` and rule; the one subtraction listed in the allow-list of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` (constitution IV; research.md R7) so T060 passes (depends on T028) (FR-007)
- [X] T068 [P] [US2] `src/LabRadio.Director.Host/Station/FetchHealth.cs`: per feed of the feed list and per enclosure host from `FetchStateStore` (research.md R6) so T059 passes (depends on T029) (FR-006)
- [X] T069 [US2] `src/LabRadio.Director.Host/Station/StationStatus.cs` (runs both probes at once, assembles the parts) and `src/LabRadio.Director.Host/Mcp/StatusReply.cs`; the `status` body in `src/LabRadio.Director.Host/Mcp/StationTools.cs` with `UseStructuredContent` and `OutputSchemaType`; registration in `src/LabRadio.Director.Host/DirectorApp.cs` (data-model.md "StatusReply") so T054, T056 to T058, T061 and T062 pass (depends on T026, T027, T065 to T068) (FR-005, FR-006)
- [X] T070 [P] [US2] `src/LabRadio.Director.Host/Mcp/HistoryCursor.cs` (base64url of `1.<offset>.<fingerprint>`, the filter text of data-model.md), `src/LabRadio.Director.Host/Mcp/HistoryPage.cs` and the `history` body in `src/LabRadio.Director.Host/Mcp/StationTools.cs` over `AsRunReader.Records()`, `development` from `ProgrammeIds.IsDevelopment` (data-model.md `HistoryPage.records`, `HistoryPage.continuation`; research.md R9) so T063 and T064 pass (depends on T028) (FR-008, FR-009)
- [X] T071 [US2] Delivery gate of User Story 2: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T072 [US2] Review gate of User Story 2: the `phase-reviewer` agent reviews the User Story 2 diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T071 runs again (constitution "Review gate for a phase")
- [X] T073 [US2] Commit of User Story 2: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-005 26 of 26 and SC-006 11 of 11 in `dotnet test`

---

## Phase 5: User Story 3 - Sign in and follow the programme text on the LAN page (Priority: P3)

**Goal**: the cookie scheme with persisted keys and token-hash revocation, the rate-limited
sign-in, the server-rendered page of the current programme with its states, marks, credits and
strict headers (FR-017 to FR-024; plan.md step 4; research.md R10, R11).

**Independent Test**: an HTTP test client against `DirectorTestHost` with a hand-written state
root (running orders, segment files, invented pair data with no real contributor); check the
sign-in replies, the cookie attributes, the `data-` attributes of contracts/lan-page.md and the
headers.

### Tests for User Story 3 (write first, must fail) ⚠️

- [X] T074 [P] [US3] SC-004 cases 10–14 in a new `tests/LabRadio.Tests/LanPage/SignInTests.cs`: (10) `GET` and `POST /page/sign-in` answer with no credential and the form holds no secret; (11) the correct token in the body gives 303 to `/page` and a cookie with `httponly`, `samesite=strict`, no `secure`, `expires` = now + `CookieLifetime` on the fake clock, and a value that does not contain the token; (12) a wrong token gives 401, "Sign-in failed." and no cookie; (13) the token in the query string only gives no cookie; (14) past `SignInAttempts` in `SignInWindow` every attempt gets 429, the correct token included, until the fake clock passes the window (FR-018, FR-019)
- [X] T075 [P] [US3] Limiter outside the count in a new `tests/LabRadio.Tests/LanPage/SignInLimiterTests.cs`: a fixed window from the first failed attempt on `GetTimestamp`; only failed attempts count (a correct one does not, changed 2026-12-23); an IPv4-mapped address counts as its IPv4 form; an entry whose window ended is dropped at the next attempt (data-model.md "SignInAttempts") (FR-019)
- [X] T076 [P] [US3] SC-004 case 15 (cookie after a restart) and case 16 (cookie after a token change) in a new `tests/LabRadio.Tests/LanPage/SignInCookieTests.cs`: (15) a second host over the same state root and `keys/` accepts the cookie; (16) a host with a changed `LabRadio:LanPage:Token` refuses it and sends the page request to sign-in (FR-020)
- [X] T077 [P] [US3] SC-004 cases 4, 6 and 8 (page refusals) in a new `tests/LabRadio.Tests/LanPage/PageTrustTests.cs`: `GET /page` with (4) no cookie, (6) a forged cookie and (8) the control token only gets 302 to `/page/sign-in` and no programme text; outside the count: the cookie alone gets 401 on the development trigger (FR-017)
- [X] T078 [US3] SC-004 case 3 (cookie only on MCP) and case 19 (no secret in logs) in `tests/LabRadio.Tests/Mcp/McpTrustTests.cs`: (3) `POST /mcp` with a cookie from a real sign-in and no bearer gets 401 and runs no tool; (19) over the trust cases of SC-004 run in one host, 0 log lines hold the control token, the LAN page token, a cookie value or a full `Authorization` header (AGENTS.md 7.4) (FR-002, FR-004, FR-017)
- [X] T079 [P] [US3] SC-007 cases 1–6 in a new `tests/LabRadio.Tests/LanPage/PageContentTests.cs`: (1) `data-unit` sections in running-order order; (2) each `data-pair` with its Japanese in `lang="ja"` and its English; (3) the podcast show title, episode title, credit and `https` publisher link under `data-room-speaker-only`; (4) the Tatoeba credit line with both licences; (5) the feed source name in `data-credits`; (6) the Kokoro line of contracts/lan-page.md (literal) (FR-021, FR-022)
- [X] T080 [US3] SC-007 cases 7–9 and 13 in `tests/LabRadio.Tests/LanPage/PageContentTests.cs`: (7) a news fallback from the segment summary shows `data-fallback`; (8) an omitted segment shows `data-omitted` with its kind; (9) a development run shows "development run" in the `data-programme-id` heading; (13) a programme with no summary file shows neither mark (FR-021); speech down, a Japanese-only pairs segment: each pair shows its English text from the pair pool by pair id (spec edge case "Speech down")
- [X] T081 [P] [US3] SC-007 cases 10–12 in a new `tests/LabRadio.Tests/LanPage/PageEncodingTests.cs`: (10) markup in each external text field (feed text, writer text, Tatoeba text, podcast configuration) shows as text; (11) an `http` publisher link shows as text, not `<a>`; (12) every reply of `/page` and `/page/sign-in` (200, 302, 401, 429) carries the CSP, `X-Content-Type-Options` and `Referrer-Policy` of contracts/lan-page.md (literals) (FR-024)
- [X] T082 [P] [US3] SC-008 cases 1–7 in a new `tests/LabRadio.Tests/LanPage/PageStateTests.cs`: (1) `before_first_programme`; (2) `skipped_day` with its reason; (3) a skipped programme that has a written running order shows `skipped_day`; (4) `next_programme` with its UTC `data-slot`; (5) `in_preparation` with its UTC slot while the gate holds `preparing`; (6) a programme with omitted segments is current; (7) a programme still on air after 00:00 UTC is current (FR-021, FR-023)
- [X] T083 [P] [US3] SC-003 case 24 (page part: replies equal with mute on and off) in a new `tests/LabRadio.Tests/LanPage/PageMuteTests.cs`: the `/page` body and headers are equal with mute off and on for the same programme; a Theory with one row per route, the audio row added in T097 (FR-016)
- [X] T084 [P] [US3] Key ring sweep row in `tests/LabRadio.Tests/Storage/TempFileCleanupTests.cs`: the start-up sweep leaves `keys/key-*.xml` in place (research.md R10) (FR-020)

### Implementation for User Story 3

- [X] T085 [P] [US3] `src/LabRadio.Director.Host/LanPage/SignInLimiter.cs`: per remote address on `TimeProvider.GetTimestamp` (data-model.md "SignInAttempts"; research.md R10 "Rate limit") so T075 passes (FR-019)
- [X] T086 [P] [US3] `src/LabRadio.Director.Host/LanPage/SecurityHeaders.cs`: one middleware for every path under `/page`, before authentication (an endpoint filter does not see the 302 and the refusals; research.md R11) with the three headers, `nosniff` on audio replies (research.md R11) (FR-024)
- [X] T087 [US3] `src/LabRadio.Director.Host/LanPage/LanPageAuthentication.cs`: `AddCookie` with the constant name, `HttpOnly`, `SameSite` Strict, `SecurePolicy` None, `ExpireTimeSpan` from `CookieLifetime`, no sliding expiry, the sign-in `LoginPath` and the injected `TimeProvider`; a cookie-only policy; the token-hash claim checked in fixed time in `OnValidatePrincipal`; `AddDataProtection().PersistKeysToFileSystem(<state-root>/keys).SetApplicationName(...)`; the default and fallback policies stay control-token only (data-model.md "Sign-in cookie"; research.md R10) (depends on T030) (FR-017, FR-018, FR-020)
- [X] T088 [US3] `src/LabRadio.Director.Host/LanPage/PageRenderer.cs`: HTML5 with the `data-` attributes of contracts/lan-page.md, every text through the range-limited encoder of `PageRenderer` (`UnicodeRanges` `BasicLatin`, `CjkUnifiedIdeographs`, `Hiragana`, `Katakana`, `CjkSymbolsandPunctuation`, `HalfwidthandFullwidthForms`), only absolute `https` URLs as `<a rel="noreferrer">`, the four states, the fallback and omitted marks from the segment summary, the credits footer; no script, no inline style (research.md R11) (depends on T066) (FR-021, FR-022, FR-023, FR-024); for a Japanese-only pairs segment the English text of each pair comes from the pair pool by pair id
- [X] T089 [US3] `src/LabRadio.Director.Host/LanPage/LanPageRoutes.cs`: `GET` and `POST /page/sign-in` with `AllowAnonymous` (the POST reads `Request.ReadFormAsync()`, the body field `token` only; order: fixed-time compare, limiter with the compare's result in one atomic step (changed 2026-12-23), `SignInAsync` with `IsPersistent`, 303), `GET /page` under the cookie policy; mapped in `src/LabRadio.Director.Host/DirectorApp.cs`; the page does not read `MuteControl` (research.md R10) so T074, T076 to T083 pass (depends on T085 to T088) (FR-016, FR-017, FR-018, FR-019)
- [X] T090 [US3] Delivery gate of User Story 3: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T091 [US3] Review gate of User Story 3: the `phase-reviewer` agent reviews the User Story 3 diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T090 runs again (constitution "Review gate for a phase")
- [X] T092 [US3] Commit of User Story 3: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected; nothing from `keys/` or another state root); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-004 cases 3, 4, 6, 8, 10–16 and 19; SC-007 13 of 13; SC-008 7 of 7; SC-003
case 24 (page part)

---

## Phase 6: User Story 4 - Listen to the current programme in the browser (Priority: P4)

**Goal**: one same-origin `<audio>` element per speech or Tatoeba entry of the current programme
and the audio route that serves only those keys (FR-025, FR-026; plan.md step 5; research.md
R12). The whole phase is the contingency cut.

**Independent Test**: an HTTP test client with the sign-in cookie against `DirectorTestHost`, a
hand-written running order and generated WAV files; check the playlist markup and the audio
replies.

- [X] T093 [US4] Contingency-cut check (stop): before any US4 edit, compare the sessions used with the M4 budget of 3 (range 3–4, lab-radio §8 "Budget") after the earlier cuts; when the re-estimate needs the cut, the project decides it and the implement report marks T094 to T102 and the audio step of T122 not needed; record the decision and its UTC date for T123 (spec Assumptions)

### Tests for User Story 4 (write first, must fail) ⚠️

- [X] T094 [P] [US4] (cut) SC-009 case 1 (playlist by unit in order) and case 2 (no podcast) in a new `tests/LabRadio.Tests/LanPage/AudioPlaylistTests.cs`: one `<audio controls preload="none" src="/page/audio/<audio_key>">` per speech and Tatoeba entry, grouped by unit in running-order order; the podcast unit has no `<audio>` and the playlist no link or episode; with speech down the pairs give the Japanese clips only (FR-025)
- [X] T095 [P] [US4] (cut) SC-009 cases 3–7 in a new `tests/LabRadio.Tests/LanPage/AudioRouteTests.cs` with the cookie: (3) the episode key, (4) a key of an earlier programme, (5) an unknown 64-hex key and (6) a key that is not `^[0-9a-f]{64}$` get 404 and no file read; (7) a key of the current programme gets its WAV as `audio/wav` with range support and `nosniff`; outside the count: a missing WAV gets 404 and the other keys still serve (FR-026)
- [X] T096 [P] [US4] (cut) SC-004 cases 5, 7 and 9 (audio refusals) in a new `tests/LabRadio.Tests/LanPage/AudioTrustTests.cs`: `GET /page/audio/<key>` with (5) no cookie, (7) a forged cookie and (9) the control token only gets 401 and no audio (FR-017)
- [X] T097 [US4] (cut) The audio row of SC-003 case 24 in `tests/LabRadio.Tests/LanPage/PageMuteTests.cs`: the audio reply of a current key is equal with mute off and on (depends on T083) (FR-016)

### Implementation for User Story 4

- [X] T098 [US4] (cut) Playlist in `src/LabRadio.Director.Host/LanPage/PageRenderer.cs`: the `<audio>` elements per entry outside the podcast unit (data-model.md "Playlist") so T094 passes (FR-025)
- [X] T099 [US4] (cut) `GET /page/audio/{key}` in `src/LabRadio.Director.Host/LanPage/LanPageRoutes.cs`: the key form check, membership in the current programme outside the podcast unit, `Results.File(..., "audio/wav", enableRangeProcessing: true)` from `audio/<key>.wav`, `DisableCookieRedirect()` for 401; `episodes/` never read (data-model.md "Playlist"; research.md R12) so T095 to T097 pass (depends on T098) (FR-017, FR-026)
- [X] T100 [US4] (cut) Delivery gate of User Story 4: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T101 [US4] (cut) Review gate of User Story 4: the `phase-reviewer` agent reviews the User Story 4 diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T100 runs again (constitution "Review gate for a phase")
- [X] T102 [US4] (cut) Commit of User Story 4: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected; no WAV file); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-009 7 of 7; SC-004 19 of 19; SC-003 26 of 26

---

## Phase 7: Polish and cross-cutting concerns

**Purpose**: the five carried refactors under the M0–M3 tests (SC-011), the deploy documents,
drift, notices, scan coverage, the full validation of quickstart.md §1 and the leak check. The
board checks need this committed build (Phase 8).

### Carried refactors (no behaviour change, research.md R14)

- [X] T103 Expectation change first: in `tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs` `DownloadEnclosureAsync_TransportCancelledByNoToken_LeavesTheBackoffAsync` (both rows) `Assert.Equal(failure, exchange.Failure)` becomes `Assert.ThrowsAsync<OperationCanceledException>`; the asserts on the request count, the backoff and `markRequested` stay; this is the one counted M3 expectation that changes (M3 SC-012 enclosure case 7); its red run is logged before T104 (FR-028)
- [X] T104 Refactors 1 and 2: `DownloadEnclosureAsync` in `src/LabRadio.Director.Host/Source/FetchEtiquetteRegistry.cs` holds the multi-host loop (open hosts, hop hook, gate releases); the per-host steps of `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` become internal members and the provider loses its registry parameter; the registry raises `OperationCanceledException` once on a transport cancellation, after the request is counted and with the backoff unchanged; the second check in `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs` goes; test support changes in construction only, so T103 passes and every other expectation stays (depends on T103) (FR-028)
- [X] T105 Refactor 4, reviewed with T104: `SendAsync` in `src/LabRadio.Shared/Fetch/EtiquetteSender.cs` takes one request record (URL, headers, hop rule, sink, header check), the two hooks and the token; callers in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` and `src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs` and `tests/LabRadio.Tests/Shared/Fetch/EtiquetteSenderTests.cs` change in construction only (depends on T104) (FR-028)
- [X] T106 Refactor 3: `src/LabRadio.Director.Host/Source/FeedSourceService.cs` computes the next podcast-day preparation start with `ProgrammeClock` and `Programme:PreparationLead` and passes it to `FetchFeedAsync`; `FetchEtiquette` and the registry drop `IOptions<ProgrammeSettings>` and `ProgrammeClock`; the wall-clock allow-list counts of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` move with the code (depends on T104) (FR-028)
- [X] T107 [P] Refactor 5: a comment at `s_numberWords` in `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` states in its own words that its length follows the largest pair count of the pairs executor (FR-028)
- [X] T108 Refactor gate (SC-011): `dotnet test` passes with the T001 count plus the new M4 tests; `git diff <T001 base>..HEAD -- tests/` over the M0–M3 test files shows construction-only changes and the one expectation of T103; pass: 5 of 5 refactors (T104 to T107), 1 of 1 gate run; record both in the implement report (depends on T104 to T107) (FR-028)

### Deploy and documents

- [X] T109 [P] `deploy/labradio.env.example`: the six keys of FR-027 (with `LabRadio__Playback__SinkControlTimeout`) and the commented bind list of contracts/configuration.md "Environment sample lines", placeholders only (`<token>`, `<duration>`, `<count>`, `192.0.2.10`), one-line range comments (AGENTS.md 9.2) (FR-010, FR-027)
- [X] T110 [P] `deploy/README.md`, an M4 section: real fetches of the radio's feeds and enclosures run on the director board only; workstation runs use replays and hand-written fixtures and point no feed key at a real feed; the Tatoeba import stays a workstation tool (spec Assumptions; research.md R16); the bind list with the board's LAN address and the bind-address check after start (the director listens on loopback and each listed address, the speech host on loopback only; an address not on the machine fails start-up with an exception, not exit 78, and the unit restarts by its policy); the configured sink of `LabRadio:Playback:Sink` must be the default audio sink, because mute acts on the default sink (plan.md "Risks"); the LAN page token is a new secret, never the control token; `keys/` stays in the state root, is not encrypted, and deleting it ends every sign-in cookie (plan.md "Risks") (FR-003, FR-010, FR-020, FR-027)
- [X] T111 [P] Compare `specs/005-mcp-station-controls/contracts/*.md` and `specs/005-mcp-station-controls/data-model.md` with the code constants (keys, tool names, codes, outcomes, routes, file layout, `data-` attributes) and the test class names with the filters of quickstart.md §2; list any drift in the implement report for a Spec Kit amendment (AGENTS.md A.1); edit no specification file
- [X] T112 [P] Licences: `THIRD-PARTY-NOTICES.md` lists every package M4 adds (the row of T002 only; AGENTS.md L.7); `REUSE.toml` covers every new file; no WAV, key file or state-root file is tracked (`git ls-files | grep -E "\.wav$|key-.*\.xml$|mute\.json$"` prints nothing)
- [X] T113 [P] Scan coverage: one planted-violation Theory row per source scan in `tests/LabRadio.Tests/Conventions/` (test style, test timing, literals, comment references, system clock, wall-clock deadline, sink access) with a path under `src/LabRadio.Director.Host/Mcp/`, `Station/` and `LanPage/` (or `tests/LabRadio.Tests/Mcp/`, `Station/`, `LanPage/` for the test scans) is reported
- [X] T114 Full validation, quickstart.md §1: `bash scripts/verify.sh` passes with no board, audio device, model server, network or real MCP client, and the counted totals hold: SC-003 26, SC-004 19, SC-005 26, SC-006 11, SC-007 13, SC-008 7, SC-009 7, SC-010 9, SC-013 4 (SC-009 and SC-004 cases 5, 7, 9 absent under the cut)
- [ ] T115 Workstation check (stop), optional by quickstart.md §3: the director against `<workstation-state-root>` with replays only and no bind list; an MCP client lists exactly four tools and `status` returns `schema_version` 1; `POST /mcp` with no header gets 401; when not run, the implement report says so
- [X] T116 Run the leak check of `.githooks/pre-commit` on the staged diff and the pre-commit checklist of AGENTS.md rule 11; stage by explicit path only
- [X] T117 Delivery gate of the Polish phase: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T118 Review gate of the Polish phase: the `phase-reviewer` agent reviews the Polish phase diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T117 runs again (constitution "Review gate for a phase")
- [X] T119 Commit of the Polish phase: the refactors, the changed expectation of T103 and the deploy documents in one commit; `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)
- [X] T128 Mute leaves the as-run log alone (decided 2026-12-23): remove the whole-entry mark and the `muted` outcome from playout (`MuteControl`, `PlayoutService`), keep `AsRunOutcome.Muted` unwritten, rewrite the SC-003 tests on outcomes and selectability (`MuteTests`, `MutePlayoutRulesTests`, `MuteAiredTests`, `MuteRestartTests`) to the new rule; red run first; `scripts/verify.sh`

**Checkpoint**: SC-011 5 of 5 and 1 of 1; the committed build is ready for the board

---

## Phase 8: Exit (board checks and the M4 exit record)

**Purpose**: the redeploy of the committed build, SC-001 and SC-002 on the director board, the
exit record and the process table (plan.md "Exit checks of M4"; quickstart.md §4 to §6).

**Record rules**: the exit record names machines by role or class only (AGENTS.md 3.1, 3.5, 3.6),
marks each measured value "Internal lab measurement" (5.3), writes times in UTC (2.3), and holds no
address, hostname, port, account, path, token, feed item text or private project name (rules 3, 4,
5, 6, 7).

- [X] T120 Board check (stop): redeploy by `deploy/README.md` §3 and §4: publish the director self-contained for linux-arm64 from the commit of T119; add the six keys of FR-027 and the bind list with the board's LAN address to the director board's untracked environment file (`git check-ignore` confirms the workstation copy is ignored, AGENTS.md 9.3); deploy; pass: start-up with no error, the bind-address check of T110 passes, and `POST /mcp` with no header from the workstation gets 401; the configured sink is the default audio sink (`wpctl inspect @DEFAULT_AUDIO_SINK@`, its `node.name`); the exit status of `wpctl set-mute @DEFAULT_AUDIO_SINK@ 1` and `0` with the USB speakerphone present (0) and unplugged (recorded; research.md R5 assumption), the sink left unmuted; record in `docs/experiments/<date>-m4-exit.md` (FR-003, FR-010, FR-027)
- [X] T121 Board check (stop): SC-001, quickstart.md §4: from the workstation's MCP client with the control token, during a programme with a podcast unit on the director board, 3 `mute` calls during an entry, each replying `muted` with the room speaker silent when the reply arrives (listening check); 3 `unmute` calls during an entry with mute on, one of them during the podcast episode, each replying `unmuted` with the sound back mid-entry when the reply arrives (listening check); at the programme's end `history` follows FR-012 (each entry `played`, as without mute, also each entry played whole with mute on); pass: 3 of 3 and 3 of 3; record the UTC call times, the entry of each call and its record, any delay heard between the reply and the change of sound, and the MCP client class (spec Assumptions); outside the count, the replug check: unplug and plug back the USB speakerphone, check whether the configured playback sink is still the default audio sink without correcting it first (a changed default is itself a finding), record the result, then one `mute` and one `unmute` during an entry in that state with listening checks; if the default changed or the room speaker keeps playing after `mute`, record it as a finding for the milestone review (mute must then target the configured sink, not the default one) (FR-010, FR-012, FR-013, FR-031)
- [X] T122 Board check (stop): SC-002, quickstart.md §5: from a second LAN machine, the page sends the browser to sign-in with no programme text; after sign-in it shows the current `programme_id`, every unit, and the Japanese and English of every pair equal to the board's `running-orders/<programme_id>.json`: 1 of 1 programme; the cookie shows HttpOnly, SameSite Strict, not Secure, and the page reply the CSP; (cut) 1 speech entry and 1 Tatoeba clip play from the page: 2 of 2 (FR-017, FR-018, FR-021, FR-024, FR-025)
- [X] T123 M4 exit record `docs/experiments/<date>-m4-exit.md` (redacted, AGENTS.md 5.8): the counted totals of T114, SC-011 (T108), SC-013 (T003), the redeploy (T120), SC-001 (T121: the entry of each call and its record, the listening checks), SC-002 (T122), and the contingency-cut decision of T093, each with its pass threshold (plan.md "Exit checks of M4")
- [X] T124 SC-012: the M4 row of the process table in `docs/process-improvements.md`: the sessions used against the plan of 3 (range 3–4), the late-task share and the escaped defects; pass: 3 of 3 fields; the session count sets no pass limit (quickstart.md §6) (depends on T123)
- [X] T125 Delivery gate of the Exit phase: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T126 Review gate of the Exit phase: the `phase-reviewer` agent reviews the Exit phase diff once, against its tasks in `specs/005-mcp-station-controls/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T125 runs again (constitution "Review gate for a phase")
- [X] T127 Commit of the Exit phase: the exit record and the process table; stage by explicit path (`git status --short` shows nothing unexpected; no board file, log or token); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-001 3 of 3 and 3 of 3; SC-002 1 of 1 (and 2 of 2 clips unless cut); SC-012 3
of 3

---

## Dependencies & Execution Order

### Phase dependencies

- Setup (Phase 1) → Foundational (Phase 2): one commit (T036). Phase 2 blocks every story.
- US1 (Phase 3) needs Phase 2 (the gate holder T025, the exit wait T032 for the killed sink command, the MCP endpoint T033).
- US2 (Phase 4) needs Phase 2 and US1 (the mute state of SC-005 case 13).
- US3 (Phase 5) needs US2 (the resolver T066) and US1 (`MuteControl` for SC-003 case 24).
- US4 (Phase 6) needs US3 (the cookie scheme, renderer and routes); T093 decides whether it runs.
- Polish (Phase 7) needs the stories that run; the refactors (T103 to T108) need only Phase 2.
- Exit (Phase 8) needs the commit T119, T128 committed, and a redeploy (T120) before T121 and T122.

### Within each phase

- Fakes and support before the tests that use them; tests first and red, the red run logged.
- Settings before registration; the store and the sink command before the control; the control
  before playout; playout before the tools; the resolver before `status` and the page.
- Delivery gate → review gate → delivery gate again → commit, once per phase.

### Parallel opportunities

- Phase 2: T004 to T016 and T019, T020 together (different files); then T021, T022, T026, T027,
  T028, T030 and T032 together.
- US1: T039, T041 to T044 together after T038; T040 after T038; T045 after T041; T046 and T047
  together before T048.
- US2: T054, T055, T057 to T061, T063 and T064 together; then T065, T067, T068 and T070.
- US3: T074 to T077, T079 and T081 to T084 together; then T085 and T086.
- US4: T094, T095 and T096 together.
- Polish: T107, T109 to T113 together, beside the refactor chain T103 → T104 → T105, T106.

---

## Parallel Example: User Story 1

```text
Task: "Mute state, sink command and timeout rows in tests/LabRadio.Tests/Playout/MuteStateTests.cs"
Task: "SC-003 cases 3-7, 18, 26 in tests/LabRadio.Tests/Playout/MuteTests.cs"
Task: "SC-003 cases 8-10 in tests/LabRadio.Tests/Playout/MutePlayoutRulesTests.cs"
Task: "SC-003 case 11 in tests/LabRadio.Tests/Playout/MuteAiredTests.cs"
Task: "SC-003 cases 20-23 in tests/LabRadio.Tests/Playout/MuteRestartTests.cs"
```

## Parallel Example: User Story 2

```text
Task: "SC-005 case 3 in tests/LabRadio.Tests/Mcp/StatusContractTests.cs"
Task: "SC-005 cases 14-19 in tests/LabRadio.Tests/Mcp/StatusHealthTests.cs"
Task: "SC-005 cases 20-22 in tests/LabRadio.Tests/Station/GateDropRatesTests.cs"
Task: "SC-006 cases 7-10 in tests/LabRadio.Tests/Mcp/HistoryErrorTests.cs"
```

## Parallel Example: User Story 3

```text
Task: "SC-004 cases 10-14 in tests/LabRadio.Tests/LanPage/SignInTests.cs"
Task: "SC-004 cases 15-16 in tests/LabRadio.Tests/LanPage/SignInCookieTests.cs"
Task: "SC-007 cases 10-12 in tests/LabRadio.Tests/LanPage/PageEncodingTests.cs"
Task: "SC-008 cases 1-7 in tests/LabRadio.Tests/LanPage/PageStateTests.cs"
```

## Parallel Example: User Story 4

```text
Task: "SC-009 cases 1-2 in tests/LabRadio.Tests/LanPage/AudioPlaylistTests.cs"
Task: "SC-009 cases 3-7 in tests/LabRadio.Tests/LanPage/AudioRouteTests.cs"
Task: "SC-004 cases 5, 7, 9 in tests/LabRadio.Tests/LanPage/AudioTrustTests.cs"
```

---

## Implementation Strategy

### MVP first (US1)

US1 alone gives the M4 exit check "Mute works" and the MCP lesson in its smallest form: two tools
in front of playout, a hosted service that stays a hosted service.

1. Phases 1 and 2 → settings, bind list, gate holder, probes, readers, segment file, MCP endpoint.
2. US1 → `mute` and `unmute` over MCP on the fake player and clock.
3. **Stop and validate**: SC-003 25 of 26 in `dotnet test`.

### Incremental delivery

1. US2: `status` and `history`.
2. US3: sign-in and the page text.
3. US4: the audio playlist, unless T093 records the cut.
4. Polish: the refactors with the one changed expectation, deploy documents, validation.
5. Exit: redeploy, SC-001, SC-002, the exit record and the process table.

### Delivery cadence

One commit per phase group, each after `scripts/verify.sh` and the phase review: Setup with
Foundational (T036), US1 (T053), US2 (T073), US3 (T092), US4 (T102, unless cut), Polish (T119),
Exit (T127). Never pushed.

---

## Traceability

| Requirement | Tasks |
|---|---|
| FR-001 | T002, T019, T033, T050, T069, T070 |
| FR-002 | T017, T033, T078 |
| FR-003 | T006, T007, T020, T023, T110, T120 |
| FR-004 | T004, T018, T033, T059, T062, T078 |
| FR-005 | T008, T009, T025, T054, T055, T056, T057, T061, T065, T066, T069 |
| FR-006 | T010, T011, T013, T026, T027, T029, T058, T059, T068, T069 |
| FR-007 | T012, T028, T060, T067 |
| FR-008 | T012, T028, T063, T070 |
| FR-009 | T063, T064, T070 |
| FR-010 | T016, T032, T039, T040, T047, T048, T050, T109, T110, T120, T121 |
| FR-011 | T008, T009, T025, T040, T045, T048, T049 |
| FR-012 | T041, T044, T045, T049, T121 |
| FR-013 | T040, T041, T048, T049, T121 |
| FR-014 | T014, T030, T039, T044, T045, T046, T048, T049 |
| FR-015 | T039, T040, T048, T050 |
| FR-016 | T083, T089, T097 |
| FR-017 | T077, T078, T087, T089, T096, T099, T122 |
| FR-018 | T074, T087, T089, T122 |
| FR-019 | T074, T075, T085, T089 |
| FR-020 | T014, T030, T076, T084, T087, T110 |
| FR-021 | T055, T066, T079, T080, T082, T088, T122 |
| FR-022 | T079, T088 |
| FR-023 | T055, T066, T082, T088 |
| FR-024 | T081, T086, T088, T122 |
| FR-025 | T094, T098, T122 |
| FR-026 | T095, T099 |
| FR-027 | T005, T006, T007, T021, T022, T023, T109, T110, T120 |
| FR-028 | T103, T104, T105, T106, T107, T108 |
| FR-029 | T003 |
| FR-030 | T014, T015, T030, T031, T061 |
| FR-031 | T042, T043, T044, T049, T121 |
| Assumptions (board-only real fetches) | T110, T115 |

| Counted case | Task |
|---|---|
| SC-001 (3 mute, 3 unmute mid-entry, one in the episode, records by FR-012) | T121 |
| SC-002 (1 programme; 2 clips, cut) | T122 |
| SC-003 cases 1, 2, 13–17 | T040 |
| SC-003 cases 3–7, 18, 26 | T041 |
| SC-003 cases 8–10 | T042 |
| SC-003 case 11 | T043 |
| SC-003 cases 20–23 | T044 |
| SC-003 cases 12, 19, 25 | T045 |
| SC-003 case 24 | T083 (audio row T097, cut) |
| SC-003 total | 7 + 7 + 3 + 1 + 4 + 3 + 1 = 26 |
| SC-004 cases 1, 2 | T017 |
| SC-004 case 3 | T078 |
| SC-004 cases 4, 6, 8 | T077 |
| SC-004 cases 5, 7, 9 | T096 (cut) |
| SC-004 cases 10–14 | T074 |
| SC-004 cases 15, 16 | T076 |
| SC-004 case 17 | T020 |
| SC-004 case 18 | T018 |
| SC-004 case 19 | T078 |
| SC-004 total | 2 + 1 + 3 + 3 + 5 + 2 + 1 + 1 + 1 = 19 |
| SC-005 cases 1, 2 | T019 |
| SC-005 case 3 | T054 |
| SC-005 cases 4–9 | T056 |
| SC-005 cases 10–13 | T057 |
| SC-005 cases 14–19 | T058 |
| SC-005 cases 20–22 | T060 |
| SC-005 cases 23–25 | T061 |
| SC-005 case 26 | T062 |
| SC-005 total | 2 + 1 + 6 + 4 + 6 + 3 + 3 + 1 = 26 |
| SC-006 cases 1–6, 11 | T063 |
| SC-006 cases 7–10 | T064 |
| SC-006 total | 7 + 4 = 11 |
| SC-007 cases 1–6 | T079 |
| SC-007 cases 7, 8, 9, 13 | T080 |
| SC-007 cases 10–12 | T081 |
| SC-007 total | 6 + 4 + 3 = 13 |
| SC-008 cases 1–7 | T082 (total 7) |
| SC-009 cases 1, 2 | T094 (cut) |
| SC-009 cases 3–7 | T095 (cut) |
| SC-009 total | 2 + 5 = 7 |
| SC-010 cases 1–5 | T005 |
| SC-010 cases 6–8 | T006 |
| SC-010 case 9 | T039 |
| SC-010 total | 5 + 3 + 1 = 9 |
| SC-011 (5 refactors, 1 gate run) | T104 (1, 2), T105 (4), T106 (3), T107 (5), T108 (gate) |
| SC-012 (3 fields) | T124 |
| SC-013 cases 1–4 | T003 (verify only, built before M4) |

---

## Notes

- `cupid:guard` runs before the first edit and `cupid:review` after implement
  (`.specify/extensions.yml`).
- A shared file (`src/LabRadio.Director.Host/DirectorApp.cs`,
  `src/LabRadio.Director.Host/Mcp/StationTools.cs`, `tests/LabRadio.Tests/Support/DirectorTestHost.cs`,
  `THIRD-PARTY-NOTICES.md`) goes into the first phase commit that needs it; tasks on it in one
  phase run one at a time.
- Comments in code and tests describe behaviour; they name no requirement, criterion, task or
  research id (constitution "Comments").
- Nothing from a state root (mute file, segment files, `keys/`, WAV files, logs) is ever staged
  (AGENTS.md 5.8, 8.1).
- Board and workstation checks are not part of `dotnet test` (constitution III); their record
  follows AGENTS.md rules 2.3, 3, 5.3 and 6.
- Stop at any checkpoint to validate a story on its own.
