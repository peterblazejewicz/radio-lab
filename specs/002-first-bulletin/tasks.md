---

description: "Task list for M1 first bulletin"
---

# Tasks: M1 first bulletin

**Input**: Design documents from `specs/002-first-bulletin/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first; AGENTS.md A.5). In each phase the test tasks
come before the implementation tasks they cover; each test is written first and fails before its
code. `dotnet test` needs no board, audio device or model server (FR-043). Test style follows the
constitution "Test style": `public sealed` classes, `Subject_Condition_Expected` names with the
`Async` suffix where a method returns `Task` or `ValueTask`, and `// Arrange`, `// Act`,
`// Assert` comments.

**Rules for every task**: check each MAF, A2A, M.E.AI and .NET API against the pinned package
(AGENTS.md A.3); read the vendored `agent-framework-builder-dotnet` skill before a MAF pattern,
package or API is chosen, and check it against the pinned 1.29.0 packages (A.6); SPDX headers on
every source file, Apache-2.0 (L.4); no file in the speech host or its tests (plan.md "Structure
Decision"); every time value through `TimeProvider` (constitution IV); "Literals and constants":
one constant per contract value, configuration key and policy value (FR-039) in the type that
owns it, literals in contract tests, production constants in test support code, exact integer
expected values; no lab value in a tracked file (AGENTS.md 3, 4, 9); no real feed item in a
fixture (L.6, 10.5); `dotnet format LabRadio.slnx` before staging (A.7).

**Citations**: `data-model.md` `Entity.field` names the data-model.md heading in PascalCase:
`FetchState` ("Fetch state"), `LastGoodBulletin`, `PhraseIndex`, `ReplayRecord`,
`PreparationCounter`; `WriterInput`, `WriterReply`, `SegmentEntry`, `RunningOrderEntry`,
`PrepareProgramme`, `SelectedItems` and `ProgrammeOutcome` as named there.

**Board checks**: a task whose description starts with "Board check (stop)" needs lab hardware.
`/speckit-implement` stops at it until its result is in the M1 exit record. Board checks are not
part of `dotnet test` (constitution III).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an open task)
- **[Story]**: US1 (prepare through the workflow), US2 (air), US3 (feed under the fetch
  etiquette), US4 (schedule and fallbacks), US5 (record and replay), US6 (workstation and board exit checks)

---

## Phase 1: Setup (packages, notices, line endings, configuration)

**Purpose**: the two new packages, their notices, the LF pin of the frozen prompt and every new
configuration key validated at start-up (plan.md "Implementation order" step 1). No commit of its
own: Setup is committed with Foundational (constitution "Delivery cadence").

- [X] T001 Add `Microsoft.Agents.AI.Workflows` 1.29.0 and `Microsoft.Extensions.AI.OpenAI` 11.0.1 to `Directory.Packages.props` and reference both from `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj`; leave the transitive `OpenAI`, `System.ClientModel` and `System.Memory.Data` unpinned; verify each version and that no API M1 uses is `[Experimental]` against the package (research.md R29, AGENTS.md A.3); no `<NoWarn>`
- [X] T002 [P] Add `THIRD-PARTY-NOTICES.md` rows for `OpenAI` 2.15.0, `System.ClientModel` 1.16.0, `System.Memory.Data` 10.0.10 and `Microsoft.Extensions.AI` 11.0.1 (MIT, in the director publish folder), licence checked on nuget.org (research.md R29, AGENTS.md L.7)
- [X] T003 [P] Add `src/LabRadio.Director.Host/Writer/*.txt text eol=lf` to `.gitattributes`, so the frozen prompt copy keeps its LF bytes (research.md R8, FR-010)

### Tests for configuration (write first, must fail) ⚠️

- [X] T004 [P] Programme and clock settings tests in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs` (contracts/configuration.md "programme and clocks"): each key missing or invalid in turn stops start-up with exit 78 and one log line that names the key, never the value (FR-039, SC-017: missing or invalid setting); a Windows zone id is refused; `OnAirEnd` later than `OnAirStart` on the same local day; `OnAirStart` ≤ slot and slot + `MinimumLength` ≤ `OnAirEnd`; `NewsBudget` > `Writer:HealthWait` and > `Writer:ItemBudget`; `RunningOrderBudget` > `Speech:CallBudget`; `SyncPollInterval` < `SyncWait`; key names as literals
- [X] T005 Budget-sum test in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs`: `PreparationLead` ≤ `NewsBudget` + `RunningOrderBudget` stops start-up with exit 78 and names the key (FR-036, SC-017: broken budget-sum invariant)
- [X] T006 [P] Feed settings tests in `tests/LabRadio.Tests/Director/FeedSettingsTests.cs` (contracts/configuration.md "feed and fetch"): each required key missing or out of range stops start-up and names the key; `Url` absolute `https`; `InfoUrl` unset is valid, an invalid `InfoUrl` stops start-up (FR-039)
- [X] T007 [P] Writer settings tests in `tests/LabRadio.Tests/Director/WriterSettingsTests.cs` (contracts/configuration.md "writer"): each key missing or invalid stops start-up and names the key; `Mode` only `live` or `replay` (FR-038); `ApiKey` 16–512 characters without white space, logged as present or missing only (AGENTS.md 7.4); `ModelFile` ends `.gguf` with no path separator; `CallTimeout` < `ItemBudget`; `MaxOutputTokens` 16–512; `HealthPollInterval` ≤ `HealthWait` when that is not 0; `BaseUrl` and `ApiKey` required in `replay` too
- [X] T008 [P] Playout settings tests in `tests/LabRadio.Tests/Director/PlayoutSettingsTests.cs` (contracts/configuration.md "playout"): `Playback:ProbeInterval`, `Playback:IdleGapLimit` and `Playback:Gain:Speech` missing or out of range stop start-up and name the key; a positive `Gain:Speech` stops start-up (FR-030); in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs` the M0 case `Start_LeadInOfZero_IsAcceptedAsync` becomes a refusal: a `Playback:LeadIn` below 0.1 s (0 included) stops start-up and names the key, and 0.1 s is accepted (contracts/configuration.md "M0 keys used by M1")

### Implementation for configuration

- [X] T009 [P] Feed settings in `src/LabRadio.Director.Host/Configuration/FeedSettings.cs` (`InfoUrl` the one optional key, FR-039) so T006 passes
- [X] T010 [P] Writer settings in `src/LabRadio.Director.Host/Configuration/WriterSettings.cs` (`ApiKey` never logged, AGENTS.md 7.4) so T007 passes
- [X] T011 [P] Playout settings in `src/LabRadio.Director.Host/Configuration/PlayoutSettings.cs` (keys under `LabRadio:Playback:`; the M0 `LeadIn`, `Margin` and `Sink` stay in `DirectorSettings`; the `LeadIn` lower bound in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs` rises to 0.1 s, and `tests/LabRadio.Tests/Director/SpeechClientTests.cs` sets a lead-in inside the new range) so T008 passes
- [X] T012 Programme and clock settings in `src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs`: one key constant each, Populate and validator, the cross-checks of contracts/configuration.md (they read the writer key constants of T010 and the M0 speech values) and the budget-sum invariant (research.md R25, R28), so T004 and T005 pass (depends on T010)
- [X] T013 Register the four settings with `ValidateOnStart` and the M0 `StartupExit` (exit 78) in `src/LabRadio.Director.Host/DirectorApp.cs`, and add every M1 key to the valid configuration of `tests/LabRadio.Tests/Support/DirectorTestHost.cs` through the production key constants, so T004, T005, T006, T007 and T008 pass and the M0 director tests stay green (depends on T009, T010, T011, T012)

**Checkpoint**: `dotnet build` 0 warnings; the settings tests pass

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: handoff records, the state root, the as-run log service, log scopes, the start-up
checks, `Playback` → `Playout`, removal of the M0 ident route, and the two new scans (plan.md
"Implementation order" step 1). No user story starts before this phase ends.

**⚠️ CRITICAL**: no user story work can begin until this phase is complete

### Tests for Foundational (write first, must fail) ⚠️

- [X] T014 [P] Record tests in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs`: one test per record (`FeedItem`, `Brief`, `GateResult`, `SegmentResult`, `RunningOrder`, `AsRunEntry`) that round-trips it through `RecordJson` of `LabRadio.Contracts` with snake_case names, snake_case string enums and UTC times with offset `+00:00`; field names and enum texts as literals (FR-042, SC-018: each handoff record round-trips)
- [X] T015 [P] JSON and JSONL tests in `tests/LabRadio.Tests/Storage/JsonLinesTests.cs`: a JSON file and a JSONL record with an unknown field are read (FR-041, SC-018: record with an unknown field); an append writes one object and `\n`, then flushes; a file that does not end with `\n` gets `\n` first; a line that does not parse is skipped and counted, its content not logged (contracts/state-root.md "Write rules")
- [X] T016 [P] Atomic write tests in `tests/LabRadio.Tests/Storage/AtomicFileTests.cs`: a write cut before the rename (a stream that throws) leaves the old file whole (FR-041, SC-018: write cut before the rename); the temporary file is `<name>.tmp` in the same folder; `*.tmp` and `*.part` files are deleted at start-up (contracts/state-root.md)
- [X] T017 [P] As-run log tests in `tests/LabRadio.Tests/Playout/AsRunLogTests.cs` with `FakeTimeProvider`: one `ended` line per entry call, field names as literals; a programme-level record is refused when the programme has entry records, and a second programme-level record is refused (FR-032); a programme-level record makes its `programme_id` terminal; the aired set holds the `ref_ids` of `ended` records with outcome `played` only (FR-006); `scheduled_at` is the programme's `start_at` and `at` the write time; a torn last line is closed with `\n` before the next record (research.md R22)
- [X] T018 [P] Log scope test in `tests/LabRadio.Tests/ServiceDefaults/TelemetryLogScopeTests.cs`: with an in-memory exporter, a log written inside `ILogger.BeginScope` with `programme_id` exports the scope attribute (research.md R27, FR-040)
- [X] T019 [P] Scan test `Repository_ProductionCode_ReadsNoSystemClock` in `tests/LabRadio.Tests/Conventions/SystemClockScanTests.cs`: Theory rows over planted text first (`DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow`: violation; `GetUtcNow()` on a `TimeProvider`: clean), then the scan of `src/` without `obj/` and `bin/` (constitution IV, research.md R30)
- [X] T020 [P] Scan test `Repository_ProductionCode_OnlyPlayoutOpensSink` in `tests/LabRadio.Tests/Conventions/SinkAccessScanTests.cs`: Theory rows over planted text first, then the scan: `IAudioPlayer` and `IProcessRunner` referenced only under `src/LabRadio.Director.Host/Playout/`, in `src/LabRadio.Director.Host/DirectorApp.cs` and in `src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs`; red until T027 and T028 (FR-031, constitution I, research.md R30)
- [X] T021 [P] Clock pump in `tests/LabRadio.Tests/Support/ClockPump.cs`: advances a `FakeTimeProvider` step by step until a condition holds, and fails the test when a bound (a step count or a fake-time limit) is reached first; first used by T022 (research.md R30)
- [X] T022 [P] Start-up check tests in `tests/LabRadio.Tests/Startup/StartupChecksTests.cs` with a new `tests/LabRadio.Tests/Fakes/FakeTimeSyncProbe.cs` and `FakeTimeProvider`: a clock still unsynchronised after `Clock:SyncWait` stops start-up with exit 78 (FR-036, SC-017: unsynchronised clock past its bound); a clock synchronised within the bound passes; the probe is polled every `Clock:SyncPollInterval`; the unchecked probe logs "not checked" with the OS name and start-up continues (plan.md Complexity Tracking); the checks finish before any other director hosted service starts
- [X] T023 [P] Probe tests in `tests/LabRadio.Tests/Startup/TimedatectlTimeSyncProbeTests.cs` with a fake process runner: `timedatectl show --property=NTPSynchronized --value` printing `yes` is synchronised; any other output or a failed run is not; standard output is bounded (research.md R25); and one case in `tests/LabRadio.Tests/Director/ProcessRunnerTests.cs` (the M0 file, moved by T027): standard output beyond the bound is truncated and the process still runs to its exit; the bound lives in `ProcessRunner`, not in the probe

### Implementation for Foundational

- [X] T024 [P] Contract records with XML docs in `src/LabRadio.Contracts/FeedItem.cs`, `src/LabRadio.Contracts/Brief.cs`, `src/LabRadio.Contracts/GateResult.cs`, `src/LabRadio.Contracts/SegmentResult.cs` (with `SegmentEntry`), `src/LabRadio.Contracts/RunningOrder.cs` (with `RunningOrderEntry`), `src/LabRadio.Contracts/AsRunEntry.cs` and the shared options `src/LabRadio.Contracts/RecordJson.cs`; each closed-list value one constant in its owning type (data-model.md `FeedItem.item_id`, `FeedItem.feed_id`, `FeedItem.source_name`, `FeedItem.title`, `FeedItem.lead`, `FeedItem.published_at`, `FeedItem.fetched_at`, `FeedItem.url`, `Brief.item_id`, `Brief.text`, `GateResult.item_id`, `GateResult.verdict`, `GateResult.rule`, `GateResult.token`, `GateResult.overlap_score`, `GateResult.programme_id`, `GateResult.feed_id`, `GateResult.at`, `SegmentResult.kind`, `SegmentResult.status`, `SegmentResult.reason`, `SegmentResult.entries`, `SegmentEntry.kind`, `SegmentEntry.audio_key`, `SegmentEntry.seconds`, `SegmentEntry.display_text`, `SegmentEntry.credit`, `SegmentEntry.ref_ids`, `RunningOrder.programme_id`, `RunningOrder.start_at`, `RunningOrder.hard_out_at`, `RunningOrder.entries`, `RunningOrderEntry.index`, `RunningOrderEntry.unit`, `RunningOrderEntry.kind`, `RunningOrderEntry.audio_key`, `RunningOrderEntry.seconds`, `RunningOrderEntry.gap_after`, `RunningOrderEntry.gain_db`, `RunningOrderEntry.display_text`, `RunningOrderEntry.credit`, `RunningOrderEntry.ref_ids`, `AsRunEntry.programme_id`, `AsRunEntry.entry_index`, `AsRunEntry.event`, `AsRunEntry.kind`, `AsRunEntry.ref_ids`, `AsRunEntry.scheduled_at`, `AsRunEntry.at`, `AsRunEntry.outcome`, `AsRunEntry.reason`) so T014 passes
- [X] T025 [P] State-root storage in `src/LabRadio.Director.Host/Storage/AtomicFile.cs`, `src/LabRadio.Director.Host/Storage/JsonLines.cs`, `src/LabRadio.Director.Host/Storage/StateRootPaths.cs` (the layout of contracts/state-root.md) and `src/LabRadio.Director.Host/Storage/TempFileCleanup.cs` (`*.tmp` with the M0 `*.part` clean-up; it replaces `PartFileCleanup` in `src/LabRadio.Director.Host/DirectorApp.cs`) (research.md R26) so T015 and T016 pass
- [X] T026 [P] Set `OpenTelemetryLoggerOptions.IncludeScopes = true` in `src/LabRadio.ServiceDefaults/Telemetry/TelemetryExtensions.cs` so T018 passes
- [X] T027 Move `src/LabRadio.Director.Host/Playback/IAudioPlayer.cs`, `IProcessRunner.cs` (with `ProcessRunner`), `NoAudioPlayer.cs`, `PwPlayPlayer.cs` and `SilenceWav.cs` to `src/LabRadio.Director.Host/Playout/` with the namespace change; move `tests/LabRadio.Tests/Director/PwPlayPlayerTests.cs`, `tests/LabRadio.Tests/Director/PlayerSelectionTests.cs` and `tests/LabRadio.Tests/Director/ProcessRunnerTests.cs` to `tests/LabRadio.Tests/Playout/`; update the `using LabRadio.Director.Host.Playback` lines in `src/LabRadio.Director.Host/DirectorApp.cs`, `src/LabRadio.Director.Host/Ident/IdentService.cs`, `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs`, `tests/LabRadio.Tests/Support/DirectorTestHost.cs` and the three moved test files `tests/LabRadio.Tests/Playout/PwPlayPlayerTests.cs`, `tests/LabRadio.Tests/Playout/PlayerSelectionTests.cs` and `tests/LabRadio.Tests/Playout/ProcessRunnerTests.cs` to `LabRadio.Director.Host.Playout`; no behaviour change (research.md R1, R21)
- [X] T028 Remove the M0 ident path: delete `src/LabRadio.Director.Host/Ident/IdentService.cs`, the `POST /control/ident` route in `src/LabRadio.Director.Host/DirectorApp.cs` and `tests/LabRadio.Tests/Director/IdentRouteTests.cs` (contracts/control-routes.md "Removed", research.md R24); declare the activity source `labradio.director` once in `DirectorApp.cs` and add the `Microsoft.Agents.AI.Workflows` source to the director's telemetry sources (research.md R27); move the director `service.name` test (literal `labradio.director`) and the host-level test `Start_PartFiles_AreDeletedWhenHostStartsAsync` from `tests/LabRadio.Tests/Director/IdentRouteTests.cs` to `tests/LabRadio.Tests/Director/DirectorStartTests.cs`; in `tests/LabRadio.Tests/Playout/PlayerSelectionTests.cs` (moved by T027) remove the `using LabRadio.Director.Host.Ident` line and the two ident tests (the `PostIdentAsync` call of `Ident_OnOtherOs_ReportsSinkUnavailableAndStartsNoProcessAsync`, and `IdentService_Constructor_TakesAudioPlayerInterface`; `PlayAsync_NoAudioPlayer_GivesFalseStartsNoProcessAndLogsOneLineAsync` keeps the no-player case); remove `PostIdentAsync` from `tests/LabRadio.Tests/Support/DirectorTestHost.cs`; remove the ident check from the board checks of `deploy/README.md`; make `tests/LabRadio.Tests/Telemetry/TracePropagationTests.cs` drive one `speak` call through `SpeechClient` instead of the ident route, so its one-trace-across-hosts check stays (depends on T027)
- [X] T029 As-run log service in `src/LabRadio.Director.Host/Playout/AsRunLog.cs` (singleton, the only writer of `as-run/as-run.jsonl`: lock, one line and `\n`, `Flush(true)`, `RecordProgrammeSkip` with the one-or-the-other refusals) and `src/LabRadio.Director.Host/Playout/AsRunReader.cs` (records of a programme, terminal programmes, aired `item_id`s), both registered as singletons in `src/LabRadio.Director.Host/DirectorApp.cs` (research.md R22; data-model.md `AsRunEntry.entry_index`, `AsRunEntry.outcome`, `AsRunEntry.reason`) so T017 passes (depends on T024, T025, T027)
- [X] T030 Time-sync probes in `src/LabRadio.Director.Host/Startup/ITimeSyncProbe.cs`, `src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs` and `src/LabRadio.Director.Host/Startup/UncheckedTimeSyncProbe.cs`, and one bounded standard-output method on `IProcessRunner` in `src/LabRadio.Director.Host/Playout/IProcessRunner.cs` (the bound in `ProcessRunner`), also implemented by the fake runner `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs` (research.md R25, R30) so T023 passes (depends on T027)
- [X] T031 Start-up checks in `src/LabRadio.Director.Host/Startup/StartupChecks.cs`: a hosted service registered first in `src/LabRadio.Director.Host/DirectorApp.cs`; the clock-sync wait with the probe chosen by `OperatingSystem.IsLinux()` through the M0 seam; a failure throws `StartupCheckException` (exit 78); a new `tests/LabRadio.Tests/Support/DirectorTestServices.cs` registers a `FakeTimeSyncProbe` that reports synchronised by default; `tests/LabRadio.Tests/Support/DirectorTestHost.cs` and the `Build` helper of `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs` call it, so the host-based M0 tests do not stop with exit 78; so T022 passes (depends on T030)
- [X] T032 Delivery gate of Setup and Foundational: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014); T019 and T020 green
- [X] T033 Review gate of Setup and Foundational: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Setup and Foundational diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T032 runs again (constitution "Review gate for a phase")
- [X] T034 Commit of Setup and Foundational: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: Foundation ready: records, storage, as-run log, start-up checks and scans are green; the ident route is gone

---

## Phase 3: User Story 1 - Prepare a restated bulletin through the workflow (Priority: P1) 🎯 MVP part 1

**Goal**: `Select` → news executor → `RunningOrderExecutor` as a MAF `Workflow` of typed executors,
with the writer `ChatClientAgent`, the `RestatementGate` and `speak`, writing one `RunningOrder`
(FR-007 to FR-027, FR-040, FR-044, FR-048; plan.md step 2).

**Independent Test**: on the workstation, with a hand-written item store, a fake model server and
the fake A2A speech server; check the `RunningOrder` file, the `GateResult` rows and the news
`SegmentResult`.

### Tests for User Story 1 (write first, must fail) ⚠️

- [X] T035 [P] [US1] Normaliser tests in `tests/LabRadio.Tests/Gate/TextNormaliserTests.cs`: NFKC; U+2019, U+2018 and U+02BC fold to `'`; the macron fold gives `"tokyo"` for `"Tōkyō"` with ICU and the test fails under invariant globalisation (constitution IV, SC-003: fold test with ICU); possessive `'s` and trailing `'` strip; abbreviation dots; split after a dot between letters; hyphen split with a capital flag per part; month abbreviations folded (research.md R10)
- [X] T036 [P] [US1] Numbers rule tests in `tests/LabRadio.Tests/Gate/NumberRuleTests.cs`: one pass and one drop each for digits, number words, magnitudes, ordinals, clock times, a bare "one" (exempt), a bare "first" (drops when the source has no value 1, passes when it has), and a unit word with a value; expected verdict and rule as literals; 0 exceptions (FR-015, SC-003 numbers)
- [X] T037 [P] [US1] Names rule tests in `tests/LabRadio.Tests/Gate/NameRuleTests.cs`: one pass and one drop each for a sentence-initial token, the stop list, an alias, a possessive, abbreviation dots, a hyphen split, the macron fold, NFKC, the ’ fold, the feed's `source_name` and its domain (both rejected even when in the source set) (FR-015, SC-003 names)
- [X] T038 [P] [US1] Overlap rule tests in `tests/LabRadio.Tests/Gate/OverlapRuleTests.cs`: a shared run of 7 words passes, 8 drops, name tokens inside a run are skipped (FR-016, SC-003 overlap)
- [X] T039 [P] [US1] Gate tests in `tests/LabRadio.Tests/Gate/RestatementGateTests.cs`: blank or white-space text drops with rule `empty` (SC-003 empty); rules run in the order empty, number, name, overlap; the first failure gives the rule and token; the overlap score is always reported, 0 for `empty`; a failing item is dropped, never rewritten (FR-014)
- [X] T040 [P] [US1] Gate data tests in `tests/LabRadio.Tests/Gate/GateDataTests.cs`: an alias table of 21 rows stops start-up (SC-003: alias table over 20 rows); a one-form row stops start-up; `#` comment and SPDX lines are skipped; stop list and alias table load from embedded resources (research.md R11)
- [X] T041 [P] [US1] Gate log tests in `tests/LabRadio.Tests/Gate/GateResultLogTests.cs`: each row appended to `gate/gate-results.jsonl` carries `programme_id`, `feed_id` and `at` (FR-017, SC-019: `GateResult` rows carry `programme_id`); readers dedupe by (`programme_id`, `item_id`), last row wins
- [X] T042 [P] [US1] G3 case tests in `tests/LabRadio.Tests/Gate/G3CaseTests.cs`: each rule case of the G3 spike gate's unit tests written again as a Theory row of `RestatementGate.Check` (brief, source title, expected verdict, rule and token as literals), each text restated in invented wording; no real feed item and no code or text copied from the spike (AGENTS.md 8.10, L.6, 10.5; research.md R10)
- [X] T043 [P] [US1] Prompt tests in `tests/LabRadio.Tests/Writer/WriterPromptTests.cs`: the embedded `writer-v2-title.txt` hashes to the literal `08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c` over its raw bytes; sections parse per contracts/writer-request.md "Prompt" (lines before `[system]` not sent; CRLF → LF after the hash) (FR-010)
- [X] T044 [P] [US1] Prompt-change test in `tests/LabRadio.Tests/Startup/StartupChecksTests.cs`: a prompt changed by one byte stops start-up with exit 78 (FR-010, SC-016: prompt changed by one byte)
- [X] T045 [P] [US1] Writer input test in `tests/LabRadio.Tests/Writer/WriterInputTests.cs`: an item with a lead gives the writer input text `Title: <title>`, the `[user]` section of the frozen T prompt rendered with the title alone and no lead text (literal expected value; FR-008, SC-016: title alone; data-model.md `WriterInput.item_id`, `WriterInput.title`, `WriterInput.user_message`)
- [X] T046 [P] [US1] Fake model server in `tests/LabRadio.Tests/Fakes/FakeModelServer.cs` (research.md R30): OpenAI-compatible `/v1/chat/completions` and `/health` on loopback Kestrel; scripted replies, `reasoning_content`, delays, refusals and HTTP statuses; records request bodies and headers
- [X] T047 [US1] Writer request tests in `tests/LabRadio.Tests/Writer/WriterAgentTests.cs` with T046 and a synthetic title: exactly two messages (system, then user) with the parsed texts, `temperature` 0, `seed` 42, `max_completion_tokens` equal to `Writer:MaxOutputTokens`, no `chat_template_kwargs`, no tools, the bearer key header, all as literals (contracts/writer-request.md "Chat request"); one new session per item (FR-009)
- [X] T048 [US1] Writer retry tests in `tests/LabRadio.Tests/Writer/WriterAgentTests.cs` with `FakeTimeProvider`: a refused connection surfaces as `ClientResultException` with `Status` 0 (pinned first, research.md R5); one retry after `Writer:RetryDelay` on a timeout or a failure with no HTTP response; no retry on an HTTP status; SDK retries 0; every attempt inside `Writer:ItemBudget`; a call ends at `Writer:CallTimeout`: only this case waits in real time, against a `FakeModelServer` reply delayed past the timeout, with a settings object built below the validator floor (for example 200 ms) in this test only; every other writer-timeout case (T190 included) expires the `TimeProvider` item budget against a hanging fake server (FR-013; data-model.md `WriterReply.status`, `WriterReply.text`, `WriterReply.error`, `WriterReply.finish_reason`)
- [X] T049 [US1] Reasoning tests in `tests/LabRadio.Tests/Writer/ReasoningCheckTests.cs`: a fixture reply with `reasoning_content` through the real `Microsoft.Extensions.AI.OpenAI` adapter and T046 gives a writer error (FR-044, SC-011: fixture reply rejected 1 of 1); each thinking marker of contracts/writer-request.md "Reply checks", in any case, gives a writer error (FR-011)
- [X] T050 [US1] Health tests in `tests/LabRadio.Tests/Writer/ModelServerHealthTests.cs` with `FakeTimeProvider`: `GET /health` with the bearer key every `Writer:HealthPollInterval` until 200 or `Writer:HealthWait`; no healthy server gives `writer_unavailable` (FR-012)
- [X] T051 [P] [US1] Date-line tests in `tests/LabRadio.Tests/News/DateLineTests.cs`: "Here is the news from Japan of <weekday>, <month> <ordinal day in words>." from `start_at` in `Programme:TimeZone`, including a local date that differs from the UTC date; attribution "From The Mainichi."; texts as literals (FR-019)
- [X] T052 [P] [US1] Phrase index tests in `tests/LabRadio.Tests/News/PhraseIndexTests.cs`: updated after each continuity `speak` whose WAV is stored; a lookup counts only when `audio/<id>.wav` exists and validates (FR-020; data-model.md `PhraseIndex.id`, `PhraseIndex.seconds`)
- [X] T053 [P] [US1] Item store tests in `tests/LabRadio.Tests/Source/ItemStoreTests.cs`: merge by `item_id`, first copy kept; `LatestItems(feed_id)` and `GetItem(item_id)`; atomic write of `source/mainichi-en/items.json` (FR-001, research.md R13)
- [X] T054 [P] [US1] Fake workflow context in `tests/LabRadio.Tests/Fakes/FakeWorkflowContext.cs` (research.md R3, R30): a hand-written `IWorkflowContext` of Microsoft.Agents.AI.Workflows 1.29.0 for executor unit tests that call `HandleAsync(message, context, cancellationToken)`; state per scope, seeded with a `ProgrammeWindow` in scope `programme`; implements `TraceContext`, `ConcurrentRunsEnabled`, `AddEventAsync`, `SendMessageAsync`, `YieldOutputAsync`, `RequestHaltAsync`, `ReadStateAsync<T>(key, scopeName, cancellationToken)`, `ReadOrInitStateAsync<T>(key, factory, scopeName, cancellationToken)`, `ReadStateKeysAsync`, `QueueStateUpdateAsync<T>(key, value, scopeName, cancellationToken)` and `QueueClearScopeAsync` (the overloads without `scopeName` are default interface members); records sent messages, outputs and events
- [X] T055 [P] [US1] Select tests in `tests/LabRadio.Tests/Workflow/SelectExecutorTests.cs`: newest first by `published_at`, else `fetched_at`, then feed order; at most 8 items; an empty list is sent; an exception sends an empty list (FR-007, research.md R16; data-model.md `SelectedItems.items`)
- [X] T056 [P] [US1] Bulletin invariant helper in `tests/LabRadio.Tests/Support/BulletinInvariant.cs`, called by every test that builds a bulletin: at most 5 `news_item` entries and summed seconds plus gaps under 60, exact integer arithmetic (SC-004)
- [X] T057 [US1] News executor tests in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs` with T046, `FakeSpeechServer` and `FakeTimeProvider`: US1 scenario 1 (8 passing items give at most 5 items, under 60 s summed, SC-004); scenario 2 (a gate drop is not retried and appends its `GateResult`); scenario 3 (a reasoning reply drops the item with no `GateResult`); scenario 4 (stops before the item that reaches 60 s); scenario 5 (date line and attribution rendered with `speak` on the first pass and counted); scenario 6 (a scheduled run that ends ready stores the last good bulletin, its `build_time` the run's end on the `FakeTimeProvider`, FR-023); an item whose lead holds a number or a name absent from its title, with a writer text that uses it, is dropped by the gate (the source texts are the title only, FR-008, FR-014); `speak` one call at a time; a failed item `speak` or download drops the item (FR-018, FR-021)
- [X] T058 [US1] Download retry test in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs`: a failed item download is retried once, with no second `speak` (FR-018, SC-019: download retried once)
- [X] T059 [US1] One-result tests in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs`: exactly one news `SegmentResult` per run on success, on an exception and on an `OperationCanceledException` not from the run token (both reason `executor_failed`), and on news-budget expiry (reason `budget_exhausted` when no item); an `OperationCanceledException` thrown by a writer or `speak` call after the news budget expired ends as budget expiry, not `executor_failed`; reasons as literals (FR-022; data-model.md `SegmentResult.reason`)
- [X] T060 [P] [US1] Last-good-bulletin store test in `tests/LabRadio.Tests/News/LastGoodBulletinStoreTests.cs`: a bulletin written to `news/last-good-bulletin.json` and read back keeps every field; the write is atomic (FR-023; data-model.md `LastGoodBulletin.build_time`, `LastGoodBulletin.programme_id`, `LastGoodBulletin.date_line`, `LastGoodBulletin.source`, `LastGoodBulletin.english_text`, `LastGoodBulletin.ref_ids`, `LastGoodBulletin.entries`)
- [X] T061 [P] [US1] Running-order tests in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: the ident "This is Lab Radio calling, read by Kokoro, a synthetic voice." and the sign-off "This is Lab Radio. That is the end of today's programme." (literals); units in the order ident, date line + attribution + first item, each further item, sign-off; `gap_after` = `Programme:EntryGap`, 0 on the last entry; `gain_db` = `Playback:Gain:Speech`; atomic write to `running-orders/<programme_id>.json`; after a rendered ident and sign-off, the phrase index holds both texts with their `id` and `seconds` (FR-020, FR-025, FR-030; research.md R19)
- [X] T062 [US1] Test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: with the speech host down, the ident and the sign-off come from the phrase index (FR-020, SC-017: ident and sign-off from the phrase index)
- [X] T063 [US1] Test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: an ident neither rendered nor in the phrase index gives no `RunningOrder` and the outcome `skipped`, `ident_unavailable` (FR-025, SC-017: missing ident)
- [X] T064 [US1] Test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: a missing sign-off is left out and the `RunningOrder` is written (FR-025, SC-017: missing sign-off)
- [X] T065 [US1] Test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: an exception gives `skipped`, `running_order_failed` (FR-027, SC-017: exception)
- [X] T066 [US1] Test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: a `Programme:RunningOrderBudget` overrun gives `skipped`, `running_order_failed` (FR-027, SC-017: budget overrun)
- [X] T067 [US1] Test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: omitted news gives no `RunningOrder` and `skipped`, `news_omitted` (FR-026); omitted news with a missing ident gives `news_omitted` (FR-048, SC-019: omitted news with a missing ident)
- [X] T068 [US1] Workflow tests in `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs`: `Select` → news → `RunningOrderExecutor` bound by factories; one `Workflow` object runs twice with new executor instances; later executors read `ProgrammeWindow` from the shared scope `programme`; a run yields exactly one `ProgrammeOutcome` (research.md R2, R3)
- [X] T069 [US1] Runner tests in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: outcome `written` returns the `ProgrammeOutcome` of the `RunningOrder` with its `programme_id` and writes no as-run record; `skipped` records its reason through `AsRunLog` as one programme-level record; two consecutive runs through one `PreparationRunner` both complete (FR-048)
- [X] T070 [US1] Test in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: a run that ends with a workflow error event, or with no output, records `workflow_failed` (FR-048, SC-019: workflow error gives `workflow_failed`)
- [X] T071 [US1] Trace and log test in `tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs`: one `prepare_programme` trace tagged with the run's `programme_id`, and the run's logs carry `programme_id` (FR-040, SC-018: logs and trace carry `programme_id`)
- [X] T072 [US1] Test in `tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs`: the run's trace holds the writer `invoke_agent` and `chat` spans and the `speak` spans as children (FR-040, SC-018: trace holds the writer and `speak` calls)

### Implementation for User Story 1

- [X] T073 [P] [US1] Normaliser in `src/LabRadio.Director.Host/Gate/TextNormaliser.cs` (research.md R10) so T035 passes
- [X] T074 [P] [US1] Gate data: `src/LabRadio.Director.Host/Gate/Data/stop-list.txt` and `src/LabRadio.Director.Host/Gate/Data/alias-table.txt` (the G3 lists, written by hand, SPDX header lines, embedded in `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj`) and the loader `src/LabRadio.Director.Host/Gate/GateData.cs` (policy constant 20 alias rows, at least 2 forms per row) (research.md R11) so T040 passes
- [X] T075 [US1] Numbers rule in `src/LabRadio.Director.Host/Gate/NumberRule.cs` (research.md R10) so T036 passes (depends on T073)
- [X] T076 [US1] Names rule in `src/LabRadio.Director.Host/Gate/NameRule.cs` (research.md R10; the feed host from `Feed:Url`) so T037 passes (depends on T073, T074)
- [X] T077 [US1] Overlap rule in `src/LabRadio.Director.Host/Gate/OverlapRule.cs` (policy constant 8 words) so T038 passes (depends on T073)
- [X] T078 [US1] `src/LabRadio.Director.Host/Gate/RestatementGate.cs` (one `Check`, rule order, data-model.md `GateResult.verdict`, `GateResult.rule`, `GateResult.token`, `GateResult.overlap_score`) and `src/LabRadio.Director.Host/Gate/GateResultLog.cs` (appends to `gate/gate-results.jsonl`; data-model.md `GateResult.programme_id`, `GateResult.feed_id`, `GateResult.at`) so T039 and T041 pass (depends on T075, T076, T077)
- [X] T079 [US1] Side-by-side gate run, untracked under `spikes/` (AGENTS.md 8.10): the G3 spike gate and `RestatementGate` over the G3 items kept in the state root (the 20 Mainichi development items of the G3 writer-measurement record; the 64 synthetic and 20 nippon.com items of the G3 synthetic record, each set with its own source name and feed host), compared per brief on verdict, rule and token; the count of disagreements, each with its cause, goes into the US1 implement report, not a tracked file; each disagreement is fixed in the gate or recorded as a task (depends on T078)
- [X] T080 [US1] Write `src/LabRadio.Director.Host/Writer/writer-v2-title.txt` again byte for byte from the G3 frozen T prompt in the local untracked spike (the one file copied, AGENTS.md 8.10; its two `# SPDX-` comment lines stay byte for byte, inside the hashed bytes, and give its REUSE coverage), confirm its SHA-256 equals the G3 record value and it holds 0 CR bytes, embed it in `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj`, and add `src/LabRadio.Director.Host/Writer/WriterPrompt.cs` (the `Sha256` constant, the section parse) so T043 passes (depends on T074, which edits the same project file)
- [X] T081 [US1] Writer input in `src/LabRadio.Director.Host/Writer/WriterInput.cs`: the `[user]` section of `WriterPrompt` rendered with the item title, `Title: <title>` (form T, no lead); this rendered user message is the writer input text (research.md R9; data-model.md `WriterInput.item_id`, `WriterInput.title`, `WriterInput.user_message`) so T045 passes (depends on T080)
- [X] T082 [P] [US1] Reasoning check in `src/LabRadio.Director.Host/Writer/ReasoningCheck.cs` (non-blank `TextReasoningContent`; the marker list as constants) so the marker half of T049 passes
- [X] T083 [P] [US1] Health wait in `src/LabRadio.Director.Host/Writer/ModelServerHealth.cs` (bearer key, timeout `Writer:CallTimeout`, `TimeProvider` delays) so T050 passes
- [X] T084 [US1] Writer agent in `src/LabRadio.Director.Host/Writer/WriterAgent.cs` (with `WriterReply`): `ChatClient` with `NetworkTimeout` infinite, `ClientRetryPolicy(0)` and an `IHttpClientFactory` client whose `Timeout` is infinite, each attempt ending at `Writer:CallTimeout` on `TimeProvider`, `AsIChatClient()`, `ChatClientAgent` named `labradio.writer` with the `[system]` instructions and `UseOpenTelemetry()`; `RunAsync` with `session: null` and `ChatOptions` (`Temperature` 0, `Seed` 42, `MaxOutputTokens`); the one project retry under `Writer:ItemBudget` (research.md R5, R6, R7; data-model.md `WriterReply.status`, `WriterReply.text`, `WriterReply.error`, `WriterReply.finish_reason`) so T047, T048 and T049 pass (depends on T080, T081, T082)
- [X] T085 [US1] Add the prompt hash, alias table and stop list checks to `src/LabRadio.Director.Host/Startup/StartupChecks.cs` (research.md R25) so T044 and the start-up half of T040 pass (depends on T080, T074)
- [X] T086 [P] [US1] Date line and attribution in `src/LabRadio.Director.Host/News/DateLine.cs` so T051 passes
- [X] T087 [P] [US1] Phrase index in `src/LabRadio.Director.Host/News/PhraseIndex.cs` (`phrases/index.json`, atomic; data-model.md `PhraseIndex.id`, `PhraseIndex.seconds`) so T052 passes
- [X] T088 [P] [US1] Last good bulletin store in `src/LabRadio.Director.Host/News/LastGoodBulletin.cs`: atomic write and read; written only by a scheduled run that ends ready; its `audio_key`s are the kept set (data-model.md `LastGoodBulletin.build_time`, `LastGoodBulletin.programme_id`, `LastGoodBulletin.source`, `LastGoodBulletin.english_text`, `LastGoodBulletin.ref_ids`, `LastGoodBulletin.entries`) so T060 passes
- [X] T089 [P] [US1] Item store and feed definition in `src/LabRadio.Director.Host/Source/ItemStore.cs` and `src/LabRadio.Director.Host/Source/MainichiFeed.cs` (`feed_id` `mainichi-en`, `source_name` `The Mainichi`, own credit `Mainichi`; no interval constant: the 180 min fetch interval is the one policy constant of `FetchEtiquette` (contracts/configuration.md), declared by T156; the feed definition references it from then on and never repeats its value) (research.md R13; data-model.md `FeedItem.item_id`, `FeedItem.feed_id`, `FeedItem.source_name`) so T053 passes
- [X] T090 [P] [US1] Workflow messages in `src/LabRadio.Director.Host/Workflow/PrepareProgramme.cs` (with `ProgrammeWindow`), `src/LabRadio.Director.Host/Workflow/SelectedItems.cs` and `src/LabRadio.Director.Host/Workflow/ProgrammeOutcome.cs` (data-model.md `PrepareProgramme.programme_id`, `PrepareProgramme.start_at`, `PrepareProgramme.hard_out_at`, `PrepareProgramme.speech_ready`, `SelectedItems.items`, `ProgrammeOutcome.programme_id`, `ProgrammeOutcome.status`, `ProgrammeOutcome.reason`)
- [X] T091 [US1] `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs` (`Executor<PrepareProgramme, SelectedItems>`; writes `ProgrammeWindow` to the shared scope `programme`; order and the policy constant 8; catches every exception) so T055 passes (depends on T089, T090)
- [X] T092 [US1] `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs` (`Executor<SelectedItems, SegmentResult>`, research.md R17 steps 1–5 under `Programme:NewsBudget`; the host stamps `Brief.item_id`; the gate's source texts are the item title only (FR-008, FR-014); policy constants 5 items and 60 s; gate rows through `GateResultLog`; a scheduled run that ends ready stores the last good bulletin through `src/LabRadio.Director.Host/News/LastGoodBulletin.cs` (FR-023); `speak` and download through the M0 `SpeechClient` and `AudioDownloader`; continuity texts into the phrase index; a fresh-news failure ends `omitted` with its reason until T202 adds the last good bulletin; data-model.md `Brief.text`, `SegmentResult.status`, `SegmentResult.reason`, `SegmentResult.entries`, `SegmentEntry.kind`, `SegmentEntry.audio_key`, `SegmentEntry.seconds`, `SegmentEntry.credit`, `SegmentEntry.ref_ids`) so T057, T058 and T059 pass (depends on T078, T084, T083, T086, T087, T088, T090)
- [X] T093 [US1] `src/LabRadio.Director.Host/Workflow/RunningOrderStore.cs` and `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` (`Executor<SegmentResult, ProgrammeOutcome>`, research.md R20 under `Programme:RunningOrderBudget`; the phrase index updated after each stored ident and sign-off WAV, research.md R19; data-model.md `RunningOrderEntry.index`, `RunningOrderEntry.unit`, `RunningOrderEntry.kind`, `RunningOrderEntry.gap_after`, `RunningOrderEntry.gain_db`, `RunningOrderEntry.display_text`, `RunningOrderEntry.credit`, `RunningOrderEntry.ref_ids`) so T061, T062, T063, T064, T065, T066 and T067 pass (depends on T087, T090)
- [X] T094 [US1] Workflow builder in `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs` (factory bindings, `WithOutputFrom(runningOrder)`, `WithName("labradio.programme")`, `WithOpenTelemetry()`, research.md R2) so T068 passes (depends on T091, T092, T093)
- [X] T095 [US1] Run part of `src/LabRadio.Director.Host/Programme/PreparationRunner.cs`: the `prepare_programme` activity on the `labradio.director` source tagged `programme_id`, `ILogger.BeginScope`, `InProcessExecution.RunStreamingAsync(workflow, start, sessionId: programme_id)` with `await using` on the `StreamingRun`, so the workflow is released for the next run, the outcome mapping and `workflow_failed` (research.md R4, R27); register the writer client, gate, stores, workflow and runner in `src/LabRadio.Director.Host/DirectorApp.cs` so T069, T070, T071 and T072 pass (depends on T094)
- [X] T096 [US1] Delivery gate of US1: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T097 [US1] Review gate of US1: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US1 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T096 runs again (constitution "Review gate for a phase")
- [X] T098 [US1] Commit of US1: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: a workflow run on the workstation writes a `RunningOrder` from a hand-written item
store

---

## Phase 4: User Story 2 - Air the programme on the room speaker (Priority: P2) 🎯 MVP part 2

**Goal**: playout plays each unit whole or skips it, never past the hard out, with the configured
gain, and writes one `ended` as-run record per entry (FR-028 to FR-032, FR-045; plan.md step 3;
K5).

**Independent Test**: on the workstation, give playout a hand-written `RunningOrder`, a scripted
player and `FakeTimeProvider`; check the as-run log (K5 cases).

### Tests for User Story 2 (write first, must fail) ⚠️

- [X] T099 [P] [US2] Scripted player in `tests/LabRadio.Tests/Fakes/ScriptedAudioPlayer.cs`: implements `PlayAsync(path, seconds, volume, leadIn)`; per-play results (played, failed, hang until the limit `leadIn` + `seconds` + `Playback:Margin`); records path, seconds, volume and lead-in; advances `FakeTimeProvider` by the lead-in plus the played seconds (research.md R21 step 8, R30)
- [X] T100 [P] [US2] Fit tests in `tests/LabRadio.Tests/Playout/UnitFitTests.cs`: a unit fits when now + Σ(lead-in when due + `seconds` + `Playback:Margin` + `gap_after`) ≤ `hard_out_at`; equal fits, one tick over does not; a later entry's lead-in is counted when the previous entry's `gap_after` is at least `Playback:IdleGapLimit` (equal included) and not when it is below; with a limit of 0 every entry's lead-in is counted; exact integer expected values (FR-029)
- [X] T101 [US2] K5 case "on time" in `tests/LabRadio.Tests/Playout/HardOutTests.cs`: 0 entries end after `hard_out_at`; one as-run record per entry or one programme-level record, never both (SC-002 case 1)
- [X] T102 [US2] K5 case "5 minutes late" in `tests/LabRadio.Tests/Playout/HardOutTests.cs`, same assertions (SC-002 case 2)
- [X] T103 [US2] K5 case "30 minutes late" in `tests/LabRadio.Tests/Playout/HardOutTests.cs`, same assertions (SC-002 case 3)
- [X] T104 [US2] K5 case in `tests/LabRadio.Tests/Playout/HardOutTests.cs`: the ident played and every content unit skipped gives one record per entry with the sign-off `skipped` too; the ident and the sign-off never air alone (US2 scenario 4, SC-002 case 4)
- [X] T105 [US2] Playout tests in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs` with T099: US2 scenario 1 (lead-in, then each unit whole with volume 10^(gain_db/20), one `ended` `played` record per entry); scenario 2 (a unit that cannot end by `hard_out_at` gives each entry `skipped`, `hard_out`); scenario 3 (a skipped first news unit skips every later news unit); the lead-in before the first entry and after an idle gap of at least `Playback:IdleGapLimit` (equal included), planned gaps included; a limit of 0 gives a lead-in before every entry; `gap_after` waited and counted (FR-029, FR-030; data-model.md `RunningOrderEntry.seconds`, `RunningOrderEntry.gap_after`, `RunningOrderEntry.gain_db`)
- [X] T106 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: when no content unit fits before the ident, one programme-level record `hard_out` is written and nothing plays (US2 scenario 4, FR-029)
- [X] T107 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: a failed readiness probe (the lead-in alone, limit lead-in + `Playback:Margin`) is retried every `Playback:ProbeInterval` until no content unit fits, then one programme-level record `sink_unavailable`; after a failed entry, playout keeps probing before each remaining unit while some remaining unit fits; when none fits, the remaining entries are `skipped`, `sink_unavailable`; a passed probe writes no as-run record and the first entry still gets its lead-in (US2 scenario 5, FR-028, FR-029)
- [X] T108 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: the sign-off plays only after a content unit played and when it fits, else it is `skipped` with the reason of the content skip (`hard_out`, `sink_unavailable` or `unit_incomplete`) (FR-029)
- [X] T109 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: a play not ended by its limit, `leadIn` (the lead-in passed with it, zero when not due) + `seconds` + `Playback:Margin` in one `PlayAsync` call, is ended and recorded `failed`, `player_failed`; the rest of its unit is `skipped`, `unit_incomplete` (FR-029, spec edge case "sink disappears")
- [X] T110 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: air starts only when the running-order file exists and the probe passed, at the later of `start_at` and ready; no probe runs before `start_at` (FR-028, SC-019: air starts only when the file exists and the probe passed)
- [X] T111 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: a programme-level record wins over a `RunningOrder` of the same `programme_id` (FR-028, SC-019: programme-level record wins)
- [X] T112 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: a `RunningOrder` found after its `hard_out_at` with no as-run record gets one programme-level record `hard_out`; one with records gets a `skipped` record per unrecorded entry (reasons of FR-028) and no programme-level record (FR-028, SC-019: `RunningOrder` found after its `hard_out_at`)
- [X] T113 [US2] Test in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`: a failed ident entry gives every remaining entry `skipped`, `ident_unavailable` (FR-029, SC-019: failed ident entry)
- [X] T114 [US2] Restart case in `tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs`: after a restart following k ended entries, 0 of those k entries play again (FR-031, SC-010 case 1, US2 scenario 6)
- [X] T115 [US2] Restart case in `tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs`: a failed entry gives `unit_incomplete` for the rest of its unit (SC-010 case 2)
- [X] T116 [US2] Restart case in `tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs`: a restart inside a unit gives `unit_incomplete` for the rest of the unit; a unit with no record plays from its start under the fit check (SC-010 case 3, spec edge case "crash in the middle of an entry")
- [X] T117 [US2] Restart case in `tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs`: a broken first news unit skips every later news unit (SC-010 case 4)
- [X] T118 [US2] Shutdown test in `tests/LabRadio.Tests/Playout/PlayoutShutdownTests.cs`: SIGTERM during air ends the `pw-play` child and records its entry `failed`, `shutdown`, with a non-cancellable write (FR-045, SC-019: SIGTERM during air)
- [X] T119 [P] [US2] Player tests in `tests/LabRadio.Tests/Playout/PwPlayPlayerTests.cs` (moved by T027 from `tests/LabRadio.Tests/Director/PwPlayPlayerTests.cs`; these cases replace `PlayAsync_ChildEnvironment_HoldsOnlyRuntimeDirectoryVariablesThatAreSetAsync`, `PlayAsync_LeadIn_PlaysFirstThenIdentOnNamedSinkAsync`, `PlayAsync_LeadInOfZero_PlaysIdentOnlyAsync` and `PlayAsync_PlayerThatDoesNotExit_IsKilledAtPlaybackLimitWithConfiguredMarginAsync`) with a fake process runner: `PlayAsync(path, seconds, volume, leadIn)` with a non-zero `leadIn` starts `pw-play` on the `SilenceWav` file of that length, then on the entry, in one call; a zero `leadIn` starts the entry only; one limit of `leadIn` + `seconds` + `Playback:Margin` covers both starts (no second margin); `--volume` with the linear value; the child environment keeps only `XDG_RUNTIME_DIR` and, when set, `PIPEWIRE_RUNTIME_DIR` (FR-031)
- [X] T120 [US2] Hand-off test in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: a `written` outcome of `PreparationRunner` puts its `programme_id` on the playout channel, and playout airs that programme (FR-028, FR-048)

### Implementation for User Story 2

- [X] T121 [P] [US2] Fit check in `src/LabRadio.Director.Host/Playout/UnitFit.cs` so T100 passes
- [X] T122 [P] [US2] Player changes in `src/LabRadio.Director.Host/Playout/IAudioPlayer.cs`, `src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs` and `src/LabRadio.Director.Host/Playout/NoAudioPlayer.cs`: `PlayAsync(path, seconds, volume, leadIn)`, where `leadIn` is the lead-in played immediately before the entry (zero when not due; playout decides it); the player plays the `SilenceWav` file of that length and then the entry with `pw-play --volume`, under the one M0 combined limit `leadIn` + `seconds` + `Playback:Margin`; the lead-in length leaves the constructor (the `new PwPlayPlayer(…, leadIn: …)` construction in `src/LabRadio.Director.Host/DirectorApp.cs`); in `tests/LabRadio.Tests/Playout/PlayerSelectionTests.cs` (moved by T027) update the `PlayAsync(path, seconds, …)` calls and rewrite the lead-in-length test so the `leadIn` argument sets the silence length; in `tests/LabRadio.Tests/Playout/PwPlayPlayerTests.cs` (moved by T027) migrate the `Create` helper and every case that T119 does not replace to the new constructor and `PlayAsync(path, seconds, volume, leadIn)`: `PlayAsync_BothStarts_TargetSinkAndDoNotReconnectAsync`, `PlayAsync_AbsentSinkExitsNonZero_GivesFalseWithNoSecondStartAsync`, `PlayAsync_LeadInFile_HasConfiguredLengthAsync` (its rows pass the length as `leadIn`), `PlayAsync_NonZeroExitOfIdent_GivesFalseAsync`, `PlayAsync_NonZeroExitOfLeadIn_GivesFalseAndDoesNotStartIdentAsync`, `PlayAsync_PlayerThatCannotStart_GivesFalseAsync`, `PlayAsync_LeadInThatDoesNotExit_IsKilledAndIdentDoesNotStartAsync` (research.md R21 step 8) so T119 passes
- [X] T123 [US2] Playout service in `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: a `BackgroundService` with an in-process channel of `programme_id`s and a start-up scan of non-terminal running-order files; research.md R21 steps 1–8; the `air_programme` activity tagged `programme_id`; SIGTERM handling; every record through `AsRunLog` (data-model.md `RunningOrderEntry.unit`, `RunningOrderEntry.kind`, `RunningOrderEntry.audio_key`, `AsRunEntry.kind`, `AsRunEntry.ref_ids`, `AsRunEntry.scheduled_at`) so T101, T102, T103, T104, T105, T106, T107, T108, T109, T110, T111, T112, T113, T114, T115, T116, T117 and T118 pass (depends on T121, T122)
- [X] T124 [US2] Register `PlayoutService` and the channel in `src/LabRadio.Director.Host/DirectorApp.cs` (`AsRunLog` and `AsRunReader` are registered by T029); `src/LabRadio.Director.Host/Programme/PreparationRunner.cs`, the only producer, writes the `programme_id` of each `written` outcome to the channel, so T120 passes (depends on T123, T095)
- [X] T125 [US2] Delivery gate of US2: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T126 [US2] Review gate of US2: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US2 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T125 runs again (constitution "Review gate for a phase")
- [X] T127 [US2] Commit of US2: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: K5 passes 4 of 4 in `dotnet test`; a written `RunningOrder` airs through playout

---

## Phase 5: User Story 3 - Read the feed under the fetch etiquette (Priority: P3) 🎯 MVP part 3

**Goal**: the source hosted service fetches the Mainichi English feed under the fetch etiquette
and stores its items; `Select` keeps only own, fresh, not-yet-aired items (FR-001 to FR-007,
FR-046; plan.md step 4).

**Independent Test**: on the workstation, against the fake feed server with the hand-written RSS
1.0 feed served as `text/html`, a fake robots.txt and `FakeTimeProvider`.

### Tests for User Story 3 (write first, must fail) ⚠️

- [X] T128 [P] [US3] Hand-written RSS 1.0 (RDF) feed `tests/LabRadio.Tests/Fixtures/feeds/feed.rdf` and `tests/LabRadio.Tests/Fixtures/feeds/README.md` (invented items, no real feed item, AGENTS.md L.6, 10.5): items with a wire dateline, a wire title credit, the own bracketed credit, another bracketed credit, no `dc:date`, links that differ only in host case or fragment, an empty lead, no title; a `syn` period; copied to output by `tests/LabRadio.Tests/LabRadio.Tests.csproj`
- [X] T129 [P] [US3] Fake feed server in `tests/LabRadio.Tests/Fakes/FakeFeedServer.cs` (research.md R30): loopback Kestrel over HTTPS with a self-signed certificate created in the test (`CertificateRequest.CreateSelfSigned`, no file), and a helper that pins the named feed client of T156 to that certificate's thumbprint: it sets only `SslOptions.RemoteCertificateValidationCallback` of the primary handler (`ConfigurePrimaryHttpMessageHandler`, handler-and-services overload); serves the fixture as `text/html` and a `robots.txt`; scripted statuses, `Retry-After`, validators, redirects, gzip, oversize bodies; records requests and headers
- [X] T130 [US3] Reader tests in `tests/LabRadio.Tests/Source/FeedReaderTests.cs` with T128: RDF items parsed whatever the content type; white space collapsed; an item without title or id skipped; an unparsable `dc:date` gives null; `feed_id`, `source_name` and `fetched_at` stamped; DTD processing prohibited (FR-001; data-model.md `FeedItem.title`, `FeedItem.lead`, `FeedItem.published_at`, `FeedItem.fetched_at`, `FeedItem.url`)
- [X] T131 [P] [US3] Item id tests in `tests/LabRadio.Tests/Source/ItemIdsTests.cs`: two links that differ only in host case or fragment give one `item_id`; `rdf:about` wins over `link` (FR-001, SC-019: one `item_id`; data-model.md `FeedItem.item_id`)
- [X] T132 [P] [US3] robots.txt tests in `tests/LabRadio.Tests/Source/RobotsTxtTests.cs`: the `LabRadio` group wins over `*` (case-insensitive); longest match wins, `allow` on a tie; `*` and `$` patterns; comments, unknown lines and empty patterns ignored (research.md R15)
- [X] T133 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs` with T129, `FakeTimeProvider` and an injected `Random`: User-Agent `LabRadio/<major.minor.patch> (+<info-url>)` with the info URL, and without the comment when it is unset; the product part matches the pattern `LabRadio/\d+\.\d+\.\d+` (no `+<commit>` suffix), and a case with a fixed version gives the exact literal (FR-002, SC-006 case 1, US3 scenario 1)
- [X] T134 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: `Accept-Encoding: gzip` sent and a gzip body read (SC-006 case 2)
- [X] T135 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: jitter, then the clamp to the feed's `ttl` and `syn` period: the next fetch is 180 min × uniform(0.9, 1.1) after the last attempt; an injected `Random` that gives the factor 0.9 gives 162 min when the body has neither `ttl` nor `syn` period (exact value); the jitter comes before the clamp (SC-006 case 3)
- [X] T136 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: the interval is never under the feed's `ttl` or its `syn` period, jitter first, then the clamp: a `syn` period of 180 min with the factor 0.9 gives 180 min, not 162 min; a `ttl` of 240 min, above the jittered 162 min, gives 240 min; exact values (SC-006 case 4)
- [X] T137 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: stored validators sent as `If-None-Match` and `If-Modified-Since`; a 304 leaves the store unchanged (SC-006 case 5, US3 scenario 2)
- [X] T138 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: `Retry-After` in seconds and as an HTTP date is waited, capped at 24 h; the 30 min floor: a `Retry-After` of 600 s gives a next fetch 30 min after the attempt; with a feed `ttl` of 60 min a `Retry-After` of 600 s gives 60 min: the next fetch waits the largest of `Retry-After`, 30 min, `ttl` and the `syn` period (research.md R14, Decided 2026-12-15) (SC-006 case 6, US3 scenario 3)
- [X] T139 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: an error without `Retry-After` doubles the interval up to 24 h; a success resets it (SC-006 case 7, US3 scenario 3)
- [X] T140 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: a 403 stops the source, logs the reason once, and no request is sent after a restart (SC-006 case 8, US3 scenario 4)
- [X] T141 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: a 451 stops the source the same way (SC-006 case 9)
- [X] T142 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: after 20 requests to the host in the UTC day no request is sent; robots.txt and redirect hops count (SC-006 case 10, US3 scenario 5; data-model.md `FetchState.request_day`, `FetchState.request_count`)
- [X] T143 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: robots.txt disallowing the feed path for `*` or for `LabRadio` gives no feed request; robots.txt is read again after 24 h; 4xx allows, 5xx or a transport error disallows until the next read (SC-006 case 11, US3 scenario 6)
- [X] T144 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: one request at a time per host (SC-006 case 12)
- [X] T145 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: stop reason, backoff end, daily count, robots cache and validators survive a restart through `source/hosts/<feed-host>.json`; a `feed_floor` of 240 min (from a fixture `ttl`) survives a restart, and the next fetch after a 304 is 240 min after the attempt (exact value) (FR-003, SC-006 case 13)
- [X] T146 [US3] Etiquette case in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: only the feed URL and robots.txt are requested; a redirect to another host or to a non-`https` URL is refused (SC-006 case 14)
- [X] T147 [US3] Limit test in `tests/LabRadio.Tests/Source/FetchLimitsTests.cs`: a redirect chain over `Feed:RedirectLimit` is refused (FR-004, SC-016: redirect chain over the limit)
- [X] T148 [US3] Limit test in `tests/LabRadio.Tests/Source/FetchLimitsTests.cs`: a feed body over `Feed:MaxBodyBytes` decompressed bytes is rejected (FR-004, SC-016: body over the size cap)
- [X] T149 [P] [US3] User-Agent test in `tests/LabRadio.Tests/Source/UserAgentTests.cs`: an unset `Feed:InfoUrl` gives `LabRadio/<major.minor.patch>` with no comment (FR-039, SC-017: unset info URL)
- [X] T150 [US3] Source service test in `tests/LabRadio.Tests/Source/FeedSourceServiceTests.cs`: an empty store at start-up gives one fetch as soon as the etiquette allows, and the items are stored (FR-046, SC-019: empty store gives one fetch); a store whose newest item was fetched more than the 180 min feed interval ago also gives one fetch at start-up (FR-046); a `DirectorTestHost` started with its defaults sends 0 requests to the fake feed server
- [X] T151 [P] [US3] Select filter tests in `tests/LabRadio.Tests/Workflow/SelectFilterTests.cs`: a wire dateline or title credit from the wire list (whole word) dropped; a bracketed credit that is not `Mainichi` dropped; repeats dropped; items over `Feed:MaxItemAge` (from `published_at`, else `fetched_at`) dropped; items with an `ended` `played` record dropped; at most 8 in order, also when empty; a stopped source gives an empty list (US3 scenario 7; FR-005, FR-006, FR-007)

### Implementation for User Story 3

- [X] T152 [P] [US3] Wire list `src/LabRadio.Director.Host/Source/Data/wire-credits.txt` (the G3 list, SPDX header lines, embedded), loaded with the gate data loader in `src/LabRadio.Director.Host/Gate/GateData.cs` (research.md R11)
- [X] T153 [P] [US3] Feed reader in `src/LabRadio.Director.Host/Source/FeedReader.cs` and `src/LabRadio.Director.Host/Source/ItemIds.cs` (research.md R13; data-model.md `FeedItem.item_id`, `FeedItem.title`, `FeedItem.lead`, `FeedItem.published_at`, `FeedItem.fetched_at`, `FeedItem.url`) so T130 and T131 pass
- [X] T154 [P] [US3] robots.txt parser in `src/LabRadio.Director.Host/Source/RobotsTxt.cs` (research.md R15) so T132 passes
- [X] T155 [P] [US3] Fetch state in `src/LabRadio.Director.Host/Source/FetchStateStore.cs` (`source/hosts/<feed-host>.json`, atomic; data-model.md `FetchState.host`, `FetchState.stop_reason`, `FetchState.next_fetch_at`, `FetchState.current_interval`, `FetchState.request_day`, `FetchState.request_count`, `FetchState.robots`, `FetchState.validators`, `FetchState.feed_floor`)
- [X] T156 [US3] Etiquette provider in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` (research.md R14: policy constants 180 min (the one declaration of the fetch interval, contracts/configuration.md), 30 min (a floor of every next-fetch wait, `Retry-After` included; the wait is max(wait, 30 min, `ttl`, `syn` period)), ±10 % (jitter, then the clamp to the floor, `ttl` and `syn` period), 24 h `Retry-After` cap, 24 h backoff cap, 20 requests a UTC day, 24 h robots cache, product token `LabRadio`; `SocketsHttpHandler` with gzip and no auto redirect, the primary handler of a named `IHttpClientFactory` client registered in `src/LabRadio.Director.Host/DirectorApp.cs`; `HttpClient.Timeout` infinite, each request (headers and body) ending at `Feed:RequestTimeout` on `TimeProvider`; the robots.txt URL from the feed URL's scheme and authority (host and port); redirects by hand; counting stream) so T133 to T146, T147, T148 and T149 pass (depends on T154, T155)
- [X] T157 [US3] Source hosted service in `src/LabRadio.Director.Host/Source/FeedSourceService.cs` (cold-boot fetch, items into `ItemStore`), registered after `StartupChecks` in `src/LabRadio.Director.Host/DirectorApp.cs` (its HTTP client is the named feed client of T156); the wire list load added to `src/LabRadio.Director.Host/Startup/StartupChecks.cs`; `tests/LabRadio.Tests/Support/DirectorTestHost.cs` uses a `FakeTimeProvider` by default (the M0 host tests that need the system clock pass it) and `tests/LabRadio.Tests/Support/DirectorTestServices.cs` leaves the feed source hosted service out unless a test opts in, so no host test fetches by accident (`DirectorSettingsTests` included); so T150 passes (depends on T153, T156, T152)
- [X] T158 [US3] Filters in `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs`: wire copy, repeats, `Feed:MaxItemAge`, the aired set from `AsRunReader`, and the stop check: `FetchState.stop_reason` read through `FetchStateStore`, an empty list when set (research.md R16; data-model.md `FetchState.stop_reason`) so T151 passes (depends on T152, T155)
- [X] T159 [US3] Delivery gate of US3: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T160 [US3] Review gate of US3: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US3 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T159 runs again (constitution "Review gate for a phase")
- [X] T161 [US3] Commit of US3: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: 14 of 14 etiquette cases pass; `Select` reads fetched items

---

## Phase 6: User Story 4 - Daily schedule, fallbacks and skipped programmes (Priority: P4) 🎯 MVP part 4

**Goal**: the host prepares the programme once a day, takes the last good bulletin when fresh news
fails, and records a skip with a reason when nothing can air; the development trigger replaces
the M0 ident route (FR-024, FR-033 to FR-037, FR-045, FR-047; plan.md step 5).

**Independent Test**: on the workstation with `FakeTimeProvider`, fake writer and speech servers
that fail on demand, and a stored last good bulletin of a chosen age.

### Tests for User Story 4 (write first, must fail) ⚠️

- [X] T162 [P] [US4] Clock tests in `tests/LabRadio.Tests/Programme/ProgrammeClockTests.cs`: local slot, `OnAirStart` and `OnAirEnd` to UTC in `Programme:TimeZone`; `programme_id` is the UTC date of `start_at`; a development id is `<day's id>.<n>` (FR-034; data-model.md `RunningOrder.programme_id`)
- [X] T163 [US4] Test in `tests/LabRadio.Tests/Programme/ProgrammeClockTests.cs`: a run that starts before UTC midnight keeps the `programme_id` of its `start_at` (FR-034, SC-019: run before UTC midnight)
- [X] T164 [US4] Clock case in `tests/LabRadio.Tests/Programme/ProgrammeClockTests.cs`: a slot in a daylight-saving gap moves forward by the gap (FR-034, SC-008 case 5)
- [X] T165 [US4] Clock case in `tests/LabRadio.Tests/Programme/ProgrammeClockTests.cs`: a slot in an overlap takes its first occurrence (FR-034, SC-008 case 6)
- [X] T166 [P] [US4] Scheduler test in `tests/LabRadio.Tests/Programme/PreparationSchedulerTests.cs`: at slot time minus `PreparationLead` one run starts for the day's `programme_id` with its `start_at` and `hard_out_at` (US4 scenario 1, FR-033)
- [X] T167 [US4] Clock case in `tests/LabRadio.Tests/Programme/PreparationSchedulerTests.cs`: now + `PreparationLead` > `hard_out_at` − `MinimumLength` gives no run and one skip `missed_slot`, also for a host that starts after `hard_out_at` (US4 scenario 5, SC-008 case 1)
- [X] T168 [US4] Clock case in `tests/LabRadio.Tests/Programme/PreparationSchedulerTests.cs`: with a programme-level record the host starts no run, re-runs nothing and writes no second skip (US4 scenario 6, SC-008 case 4)
- [X] T169 [US4] Test in `tests/LabRadio.Tests/Programme/PreparationSchedulerTests.cs`: a scheduled preparation due during a development run waits until it ends, then starts under the `missed_slot` check (FR-037, SC-019: scheduled preparation waits)
- [X] T170 [US4] Clock case in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: a run past its backstop (now + `PreparationLead`, set on every start) is cancelled, writes no `RunningOrder` and records `preparation_timeout` (US4 scenario 4, FR-033, SC-008 case 2)
- [X] T171 [US4] Test in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: SIGTERM during preparation cancels the run, which writes no `RunningOrder` and no record (FR-045, SC-019: SIGTERM during preparation)
- [X] T172 [US4] Test in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: SIGTERM during the preparation of a triggered run cancels it through `ApplicationStopping`; the host stop returns only after the run's task ended; no `RunningOrder` and no record (FR-045)
- [X] T173 [P] [US4] Clock case in `tests/LabRadio.Tests/Programme/PreparationCounterTests.cs`: a restart during preparation starts the run again at most once per `programme_id`, never when a `RunningOrder` or a programme-level record exists; the counter is written before the run (FR-035, SC-008 case 3; data-model.md `PreparationCounter.programme_id`, `PreparationCounter.starts`)
- [X] T174 [US4] Test in `tests/LabRadio.Tests/Programme/PreparationCounterTests.cs`: a start that reads `starts` 2 with no `RunningOrder` and no programme-level record records `preparation_failed` (FR-035, SC-019: used-up restart run)
- [X] T175 [P] [US4] Last-good-bulletin case in `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`: a bulletin 47 h old (from its build) airs as fallback with its own date line (FR-024, SC-007 case 1)
- [X] T176 [US4] Last-good-bulletin case in `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`: a bulletin 49 h old gives omitted; a missing WAV also gives omitted (FR-024, SC-007 case 2)
- [X] T177 [US4] Last-good-bulletin case in `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`: a fallback run leaves the stored bulletin unchanged, and an omitted run does too (FR-024, SC-007 case 3)
- [X] T178 [P] [US4] Agent-card route on the fake speech server in `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs`: `GET /speech/.well-known/agent-card.json` behind the control token (the path of research.md R19), 200 with a card, and a switch that makes it fail so readiness reports not ready (research.md R30)
- [X] T179 [P] [US4] Readiness test in `tests/LabRadio.Tests/Programme/SpeechReadinessTests.cs`: the agent card route with the control token gives ready on 200; a speech host not ready at preparation gives the speech-down fallbacks (news fallback or omitted with `speech_unavailable`, ident and sign-off from the phrase index) (FR-047, SC-019: speech host not ready)
- [X] T180 [P] [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: `POST /control/prepare` gives 202 with `{"outcome":"started","programme_id":"<day>.1"}`, `start_at` = now and the day's `hard_out_at` (literals; FR-037, SC-018: development `programme_id`)
- [X] T181 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: the day's scheduled programme still airs after a triggered run (FR-037, SC-018: day's programme still airs)
- [X] T182 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: the triggered run's `played` items are marked as aired for `Select` (FR-037, SC-018: `played` items marked as aired)
- [X] T183 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: a second trigger while a programme is being prepared, waits to air or airs gives 409 `{"outcome":"busy"}` (FR-037, SC-018: second trigger refused as busy)
- [X] T184 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: a host that starts with a non-terminal running order, adopted by the playout start-up scan, holds the programme gate: a trigger gives 409 `{"outcome":"busy"}` until playout ends that programme (FR-037, research.md R24)
- [X] T185 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: a trigger outside the on-air hours gives 409 `{"outcome":"off_air"}` (FR-037, SC-019: trigger outside the on-air hours)
- [X] T186 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: a development run that ends ready writes no last good bulletin (FR-037, SC-019: development run writes no last good bulletin)
- [X] T187 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: a non-loopback remote address (set through the remote-address override of `DirectorTestHost`, T207) and a missing one each give 403; a missing or wrong token gives 401; any other failure gives 500 with no body detail (contracts/control-routes.md)
- [X] T188 [US4] Trigger test in `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`: a trigger inside the on-air hours when now + `PreparationLead` > `hard_out_at` − `Programme:MinimumLength` gives 202 `started`, starts no run, writes no `RunningOrder` and no preparation counter, and records one programme-level skip `missed_slot` under the development id (contracts/control-routes.md "Rules", FR-037)
- [X] T189 [P] [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: model server unhealthy ends with exactly one news `SegmentResult` and either a `RunningOrder` or one programme-level skip record, 3 of 3 runs, 0 workflow error events (US4 scenario 2, SC-005 case 1)
- [X] T190 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: writer timeout (the `TimeProvider` item budget expires against a hanging `FakeModelServer`; no real-time wait, T048), same assertions (SC-005 case 2)
- [X] T191 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: reasoning reply on every item, same assertions (SC-005 case 3)
- [X] T192 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: speech host down, same assertions (SC-005 case 4)
- [X] T193 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: date-line `speak` failure, same assertions, and the news `SegmentResult.reason` is `continuity_failed` (literal) (SC-005 case 5)
- [X] T194 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: all items dropped at the gate, same assertions, and the news `SegmentResult.reason` is `all_items_dropped` (literal) (SC-005 case 6)
- [X] T195 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: empty item list, same assertions, and the news `SegmentResult.reason` is `no_items` (literal) (SC-005 case 7)
- [X] T196 [US4] Failure case in `tests/LabRadio.Tests/Programme/FailureCaseTests.cs`: feed stopped (403 state), same assertions; with omitted news the programme is skipped `news_omitted` and nothing airs (US4 scenario 3, SC-005 case 8)

### Implementation for User Story 4

- [X] T197 [P] [US4] Programme clock and ids in `src/LabRadio.Director.Host/Programme/ProgrammeClock.cs` and `src/LabRadio.Director.Host/Programme/ProgrammeIds.cs` (research.md R23; data-model.md `RunningOrder.programme_id`: `yyyy-MM-dd`, or `yyyy-MM-dd.<n>` for a development run) so T162, T163, T164 and T165 pass
- [X] T198 [P] [US4] Preparation counter in `src/LabRadio.Director.Host/Programme/PreparationCounter.cs` (`programmes/<programme_id>.preparation.json`, atomic; data-model.md `PreparationCounter.programme_id`, `PreparationCounter.starts`) so T173 passes
- [X] T199 [P] [US4] Programme gate in `src/LabRadio.Director.Host/Programme/ProgrammeGate.cs`: one in-process lock held from the start of a preparation until playout ends the programme or a skip is recorded (research.md R24)
- [X] T200 [P] [US4] Speech readiness in `src/LabRadio.Director.Host/Speech/SpeechReadiness.cs` (`GET /speech/.well-known/agent-card.json` with the control token on the download client, research.md R19)
- [X] T201 [US4] `LastGoodBulletin.Resolve(freshFailureReason, now)` in `src/LabRadio.Director.Host/News/LastGoodBulletin.cs`: the one function; policy constant 48 h; every WAV present with a valid RIFF size (research.md R18; data-model.md `LastGoodBulletin.build_time`, `LastGoodBulletin.date_line`, `LastGoodBulletin.entries`) so T175, T176 and T177 pass
- [X] T202 [US4] Fallback path in `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs`: every fresh-news failure calls `LastGoodBulletin.Resolve`; a development run never writes the last good bulletin (FR-024, FR-037) (depends on T201)
- [X] T203 [US4] Host rules in `src/LabRadio.Director.Host/Programme/PreparationRunner.cs`: backstop `CancellationTokenSource(PreparationLead, TimeProvider)` on every start → `CancelRunAsync` started without blocking the callback (fire and forget; the `await using` of T095 waits for the run end) and `preparation_timeout`; the `missed_slot` check (now + `PreparationLead` > `hard_out_at` − `Programme:MinimumLength` → no run and one skip `missed_slot`), used by the scheduler and the trigger; SIGTERM cancels with no record; a triggered run's task is owned by the runner, its token linked to `IHostApplicationLifetime.ApplicationStopping`, and the host stop waits for it (FR-045); speech readiness into `PrepareProgramme`; the programme gate; the counter, for scheduled runs only (research.md R4, R23, R24) so T170, T171, T172, T174 and T179 pass (depends on T198, T199, T200)
- [X] T204 [US4] Scheduler in `src/LabRadio.Director.Host/Programme/PreparationScheduler.cs` (`BackgroundService`, waits for the programme gate, starts each run through `PreparationRunner`, which applies the `missed_slot` rule, delays on `TimeProvider`) so T166, T167, T168 and T169 pass (depends on T197, T203)
- [X] T205 [US4] Development trigger in `src/LabRadio.Director.Host/Programme/DevelopmentTrigger.cs`: `POST /control/prepare` with the outcome constants of contracts/control-routes.md, loopback check, on-air check, busy on the programme gate (research.md R24) (T180 to T187 pass once T207 maps the route; depends on T197, T203)
- [X] T206 [US4] In `src/LabRadio.Director.Host/Playout/PlayoutService.cs` start the programme gate held at host start; release it when the start-up scan adopts nothing or has ended the adopted programmes, and after each programme of the channel (when the programme ends or a skip is recorded); take `programme_id`s from the channel, whose only producer is `PreparationRunner` (the `written` outcomes of scheduled and triggered runs) (research.md R21, R24) (depends on T199)
- [X] T207 [US4] Register the clock, counter, gate, readiness, scheduler and the trigger route in `src/LabRadio.Director.Host/DirectorApp.cs`; `tests/LabRadio.Tests/Support/DirectorTestHost.cs` installs an `IStartupFilter` that sets `HttpContext.Connection.RemoteIpAddress` to `IPAddress.Loopback` (the test server leaves it null), with a per-test override that T187 uses for a non-loopback and a missing address; `tests/LabRadio.Tests/Support/DirectorTestServices.cs` leaves the scheduler hosted service out unless a test opts in (with the default `FakeTimeProvider` of `DirectorTestHost`, T157); so T180 to T196 pass (depends on T202, T204, T205, T206)
- [X] T208 [US4] End-to-end test in `tests/LabRadio.Tests/EndToEnd/FirstBulletinEndToEndTests.cs` (implementation strategy "Stop and validate"): `DirectorTestHost` with the feed source opted in against `FakeFeedServer` (T129), `FakeModelServer` (T046) in `live` mode, `FakeSpeechServer` with its agent-card route (T178), `ScriptedAudioPlayer` (T099) as the audio player and the default `FakeTimeProvider` driven by `ClockPump` (T021); `POST /control/prepare` inside the on-air hours; pass: `running-orders/<day>.1.json` is written and the as-run log holds `ended` `played` for the ident, every news entry and the sign-off of `<day>.1`; stop and fix before the delivery gate when it fails (FR-001, FR-028, FR-037) (depends on T207)
- [X] T209 [US4] Delivery gate of US4: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T210 [US4] Review gate of US4: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US4 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T209 runs again (constitution "Review gate for a phase")
- [X] T211 [US4] Commit of US4: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: MVP complete: the host fetches, prepares once a day or on trigger, and airs or
records a skip

---

## Phase 7: User Story 5 - Record and replay the writer (Priority: P5)

**Goal**: in `live` mode every writer prompt and response goes to the replay corpus; `replay` mode
answers writer calls only from it (FR-038, FR-013 key; plan.md step 6).

**Independent Test**: prepare a programme against a fake writer in `live` mode, then again in
`replay` mode with the writer unreachable; compare the results.

### Tests for User Story 5 (write first, must fail) ⚠️

- [X] T212 [P] [US5] Replay key test in `tests/LabRadio.Tests/Writer/ReplayKeyTests.cs`: lower-case hex SHA-256 over UTF-8 `<prompt sha256>\n<writer input text>\n<model file>`, where the writer input text is the rendered user message `Title: <title>` of a synthetic title; the expected value is a literal computed over that rendered message, not the bare title; no `programme_id`, no time (FR-038; data-model.md `ReplayRecord.key`, `WriterInput.user_message`)
- [X] T213 [P] [US5] Recording tests in `tests/LabRadio.Tests/Writer/RecordingChatClientTests.cs`: in `live` mode each answered call appends one record to `replay/writer.jsonl` (US5 scenario 1; data-model.md `ReplayRecord.prompt_sha256`, `ReplayRecord.input`, `ReplayRecord.response`, `ReplayRecord.reasoning`, `ReplayRecord.finish_reason`, `ReplayRecord.model_file`, `ReplayRecord.at`)
- [X] T214 [P] [US5] Replay tests in `tests/LabRadio.Tests/Writer/ReplayChatClientTests.cs`: a recorded key gives the recorded response and 0 requests reach T046 (US5 scenario 2); the last record per key wins; no health wait in `replay`
- [X] T215 [US5] Replay miss test in `tests/LabRadio.Tests/Writer/ReplayChatClientTests.cs`: a key with no record is a writer error, never a live call (US5 scenario 3, SC-009: replay miss 1 of 1)
- [X] T216 [P] [US5] Replay preparation test in `tests/LabRadio.Tests/Workflow/ReplayPreparationTests.cs`: 2 preparations from the same items and corpus give the same briefs, `GateResult`s and `RunningOrder` entries, 2 of 2 (SC-009: same results)
- [X] T217 [US5] Key reuse test in `tests/LabRadio.Tests/Writer/WriterAgentTests.cs`: the retry of FR-013 reuses the replay key as the idempotency key; it is logged and kept in the corpus, never sent to the model server (FR-013, research.md R12)

### Implementation for User Story 5

- [X] T218 [P] [US5] Corpus in `src/LabRadio.Director.Host/Writer/ReplayCorpus.cs` (append, load with last record per key; data-model.md `ReplayRecord.key`, `ReplayRecord.model_file`) so T212 passes
- [X] T219 [US5] `src/LabRadio.Director.Host/Writer/RecordingChatClient.cs` (`DelegatingChatClient`, the only writer of `replay/writer.jsonl`; data-model.md `ReplayRecord.prompt_sha256`, `ReplayRecord.input`, `ReplayRecord.response`, `ReplayRecord.reasoning`, `ReplayRecord.finish_reason`, `ReplayRecord.at`) so T213 passes (depends on T218)
- [X] T220 [US5] `src/LabRadio.Director.Host/Writer/ReplayChatClient.cs` with `ReplayMissException` (implements `IChatClient` directly, no inner client; builds no adapter) so the response and last-record parts of T214 and the miss test T215 pass (depends on T218)
- [X] T221 [US5] Mode wiring: the `IChatClient` pipeline by `Writer:Mode` in `src/LabRadio.Director.Host/Writer/WriterAgent.cs` (key logged and reused by the retry); `ReplayMissException` → `replay_miss` writer error and no health wait in `replay` in `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs`; registration in `src/LabRadio.Director.Host/DirectorApp.cs` (research.md R12; data-model.md `WriterReply.error`) so the no-health-wait part of T214, T216 and T217 pass (depends on T219, T220)
- [X] T222 [US5] Delivery gate of US5: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T223 [US5] Review gate of US5: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US5 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T222 runs again (constitution "Review gate for a phase")
- [X] T224 [US5] Commit of US5: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: a workstation replay run needs no model server

---

## Phase 8a: User Story 6 - Deploy files and workstation checks (Priority: P6)

**Goal**: the deploy files and the workstation checks of quickstart.md §1–§2, committed before
any board check (plan.md step 7).

**Independent Test**: on the workstation.

### Deploy files

- [X] T225 [P] [US6] Add every M1 key of contracts/configuration.md to `deploy/labradio.env.example` with placeholders only (AGENTS.md 9.2; FR-039)
- [X] T226 [P] [US6] Update `deploy/README.md`: the model server start flags with placeholders (`--reasoning off`, `--reasoning-format deepseek`, `--n-predict <MaxOutputTokens>`, `-np 1`, the API key from the server's environment, the model file of `LabRadio:Writer:ModelFile`) and the M1 board checks of quickstart.md §3–§9 (FR-009, FR-038)

### Workstation checks (before the first board check)

- [X] T227 [US6] Run `specs/002-first-bulletin/quickstart.md` §1 on the workstation: `dotnet build -c Release` 0 warnings, `dotnet test -c Release` passes with no board, audio device or model server, `reuse lint` passes (SC-014, FR-043)
- [X] T228 [US6] Replay seed helper in `tests/LabRadio.Tests/Support/ReplaySeed.cs` with the explicit test `tests/LabRadio.Tests/EndToEnd/ReplaySeedTests.cs` (xUnit v3 `Explicit`, run only on request): writes invented items (no real feed item, AGENTS.md L.6, 10.5; `fetched_at` now, so `Feed:MaxItemAge` keeps them) to `source/mainichi-en/items.json` through `ItemStore`, and one replay record per item with a brief text that passes the gate to `replay/writer.jsonl` through `ReplayCorpus`, keyed by the production replay key over `WriterPrompt.Sha256`, the rendered user message and the model file; the state root and the model file come from the environment (`LabRadio__StateRoot`, `LabRadio__Writer__ModelFile`, AGENTS.md 9.1); one non-explicit case seeds a temporary state root and reads each seeded item's key back from `ReplayCorpus` (quickstart.md §2; depends on T089, T218)
- [X] T229 [US6] Run `specs/002-first-bulletin/quickstart.md` §2 on the workstation in `replay` mode with a state root seeded by T228: 202 with `<day>.1`, a second call 409 `busy`, `running-orders/<day>.1.json` with the ident, the first news unit, further items and the sign-off, `gate/gate-results.jsonl` rows with the `programme_id`, one `prepare_programme` trace with workflow, writer and `speak` spans; a second run gives equal results (SC-009); one corpus record removed gives a writer error and no request leaves the host (US1, US5)
- [X] T230 [US6] Delivery gate of US6 part 8a: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T231 [US6] Review gate of US6 part 8a: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the 8a diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T230 runs again (constitution "Review gate for a phase")
- [X] T232 [US6] Commit of US6 part 8a: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: deploy files and workstation checks committed; Polish (Phase 9) can start

---

## Phase 8b: User Story 6 - M1 exit checks on the boards (Priority: P6)

**Goal**: the model server flag check, deploy, then the other board checks that plan.md "Board
checks of M1" names, each recorded in the M1 exit record (plan.md step 8; quickstart.md §3–§9).

**Independent Test**: on the director board and the GPU board (the flag check before deploy, the
other checks after it).

**Record rules**: the exit record names machines by role or class only (AGENTS.md 3.1, 3.5,
3.6), marks each measured value "Internal lab measurement" (5.3), writes times in UTC (2.3), and
holds no address, hostname, account, path or private project name (rules 3, 4, 5).

### Board checks (stop at each)

- [ ] T233 [US6] Board check (stop): `--help` of the board's model server build lists `--reasoning`, `--reasoning-format`, `--n-predict`, `-np` and `--api-key`; if `--reasoning` is missing, use `--chat-template-kwargs` and run the render comparison with that flag (quickstart.md §3, plan.md "Board checks of M1"); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T234 [US6] Board check (stop): deploy both hosts to the director board and start the model server on the GPU board per `deploy/README.md`, with every M1 key in the untracked environment file; record in `docs/experiments/<date>-m1-exit.md`
- [ ] T235 [US6] Board check (stop): thinking-off render comparison: `/apply-template` with the writer's two messages for a synthetic title, without and with `chat_template_kwargs` `enable_thinking=false`; pass: byte-identical renders with no `<|think|>` (quickstart.md §3, research.md R7); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T236 [US6] Board check (stop): output-token cap: one synthetic request that asks for a long text with the writer's settings; pass: `finish_reason` `length` and `usage.completion_tokens` equal to `LabRadio:Writer:MaxOutputTokens`; a longer reply means the server flag is missing: fix the deploy first (quickstart.md §4, FR-009, research.md R6); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T237 [US6] Board check (stop): model file name from `GET /v1/models` and `GET /props`; pass: it equals `LabRadio:Writer:ModelFile`, 1 of 1; record which field carries it (US6 scenario 5, SC-011, FR-038); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T238 [US6] Board check (stop): 10 writer calls (a development run or a test harness against the board); pass: 0 of 10 replies carry reasoning content (US6 scenario 1, SC-011); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T239 [US6] Board check (stop): `timedatectl show --property=NTPSynchronized --value` gives `yes` on the director board and the director log shows the sync check passed before the source and the scheduler started (quickstart.md §5, FR-036); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T240 [US6] Board check (stop): 3 programmes (scheduled, or development runs inside the on-air hours) on the room speaker; pass: each plays the ident, the first news unit, the further items and the sign-off before `hard_out_at`, 3 of 3 (US6 scenario 4, SC-001); every writer call within the 20 s item budget by trace durations (SC-013); the first word of every entry after the first audible, every entry counted (US6 scenario 2, SC-015); on a miss set `LabRadio__Playback__IdleGapLimit=00:00:00` and run the 3 programmes again (quickstart.md §6); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T241 [US6] Board check (stop): unplug the speakerphone during a news item of a development run; pass: the entry is `failed`, `player_failed` within its play limit (lead-in when played before it + seconds + margin), the rest of its unit `skipped`, `unit_incomplete`, the sink probed at the probe interval, and with the speakerphone back before the hard out the next unit plays; record whether `pw-play` exited non-zero or was ended by the margin (quickstart.md §7, FR-029); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T242 [US6] Board check (stop): K3 re-run with `tools/k3-run.cs` on the 20 counted G3 items in `<state-root>/k3/input` (never committed); needs the G3 counted run (plan.md Risks); pass: 0 items with a word without phonemes and 20 of 20 two-sentence briefs synthesised whole (US6 scenario 3, SC-012, quickstart.md §8)
- [ ] T243 [US6] Board check (stop): count the M1 sessions and re-estimate the remaining milestones once from actuals; pass: recorded, 1 of 1 (US6 scenario 6, SC-011, quickstart.md §9); record in `docs/experiments/<date>-m1-exit.md`
- [ ] T244 [US6] M1 exit record `docs/experiments/<date>-m1-exit.md` (redacted, AGENTS.md 5.8): every count of T233 to T243 with its pass threshold, the `pw-play` behaviour of T241, the model-file field of T237, and the M1 result
- [ ] T245 [US6] Delivery gate of US6 part 8b: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [ ] T246 [US6] Review gate of US6 part 8b: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the 8b diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T245 runs again (constitution "Review gate for a phase")
- [ ] T247 [US6] Commit of US6 part 8b: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: every board check of M1 is recorded; M1 exits when each passes its criterion

---

## Phase 9: Polish and cross-cutting concerns

**Purpose**: notices, licences, document drift and the leak check

- [X] T248 [P] Compare `specs/002-first-bulletin/contracts/*.md` and `specs/002-first-bulletin/data-model.md` with the code constants (keys, reasons, outcomes, routes, file layout); list any drift in the implement report for a Spec Kit amendment (AGENTS.md A.1); edit no specification file
- [X] T249 [P] Confirm `THIRD-PARTY-NOTICES.md` lists every package, asset and content source that M1 adds (AGENTS.md L.7, research.md R29)
- [X] T250 Run the leak check of `.githooks/pre-commit` on the staged diff and the pre-commit checklist of AGENTS.md rule 11; stage by explicit path only
- [X] T251 Delivery gate of Polish: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T252 Review gate of Polish: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Polish diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T251 runs again (constitution "Review gate for a phase")
- [X] T253 Commit of Polish: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

---

## Dependencies & Execution Order

### Phase dependencies

- Setup (Phase 1) → Foundational (Phase 2): one commit (T034). Phase 2 blocks every story.
- US1 (Phase 3) needs Phase 2.
- US2 (Phase 4) needs Phase 2 and T093 (US1: `RunningOrderStore` and the running-order file
  that playout reads); T120 and T124 need T095 (US1) for the `written` hand-off.
- US3 (Phase 5) needs Phase 2 and T089 and T091 (US1).
- US4 (Phase 6) needs US1, US2 and US3: T202 changes the US1 news executor, T206
  changes the US2 playout service, T196 needs the US3 stop state. T208 (end-to-end test) ends the
  MVP before the US4 delivery gate.
- US5 (Phase 7) needs US1 (writer pipeline) and US4 (T216 runs a full preparation).
- US6 part 8a (Phase 8a: deploy files, workstation checks) needs US1 to US5; T232 commits it
  before the first board check.
- US6 part 8b (Phase 8b: board checks, exit record) needs 8a and a deploy; T242 also needs the
  G3 counted run (plan.md Risks).
- Polish (Phase 9) needs 8a, not 8b: no Polish task needs a board result.

### Within each story

- Tests first and red; fakes and fixtures before the tests that use them.
- Messages, records and data files before executors and services; executors before the
  workflow builder; services before `DirectorApp.cs` registration.
- Delivery gate → review gate → done gate again → commit, once per phase.

### Parallel opportunities

- Phase 1: T002, T003 and the four settings test tasks together; then T009, T010 and T011
  together; then T012 (it reads the writer key constants of T010).
- Phase 2: the nine test tasks and T021 together; then T024, T025 and T026 together.
- US1: the `[P]` test tasks together; then T073, T074, T082, T083, T086, T087, T088,
  T089 and T090 together; T080 after T074 (same project file), T081 after T080.
- US2: T099, T100 and T119 together; then the tests that use the scripted player; then T121 and T122 together.
- US3: T128, T129 and the `[P]` tests together; then T152, T153, T154 and
  T155 together.
- US4: T197, T198, T199 and T200 together.
- US6 8a: T225 and T226 together; then T227, T228 and T229. 8b: the board checks run in order.

---

## Parallel Example: User Story 1

```text
Task: "Normaliser tests in tests/LabRadio.Tests/Gate/TextNormaliserTests.cs"
Task: "Numbers rule tests in tests/LabRadio.Tests/Gate/NumberRuleTests.cs"
Task: "Prompt tests in tests/LabRadio.Tests/Writer/WriterPromptTests.cs"
Task: "Fake model server in tests/LabRadio.Tests/Fakes/FakeModelServer.cs"
```

## Parallel Example: User Story 2

```text
Task: "Scripted player in tests/LabRadio.Tests/Fakes/ScriptedAudioPlayer.cs"
Task: "Fit tests in tests/LabRadio.Tests/Playout/UnitFitTests.cs"
Task: "Player tests in tests/LabRadio.Tests/Playout/PwPlayPlayerTests.cs"
```

## Parallel Example: User Story 3

```text
Task: "Hand-written RSS 1.0 feed tests/LabRadio.Tests/Fixtures/feeds/feed.rdf"
Task: "Fake feed server in tests/LabRadio.Tests/Fakes/FakeFeedServer.cs"
Task: "robots.txt tests in tests/LabRadio.Tests/Source/RobotsTxtTests.cs"
Task: "Item id tests in tests/LabRadio.Tests/Source/ItemIdsTests.cs"
```

## Parallel Example: User Story 4

```text
Task: "Programme clock and ids in src/LabRadio.Director.Host/Programme/ProgrammeClock.cs"
Task: "Preparation counter in src/LabRadio.Director.Host/Programme/PreparationCounter.cs"
Task: "Programme gate in src/LabRadio.Director.Host/Programme/ProgrammeGate.cs"
Task: "Speech readiness in src/LabRadio.Director.Host/Speech/SpeechReadiness.cs"
```

## Parallel Example: User Story 5

```text
Task: "Replay key test in tests/LabRadio.Tests/Writer/ReplayKeyTests.cs"
Task: "Recording tests in tests/LabRadio.Tests/Writer/RecordingChatClientTests.cs"
Task: "Replay preparation test in tests/LabRadio.Tests/Workflow/ReplayPreparationTests.cs"
```

## Parallel Example: User Story 6

```text
Task: "Add every M1 key to deploy/labradio.env.example"
Task: "Update deploy/README.md"
```

---

## Implementation Strategy

### MVP first (US1 to US4)

The MVP is the smallest story set that airs one bulletin end to end, from the feed to the room
speaker (spec.md "Overview" steps 1–6): US1 (workflow, writer, gate, `RunningOrder`), US2
(playout and as-run log), US3 (source under the fetch etiquette) and US4 (the preparation clock
and the trigger that start a run). US1 and US2 alone have no path in the host that starts a run;
US5 and US6 are not needed to air.

1. Phases 1 and 2 → foundation.
2. US1 → a workflow run writes a `RunningOrder` on the workstation.
3. US2 → K5 green; playout airs a written `RunningOrder`.
4. US3 → fetched items reach `Select`.
5. US4 → the host prepares by itself and on trigger. **Stop and validate** (T208): an
   end-to-end test of one triggered programme, from the fake feed to `played` as-run records;
   the manual workstation run is T229.

### Incremental delivery

1. US5: record and replay; workstation runs without the GPU board.
2. US6 part 8a: deploy files and workstation quickstart checks (§1, §2).
3. Polish: notices, licences, drift report, leak check.
4. US6 part 8b: the flag check, deploy, then the other board checks; the M1 exit record.

---

## Traceability

| Requirement | Tasks |
|---|---|
| FR-001 | T053, T089, T130, T131, T153, T157, T208 |
| FR-002 | T133, T134, T135, T136, T137, T138, T139, T140, T141, T142, T143, T144, T146, T132, T154, T156, T276, T292 |
| FR-003 | T140, T145, T155, T156, T276 |
| FR-004 | T147, T148, T009, T156 |
| FR-005 | T151, T152, T158 |
| FR-006 | T017, T029, T151, T158 |
| FR-007 | T055, T091, T151 |
| FR-008 | T045, T081 |
| FR-009 | T047, T084, T226, T236 |
| FR-010 | T003, T043, T044, T080, T085 |
| FR-011 | T049, T082, T057 |
| FR-012 | T050, T083, T189 |
| FR-013 | T048, T084, T217, T221 |
| FR-014 | T039, T057, T078, T092 |
| FR-015 | T035, T036, T037, T040, T073, T075, T076, T074, T042, T079, T279 |
| FR-016 | T038, T077, T279 |
| FR-017 | T041, T078 |
| FR-018 | T057, T058, T092, T254, T255 |
| FR-019 | T051, T086, T057, T193 |
| FR-020 | T052, T087, T061, T062, T093 |
| FR-021 | T056, T057, T092 |
| FR-022 | T059, T092 |
| FR-023 | T057, T060, T088, T092 |
| FR-024 | T175, T176, T177, T201, T202, T291 |
| FR-025 | T061, T063, T064, T093 |
| FR-026 | T067, T093, T196 |
| FR-027 | T065, T066, T093 |
| FR-028 | T107, T110, T111, T112, T120, T123, T124, T208, T256 |
| FR-029 | T100, T101, T102, T103, T104, T105, T106, T107, T108, T109, T113, T115, T116, T117, T121, T123, T241 |
| FR-030 | T008, T011, T061, T105, T122, T123 |
| FR-031 | T020, T027, T028, T119, T114, T122 |
| FR-032 | T017, T029 |
| FR-033 | T166, T170, T203, T204 |
| FR-034 | T162, T163, T164, T165, T197 |
| FR-035 | T173, T174, T198, T203 |
| FR-036 | T005, T012, T022, T031, T030, T239, T275 |
| FR-037 | T180, T181, T182, T183, T185, T186, T187, T169, T199, T205, T202, T184, T188, T208 |
| FR-038 | T007, T010, T212, T213, T214, T215, T218, T219, T220, T221, T237, T228 |
| FR-039 | T004, T006, T007, T008, T012, T009, T010, T011, T013, T149, T225, T254, T263, T281 |
| FR-040 | T018, T026, T071, T072, T095, T123 |
| FR-041 | T015, T016, T025, T257 |
| FR-042 | T014, T024 |
| FR-043 | T032, T096, T125, T159, T209, T222, T227 |
| FR-044 | T049, T084 |
| FR-045 | T118, T171, T123, T203, T172 |
| FR-046 | T150, T157 |
| FR-047 | T179, T200, T203, T178 |
| FR-048 | T069, T070, T067, T120, T095, T029 |
| SC-001 | T240 |
| SC-002 | T101, T102, T103, T104 |
| SC-003 | T035, T036, T037, T038, T039, T040, T279 |
| SC-004 | T056, T057 |
| SC-005 | T189, T190, T191, T192, T193, T194, T195, T196 |
| SC-006 | T133, T134, T135, T136, T137, T138, T139, T140, T141, T142, T143, T144, T145, T146, T276, T280 |
| SC-007 | T175, T176, T177 |
| SC-008 | T167, T170, T173, T168, T164, T165 |
| SC-009 | T216, T215, T229 |
| SC-010 | T114, T115, T116, T117 |
| SC-011 | T049, T238, T237, T243 |
| SC-012 | T242 |
| SC-013 | T240 |
| SC-014 | T032, T096, T125, T159, T209, T222, T245, T251, T227, T230 |
| SC-015 | T240 |
| SC-016 | T147, T148, T045, T044 |
| SC-017 | T062, T063, T064, T065, T066, T022, T005, T004, T149, T275 |
| SC-018 | T180, T181, T182, T183, T071, T072, T016, T015, T014, T257 |
| SC-019 | T110, T111, T112, T163, T174, T185, T186, T169, T118, T171, T150, T179, T067, T131, T041, T058, T113, T070, T255, T256 |

SC-017 counts 9 clauses, SC-018 11 and SC-019 20; each row above lists one test task
per clause, in the clause order of spec.md.

---

## Notes

- `cupid:guard` runs before the first edit and `cupid:review` after implement
  (`.specify/extensions.yml`).
- One commit per phase that stands alone, made by its commit task (AGENTS.md A.1, rule 8): staged
  by explicit path, hooks run, never pushed; Setup is committed with Foundational.
- A shared file (`src/LabRadio.Director.Host/DirectorApp.cs`, `Directory.Packages.props`,
  `THIRD-PARTY-NOTICES.md`) goes into the first phase commit that needs it.
- Board checks are not part of `dotnet test` (constitution III); their record follows AGENTS.md
  rules 3 and 5.3.

## Phase 10: Convergence

- [X] T254 Add the new required setting `LabRadio:Speech:SegmentLimit` (new key; a duration `hh:mm:ss`, valid 00:00:01–00:10:00, that is 1–600 s): tests first in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs`: the key missing, not a duration, `00:00:00.999` and `00:10:00.001` each stop start-up with exit 78 and one log line that names `LabRadio:Speech:SegmentLimit` (literal), never the value; `00:00:01` and `00:10:00` are accepted; then one key constant `SegmentLimitKey`, the `SegmentLimit` property, Populate and validator in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs` (the class that declares the `LabRadio:Speech:` keys), and the key, through the production constant, in every test configuration that populates `DirectorSettings`: `tests/LabRadio.Tests/Support/DirectorTestHost.cs`, `tests/LabRadio.Tests/Support/PlayoutRig.cs`, `tests/LabRadio.Tests/Support/TestSettings.cs`, `tests/LabRadio.Tests/Director/SpeechClientTests.cs`, `tests/LabRadio.Tests/Startup/StartupChecksTests.cs` and `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs` (search `DirectorSettings.DownloadTimeoutKey` for any other), so the existing tests stay green per FR-018, FR-039, SC-017 (missing)
- [X] T255 Count a `speak` reply whose `seconds` is above `LabRadio:Speech:SegmentLimit` as a failed `speak`, at the one seam that every `speak` use passes (a reply with `seconds` ≤ 0 already fails in `SpeechEnvelopeCodec.TryParseReply` as `invalid_reply`; keep that): tests first: in `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs` add a step that writes the success reply with a raw per-call `seconds` value (`SpeechEnvelope.Success` refuses ≤ 0); in `tests/LabRadio.Tests/Director/SpeechClientTests.cs`, with a limit of `00:01:00`, a reply of `seconds` 0 and −1 gives `SpeechCallStatus.Error` with detail `invalid_reply`, 60.001 gives `Error` with detail `invalid_seconds` (literals), each after 1 call (no retry), and 0.001 and 60 give `Ok`; in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs` an item reply with `seconds` 0, and in a second case above the limit, drops the item like a failed `speak` (0 audio downloads for it, the next item is tried, its `GateResult` row stays); a date-line reply above the limit, and in a second case an attribution reply, ends fresh news with reason `continuity_failed` (fallback or omitted) and leaves `phrases/index.json` without that text; in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` an ident reply above the limit counts as not rendered: the phrase-index entry is used when present, else the outcome is `skipped`, `ident_unavailable`, and the index is not updated from the rejected reply; a sign-off reply above the limit is taken from the phrase index, else left out; then in `src/LabRadio.Director.Host/Speech/SpeechClient.cs` (`Interpret`; the class already reads `DirectorSettings`) return `Ok` only when `seconds` ≤ `SegmentLimit`, else `Error` with the detail constant `invalid_seconds` and one warning log with the seconds value and the key name, never the text; this one check covers every caller through `src/LabRadio.Director.Host/Workflow/SpeechRendering.cs`: the news item (`NewsExecutor.BuildAsync`), the date line and the attribution (`NewsExecutor.RenderContinuityAsync`), the ident and the sign-off (`RunningOrderExecutor.ContinuityAsync`); a rejected reply gets no download and no phrase-index update per FR-018, SC-019 (partial)
- [X] T256 Complete the as-run records of a `RunningOrder` found after its `hard_out_at` with some records: tests first in `tests/LabRadio.Tests/Playout/PlayoutServiceTests.cs`, replacing `AirAsync_RunningOrderWithRecordsFoundAfterHardOut_IsLeftAsItIsAsync`: (a) the ident and the date line `played`, no other record, now after `hard_out_at`: the attribution and the first item get `skipped`, `unit_incomplete`, every further news entry and the sign-off get `skipped`, `hard_out`; (b) the ident `failed` and no other record: every other entry gets `skipped`, `ident_unavailable`; (c) case (a) through the start-up scan (`StartAsync`): the same records, and the programme gate is free when the scan ends; in each case the earlier records stay unchanged, no programme-level record is written, 0 plays and 0 probes run, and the programme then has one record per entry; reasons and outcomes as literals; then in `src/LabRadio.Director.Host/Playout/PlayoutService.cs` `AirAsync` (the branch `GetUtcNow() > order.HardOutAt` with records, now a bare return) record each entry without a record in index order through `AsRunLog.RecordEntryAsync` with a non-cancellable write: `ident_unavailable` when the ident entry has no `played` record (the unrecorded ident entry itself gets `hard_out`), else `unit_incomplete` for an entry of a unit that has some record, else `hard_out`; the channel path and the start-up scan both reach this branch through `AirAsync` per FR-028, FR-029, FR-032, SC-019 (partial)
- [X] T257 Rename an unreadable item store aside on any read: tests first in `tests/LabRadio.Tests/Source/ItemStoreTests.cs`, replacing `LatestItemsAsync_IncompleteStore_IsEmptyAndTheNextMergeReplacesItAsync`, with `FakeTimeProvider` and `ListLoggerProvider`: rows for JSON that does not parse (`{"items":[`), a missing required field (`{}`; an item without `title`) and a null element (`{"items":[null]}`), each read once through `LatestItemsAsync`, once through `GetItemAsync` and once through `MergeAsync`: the read gives an empty list (null for `GetItemAsync`); `source/mainichi-en/items.json` is gone and one file `source/mainichi-en/items.json.bad-<UTC time>` holds the original bytes, its name from the fake clock in the form `yyyyMMddTHHmmssfffZ` (literal expected name); one error log line names the state-root-relative path `source/mainichi-en/items.json` and holds neither an absolute path nor file content; a merge after it writes a complete store with only the merged items; a second read that finds the file already renamed (a concurrent reader) gives an empty list with no second error; in `tests/LabRadio.Tests/Workflow/SelectFilterTests.cs` `Select` over an unparsable store sends an empty list and leaves the renamed file; and, so the SC-018 clause has its own generic test, `tests/LabRadio.Tests/Storage/JsonLinesTests.cs` (a JSONL line with a missing required field is skipped and counted) and `tests/LabRadio.Tests/Storage/AtomicFileTests.cs` (a JSON file with a missing required field throws `JsonException`); then in `src/LabRadio.Director.Host/Source/ItemStore.cs` inject `TimeProvider`, and in the read path, on `JsonException`, move the file to `<name>.bad-<yyyyMMddTHHmmssfffZ>` (UTC, `File.Move` without overwrite; reads and merges share one lock in `ItemStore`, so a reader never renames a store that a merge has just written), log one error with the relative path from a new `Relative(string path)` method on `src/LabRadio.Director.Host/Storage/StateRootPaths.cs` (forward slashes), and return empty; every reader goes through this path: `SelectExecutor` (`src/LabRadio.Director.Host/Workflow/SelectExecutor.cs`), `FeedSourceService` through `MergeAsync`, and `GetItemAsync`; update the `new ItemStore(...)` calls in `tests/LabRadio.Tests/Support/TestSelect.cs`, `tests/LabRadio.Tests/Support/ReplaySeed.cs`, `tests/LabRadio.Tests/EndToEnd/ReplaySeedTests.cs`, `tests/LabRadio.Tests/Source/FeedSourceServiceTests.cs` and `tests/LabRadio.Tests/Workflow/SelectFilterTests.cs`; `TempFileCleanup` leaves `.bad-` files; the other JSON stores keep their own unreadable-file rules (no rename) per FR-041, SC-018 (missing)
- [X] T258 Update `specs/002-first-bulletin/contracts/configuration.md`: a row for the new key `LabRadio:Speech:SegmentLimit` (required; 00:00:01–00:10:00; a `speak` reply with `seconds` ≤ 0 or above it is a failed `speak`, FR-018; recommended value 00:01:00; the sample in `deploy/labradio.env.example` is the placeholder `<duration>`, AGENTS.md 9.2), and the 4096-character cap on a child process's captured standard output (`ProcessRunner`) in the policy-constant list; and `specs/002-first-bulletin/contracts/state-root.md`: in "Read", a record with a missing required field, or a null where its type allows none, is unreadable: a JSONL line is skipped and counted, a JSON file is unreadable as a whole; in the layout and under `source/mainichi-en/items.json`, an unreadable store is renamed to `items.json.bad-<yyyyMMddTHHmmssfffZ>` (UTC) on any read, one error log names its state-root-relative path, the store counts as empty, and start-up does not delete `.bad-` files per plan: contracts/configuration.md, plan: contracts/state-root.md (contradicts)
- [X] T259 Update `specs/002-first-bulletin/data-model.md`: `SegmentEntry.seconds` and `RunningOrderEntry.seconds` are > 0 and ≤ `LabRadio:Speech:SegmentLimit`; `GateResult.token` is `""` for rule `empty` and null on a pass; `RunningOrderEntry.kind` and `AsRunEntry.kind` share one `EntryKind` enum: the five entry kinds plus `programme`, which only programme-level as-run records use; `RunningOrder.programme_id` `yyyy-MM-dd` is the UTC date of `start_at` (FR-034); in "Programme lifecycle", a running order found after `hard_out_at` with some records ends `done`, each unrecorded entry `skipped` with the reasons of FR-028 per plan: data-model.md (contradicts)
- [X] T260 Update `specs/002-first-bulletin/research.md`: R13 (an unreadable item store is renamed aside on any read, error log with the state-root-relative path, store empty, as T257); R17 step 3 and R19 (a `speak` reply above `Speech:SegmentLimit` is a failed `speak`: an item drops, a date line or attribution gives `continuity_failed`, an ident or sign-off falls back to the phrase index); R21 step 1 (a file found after `hard_out_at` with some records gets one `skipped` record per unrecorded entry, reasons as T256, no programme-level record); R24 (the programme gate starts held at host start; playout releases it when its start-up scan adopts nothing, before its start returns, or when it has ended the adopted programmes; it no longer says the scan takes the gate per programme); R25 (the output bound is the policy constant 4096 characters in `ProcessRunner`); R26 (missing required field = unreadable, read through one strict reader; the item-store rename); R28 (a row for the segment limit, start 60 s, and the sample-value exception of T258) per plan: research.md (contradicts)
- [X] T261 Update `specs/002-first-bulletin/quickstart.md`: §1 counts SC-018 11 of 11 and SC-019 20 of 20; §2 states that when the day's slot minus `PreparationLead` is already past at host start and the day's programme is not terminal, the scheduler prepares the day's programme (or records `missed_slot`) first and holds the programme gate, so a trigger then gets 409 `busy`: set `SlotTime` later than now + `PreparationLead`, or use a day whose programme is terminal per plan: quickstart.md (contradicts)
- [X] T262 Update `specs/002-first-bulletin/tasks.md`: T112 text to the FR-028 rule (a `RunningOrder` found after its `hard_out_at` with records gets a `skipped` record per unrecorded entry, as T256); T206 text to the code: the programme gate starts held at host start and playout releases it when its start-up scan adopts nothing or has ended the adopted programmes, and after each programme of its channel; Traceability rows FR-018 (+T254, T255), FR-028 (+T256), FR-039 (+T254, T263), FR-041 (+T257), SC-018 (+T257), SC-019 (+T255, T256), and the count note: SC-017 9 clauses, SC-018 11, SC-019 20 per plan: tasks.md (contradicts)
- [X] T263 Update the deploy files: in `deploy/labradio.env.example`, under "Director host only", `LabRadio__Speech__SegmentLimit=<duration>` with a comment line "1 s to 600 s; a speak reply longer than this is a failed speak." (placeholder only, AGENTS.md 9.2); in `deploy/README.md`, the recommended value 00:01:00 for this key where the guide lists the director settings, and in §4 an operator note: an item store that does not parse is renamed to `source/mainichi-en/items.json.bad-<UTC time>` under the state root with one error log line, the source refills the store at its next fetch, and the renamed file may be inspected and deleted per FR-039, FR-041 (missing)
- [X] T264 Delivery gate of Convergence: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T265 Review gate of Convergence: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Convergence diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T264 runs again (constitution "Review gate for a phase")
- [X] T266 Commit of Convergence: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

## Phase 11: Convergence

- [X] T267 CRITICAL: Catch a failure of the programme-window read in `RunningOrderExecutor` (the `ReadStateAsync` of the window and its missing-window `InvalidOperationException` are now before the `try`, so such a failure ends the run with an executor failure, recorded `workflow_failed`, not `running_order_failed`): tests first in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`, as the news executor already has (`HandleAsync_ExceptionWithFreshStoredBulletin_EndsFallbackExecutorFailedAsync`): `HandleAsync_StateReadFails_SkipsRunningOrderFailedAsync` with `new FakeWorkflowContext(ProgrammeRig.Window()) { ReadFailure = ... }`, one row `new InvalidOperationException("state store failed")` and one row `new OperationCanceledException()` with the run token not cancelled, and `HandleAsync_NoWindowInState_SkipsRunningOrderFailedAsync` with `new FakeWorkflowContext()`: each returns a `ProgrammeOutcome` with status `Skipped` and reason `RunningOrderFailed`, throws nothing, makes 0 `speak` calls and writes no file under `running-orders/`; `HandleAsync_RunTokenCancelledDuringIdentDownload_ThrowsAndWritesNothingAsync` stays green (a cancelled run token still propagates); then in `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` `HandleAsync` move the window read and the missing-window throw inside the `try`, so the catch-all returns `ProgrammeOutcome.Skipped(window?.ProgrammeId ?? string.Empty, AsRunReason.RunningOrderFailed)`; `PreparationRunner.RunAsync` already records a skip under its own programme id and never reads `ProgrammeOutcome.ProgrammeId`; the doc comment of `ProgrammeOutcome.ProgrammeId` in `src/LabRadio.Director.Host/Workflow/ProgrammeOutcome.cs` states that it is empty when the executor could not read the window per Constitution II, FR-027 (partial)
- [X] T268 CRITICAL: Catch a failure of the programme-window write in `Select` (`context.QueueStateUpdateAsync` is now before the `try`, so its failure leaves the run without a `SelectedItems`): tests first: in `tests/LabRadio.Tests/Fakes/FakeWorkflowContext.cs` add `WriteFailure`, an exception that `QueueStateUpdateAsync` throws, as `ReadFailure` does for reads; in `tests/LabRadio.Tests/Workflow/SelectExecutorTests.cs` `HandleAsync_StateWriteFails_SendsAnEmptyListAsync` with stored items and `WriteFailure = new InvalidOperationException("state store failed")`: the result holds 0 items and nothing is thrown; and `HandleAsync_StateWriteCancelledByRunToken_ThrowsAsync` with `WriteFailure = new OperationCanceledException()` and the caller's token cancelled: the exception propagates; then in `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs` `HandleAsync` move the `QueueStateUpdateAsync` call inside the `try`, so the existing catch sends the empty list and its `when` filter keeps a cancelled run token propagating; downstream the news executor ends `executor_failed` on the missing window (existing path) per Constitution II, FR-007, FR-022 (partial)
- [X] T269 CRITICAL: Declare each repeated contract literal once (constitution "Literals and constants": a literal's second use promotes it to a constant): `src/LabRadio.Director.Host/Storage/StateRootPaths.cs` writes the state-root folder `"source"` twice (`HostState`, `Items`) and the audio extension `".wav"` in `AudioFile`, which `src/LabRadio.Director.Host/News/PhraseIndex.cs` declares again (`WavExtension`; `LookupAsync` builds the audio path itself) and `src/LabRadio.Director.Host/Speech/AudioDownloader.cs` writes again (`DownloadAsync`, `id + ".wav"`); `src/LabRadio.Contracts/SpeechEnvelopeCodec.cs` writes the envelope field names `"op"` and `"version"` twice each in `TryParse` (the property read and the `Invalid(...)` detail), beside its constants `IdempotencyKeyField` and `PayloadField`. Make one private constant `SourceFolder` and one internal constant `WavExtension` in `StateRootPaths`; `PhraseIndex.LookupAsync` uses `paths.AudioFile(entry.Id)` and drops its own constant; `AudioDownloader.DownloadAsync` uses `StateRootPaths.WavExtension`; add `OpField` and `VersionField` to `SpeechEnvelopeCodec` with the visibility of `IdempotencyKeyField` (the A2A metadata keys `SpeechEnvelope.OpMetadataKey` and `VersionMetadataKey` stay separate constants: equal text, distinct contract values). No behaviour change: the existing literal pins are the tests and stay green unchanged (`tests/LabRadio.Tests/Contracts/SpeechEnvelopeCodecTests.cs` with its test-local `OpField` and `VersionField`, `tests/LabRadio.Tests/News/PhraseIndexTests.cs`, `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`, `tests/LabRadio.Tests/Director/AudioDownloaderTests.cs`, `tests/LabRadio.Tests/Source/ItemStoreTests.cs` with its literal `source/mainichi-en/items.json`) per Constitution "Literals and constants" (contradicts)
- [X] T270 Update the design documents to the HTTP call timeouts on the time provider (constitution 1.5.0 principle II: each agent HTTP call takes its configured timeout on `TimeProvider`, the transport timeout is infinite; the code sets `Timeout.InfiniteTimeSpan` on every named client in `src/LabRadio.Director.Host/DirectorApp.cs` and as `NetworkTimeout` in `src/LabRadio.Director.Host/Writer/WriterAgent.cs`, and bounds each call with a `CancellationTokenSource` on `TimeProvider` in `Writer/WriterAgent.cs`, `Writer/ModelServerHealth.cs`, `Source/FetchEtiquette.cs`, `Speech/SpeechClient.cs`, `Speech/SpeechReadiness.cs` and `Speech/AudioDownloader.cs`): in `specs/002-first-bulletin/plan.md` delete the first Complexity Tracking row (`HttpClient.Timeout` and `NetworkTimeout` do not take `TimeProvider`) and the words "Exceptions: `HttpClient.Timeout` and `NetworkTimeout`;" of Constitution Check row IV (the clock-sync exception stays), and in row II say that the explicit writer, feed, health and speech timeouts run on `TimeProvider`; in `specs/002-first-bulletin/research.md` R5 (`NetworkTimeout = Timeout.InfiniteTimeSpan`, the factory client's `Timeout` infinite, each attempt bounded by `Writer:CallTimeout` on `TimeProvider` inside `Writer:ItemBudget`; drop "one value decides"), R14 (`HttpClient.Timeout` infinite; each request, headers and body, ends at `Feed:RequestTimeout` on `TimeProvider`), R17 rationale (a call timeout arrives as an `OperationCanceledException` with the run token not cancelled) and R19 (the readiness GET ends at `Speech:DownloadTimeout` on `TimeProvider`; the download client has no timeout of its own); in `specs/002-first-bulletin/contracts/writer-request.md` "Transport" (`NetworkTimeout` and `HttpClient.Timeout` infinite, SDK retries 0, each attempt ends at `Writer:CallTimeout` on `TimeProvider`) and "Health" (each poll ends at `Writer:CallTimeout` on `TimeProvider`) per plan: plan.md, plan: research.md, plan: contracts/writer-request.md (contradicts)
- [X] T271 Update `specs/002-first-bulletin/research.md` R21, first paragraph: at start, playout adopts every running-order file whose programme is not terminal while the programme gate, held from host start, stays held, and releases the gate once, when its start-up scan adopts nothing (before its start returns) or when it has ended the adopted programmes, as R24 and `src/LabRadio.Director.Host/Playout/PlayoutService.cs` (`StartAsync`, `ExecuteAsync`) do; remove "(taking the programme gate for each, R24)" per plan: research.md (contradicts)
- [X] T272 Delivery gate of Phase 11 Convergence: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T273 Review gate of Phase 11 Convergence: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Phase 11 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T272 runs again (constitution "Review gate for a phase")
- [X] T274 Commit of Phase 11 Convergence: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

## Phase 12: Convergence

- [X] T275 CRITICAL: Remove the real-time settle that decides the start-up clock-sync verdicts (constitution "Test timing": no real-time limit or speed assumption decides a pass): `tests/LabRadio.Tests/Support/ClockPump.cs` waits a real 5 ms (`Task.Delay(s_settle, …)`) and then advances fake time whether or not the code under test has created its next timer, and `tests/LabRadio.Tests/Startup/StartupChecksTests.cs` (its only user, lines 45, 64, 114, 132, 178, 201) asserts exact probe call counts and times (`probe.Calls.Count == 5`, `s_boot.AddSeconds(20)`), so a slow or busy volume changes the verdict; no production change: in `StartupChecksTests` use `TrackingTimeProvider` (`tests/LabRadio.Tests/Support/TrackingTimeProvider.cs`) and advance fake time only after the code under test has created the timer it waits on (`WaitForTimerAsync`/`AdvanceTimerAsync` with that timer's due time: `Clock:SyncPollInterval` for a poll, `Clock:SyncWait` for the hanging probe), ending when the start task completes (`Task.WhenAny` of the start task and the timer wait, no `Task.Delay`); the probe-cut timers of `StartupChecks` are tracked too, so wait on the poll timer by its due time together with the probe call count, not on the first tracked timer; every expected count, time and exception stays as it is; delete `tests/LabRadio.Tests/Support/ClockPump.cs` per Constitution "Test timing", FR-036, SC-017 (contradicts)
- [X] T276 CRITICAL: Apply the normal next-fetch rule when the daily request cap stops an attempt (spec Clarifications "Session 2026-12-16 (fetch cap)"; constitution VI, etiquette enforced in code): `CappedAsync` in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` returns the next UTC midnight and keeps the stored `next_fetch_at`, so after a robots.txt request or redirect hop sent at 23:50 UTC the next feed request goes out at 00:00, under the 30 min floor; tests first in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`, extending the existing cases rather than adding parallel ones: in `FetchFeedAsync_RedirectHops_CountAgainstCapAsync` (row seeded 19, the hop capped) run at 23:50 UTC with `FixedRandom(0)` (jitter factor 0.9, interval 162 min): the returned next fetch and the stored `next_fetch_at` are 02:32 UTC the next day (literal); a row with `feed_floor` 14400 s gives 03:50 UTC (the floor above the jittered interval); `FetchFeedAsync_TwentyRequestsToday_SendsNoRequestAsync` at 10:00 UTC also asserts the stored `next_fetch_at` is the next UTC midnight (the later of the two); then in `CappedAsync` set next = the later of the next UTC midnight and now + `Max(Jittered(), floor)` (the rule of every other path) and store it as `NextFetchAt` per FR-002, FR-003, US3/AC5, Constitution VI (partial)
- [X] T277 CRITICAL: Use the WAV extension constant in the lead-in file name: `src/LabRadio.Director.Host/Playout/SilenceWav.cs` writes `$"lead-in-{samples}.wav"`, a second use of the state-root audio extension that `StateRootPaths.WavExtension` declares (constitution "Literals and constants": a literal's second use promotes it; the constant exists); build the name with `StateRootPaths.WavExtension`; no behaviour change, the existing tests in `tests/LabRadio.Tests/Playout/` stay green unchanged per Constitution "Literals and constants" (contradicts)
- [X] T278 CRITICAL: Declare each contract literal that a test class uses more than once as one test-local constant, as `RunningOrderExecutorTests` (`RunningOrdersFolder`) and `DevelopmentTriggerTests` (`Route`) already do (constitution "Literals and constants"; the scan does not see literals in test classes): `tests/LabRadio.Tests/Source/ItemStoreTests.cs` (`"items.json"` lines 59, 81, 196, 222 and `"source"` lines 32, 195), `tests/LabRadio.Tests/Workflow/SelectFilterTests.cs` (`"items.json"` lines 192, 199), `tests/LabRadio.Tests/Programme/PreparationCounterTests.cs` (`"programmes"` lines 153, 157, 158 and `".preparation.json"` lines 153, 158), `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs` (`"as-run"` and `"as-run.jsonl"` lines 276, 342), `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs` (`"/control/prepare"` lines 218, 294), `tests/LabRadio.Tests/Director/DirectorStartTests.cs` (`"audio"` lines 53, 54), `tests/LabRadio.Tests/Writer/RecordingChatClientTests.cs` (the replay-record field names `"key"`, `"response"`, `"reasoning"`, `"finish_reason"`) and `tests/LabRadio.Tests/Writer/WriterPromptTests.cs` (the prompt hash, lines 20 and 50), `tests/LabRadio.Tests/Storage/AtomicFileTests.cs` (`"items.json"` lines 71, 95, 135 and `"source"`, `"mainichi-en"` lines 124, 135), `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostHttpTests.cs` (`"speech"` and `"audio"` lines 160, 193; GPL-3.0-or-later project, its own header); in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs` (lines 373–374, 400–401) and `tests/LabRadio.Tests/Writer/ModelServerHealthTests.cs` (lines 99, 118), which feed configuration and pin no key, use the production constants `ProgrammeSettings.NewsBudgetKey` and `WriterSettings.HealthWaitKey`; values stay literal in the constants; `"running-orders"` in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs` (5 uses), `tests/LabRadio.Tests/Programme/FailureCaseTests.cs` (2) and `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs` (2, one in `OrderPath`) becomes a test-local `RunningOrdersFolder` in each class, as in `RunningOrderExecutorTests`; no assertion helper (decided); no expected value changes per Constitution "Literals and constants" (contradicts)
- [X] T279 Complete the SC-003 name and overlap cases with their missing pass rows: tests only, the rules already behave so: in `tests/LabRadio.Tests/Gate/NameRuleTests.cs` pass rows in `Check_CapitalisedPart_PassesOnlyWhenTheSourceAllowsIt` with brief `The dock opened.` and title `The Mainichi: dock opens` (verdict pass, token null) and title `mainichiexample: dock opens` (verdict pass, token null), and a drop row in `Check_SourceNameOrDomain_DropsAsName` with brief `Mainichiexample reports the dock opened.` and title `Mainichiexample: dock opens` (rule `name`, token `Mainichiexample`), so the domain, like the source name, is shown to drop even when the source set holds it; in `tests/LabRadio.Tests/Gate/OverlapRuleTests.cs` a pass case where the brief and the title share one run of 7 words that holds a name (for example brief `Officials in Osaka said the new dock opened today.` and a title holding `in Osaka said the new dock opened`): verdict pass, `OverlapScore` 7 (literals) per SC-003, FR-015, FR-016 (partial)
- [X] T280 Prove that a 304 leaves the item store unchanged: test only, in `tests/LabRadio.Tests/Source/FeedSourceServiceTests.cs`: the fake feed server answers 200 with the fixture feed, then 304 to the conditional GET; the test asserts the conditional request was sent, then waits for the service's next delay timer (`TrackingTimeProvider.WaitForTimerAsync`), so a merge after the 304 would already have run; then the bytes of `source/mainichi-en/items.json` (literal path) equal the bytes after the first per US3/AC2, SC-006 (partial)
- [X] T281 Accept only the documented duration forms: `TryDuration` in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs` uses `TimeSpan.TryParse`, which reads a bare number as days and `hh:mm` as hours and minutes, so `LabRadio__Feed__MaxItemAge=2` starts with 2 days where `specs/002-first-bulletin/contracts/configuration.md` (lines 7–8) gives `hh:mm:ss`; tests first in `tests/LabRadio.Tests/Director/FeedSettingsTests.cs` (`Start_EachInvalidValue_Exits78AndNamesOnlyKeyAsync`): rows `LabRadio:Feed:MaxItemAge` = `2` and `02:00` each stop start-up with exit 78 and one log line that names the key (literal), never the value; `1.12:00:00` and `00:00:00` stay accepted; then `TryDuration` uses `TimeSpan.TryParseExact` with the invariant culture and the four custom forms `hh\:mm\:ss`, `d\.hh\:mm\:ss`, `hh\:mm\:ss\.FFFFFFF` and `d\.hh\:mm\:ss\.FFFFFFF` (`[d.]hh:mm:ss[.fff]`; the constant format `c` would read `2` as 2 days and `00:05` as 5 minutes), so a value without `:` or without seconds is refused; in `contracts/configuration.md` write the form as `[d.]hh:mm:ss[.fff]` (invariant culture) and change each bare `0` value (the `EntryGap` and `IdleGapLimit` rows, lines 25 and 80) to `00:00:00`; in `deploy/labradio.env.example` change the `0` comment (line 39) the same way; check every duration in the env sample, `deploy/README.md` and the test configs against the new form; in `deploy/README.md` §4 add one note: durations use `[d.]hh:mm:ss`, a bare number or `hh:mm` stops start-up with exit 78 naming the key, so check the board's env file before deploying this release (`0` becomes `00:00:00`) per FR-039, plan: contracts/configuration.md (contradicts)
- [X] T282 Update `specs/002-first-bulletin/quickstart.md` §2: the source service runs in every writer mode, so a workstation replay run against the real feed URL fetches and merges live items, which lead `Select`'s list and drop as replay misses; state that the replay run sets `LabRadio__Feed__Url` to an https URL in the documentation domain (for example `https://mainichi.example/rss`, the form of `TestGate.FeedHost`, so the gate's bound host names match a live run), so robots.txt is unreachable, no feed request is sent and the hand-written item store stays as it is per plan: quickstart.md (contradicts)
- [X] T283 Update `specs/002-first-bulletin/research.md` R10 decision sentence to the code: `RestatementGate.Check(brief, sourceTexts)` → `GateCheck`, with the source name and the feed host bound at construction, and `GateCheck.ToResult(programme_id, feed_id, at)` makes the `GateResult` row that `GateResultLog` appends (`src/LabRadio.Director.Host/Gate/RestatementGate.cs`) per plan: research.md (contradicts)
- [X] T287 Update the plan documents to the cap rule (spec Clarifications "Session 2026-12-16 (fetch cap)"): `specs/002-first-bulletin/data-model.md` `FetchState.next_fetch_at` sources add "or the cap: the later of the next UTC midnight and the normal next fetch", and its transitions add the cap reached inside an attempt (robots.txt request or redirect hop); `specs/002-first-bulletin/research.md` R14 states the same rule beside the daily cap; `contracts/state-root.md` only if it states the fetch-state rules per FR-002, FR-003, plan: data-model.md, plan: research.md (partial)
- [X] T288 Update `specs/002-first-bulletin/tasks.md` Traceability rows: FR-002 (+T276), FR-003 (+T276), FR-015 and FR-016 (+T279), FR-036 (+T275), FR-039 (+T281), SC-003 (+T279), SC-006 (+T276, T280), SC-017 (+T275) per plan: tasks.md (partial)
- [X] T284 Delivery gate of Phase 12 Convergence: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T285 Review gate of Phase 12 Convergence: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Phase 12 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason in the implement report; then T284 runs again (constitution "Review gate for a phase")
- [X] T286 Commit of Phase 12 Convergence: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

## Phase 13: Convergence

- [X] T289 CRITICAL: State the fetch-etiquette tests in behaviour, not by case number: in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs` rewrite the class summary ("The 14 fetch-etiquette cases") and every doc comment that starts "Case N:" or "Cases N and M:" so it states the behaviour in its own words, and remove "(Decided 2026-12-15)" (line 155); then extend `CommentReferenceScanner` in `tests/LabRadio.Tests/Conventions/CommentReferenceScanTests.cs` with `\b(?i:cases? \d+)\b` and `\bDecided \d{4}-\d{2}-\d{2}\b`, with planted rows `/// Case 3: the next fetch ...` and `// (Decided 2026-12-15)` reported and a clean row (`// a switch case`) not reported; the repository scan stays green after the rewrite; no production change per Constitution "Comments" (contradicts)
- [X] T290 CRITICAL: Declare each speech-host contract value once: in `src/LabRadio.Speech.Host/Assets/AssetManifest.cs` the wire field `"sha256"` (lines 48 and 53) becomes one private constant used by both reads; in `src/LabRadio.Speech.Host/Hosting/AgentCardFactory.cs` the skill id and the skill name (lines 34–35, both `"speak"`) become two separate constants (distinct contract values with equal text, kept apart from `SpeechEnvelope.SpeakOp`); GPL-3.0-or-later headers stay, no speech-host type moves into the contracts project (AGENTS.md L.3); no behaviour change: the literal pins in `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostHttpTests.cs`, `tests/LabRadio.Speech.Host.Tests/Assets/AssetCheckTests.cs` and `tests/LabRadio.Tests/Deploy/AssetManifestFormatTests.cs` stay green unchanged per Constitution "Literals and constants" (contradicts)
- [X] T291 Keep a last-good-bulletin entry above the segment limit out of the running order, as `RunningOrderExecutor.ContinuityAsync` already does for a phrase-index entry: tests first in `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`: a stored bulletin 1 h old with valid WAVs and one `news_item` entry of `seconds` 61 under a `SegmentLimit` of `00:01:00` gives `omitted` with the fresh-failure reason (literal) and leaves `news/last-good-bulletin.json` unchanged; the same bulletin with every entry at most 60 s still gives `fallback`; then in `src/LabRadio.Director.Host/News/LastGoodBulletin.cs` `ResolveAsync` treats an entry with `seconds` ≤ 0 or above `SegmentLimit` like a missing WAV, with one warning that names `DirectorSettings.SegmentLimitKey` and never the text; update the `LastGoodBulletinStore` constructions in the tests per data-model: `RunningOrderEntry.seconds`, FR-024 (partial)
- [X] T292 Add the operator note for a stopped source to `deploy/README.md` §4, beside the note for an unreadable item store: a 403 or 451 from the feed host stops the source across restarts; `Select` then gets an empty list, so news takes the last good bulletin or is omitted; to resume, stop the director, delete `source/hosts/<feed-host>.json` under the state root (the daily count and the robots.txt cache start again) and start the director; document only, `FetchFeedAsync_StopStatus_StopsAndStaysStoppedAfterRestartAsync` already proves the stop survives a restart per plan: contracts/state-root.md, US3/AC4 (missing)
- [X] T293 Update `specs/002-first-bulletin/tasks.md` Traceability rows: FR-002 (+T292), FR-024 (+T291) per plan: tasks.md (partial)
- [X] T294 Delivery gate of Phase 13 Convergence: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T295 Review gate of Phase 13 Convergence: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Phase 13 diff, against its tasks in `specs/002-first-bulletin/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/002-first-bulletin/tasks.md`, or rejected with a one-line reason
- [X] T296 Commit of Phase 13 Convergence: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

## Phase 14: Follow-ups of US6 part 8b

- [X] T297 Remove the timer race in `RunAsync_WrittenOutcome_IsAiredByPlayoutAsync` (`tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`): the run's 15 min backstop and playout's wait for the start have the same due time and the backstop is always created first; the test takes the backstop's timer without advancing, then advances by playout's own timer, so the advance cannot run before playout has set its timer (a delivery-gate run hung on it for the 30 min session timeout); no production change per Constitution "Test timing" (contradicts)
- [ ] T298 Amend `docs/ideas/lab-radio.md` §3.5 "Playout" ("no drop-in"): allow one unit drop-in per host that orders the unit after the mount of the volume that holds its state root (`RequiresMountsFor=<state-root>`), as `deploy/README.md` §4 describes; decided 2026-12-17 (M1 exit record §8) per plan: deploy (contradicts)
- [ ] T299 Decide how development and board checks get news items without waiting for the fetch schedule: more feeds, or a development mode (re-air aired items in a development run, a development source fed from recorded items in the state root, or the replay store as an item source); M1 exit record §7; a decision for the M2 specification, no change in M1 per plan: Risks (missing)
