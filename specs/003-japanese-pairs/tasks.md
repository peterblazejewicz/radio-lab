---

description: "Task list for M2 Japanese pairs"
---

# Tasks: M2 Japanese pairs

**Input**: Design documents from `specs/003-japanese-pairs/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first; AGENTS.md A.5). In each phase the test tasks
come before the implementation tasks they cover; each test is written first and fails before its
code. `dotnet test` needs no board, audio device, model server, FFmpeg or network (FR-026,
SC-014). Test style follows the constitution "Test style": `public sealed` classes,
`Subject_Condition_Expected` names with the `Async` suffix where a method returns `Task` or
`ValueTask`, and `// Arrange`, `// Act`, `// Assert` comments. "Test timing": no real-time limit
decides a pass; a wait ends on its condition or a signal from the code under test; time inside the
code under test comes from a fake `TimeProvider`.

**Rules for every task**: `cupid:guard` runs before the first edit (`.specify/extensions.yml`);
check each MAF, A2A and .NET API against the pinned package (AGENTS.md A.3); read the vendored
`agent-framework-builder-dotnet` skill before a MAF pattern, package or API is chosen
(`StatefulExecutor`, state scopes, edges) and check it against the pinned 1.29.0 packages (A.6);
SPDX headers on every source file, Apache-2.0 in both new projects (L.4); no file in the speech
host or its tests and no reference to them (L.2, plan.md "Structure Decision"); every time value
through `TimeProvider` (constitution IV); "Literals and constants": one constant per contract value,
configuration key and policy constant (FR-023: 5 pairs, the level filter 20, -16 LUFS, -1.5 dBTP;
plan constants: the -1.6 dBTP gain cap, the 8 s crawl-delay floor, the decode input format `mp3`, the protocol list `file` and the 60 s decode limit, the -50 dB trim threshold with
50 ms kept, the 262,144 and 4,096 character bounds, the 512-character logged standard-error tail,
the -70 LUFS gate) in the type that owns it,
literals in contract tests, production constants in test support code, exact integer expected
values; "Comments": behaviour in own words, no planning or rule identifiers; no lab value in a
tracked file (AGENTS.md 3, 4, 9); no Tatoeba sentence, recording or contributor name in a fixture,
test, log sample or document: invented ids (`9000001` up) and invented placeholder text (L.6, 6.1,
6.4); `dotnet format LabRadio.slnx` before staging (A.7).

**Refactor rule (Phase 2)**: the source-independent M1 code moves into `LabRadio.Shared` with no
behaviour change, before any new behaviour; the M1 suite passes before (T001) and after (T019); in a
moved M1 test only namespaces, `using` lines and type names change, and the director cases of
`AtomicFileTests.cs` move unchanged into a new file (T015) (research.md R2 "Order").

**Citations**: `data-model.md` `Entity.field` names the data-model.md heading in PascalCase:
`PairRecord`, `SegmentResult`, `SegmentEntry` (the "`SegmentEntry` of a pair" paragraph), `Slots`,
`RunningOrderEntry`, `AsRunEntry`, `ProgrammeOutcome`, `ClipFetchState` ("Clip fetch state"),
`JoinCounts` ("Join counts"), `ImportLog` ("Import log records": `ImportLog.<event>`), `ExportRows`
("Export rows"), `ClipLife` ("Clip life"); "Candidate and choice" and "Pair pool" are cited by their
headings.

**Counted cases**: each counted case of SC-004 (15), SC-008 (10), SC-009 (5), SC-010 (30) and SC-013
(12) has exactly one test task, named "SC-0nn case n (label)", and its own test; one task may hold
several cases of one criterion (SC-004 cases 10, 11 and 12 in the pool reader task of US1). SC-004
cases 2, 3, 7, 8 and 10–14 and SC-008 cases 1–4 and 7–9 are written in US1 with the behaviour they
pin, so they fail first; US3 adds SC-004 cases 1, 4, 5, 6, 9 and 15. A counted case that pins behaviour built in an earlier phase passes when
written (as the M1 counted failure cases did); its behaviour had its own failing test in that phase.

**Board and workstation checks**: a task whose description starts with "Board check (stop)" needs
the director board; one that starts with "Workstation check (stop)" needs the workstation, the
network or the operator. `/speckit-implement` stops at it until its result is in the M2 exit record
`docs/experiments/<date>-m2-exit.md`. Neither is part of `dotnet test` (constitution III).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an open task)
- **[Story]**: US1 (pairs after the news, with the fallbacks), US2 (offline import), US3 (seeded
  rotation), US4 (pool failures and failure cases), US5 (board exit checks)

---

## Phase 1: Setup (shared library project, director keys)

**Purpose**: the shared library project and the three new director keys with the new budget-sum
check (plan.md "Implementation order" step 1; SC-013 cases 1–5). No commit of its own: Setup is
committed with Foundational (constitution "Delivery cadence").

- [X] T001 Baseline of the refactor: on the branch head before any M2 code edit run `dotnet build LabRadio.slnx` and `dotnet test`; record the passed-test count in the implement report; T019 compares against it (research.md R2 "Order")
- [X] T002 Create `src/LabRadio.Shared/LabRadio.Shared.csproj` (`Microsoft.NET.Sdk`, `net10.0`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />` as `src/LabRadio.ServiceDefaults/LabRadio.ServiceDefaults.csproj` has, a `ProjectReference` to `src/LabRadio.Contracts/LabRadio.Contracts.csproj`; no package; no `InternalsVisibleTo`, its types are public, research.md R2); add it to `LabRadio.slnx`; reference it from `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj` and `tests/LabRadio.Tests/LabRadio.Tests.csproj`; no reference to the speech host (AGENTS.md L.2; `tests/LabRadio.Tests/Licensing/GplIsolationTests.cs` covers the new project); `dotnet build LabRadio.slnx` 0 warnings

### Tests for configuration (write first, must fail) ⚠️

- [X] T003 [P] SC-013 case 1 (missing pairs budget) in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs`: `LabRadio:Programme:PairsBudget` missing stops start-up with exit 78 and one log line that names the key (literal), never the value (FR-023)
- [X] T004 SC-013 case 2 (missing pair pause) in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs`: `LabRadio:Programme:PairPause` missing, same assertions (FR-023)
- [X] T005 SC-013 case 5 (budget sum) in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs`: with `NewsBudget` 00:10:00, `PairsBudget` 00:02:00 and `RunningOrderBudget` 00:03:00, a `PreparationLead` of 00:15:00 (equal to the sum) stops start-up with exit 78 and names `LabRadio:Programme:PreparationLead` (literal); 00:15:01 starts (FR-023; contracts/configuration.md "Checks with the start values")
- [X] T006 Range tests in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs` (contracts/configuration.md "Director host: new keys"): `PairsBudget` 00:00:29, 00:30:01 and a value not above `LabRadio:Speech:CallBudget`, and `PairPause` 00:00:10.001 and a bare number each stop start-up and name the key; `PairsBudget` 00:00:30 (in that row `LabRadio:Speech:CallBudget` is set to 00:00:20, because `PairsBudget` must be greater than `CallBudget` and the test host's `CallBudget` is 00:00:30) and 00:30:00, and `PairPause` 00:00:00 and 00:00:10 are accepted
- [X] T007 [P] SC-013 case 3 (missing Tatoeba gain) in `tests/LabRadio.Tests/Director/PlayoutSettingsTests.cs`: `LabRadio:Playback:Gain:Tatoeba` missing stops start-up with exit 78 and names the key (literal) (FR-019, FR-023)
- [X] T008 SC-013 case 4 (positive Tatoeba gain) in `tests/LabRadio.Tests/Director/PlayoutSettingsTests.cs`: `0.1` stops start-up and names the key; `-40.1` stops it too; `0` and `-40` are accepted (FR-019)

### Implementation for configuration

- [X] T009 [P] Tatoeba gain in `src/LabRadio.Director.Host/Configuration/PlayoutSettings.cs`: one key constant `LabRadio:Playback:Gain:Tatoeba`, the property, Populate and the validator (−40 to 0 dB, the rule of `Gain:Speech`) so T007 and T008 pass
- [X] T010 [P] Pairs keys in `src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs`: key constants `LabRadio:Programme:PairsBudget` and `LabRadio:Programme:PairPause`, properties, ranges, `PairsBudget` greater than `Speech:CallBudget`, and the budget-sum invariant `PreparationLead` > `NewsBudget` + `PairsBudget` + `RunningOrderBudget` (research.md R16) so T003, T004, T005 and T006 pass
- [X] T011 Test configuration: add the three keys through the production constants to `tests/LabRadio.Tests/Support/DirectorTestHost.cs` (`ValidConfig`: `PairsBudget` 00:01:00, `PairPause` 00:00:03, Tatoeba gain -9) and keep its `PreparationLead` at 00:15:00, because the M1 tests assume a 15-minute lead in their timer waits and schedule times: the budget sum 10 + 1 + 3 = 14 minutes stays under the lead, and 1 minute is above the test host's 30 s `CallBudget`; the deploy values 20 minutes and 2 minutes come from the environment file (US5a); search `PreparationLeadKey`, `NewsBudgetKey` and `RunningOrderBudgetKey` under `tests/` for any other configuration that must hold the new sum; the M1 suite stays green (depends on T009, T010)

**Checkpoint**: `dotnet build` 0 warnings; the settings tests pass

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: the move of the source-independent M1 code into `LabRadio.Shared` under the M1 tests
(storage, fetch etiquette core, strict readers, process runner), then the contract additions
(`PairRecord`, enum members, `content_omitted`) and the as-run reader's filter by entry kind
(plan.md "Implementation order" step 1; research.md R2, R7, R9).

**⚠️ CRITICAL**: no user story work can begin until this phase is complete

### Guards for the move (write first) ⚠️

- [X] T012 [P] SC-013 case 9 (M1 running order) in `tests/LabRadio.Tests/Playout/M1RunningOrderTests.cs` with `PlayoutRig` and `ScriptedAudioPlayer`: a hand-written literal running order in the M1 form (ident, date line, attribution, news item, sign-off; no pair entry) written to `running-orders/<programme_id>.json` is read and aired as M1 airs it: the same plays, volumes and gaps and one `ended` `played` record per entry; it passes on the M1 code when written, as a regression guard, and stays green through the move and through the playout change of T075 (FR-022, US1 scenario 5)
- [X] T013 [P] Fetch-state guard in `tests/LabRadio.Tests/Source/FetchStateStoreTests.cs`: a literal `source/hosts/<feed-host>.json` in the M1 form (`stop_reason` `http_403`, a robots cache, validators, request count, feed floor) reads back through `FetchStateStore` with every field, and `FetchEtiquette` sends 0 requests for it; it passes on the M1 code and after T016 and T017, so a stored stop survives the deploy (research.md R2 "What stays per source")
- [X] T014 [P] Sink-scan rows in `tests/LabRadio.Tests/Conventions/SinkAccessScanTests.cs`: Theory rows `src/LabRadio.Shared/Processes/IProcessRunner.cs` and `src/LabRadio.Shared/Processes/ProcessRunner.cs` with `IProcessRunner` are clean, `src/LabRadio.Shared/Storage/AtomicFile.cs` with `IProcessRunner runner` is a violation; red until T018 (research.md R13)

### Move (no behaviour change)

- [X] T015 Move storage: `src/LabRadio.Director.Host/Storage/AtomicFile.cs`, `src/LabRadio.Director.Host/Storage/JsonLines.cs` and `src/LabRadio.Director.Host/Storage/StateJson.cs` to `src/LabRadio.Shared/Storage/` (public types, namespace `LabRadio.Shared.Storage`, bodies unchanged); the `*.tmp` sweep loop of `src/LabRadio.Director.Host/Storage/TempFileCleanup.cs` becomes one shared method in `src/LabRadio.Shared/Storage/AtomicFile.cs` that takes a root, and `TempFileCleanup` calls it and keeps its `.part` sweep; `StateRootPaths` and `TempFileCleanup` stay in the director; move `tests/LabRadio.Tests/Storage/JsonLinesTests.cs` to `tests/LabRadio.Tests/Shared/Storage/JsonLinesTests.cs` and the generic cases of `tests/LabRadio.Tests/Storage/AtomicFileTests.cs` to `tests/LabRadio.Tests/Shared/Storage/AtomicFileTests.cs`; the cases that need director types (the `.part` sweep through `AudioDownloader`, the item-store path) move, bodies unchanged, to a new file `tests/LabRadio.Tests/Storage/TempFileCleanupTests.cs` (none exists today); update every `using` of a moved type (search `AtomicFile`, `JsonLines`, `StateJson` under `src/` and `tests/`) (depends on T002)
- [X] T016 Move robots.txt: `src/LabRadio.Director.Host/Source/RobotsTxt.cs` to `src/LabRadio.Shared/Fetch/RobotsTxt.cs`, and `RobotsStatus` and `RobotsCache` out of `src/LabRadio.Director.Host/Source/FetchStateStore.cs` to `src/LabRadio.Shared/Fetch/RobotsCache.cs` (public, namespace `LabRadio.Shared.Fetch`); `FetchState` keeps its JSON form; move `tests/LabRadio.Tests/Source/RobotsTxtTests.cs` to `tests/LabRadio.Tests/Shared/Fetch/RobotsTxtTests.cs`; T013 stays green (depends on T015)
- [X] T017 Move the fetch core out of `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` into `src/LabRadio.Shared/Fetch/`: `UserAgent.cs` (the format `LabRadio/<major.minor.patch> (+<info-url>)` and the product token `LabRadio`, now `FetchEtiquette.UserAgent` and `FetchEtiquette.ProductToken`), `RetryAfter.cs` (delta or date, the 24 h cap), `Backoff.cs` (the doubling step, the 24 h cap), `StopReasons.cs` (`http_403`, `http_451`), the 24 h robots.txt read age beside `RobotsCache`, and `EtiquetteSender.cs` (one GET: redirects followed by hand under a given limit, `https` only, same host; the body read under a size cap with a counting stream; each request, headers and body, ending at a given timeout on `TimeProvider`; a hook called before every request, robots.txt and each redirect hop included, that may wait, count or refuse); `FetchEtiquette` keeps the interval, floor, jitter, conditional GET, gzip, the daily cap (through the hook), the feed parse and `FetchState` on the shared sender; move `tests/LabRadio.Tests/Source/UserAgentTests.cs` to `tests/LabRadio.Tests/Shared/Fetch/UserAgentTests.cs`; `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`, `FetchLimitsTests.cs` and `FeedSourceServiceTests.cs` stay and pass with namespace changes only (research.md R2) (depends on T016)
- [X] T018 Move the process runner: `IProcessRunner` and `ProcessRunner` (with its 4,096-character output bound) from `src/LabRadio.Director.Host/Playout/IProcessRunner.cs` to `src/LabRadio.Shared/Processes/IProcessRunner.cs` and `src/LabRadio.Shared/Processes/ProcessRunner.cs` (public, namespace `LabRadio.Shared.Processes`); update every user (search `IProcessRunner`: `src/LabRadio.Director.Host/Playout/PwPlayPlayer.cs`, `src/LabRadio.Director.Host/Startup/TimedatectlTimeSyncProbe.cs`, `src/LabRadio.Director.Host/DirectorApp.cs`, `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs`, `tests/LabRadio.Tests/Support/PlayoutRig.cs`, the probe and player tests); move `tests/LabRadio.Tests/Playout/ProcessRunnerTests.cs` to `tests/LabRadio.Tests/Shared/Processes/ProcessRunnerTests.cs`; add the two shared files to the allow-list of `tests/LabRadio.Tests/Conventions/SinkAccessScanTests.cs` so T014 passes (depends on T014, T015)
- [X] T019 Refactor gate: `dotnet build LabRadio.slnx` 0 warnings; `dotnet test` passes with the T001 count plus the new tests of T012, T013 and T014; `git diff -M --stat` shows each moved file as a rename, and the moved M1 tests differ only in namespaces, `using` lines and type names; the one allowed split is T015's: the director cases of `tests/LabRadio.Tests/Storage/AtomicFileTests.cs` in the new `tests/LabRadio.Tests/Storage/TempFileCleanupTests.cs` with unchanged bodies (depends on T015, T016, T017, T018)
- [X] T020 [P] Sender tests in `tests/LabRadio.Tests/Shared/Fetch/EtiquetteSenderTests.cs` with `FakeFeedServer` and `FakeTimeProvider`, pinning the moved sender for its second consumer: a redirect chain within the limit is followed by hand, each hop a request; a hop to another host or to `http` is refused before any request to it; a body over the cap is refused; a hanging response ends at the given timeout on the fake clock; the hook is called before every request (robots.txt and each hop included), and a refusing hook sends nothing (research.md R2) (depends on T017)

### Tests for contracts and the as-run reader (write first, must fail) ⚠️

- [X] T021 [P] Enum texts in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs`: Theory rows with literals `pair_japanese`, `pair_english` (`EntryKind`), `pairs` (`SegmentKind`), `pool_unavailable`, `no_candidates`, `english_failed` (`SegmentReason`) and `content_omitted` (`AsRunReason`); the `news_omitted` rows stay, so an older record still reads (FR-018, FR-024)
- [X] T022 [P] SC-013 case 6 (`PairRecord` round trip) in `tests/LabRadio.Tests/Contracts/PairRecordTests.cs`: a literal line in the form of contracts/state-root.md "`pairs/pool.jsonl`" (invented ids and placeholder text) round-trips through `RecordJson.Options` with every field and reads through `StateJson.Options`; a line without one required field throws `JsonException` (FR-024)
- [X] T023 SC-013 case 7 (pairs `SegmentResult` round trip) in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs`: a pairs `SegmentResult` with a `pair_japanese` and a `pair_english` `SegmentEntry` (credit, `ref_ids` [`"9000001"`]) round-trips with literal JSON (FR-024)
- [X] T024 SC-013 case 8 (`RunningOrder` with pair entries round trip) in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs`: the two entries of contracts/state-root.md "`running-orders/<programme_id>.json` (pair entries)" inside a `RunningOrder` round-trip with literal JSON (FR-024)
- [X] T025 [P] As-run reader tests in `tests/LabRadio.Tests/Playout/AsRunLogTests.cs`: an `ended` `played` `pair_japanese` record with ref id `9000001` is in neither `PlayedItemIds` nor `AiredItemIds`, and `news_item` records still are; `PairAirings(scheduledOnly: true)` counts, per pair id, the `ended` `played` `pair_japanese` records under scheduled ids only, `PairAirings(scheduledOnly: false)` under every run; a `pair_english` record with the same ref id and a `skipped` or `failed` record are not counted; ids and counts as literals (FR-021; research.md R9; data-model.md "Candidate and choice")

### Implementation for Foundational

- [X] T026 [P] Contract members: `PairJapanese` and `PairEnglish` in `EntryKind` (`src/LabRadio.Contracts/RunningOrder.cs`); `Pairs` in `SegmentKind`, and `PoolUnavailable`, `NoCandidates`, `EnglishFailed` in `SegmentReason`, whose doc becomes "segment failure" (`src/LabRadio.Contracts/SegmentResult.cs`); `ContentOmitted` in `AsRunReason`, with `NewsOmitted` documented as written only by earlier builds (`src/LabRadio.Contracts/AsRunEntry.cs`; plan.md Complexity Tracking); no new field on any M1 record (data-model.md `SegmentResult.kind`, `SegmentResult.reason`, `RunningOrderEntry.kind`, `AsRunEntry.kind`, `AsRunEntry.reason`) so T021, T023 and T024 pass
- [X] T027 [P] `src/LabRadio.Contracts/PairRecord.cs`: positional record, every parameter required, XML docs, ids `long` (data-model.md `PairRecord.pair_id`, `PairRecord.ja`, `PairRecord.en`, `PairRecord.en_id`, `PairRecord.audio_id`, `PairRecord.audio_key`, `PairRecord.seconds`, `PairRecord.ja_length`, `PairRecord.source_url`, `PairRecord.credit`, `PairRecord.text_licence`, `PairRecord.audio_licence`, `PairRecord.loudness_lufs`, `PairRecord.true_peak_dbtp`); the level filter 20 is one public constant here, used by the import's join and the director's candidate check (FR-023: one declaration for both assemblies) so T022 passes
- [X] T028 `src/LabRadio.Director.Host/Playout/AsRunReader.cs`: `PlayedItemIds` and `AiredItemIds` take only `news_item` records; `PairAirings(bool scheduledOnly)` per research.md R9, the run kind from `ProgrammeIds.IsDevelopment` (data-model.md `AsRunEntry.kind`, `AsRunEntry.ref_ids`; `specs/002-first-bulletin/data-model.md` `AsRunEntry.outcome`) so T025 passes (depends on T026)
- [X] T029 Delivery gate of Setup and Foundational: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T030 Review gate of Setup and Foundational: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Setup and Foundational diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T029 runs again (constitution "Review gate for a phase")
- [X] T031 Commit of Setup and Foundational: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: the shared library carries storage, fetch core and process runner under green M1
tests; the contracts know pairs and `content_omitted`; the as-run reader counts pair airings

---

## Phase 3: User Story 1 - Hear 5 pairs after the news (Priority: P1) 🎯 MVP

**Goal**: the pairs executor on the edge news → pairs chooses up to 5 pairs and voices the English,
or falls back to Japanese clips only; `RunningOrderExecutor` becomes a
`StatefulExecutor<Slots, SegmentResult>` that keeps the news and pairs results across supersteps
and writes one `RunningOrder`, or skips with `content_omitted` only when news and pairs are both
omitted; playout airs the pairs unit; an M1 running order still airs (FR-008, FR-009, FR-011 to
FR-020, FR-022, FR-025; plan.md step 2).

**Independent Test**: on the workstation, with a hand-written pool and generated clips in the state
root, the fake A2A speech server and a fake `TimeProvider`; no board, no Tatoeba data and no audio
device. Check the `RunningOrder` file, the two `SegmentResult`s and the as-run log of the scripted
player.

### Tests for User Story 1 (write first, must fail) ⚠️

- [X] T032 [P] [US1] Generated test clips in `tests/LabRadio.Tests/Fakes/TestClips.cs` (FR-026, research.md R18): writes a `pcm_s16le` RIFF WAV of a given channel count (1 or 2), sample rate and sample count, its byte length exact from named parts (`44 + (channels * 2 * samples)`), and returns its lower-hex SHA-256; first used by T033, later by T084
- [X] T033 [US1] Pool seed in `tests/LabRadio.Tests/Support/PairPoolSeed.cs`: writes hand-written `PairRecord`s (invented ids `9000001` up, invented placeholder text of a chosen code-point length, `source_url` and `credit` on `https://tatoeba.example` with the placeholder contributor `<contributor>`) to `pairs/pool.jsonl` with `RecordJson.Options`, and each record's clip from T032 to `audio/<audio_key>.wav`, `audio_key` its SHA-256; options leave a clip out, write a clip with a wrong RIFF size, or add an unreadable line (depends on T032)
- [X] T034 [P] [US1] In `tests/LabRadio.Tests/Fakes/FakeWorkflowContext.cs`: a value queued in the private scope (`scopeName` null) by one `HandleAsync` call is read by the next call on the same context, as the 1.29.0 `StateManager` publishes queued state at the end of a superstep (research.md R3); outputs are recorded per call, so a test sees that a call yielded nothing
- [X] T035 [US1] Pairs support in `tests/LabRadio.Tests/Support/ProgrammeRig.cs`: seed a pool through T033; create the pairs executor; send a news result and then a pairs result to one `RunningOrderExecutor` through one `FakeWorkflowContext`; it wires the fakes of FR-026 that M1 already has: `TrackingTimeProvider` (the fake `TimeProvider` of the pairs budget and the speech timeouts) and `FakeSpeechServer` (the fake A2A speech server; its recorded `speak` texts serve SC-012) (depends on T033, T034)
- [X] T036 [P] [US1] SC-004 cases 10 (over length 20), 11 (no clip) and 12 (unreadable record), and the pool reader tests, in `tests/LabRadio.Tests/Pairs/PairPoolTests.cs` with T033: readable records with clips are candidates; one row per readability rule: a line that does not parse, a record without a field, an empty `ja`, an empty `en`, `ja_length` 0, `seconds` 0, an `audio_key` that is not 64 lower hex, and a second record with the same `pair_id` are each skipped and counted, their content not logged; case 12: a record without `en` is no candidate and the others still are; case 10: a readable record with `ja_length` 21 is no candidate; case 11: a record whose `audio/<audio_key>.wav` is missing is no candidate; a clip with a wrong RIFF size is no candidate either, and the count of missing or invalid clips is logged; the read result tells a missing file, a read error and a file with no readable line apart from a readable pool (FR-009; contracts/state-root.md "Write and read rules"; data-model.md `PairRecord`, "Candidate and choice")
- [X] T037 [P] [US1] SC-004 case 2 (next count fills) and the selection tests in `tests/LabRadio.Tests/Pairs/PairSelectionTests.cs`: one test pins the 5 chosen `pair_id`s in air order for a hand-written pool of 12 equal-count pairs and a fixed `programme_id`, as literals computed once at test-writing time with an independent tool (`sha256sum` or Python `hashlib`); one test pins one `rank` as a literal 64-hex value; case 2: with 3 candidates at count 0, 4 at count 1 and 5 at count 2, all 3 and 2 of the 4 by rank are chosen, none from count 2; the pool in any order gives the same result (research.md R6; FR-009, FR-011)
- [X] T038 [US1] SC-004 case 3 (air order) in `tests/LabRadio.Tests/Pairs/PairSelectionTests.cs`: shortest `ja_length` first, equal lengths by numeric `pair_id`: the pool holds pairs of equal `ja_length` with ids of different digit counts (`9999999` and `10000000`), so ordinal text order and numeric order differ, and `9999999` airs first (FR-009)
- [X] T039 [US1] Ready-path tests in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs` with T035, speech ready and 6 candidates: exactly one `SegmentResult`, kind `pairs`, status `ready`, no reason; 5 pairs in air order; per pair a `pair_japanese` entry (`audio_key` and `seconds` from the pool, `display_text` the `ja`, `credit` the pair's credit line, `ref_ids` [`pair_id` in invariant decimal]) then a `pair_english` entry (`audio_key` and `seconds` of the rendered English, `display_text` the `en`, the same credit and ref ids); one `speak` per pair with the `en` verbatim, one call at a time; a news result of each status (ready, fallback, omitted) starts the run; the window is read from the shared scope `programme`; literals (US1 scenario 1; FR-008, FR-012, FR-014, FR-015)
- [X] T040 [US1] SC-004 case 14 (0 candidates) and the omitted-path tests in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: a missing pool file, a read error and a file with no readable line each give `omitted`, `pool_unavailable`; case 14: a pool whose every record is over length gives `omitted`, `no_candidates`; an exception before the choice and an `OperationCanceledException` with the run token not cancelled (both through `FakeWorkflowContext.ReadFailure`) each give `omitted`, `executor_failed`; a cancelled run token propagates; every other case gives exactly one result and throws nothing; reasons as literals (US1 scenario 4; FR-008, FR-014; research.md R5 steps 2, 3, 8)
- [X] T041 [US1] SC-004 case 7 (scheduled airings hold back) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs` with T035: with `ended` `played` `pair_japanese` records of 5 pairs under a scheduled id, the next scheduled programme chooses none of them while other candidates have 0 airings (FR-009, US3 scenario 2)
- [X] T042 [US1] SC-004 case 8 (development airings ignored) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: `played` records under `<day>.1` leave a scheduled programme's choice as with an empty log (FR-010, US3 scenario 3)
- [X] T043 [US1] SC-004 case 13 (1–4 candidates) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: Theory rows with 1, 2, 3 and 4 candidates give `ready` with 1, 2, 3 and 4 pairs (FR-014)
- [X] T044 [US1] Log test in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs` with `ListLoggerProvider`: the pairs executor logs the counts, the chosen pair ids and the reason; no line holds a `ja`, an `en` or a credit text (FR-025; AGENTS.md 6.1; research.md R5)
- [X] T045 [P] [US1] SC-006 part 1 (slots) in `tests/LabRadio.Tests/Workflow/RunningOrderSlotsTests.cs` with T035, 3 of 3 runs with new executor instances: after the news result alone no output is yielded and no file exists under `running-orders/`; after the pairs result exactly one `RunningOrder` file and one `ProgrammeOutcome`; the pairs result first, then the news, gives the same; a second result of a filled kind is ignored with one log line and the build runs once; the state is under the key `slots` (literal) in the private scope; a new run starts with empty slots (US1 scenario 2; FR-016; data-model.md "Slots")
- [X] T046 [US1] SC-006 part 2 (pairs withheld) in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: the registered `Workflow` is replaced in the test's services by a hand-built workflow with the edges of `ProgrammeWorkflow` and a test pairs executor that emits nothing; one preparation writes 0 `RunningOrder`s and records the programme `skipped`, `workflow_failed`, 1 of 1, with no workflow error event (FR-016, research.md R3)
- [X] T047 [US1] Move the M1 cases of `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` to the two-message form: each case sends its news result and a pairs result (`omitted`, `no_candidates`, unless the case needs pairs) through one `FakeWorkflowContext` and reads the yielded `ProgrammeOutcome`; every expected value stays, except the omitted-news case of T049 (depends on T035)
- [X] T048 [US1] Build tests in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: news ready and 5 pairs ready give unit 0 the ident, the news units of M1, one pairs unit with the 10 pair entries in order, then the sign-off (FR-017); `gain_db` -9 (the Tatoeba gain) on each `pair_japanese` and the speech gain on every other entry (FR-019); `gap_after` = `Programme:PairPause` on a `pair_japanese` followed by its `pair_english`, `Programme:EntryGap` on every other entry, 0 on the last (FR-015); each `pair_english` directly follows the `pair_japanese` of its `pair_id`; on the fake speech server the ident and sign-off `speak` calls come after the 5 English calls (M1 FR-018, one call at a time); literals (US1 scenario 1)
- [X] T049 [US1] Reason change in the M1 tests whose fresh runs have no pool, so pairs and news are both omitted: they now expect `content_omitted` (FR-018): `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` (`HandleAsync_NewsOmitted_SkipsNewsOmittedAsync`, renamed), `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs`, `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`, `tests/LabRadio.Tests/Programme/SpeechReadinessTests.cs`, `tests/LabRadio.Tests/Programme/FailureCaseTests.cs` (`Run_FeedStopped_SkipsNewsOmittedAndAirsNothingAsync`, renamed) and `tests/LabRadio.Tests/Programme/DevelopmentTriggerTests.cs`, with their doc comments; `tests/LabRadio.Tests/Playout/AsRunLogTests.cs`, `tests/LabRadio.Tests/Programme/PreparationCounterTests.cs` and the `news_omitted` rows of `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs` keep it (an older record stays readable); `RunningOrderExecutorTests.cs` is red until T073, the workflow, preparation and failure-case tests until the edges and the registration (T074, T076) (plan.md "Implementation order" step 2)
- [X] T050 [US1] Workflow tests in `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs`: the graph holds the edges select → news, news → pairs, news → running-order and pairs → running-order and the executor id `pairs` (literal); `RunningOrderExecutor` gets the news result in one superstep and the pairs result in a later one, read from the run's superstep events (event types checked against 1.29.0, AGENTS.md A.3); one `Workflow` object runs twice and each run yields exactly one `ProgrammeOutcome` with slots that start empty (research.md R3, R4)
- [X] T051 [P] [US1] SC-009 case 1 (pairs unit does not fit) in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs` with `PlayoutRig`, `ScriptedAudioPlayer` and the fake clock: a `hard_out_at` that leaves room for the news units but not the pairs unit gives every pairs entry `skipped`, `hard_out`, none played; 0 entries end after `hard_out_at` (FR-020)
- [X] T052 [US1] SC-009 case 2 (failed clip) in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs`: the second Japanese clip ends `failed`, `player_failed`; the rest of the pairs unit is `skipped`, `unit_incomplete`; 0 entries end after `hard_out_at` (FR-020)
- [X] T053 [US1] SC-009 case 3 (broken first news unit) in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs`: a failed first news unit skips the later news units (M1) and the pairs unit plays; 0 entries end after `hard_out_at` (FR-020)
- [X] T054 [US1] SC-009 case 4 (sign-off after pairs alone) in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs`: an order with the ident, a pairs unit and the sign-off plays the sign-off after the pairs unit; 0 entries end after `hard_out_at` (FR-020)
- [X] T055 [US1] SC-009 case 5 (gains and pause) in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs`: the Japanese clip plays with the volume of the Tatoeba gain and is followed by the pair pause, the English plays with the speech gain; exact values; 0 entries end after `hard_out_at` (FR-015, FR-019, FR-020)
- [X] T056 [US1] Playout tests in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs`: when neither the first news unit nor the pairs unit fits after the ident, one programme-level record `hard_out` is written and nothing plays; a clip plays from `audio/<audio_key>.wav`; each pair entry gets exactly one `ended` record with `ref_ids` [`pair_id`]; a restart inside the pairs unit gives `unit_incomplete` for its rest and plays no ended entry again (US1 scenario 3; FR-020)
- [X] T057 [US1] SC-013 case 10 (trace) in `tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs` with a 5-pair pool from T033: `RunAsync_OneRun_TraceHoldsWriterAndSpeakSpansAsync` expects 10 A2A server spans (5 more than M1), one span with tag `executor.id` = `pairs` (literal) under the run, and the 5 English `speak` spans as its children (FR-025, research.md R17)
- [X] T058 [US1] SC-013 case 11 (logs) in `tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs`: a pairs-executor log line carries the run's `programme_id` (FR-025)
- [X] T059 [US1] SC-008 case 1 (speech not ready) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: a window with `speech_ready` false gives `fallback`, `speech_unavailable`, the pairs chosen with speech ready, `pair_japanese` entries only and 0 `speak` calls (FR-013, US4 scenario 1)
- [X] T060 [US1] SC-008 case 2 (English `speak` failure) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: the third English `speak` fails after its retry: `fallback`, `english_failed`, the same 5 pairs, Japanese entries only (FR-013, US4 scenario 2)
- [X] T061 [US1] SC-008 case 3 (download failure) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: the second English download fails after its retry: same assertions (FR-013)
- [X] T062 [US1] SC-008 case 4 (pairs budget) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: a `speak` that hangs past `Programme:PairsBudget` on the fake clock gives `fallback`, `budget_exhausted`, the same pairs, Japanese only (FR-013)
- [X] T063 [US1] Fallback edge tests in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: a `speak` reply with `seconds` 0 or above `Speech:SegmentLimit` gives `english_failed`; an exception after the choice and an `OperationCanceledException` after the choice with neither token cancelled give `fallback`, `executor_failed` with the chosen pairs; an `OperationCanceledException` while the budget token is cancelled gives `budget_exhausted`, not `executor_failed`; reasons as literals (research.md R5 steps 6, 8)
- [X] T064 [US1] SC-008 case 7 (no news, pairs ready) in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: news `omitted` and pairs `ready` give the ident, the pairs unit and the sign-off, outcome `written`, no skip reason; pairs in `fallback` give the same with Japanese entries only (FR-018, US4 scenario 4)
- [X] T065 [US1] SC-008 case 8 (both omitted) in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` and `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: news and pairs `omitted` give no `RunningOrder`, outcome `skipped`, `content_omitted`, and through `PreparationRunner` one programme-level as-run record `content_omitted`; no record holds `news_omitted` (FR-018, US4 scenario 5)
- [X] T066 [US1] SC-008 case 9 (both omitted, ident missing) in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: speech down and no ident in the phrase index, with news and pairs `omitted`, give `content_omitted`, not `ident_unavailable` (FR-018)
- [X] T067 [US1] Fallback unit test in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: each `pair_japanese` of a fallback unit has the Tatoeba gain and `gap_after` = `Programme:EntryGap`, the last entry 0 (contracts/state-root.md "`running-orders/<programme_id>.json` (pair entries)")

### Implementation for User Story 1

- [X] T068 [P] [US1] Shared state-root names: the `audio` folder and the `.wav` extension (now in `src/LabRadio.Director.Host/Storage/StateRootPaths.cs`) and the pool path `pairs/pool.jsonl` are declared once in `src/LabRadio.Shared/Storage/StateRootLayout.cs`, because both state roots use them (contracts/state-root.md, contracts/import-state-root.md); `StateRootPaths` uses them and gains `PairPool`; test first: a row with the literal relative path in `tests/LabRadio.Tests/Storage/StateRootPathsTests.cs`
- [X] T069 [US1] Pool reader in `src/LabRadio.Director.Host/Pairs/PairPool.cs`: the strict per-line read through the shared `JsonLines` and `StateJson`; readable per data-model.md `PairRecord.ja` and `PairRecord.en` (not empty), `PairRecord.ja_length` (≥ 1), `PairRecord.seconds` (> 0), `PairRecord.audio_key` (64 lower hex, `SpeechEnvelopeCodec.IsValidId`) and `PairRecord.pair_id` (unique: a repeat is skipped and counted) with every field present; candidate per `PairRecord.ja_length` ≤ the level filter of T027 and `audio/<audio_key>.wav` with a valid RIFF size (`AudioDownloader.HasValidRiffSize`); counts of skipped lines and of missing or invalid clips logged, never content; a result that tells missing, read error, no readable line and readable apart, so T036 passes (depends on T068)
- [X] T070 [P] [US1] Selection in `src/LabRadio.Director.Host/Pairs/PairSelection.cs`: one pure static function of (`programme_id`, candidates with airing counts): seed SHA-256(UTF-8(`programme_id`)); rank SHA-256(seed ‖ UTF-8(`pair_id` in invariant decimal)), compared as unsigned bytes, ties by `pair_id`; group fill from the lowest count, a whole group while it fits, else by rank; at most 5 (policy constant); air order `ja_length`, then `pair_id` numeric; no `Random`, no `GetHashCode` (research.md R6; data-model.md "Candidate and choice") so T037 and T038 pass
- [X] T071 [US1] Pairs executor in `src/LabRadio.Director.Host/Workflow/PairsExecutor.cs`: `Executor<SegmentResult, SegmentResult>`; one handler under `CancellationTokenSource(Programme:PairsBudget, TimeProvider)` linked to the run token; the window from scope `programme`; pool read → `pool_unavailable`; candidates → `no_candidates`; airing counts from `AsRunReader.PairAirings(scheduledOnly: true)` (T153 adds development runs); choice by `PairSelection`; per chosen pair `speak` of the `en` verbatim and its download through `SpeechRendering` (M1: one call at a time, one retry each, the segment limit); the Japanese text is never sent (FR-012); the fallbacks, each with the same chosen pairs as `pair_japanese` entries only: speech not ready → `fallback`, `speech_unavailable`, no `speak`; a failed English `speak` or download after its retry, or a reply with `seconds` ≤ 0 or above the segment limit → `fallback`, `english_failed`; budget expiry checked first → `fallback`, `budget_exhausted`; a caught exception after the choice → `fallback`, `executor_failed`; a caught exception before the choice → `omitted`, `executor_failed`; only a cancelled run token propagates; entries per data-model.md `SegmentEntry.kind`, `SegmentEntry.audio_key`, `SegmentEntry.seconds`, `SegmentEntry.display_text`, `SegmentEntry.credit`, `SegmentEntry.ref_ids` and the result per `SegmentResult.kind`, `SegmentResult.status`, `SegmentResult.reason`, `SegmentResult.entries` (research.md R5 steps 1–8) so T039, T040, T041, T042, T043, T044 and T059 to T063 pass (depends on T069, T070)
- [X] T072 [P] [US1] `src/LabRadio.Director.Host/Workflow/Slots.cs`: internal record `Slots(SegmentResult? News, SegmentResult? Pairs)` with `Empty` and a fill by `SegmentResult.Kind` (data-model.md `Slots.news`, `Slots.pairs`)
- [X] T073 [US1] `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs` as `StatefulExecutor<Slots, SegmentResult>(id, () => Slots.Empty, new StatefulExecutorOptions { StateKey = <constant "slots"> }, outputTypes: [typeof(ProgrammeOutcome)])`, no scope name, still bound by a factory and in `WithOutputFrom`: read the slots, fill the slot of the message's kind, queue the update; a second result of a filled kind is logged and ignored; when the last slot fills, the building call under `Programme:RunningOrderBudget` (window read, ident and sign-off, units; M1 catch-all `running_order_failed`): `skipped`, `content_omitted` only when news and pairs are both omitted, decided before any ident work; news omitted and pairs not omitted → ident, pairs unit, sign-off; units, gains and gaps, the fallback unit's gaps included, per research.md R8 steps 1–5 (data-model.md `RunningOrderEntry.unit`, `RunningOrderEntry.kind`, `RunningOrderEntry.gap_after`, `RunningOrderEntry.gain_db`, `RunningOrderEntry.display_text`, `RunningOrderEntry.credit`, `RunningOrderEntry.ref_ids`, `ProgrammeOutcome.reason`); the outcome through `context.YieldOutputAsync`; every member checked against 1.29.0 (AGENTS.md A.3, A.6); the doc of `src/LabRadio.Director.Host/Workflow/ProgrammeOutcome.cs` names `content_omitted` (research.md R3, R8) so T045, T047, T048, T064, T066, T067 and the `RunningOrderExecutorTests.cs` parts of T049 and T065 pass (depends on T072)
- [X] T074 [US1] `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs`: the id constant `pairs`, the pairs executor bound by a factory, `.AddEdge(select, news).AddEdge(news, pairs).AddEdge(news, runningOrder).AddEdge(pairs, runningOrder)`, `WithOutputFrom(runningOrder)` unchanged (research.md R4) so T046 and T050 pass (depends on T071, T073)
- [X] T075 [US1] Playout in `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: a unit is classified by its entry kinds (news: `date_line`, `attribution`, `news_item`; pairs: `pair_japanese`, `pair_english`; ident; sign-off); the broken-first-news-unit rule applies to news units only; the pre-ident fit check takes the first news unit or the pairs unit; the sign-off plays only after a content unit played; a clip plays from `audio/<audio_key>.wav` with the entry's `gain_db`; gaps, lead-in, fit, idempotency and restart unchanged (research.md R9) so T051 to T056 pass and T012 stays green
- [X] T076 [US1] Register `PairPool` and the pairs executor's dependencies in `src/LabRadio.Director.Host/DirectorApp.cs`, so a host preparation runs the M2 graph and T057, T058 and the workflow, preparation and failure-case parts of T049 and T065 pass (depends on T069, T074, T075)
- [X] T077 [US1] Read the 1.29.0 state-store source (`Execution/StateManager.cs` and the storage it uses, `microsoft/agent-framework` at tag `dotnet-1.29.0`) for a concurrent read during one queued write; research.md R3 records the result (plan.md "Risks": workflow state without a lock); no code change
- [X] T078 [US1] Delivery gate of US1: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T079 [US1] Review gate of US1: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US1 diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T078 runs again (constitution "Review gate for a phase")
- [X] T080 [US1] Commit of US1: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: a workflow run on the workstation writes one `RunningOrder` with a pairs unit from a
hand-written pool, and playout airs it; the fallbacks and `content_omitted` hold (SC-008 cases 1–4
and 7–9); the selection holds SC-004 cases 2, 3, 7, 8 and 10–14; an M1 running order still airs

---

## Phase 4: User Story 2 - Import the Tatoeba pairs offline (Priority: P2)

**Goal**: the offline import console joins the official exports, downloads each clip once under
the full fetch etiquette on the shared sender, normalises it with FFmpeg as a separate process, and
writes the pool and the clips into the workstation state root (FR-001 to FR-007, FR-023; plan.md
step 3).

**Independent Test**: on the workstation, with the hand-written export files, the fake clip server
with a fake robots.txt, the scripted process runner as the fake loudness tool and a fake
`TimeProvider`; no FFmpeg and no network.

### Setup for User Story 2

- [X] T081 [US2] Create `src/LabRadio.Pairs.Import/LabRadio.Pairs.Import.csproj` (`Microsoft.NET.Sdk`, `OutputType` `Exe`, `net10.0`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />`, `ProjectReference`s to `LabRadio.Contracts` and `LabRadio.Shared`, `InternalsVisibleTo` `LabRadio.Tests`, `IsPublishable` false: workstation only, never published, FR-001) with a `src/LabRadio.Pairs.Import/Program.cs` that returns 0 until T141 (so a test of an exit code or a run record stays red until then); add it to `LabRadio.slnx` and reference it from `tests/LabRadio.Tests/LabRadio.Tests.csproj`; no reference to the director host or the speech host (research.md R1, AGENTS.md L.2)
- [X] T082 [P] [US2] Export fixtures in `tests/LabRadio.Tests/Fixtures/tatoeba/`: `jpn_sentences.tsv`, `eng_sentences.tsv`, `jpn-eng_links.tsv`, `sentences_with_audio.csv` (tab-separated, as exported), `sentences_CC0.csv` and `README.md`, hand-written with invented ids and placeholder text and a placeholder contributor (AGENTS.md L.6, 6.4; research.md R18): recordings under CC BY 4.0, CC BY-NC 4.0, an empty licence and another licence, one with an empty contributor, two recordings of one sentence; an unlinked sentence; links in both column orders; a sentence with two English links; Japanese lengths of 20 and 21 code points after NFC (one written decomposed so NFC shortens it); a pair whose two sentences are in the CC0 list and one with only one; one malformed line per file; a BOM and CRLF line ends in one file; the README states that the files are invented and follow the column layout of the official downloads page; copied to output by `tests/LabRadio.Tests/LabRadio.Tests.csproj`
- [X] T083 [P] [US2] Fake clip server in `tests/LabRadio.Tests/Fakes/FakeClipServer.cs` (FR-026, research.md R18): loopback Kestrel over HTTPS with a self-signed certificate made in the test and a pin helper for the import's client, as `FakeFeedServer`; `/robots.txt` with groups `*` and `LabRadio`, `Crawl-delay` and `Disallow`; `/audio/download/<audio_id>` with scripted statuses, content types, `Content-Length`, `Retry-After` (delta and HTTP date), redirects to the same host, to another host and to `http`, chains of a given length, oversize bodies and a hang; bodies from T032; records each request (path, headers, start and end on the fake clock) and the largest number in flight
- [X] T084 [P] [US2] Scripted process runner in `tests/LabRadio.Tests/Fakes/ScriptedProcessRunner.cs`, the fake loudness tool (FR-026, research.md R18): implements the shared `IProcessRunner`; for each FFmpeg step, matched by its argument list, it writes a generated WAV (T032) of a scripted channel count, rate and length to the output path and returns scripted `ametadata` lines (`lavfi.r128.I`, `lavfi.r128.true_peak`), an exit code, truncated output or a standard-error text; `-version` answers a scripted first line or a failure; records every argument list and environment; starts no process
- [X] T085 [US2] Import support in `tests/LabRadio.Tests/Support/ImportRig.cs`: a temporary import state root alone inside a temporary parent folder (for SC-010 case 27), the fixtures of T082 copied into `import/exports/`, `FakeTimeProvider` (the fake `TimeProvider` of every crawl delay, backoff and timeout), T083 and T084, the import settings through the production key constants (the clip host the fake server's origin), and a run helper that returns the exit code, the console lines and the import log records (depends on T082, T083, T084)

### Tests for User Story 2 (write first, must fail) ⚠️

- [X] T086 [P] [US2] SC-013 case 12 (missing import setting) in `tests/LabRadio.Tests/Import/ImportSettingsTests.cs`: each of the seven required keys missing in turn stops the import with exit 78 before its first request (0 requests on the fake clip server) and one log line that names the key (literal), never the value (FR-023)
- [X] T087 [US2] Invalid import settings in `tests/LabRadio.Tests/Import/ImportSettingsTests.cs` (contracts/configuration.md "Import"): `ClipHost` not `https` or with a path, query or fragment; `RedirectLimit` 11; `MaxClipBytes` 524287 and 16777217; `LoudnessFloor` -30.1 and -15.9; `RequestTimeout` 00:00:00.999 and 00:02:00.001; `FfmpegPath` relative, missing, or with `-version` exiting non-zero; `StateRoot` relative or missing; an invalid `InfoUrl`: each exits 78 and names the key; the bounds and an unset `InfoUrl` are accepted
- [X] T088 [P] [US2] Export reader tests in `tests/LabRadio.Tests/Import/ExportReaderTests.cs` with T082: UTF-8 with a leading BOM ignored, `\n` and `\r\n`; a line with the wrong column count, and a sentence line with an empty text, is skipped and counted per file, so the join never sees an empty sentence; a required export that is missing, or of which every line is skipped, stops the import with exit 78 before the first request; an absent CC0 file is valid (research.md R10; data-model.md `ExportRows`, `JoinCounts.lines_skipped`)
- [X] T089 [P] [US2] SC-010 case 1 (join) in `tests/LabRadio.Tests/Import/PairJoinTests.cs` with T082 and ICU: the join keeps exactly the expected pair ids (literals): a recording licence `CC BY <version>` or `CC BY-NC <version>` exactly, the empty licence, another licence and an empty contributor excluded; the lowest audio id of two; a link in either column order; the lowest English id; length 20 kept and 21 dropped, in code points of the NFC text; the join never writes a record with an empty `ja` or `en`, a `ja_length` of 0 or a repeated `pair_id`; the join counts as literals (FR-002; research.md R10; data-model.md `JoinCounts`)
- [X] T090 [P] [US2] SC-010 case 26 (credit fields) in `tests/LabRadio.Tests/Import/PairCreditTests.cs`: each record carries `source_url` `<clip host>/en/sentences/show/<pair_id>`, `credit` `Tatoeba, <source_url>; audio: <contributor>, <audio_licence>, loudness-normalised; text: <text_licence>`, `text_licence` and `audio_licence`, as literals with the fixture's placeholder contributor (FR-006; research.md R11)
- [X] T091 [P] [US2] Text-licence tests in `tests/LabRadio.Tests/Import/TextLicenceTests.cs`: both sentences in the CC0 export give `CC0 1.0`; one gives `CC BY 2.0 FR`; with no CC0 file every pair is `CC BY 2.0 FR` and `run_started` logs `text_licence_source` `cc_by_only`; with the CC0 file present `run_started` logs `text_licence_source` `cc0_export` (literals; research.md R11)
- [X] T092 [P] [US2] `Crawl-delay` tests in `tests/LabRadio.Tests/Shared/Fetch/RobotsTxtTests.cs`: the chosen group's `Crawl-delay` (the `LabRadio` group over `*`), decimal seconds; a non-numeric or negative value is ignored; a group without the line gives none (research.md R12)
- [X] T093 [P] [US2] Runner tests in `tests/LabRadio.Tests/Shared/Processes/ProcessRunnerTests.cs`: a per-call standard-output bound of 262,144 characters keeps that many and reports truncation, while the 4,096 bound of the existing method stays; standard error is captured with its last 4,096 characters kept (a longer text keeps its end); past either bound the program still runs to its exit; the child environment is exactly the given one (research.md R13)
- [X] T094 [P] [US2] Whole-file JSONL tests in `tests/LabRadio.Tests/Shared/Storage/JsonLinesTests.cs`: a whole-file write through `AtomicFile` (`<name>.tmp`, flush, rename) writes one object and `\n` per record; a write cut before the rename leaves the old file whole (research.md R2; contracts/import-state-root.md "Write rules")
- [X] T095 [P] [US2] SC-010 case 2 (User-Agent) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs` with T085: every request (robots.txt, clip, each redirect hop) carries `LabRadio/<major.minor.patch> (+<info-url>)`, and no comment with `InfoUrl` unset; a fixed version gives the exact literal (FR-003)
- [X] T096 [US2] SC-010 case 3 (robots.txt per run) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: each of 2 runs requests `/robots.txt` before its first clip request (FR-003)
- [X] T097 [US2] SC-010 case 4 (robots.txt after 24 h) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: once the fake clock passes 24 h since the read, the run requests `/robots.txt` again before its next clip request (FR-003)
- [X] T098 [US2] SC-010 case 5 (`*` group) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a clip path that the `*` group disallows gets 0 requests, and the clip is `failed`, `robots_disallowed` (FR-003)
- [X] T099 [US2] SC-010 case 6 (own token group) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a clip path that the `LabRadio` group disallows, with `*` allowing it, gets 0 requests (FR-003)
- [X] T100 [US2] SC-010 case 7 (crawl delay) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: with `Crawl-delay: 8` no two request starts are closer than 8 s on the fake clock, and each request starts no earlier than the end of the previous response plus the delay; `Crawl-delay: 3` gives the 8 s floor and `Crawl-delay: 12` gives 12 s; exact values (FR-003; research.md R12)
- [X] T101 [US2] SC-010 case 8 (one in flight) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: the fake server records at most 1 request in flight over a run of several clips (FR-003)
- [X] T102 [US2] SC-010 case 9 (redirect to non-HTTPS) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a redirect to an `http` URL gets 0 requests (a clip URL itself is always `https`, from `ClipHost`), and the clip is `failed`, `redirect_refused` (FR-003)
- [X] T103 [US2] SC-010 case 10 (redirect limit) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a chain longer than `RedirectLimit` is rejected, `redirect_limit` (FR-003)
- [X] T104 [US2] SC-010 case 11 (size cap) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a `Content-Length` above `MaxClipBytes` is refused before the body, and a body without `Content-Length` is refused when its counted bytes pass the cap, `body_too_large` (FR-003)
- [X] T105 [US2] SC-010 case 12 (content type) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a 200 with `text/html` is rejected, `content_type` (FR-003)
- [X] T106 [US2] SC-010 case 13 (configured host) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a redirect to another host gets 0 requests, `redirect_refused` (FR-003)
- [X] T107 [US2] SC-010 case 14 (`Retry-After`) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: `Retry-After: 120` delays the next request by 120 s, an HTTP-date value by its distance, and a value below the crawl delay is raised to it; exact values (FR-003)
- [X] T108 [US2] SC-010 case 15 (`Retry-After` cap) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a `Retry-After` of 2 days delays the next request by 24 h (FR-003)
- [X] T109 [US2] SC-010 case 16 (backoff) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a 500 with no `Retry-After` sets backoff = min(max(backoff × 2, 2 × delay), 24 h): 16 s, then 32 s, up to 24 h; a success resets it to 0; exact values (FR-003; research.md R12)
- [X] T110 [US2] SC-010 case 17 (403) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a 403 stores `stop_reason` `http_403`, ends the run with exit 69 and sends nothing more (FR-003)
- [X] T111 [US2] SC-010 case 18 (451) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: the same with `http_451` (FR-003)
- [X] T112 [US2] SC-010 case 19 (state after restart) in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: after case 17 a new run reads `import/fetch/<clip-host>.json`, sends 0 requests and exits 69; a run stopped after a 500 leaves `next_request_at`, `backoff_until` and `backoff` in the file, and the next run waits for them (literal JSON; data-model.md `ClipFetchState`) (FR-003)
- [X] T113 [P] [US2] SC-010 case 20 (stored clips) in `tests/LabRadio.Tests/Import/ImportRunTests.cs`: a second run requests 0 clips whose source is stored under `import/sources/<audio_id>`, and requests only new pairs (FR-003, US2 scenario 5)
- [X] T114 [US2] SC-010 case 21 (failed clip) in `tests/LabRadio.Tests/Import/ImportRunTests.cs`: a clip that fails (404) is left out of the pool, logged `failed`, `http_status`, and is requested by the next run (FR-003)
- [X] T115 [US2] SC-010 case 25 (clip name) in `tests/LabRadio.Tests/Import/ImportRunTests.cs`: each stored clip's name equals the SHA-256 of its WAV bytes and the record's `audio_key` (FR-005)
- [X] T116 [US2] SC-010 case 27 (write scope) in `tests/LabRadio.Tests/Import/ImportRunTests.cs`: a full run writes 0 files outside the import state root: the temporary parent folder holds only the state root (FR-001)
- [X] T117 [P] [US2] SC-010 case 22 (licence change) in `tests/LabRadio.Tests/Import/PoolStoreTests.cs`: a stored pair whose recording licence is `CC BY-ND 4.0` in newer exports leaves the pool (FR-005, US2 scenario 7)
- [X] T118 [P] [US2] SC-010 case 23 (loudness floor) in `tests/LabRadio.Tests/Import/FfmpegLoudnessTests.cs` with T084: a clip whose after-loudness is below `LoudnessFloor` is left out, `dropped`, `below_floor`, with its before and after measures logged (FR-004)
- [X] T119 [US2] SC-010 case 24 (stereo source) in `tests/LabRadio.Tests/Import/FfmpegLoudnessTests.cs`: a 2-channel source is downmixed with `pan=mono|c0=0.5*c0+0.5*c1`, stored as a 1-channel WAV, and its clip record logs `source_channels` 2 (FR-004)
- [X] T120 [US2] robots.txt status tests in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a 404 allows every path; a 503, a transport error and a timeout each end the run with exit 75 and `run_ended.stop_reason` `robots_unreachable`, with nothing more requested (research.md R12; contracts/import-command.md "Exit codes")
- [X] T121 [US2] Clip failure tests in `tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs`: a clip request past `RequestTimeout` on the fake clock logs `failed`, `timeout`; a transport error logs `failed`, `transport`; after a 403 stop the remaining clips log `failed`, `source_stopped`, with 0 requests for them (literals; FR-003; data-model.md `ImportLog.clip`)
- [X] T122 [US2] FFmpeg recipe tests in `tests/LabRadio.Tests/Import/FfmpegLoudnessTests.cs` with T084, and `tests/LabRadio.Tests/Import/WavHeaderTests.cs`: the argument list of each step (decode to `pcm_s16le`; downmix and trim with `silenceremove` at -50 dB keeping 50 ms and `areverse` twice; measure with `ebur128=peak=true:metadata=1:dualmono=false` and `ametadata=print:file=-`; gain with `volume=<gain>dB:precision=double`), each with `-nostdin -hide_banner -nostats -loglevel error` and files only under `import/work/`; the parse takes the last `lavfi.r128.I` and the largest `lavfi.r128.true_peak` as dBTP = 20·log10(peak), invariant culture; gain = min(-16 − I, -1.6 − TP); an after true peak above -1.5 dBTP drops `true_peak_over`; no I line, a non-finite value or I ≤ -70 drops `below_floor`; a non-zero exit or truncated output drops `measure_failed`, and its clip record holds `stderr_tail`: the captured standard error redacted whole first (the input and output paths as `<source>` and `<output>`, any other absolute path as `<path>`), then cut to its last 512 characters, so the log line holds no state-root path; a row with an absolute path that starts before and ends inside the last 512 characters of the scripted standard error leaves no fragment of that path in the logged tail (data-model.md `ImportLog.clip`; AGENTS.md 10.1); the WAV header reader gives the channels and rate of T032 clips (FR-004; research.md R13)
- [X] T123 [US2] Pool and write-rule tests in `tests/LabRadio.Tests/Import/PoolStoreTests.cs` and `tests/LabRadio.Tests/Import/ImportRunTests.cs`: a later run keeps a stored pair that still passes the join and whose WAV exists, refreshes its text, licence and credit fields and adds new pairs (FR-005); the pool is rewritten whole after each stored clip (`pairs/pool.jsonl.tmp`, then rename); a body goes to `import/work/<audio_id>.part` and becomes `import/sources/<audio_id>` only after its checks; a WAV enters `audio/` only after the after-measure passes; a stored source without its WAV is normalised again with 0 requests and no crawl-delay wait on the fake clock; at start `*.tmp` and `*.part` are deleted and `import/work/` is emptied (contracts/import-state-root.md; data-model.md `ClipLife`)
- [X] T124 [US2] Log and console tests in `tests/LabRadio.Tests/Import/ImportLogTests.cs`: the records `run_started` (with the `JoinCounts`), `robots`, `request`, `clip` and `run_ended` (with `kept`, `added`, `removed`, `failed`, `dropped`) with their fields (literal names); `min_request_gap` is the smallest gap between request starts, null with fewer than 2; no record or console line holds a fixture sentence text, the fixture contributor or an absolute path; one console line per clip in the form of contracts/import-command.md "Console output", times in UTC (FR-006; AGENTS.md 6.1, 10.1; data-model.md `ImportLog`)
- [X] T125 [US2] Run-order and exit-code tests in `tests/LabRadio.Tests/Import/ImportRunTests.cs`: exit 0 with failed clips logged; 69 on a stored stop, before any request; 78 on a failing `ffmpeg -version`, before any request; cancellation (Ctrl+C) ends after the pool write of the last finished clip with exit 130 and `run_ended.stop_reason` `interrupted` (contracts/import-command.md "Run", "Exit codes")
- [X] T126 [P] [US2] Sink-scan rows in `tests/LabRadio.Tests/Conventions/SinkAccessScanTests.cs`: Theory rows `src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs` and `src/LabRadio.Pairs.Import/ImportApp.cs` with `IProcessRunner` are clean, `src/LabRadio.Pairs.Import/Exports/PairJoin.cs` with it is a violation; red until T141 (research.md R13)

### Implementation for User Story 2

- [X] T127 [P] [US2] `src/LabRadio.Pairs.Import/Configuration/ImportSettings.cs`: one constant per key (`LabRadio:Import:ClipHost`, `RedirectLimit`, `MaxClipBytes`, `LoudnessFloor`, `RequestTimeout`, `FfmpegPath`, `StateRoot`; optional `InfoUrl`), Populate and the validator of contracts/configuration.md "Import"; a failure names the key, never the value, and gives exit 78 so T086 and T087 pass with T140 and T141 (the run before its first request, the exit code)
- [X] T128 [P] [US2] `src/LabRadio.Pairs.Import/ImportPaths.cs`: the layout of contracts/import-state-root.md, the shared names of T068 for `audio/` and `pairs/pool.jsonl`
- [X] T129 [P] [US2] `src/LabRadio.Pairs.Import/Exports/ExportReader.cs`: the fixed export names, UTF-8, BOM, line ends, the column counts, skipped lines counted per file (data-model.md `ExportRows`, `JoinCounts.lines_skipped`) so T088 passes with T140 and T141 (its exit 78)
- [X] T130 [US2] `src/LabRadio.Pairs.Import/Exports/PairJoin.cs` and `src/LabRadio.Pairs.Import/Exports/TextLicence.cs`: the join of research.md R10 with the level filter of T027 and NFC code points, and the text licence of research.md R11 (data-model.md `PairRecord.pair_id`, `PairRecord.ja`, `PairRecord.en`, `PairRecord.en_id`, `PairRecord.audio_id`, `PairRecord.ja_length`, `PairRecord.text_licence`, `JoinCounts`) so T089 passes, and T091 with T139 and T140 (its `run_started` record) (depends on T129)
- [X] T131 [P] [US2] `src/LabRadio.Pairs.Import/Pool/PairCredit.cs`: the sentence path constant `/en/sentences/show/` and the credit form (data-model.md `PairRecord.source_url`, `PairRecord.credit`, `PairRecord.audio_licence`) so T090 passes
- [X] T132 [P] [US2] `Crawl-delay` in `src/LabRadio.Shared/Fetch/RobotsTxt.cs` so T092 passes
- [X] T133 [P] [US2] Runner in `src/LabRadio.Shared/Processes/IProcessRunner.cs` and `src/LabRadio.Shared/Processes/ProcessRunner.cs`: a per-call output bound and the standard-error capture that keeps the last 4,096 characters (policy constant); the director's calls unchanged; the fake runner in `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs` implements the new member, so T093 passes
- [X] T134 [P] [US2] Whole-file write in `src/LabRadio.Shared/Storage/JsonLines.cs` through `AtomicFile` so T094 passes
- [X] T135 [US2] `src/LabRadio.Pairs.Import/Fetch/ClipFetchState.cs` and `src/LabRadio.Pairs.Import/Fetch/ClipFetchStateStore.cs`: `import/fetch/<clip-host>.json`, written atomically (data-model.md `ClipFetchState.host`, `ClipFetchState.stop_reason`, `ClipFetchState.next_request_at`, `ClipFetchState.backoff_until`, `ClipFetchState.backoff`) (depends on T128)
- [X] T136 [US2] `src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs` on the shared `EtiquetteSender`, `RetryAfter`, `Backoff`, `StopReasons` and `UserAgent`: the URL `<clip host>/audio/download/<audio_id>` (path constant); robots.txt at the run start and again after 24 h, the `LabRadio` group else `*`, 4xx allows all, 5xx, transport error or timeout ends the run; the delay max(`Crawl-delay`, the 8 s floor), capped at 24 h; `next_request_at` written before and after each request; one request at a time; status 200 with `audio/*`; `MaxClipBytes`, `RedirectLimit` and `RequestTimeout` on `TimeProvider`; no `Accept-Encoding` and no validators; the closed failure reasons of data-model.md `ImportLog` (research.md R12) so T095, T097 to T109 and T121 pass, and T096, T110 to T112 and T120 with T140 and T141 (runs, exit codes 69 and 75, `run_ended`) (depends on T132, T135)
- [X] T137 [US2] `src/LabRadio.Pairs.Import/Audio/WavHeader.cs` and `src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs`: the recipe of research.md R13 on the shared runner with its cleared environment and no FFmpeg timeout; policy constants -16 LUFS, -1.5 dBTP, -1.6 dBTP, -50 dB, 50 ms, 262,144 characters, the 512-character logged tail and -70 LUFS; the standard-error tail of a `measure_failed` clip, redacted whole and then cut to its last 512 characters; the WAV written mono `pcm_s16le` at the source rate and named by its SHA-256 (data-model.md "Pair pool", `PairRecord.audio_key`, `PairRecord.seconds`, `PairRecord.loudness_lufs`, `PairRecord.true_peak_dbtp`, `ImportLog.clip`) so T118, T119 and T122 pass, their clip records with T140 (depends on T133)
- [X] T138 [US2] `src/LabRadio.Pairs.Import/Pool/PoolStore.cs`: refresh (keep, refresh, remove) and the whole-file pool write (FR-005) so T117 and the pool half of T123 pass (depends on T130, T131, T134)
- [X] T139 [US2] `src/LabRadio.Pairs.Import/ImportLog.cs`: append one JSON object and `\n`, then flush; one writer; no sentence text, contributor or absolute path (data-model.md `ImportLog.run_started`, `ImportLog.robots`, `ImportLog.request`, `ImportLog.clip`, `ImportLog.run_ended`, and the closed clip reasons) so T124 passes with T140 (depends on T128)
- [X] T140 [US2] `src/LabRadio.Pairs.Import/ImportRun.cs`: the steps of contracts/import-command.md "Run" (sweep; settings, exports and `ffmpeg -version`; a stored stop; join, refresh and pool write; each stored source without its WAV normalised again with no request and no crawl-delay wait; robots.txt; one unit of work per pair without a stored clip per data-model.md `ClipLife`; `run_ended`), the WAV stored as `audio/<audio_key>.wav` (data-model.md "Pair pool": mono `pcm_s16le` at the source rate; `PairRecord.audio_key`: the SHA-256 of the WAV), the progress line, and cancellation after the last pool write so T113 to T116, T123 and T124 pass, and T125 with T141 (its exit codes) (depends on T135, T136, T137, T138, T139)
- [X] T141 [US2] `src/LabRadio.Pairs.Import/ImportApp.cs` and `src/LabRadio.Pairs.Import/Program.cs`: configuration from the environment only (AGENTS.md 9.1); a named `HttpClient` with an infinite transport timeout, no automatic redirect and no decompression; `TimeProvider.System`; the shared `ProcessRunner`; Ctrl+C to the run's token; the exit codes as constants; no telemetry export (research.md R17); the allow-list of `tests/LabRadio.Tests/Conventions/SinkAccessScanTests.cs` gains `src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs` and `src/LabRadio.Pairs.Import/ImportApp.cs` so T126 passes, and with T140 the tests whose exit codes, 0 requests, `run_started` or `run_ended` need the whole program: T086 to T088, T091, T096, T110 to T112, T120 and T125 (depends on T127, T140)
- [X] T142 [US2] Delivery gate of US2: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T143 [US2] Review gate of US2: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US2 diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T142 runs again (constitution "Review gate for a phase")
- [X] T144 [US2] Commit of US2: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7: the Tatoeba and FFmpeg rows exist; a new dependency, asset or source adds its row in this commit); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-010 30 of 30 in `dotnet test`; the import writes a pool and clips from the
hand-written exports with no FFmpeg and no network

---

## Phase 5: User Story 3 - Rotate the pairs by a seeded mix (Priority: P3)

**Goal**: the development-run count (FR-010) and the remaining counted selection cases over the
selection built in US1 (plan.md step 4): SC-004 cases 1, 4, 5, 6, 9 and 15, and SC-005. SC-004
cases 2, 3, 7, 8 and 10–14 are counted in US1 (T036, T037, T038, T040, T041, T042, T043). The
cases here that pin US1 behaviour pass when written; case 9 and the development-series test fail
until T153.

**Independent Test**: on the workstation, with a hand-written pool, a hand-written as-run log and a
fake `TimeProvider`, run the selection for a series of scheduled and development `programme_id`s:
SC-004 cases 1, 4, 5, 6, 9 and 15, SC-005 and the development series.

### Tests for User Story 3 (write first) ⚠️

- [X] T145 [P] [US3] SC-004 case 1 (fewest scheduled airings) in `tests/LabRadio.Tests/Pairs/PairSelectionTests.cs`: with 6 candidates at count 0 and 4 at count 1, the 5 come only from the 6 (FR-009)
- [X] T146 [US3] SC-004 case 6 (lengths over a series) in `tests/LabRadio.Tests/Pairs/PairSelectionTests.cs`: on a pool of equal airing counts with two pairs of each length 1 to 20, over 50 consecutive `programme_id`s every length is chosen at least once and no choice is the 5 shortest (FR-009, US3 scenario 5)
- [X] T147 [P] [US3] SC-004 case 4 (same id twice) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: 2 runs of one `programme_id` on the same pool and as-run log choose the same 5 `pair_id`s in the same order (FR-011, US3 scenario 1)
- [X] T148 [US3] SC-004 case 5 (restart run) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: a new executor and a new context over the same state root, as the M1 restart run has, choose as the first run did (FR-011)
- [X] T149 [US3] SC-004 case 9 (development run counts every run) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: a development `programme_id` with scheduled and development airings chooses only among the candidates with the fewest airings of any run; red until T153 (FR-010)
- [X] T150 [US3] SC-004 case 15 (any news result) in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: Theory rows with a news result `ready`, `fallback` and `omitted` give the same 5 pairs in the same order (FR-009)
- [X] T151 [P] [US3] SC-005 (rotation) in `tests/LabRadio.Tests/Pairs/PairRotationTests.cs` with `FakeTimeProvider`: a hand-written pool of 23 candidates; 300 simulated scheduled programmes, one per fake day, each choice's Japanese entries recorded `ended` `played` through `AsRunLog`; after every programme the airing counts of the candidates differ by at most 1, 300 of 300 (FR-009)
- [X] T152 [US3] Development series in `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`: 3 development runs `<day>.1`, `<day>.2` and `<day>.3` in a row, each run's Japanese entries recorded `played`, air 15 distinct `pair_id`s; red until T153 (US3 scenario 4; the workstation counterpart of SC-003)

### Implementation for User Story 3

- [X] T153 [US3] Development count in `src/LabRadio.Director.Host/Workflow/PairsExecutor.cs`: the run kind from `ProgrammeIds.IsDevelopment(programme_id)`; `PairAirings(scheduledOnly: !development)`; a development run's records never change a scheduled choice (FR-010; research.md R9) so T149 and T152 pass
- [X] T154 [US3] Delivery gate of US3: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T155 [US3] Review gate of US3: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US3 diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T154 runs again (constitution "Review gate for a phase")
- [X] T156 [US3] Commit of US3: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-004 15 of 15 and SC-005 300 of 300 in `dotnet test`

---

## Phase 6: User Story 4 - Pool failures and failure cases (Priority: P4)

**Goal**: the counted cases of a missing or unreadable pool (SC-008 cases 5 and 6), the airing
count after a fallback, the pairs-executor failure cases (SC-007) and no Japanese to speech
(SC-012 part 1), over the fallbacks and the `content_omitted` rule built in US1 (FR-008, FR-012,
FR-013, FR-014; plan.md step 5). SC-008 cases 1–4 and 7–9 are counted in US1. Every case here pins
behaviour built in US1 and passes when written; no production code changes.

**Independent Test**: on the workstation with the fake speech and writer servers, a speech fault on
demand, a missing or broken pool file, and a fake `TimeProvider`.

### Tests for User Story 4 (write first) ⚠️

- [X] T157 [P] [US4] Speech fault in `tests/LabRadio.Tests/Support/ProgrammeRig.cs`: a `StartAsync` option that puts a delegating handler on the speech client's named `HttpClient` (`SpeechClient.HttpClientName`); it throws a given exception on every `speak` request whose text is a pool `en` and passes every other request (the speech client retries a cancellation once, so only a fault on the retry too ends the English call; the executor sends no further English after a failed call, so in effect it hits the first English call); used by T161 and T163
- [X] T158 [P] [US4] SC-008 case 5 (missing pool) in `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs` with `ProgrammeRig`: no pool file gives pairs `omitted`, `pool_unavailable`, and a running order with the ident, the news units and the sign-off and no pairs unit (FR-014, US4 scenario 3)
- [X] T159 [US4] SC-008 case 6 (unreadable pool) in `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs`: a pool file of which no line is readable gives the same (FR-014)
- [X] T160 [P] [US4] Aired after fallback in `tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs`: a played Japanese-only pairs unit counts each of its pairs once in `PairAirings` (spec edge case; FR-013)
- [X] T161 [US4] SC-007 case (exception) in `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs`: 3 full preparations through `PreparationRunner`, an exception injected through the rig's speech client by T157 on the first English `speak`: exactly one pairs `SegmentResult`, a `RunningOrder` or a skip outcome, and 0 `WorkflowErrorEvent` and 0 `ExecutorFailedEvent` in the run's event stream; 3 of 3 (FR-008; research.md R4)
- [X] T162 [US4] SC-007 case (timeout) in `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs`, 3 full preparations through `PreparationRunner` in which, on the fake clock with `Programme:PairsBudget` 00:00:31 and a speech call timeout of 20 s, the first English `speak` hangs once and its retry answers and the second hangs past the pairs budget (a single hanging call ends `english_failed` first, because the pairs budget must exceed the speech call budget): one pairs `SegmentResult` (`fallback`, `budget_exhausted`), a `RunningOrder`, 0 workflow error events; 3 of 3 (FR-008)
- [X] T163 [US4] SC-007 case (internal cancellation) in `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs`: as T161, with an `OperationCanceledException` injected by T157 while the run token is not cancelled; the same counts, 0 `WorkflowErrorEvent` and 0 `ExecutorFailedEvent`; 3 of 3 (FR-008)
- [X] T164 [P] [US4] SC-012 part 1 (no Japanese to speech) in `tests/LabRadio.Tests/Programme/PairsSpeechTextTests.cs`: full preparations with a pool whose `ja` texts are invented Japanese placeholders, once ready and once in fallback after an English failure: every `speak` text that the fake speech server recorded is a chosen pair's `en` or a continuity text, and 0 hold a `ja` text or a kana or CJK ideograph code point (FR-012)

### Implementation for User Story 4

No new code: every case of this phase pins behaviour built in US1.

- [X] T165 [US4] Delivery gate of US4: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T166 [US4] Review gate of US4: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the US4 diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T165 runs again (constitution "Review gate for a phase")
- [X] T167 [US4] Commit of US4: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-007 9 of 9 and SC-008 9 of 9 in `dotnet test` (SC-008 cases 1–4 and 7–9 in
US1, cases 5 and 6 here); the programme airs whatever segment it has

---

## Phase 7a: User Story 5 - Deploy files and workstation checks (Priority: P5)

**Goal**: the deploy files for the new settings and the copy step, then the workstation checks of
quickstart.md §2–§5, including the first real import (SC-011), committed before any board check
(plan.md step 6).

**Independent Test**: on the workstation.

### Deploy files

- [X] T168 [P] [US5] `deploy/labradio.env.example`: under "Director host only" `LabRadio__Programme__PairsBudget=<duration>`, `LabRadio__Programme__PairPause=<duration>` and `LabRadio__Playback__Gain__Tatoeba=<gain-db>` with one-line range comments; the budget-sum comment becomes "Greater than NewsBudget + PairsBudget + RunningOrderBudget."; a new "Import (workstation only)" section with the seven `LabRadio__Import__*` keys and the optional `InfoUrl`, placeholders only (`https://tatoeba.example`, `<ffmpeg-path>`, `<import-state-root>`) (AGENTS.md 9.2; contracts/configuration.md)
- [X] T169 [P] [US5] `deploy/README.md`: set `PreparationLead` to 00:20:00 in the board's untracked environment file before the M2 build starts (with 00:15:00 the M2 build stops at start-up and names the key); the recommended values of the three director keys (00:02:00, 00:00:03, -9); the import on the workstation (exports from the official downloads page at most once a week, the command of contracts/import-command.md, its exit codes, and the resume after a 403 or 451 stop: delete `import/fetch/<clip-host>.json` under the import state root); the copy step of FR-007 (the pool's clips into the director's `<state-root>/audio/` first, existing names skipped, then `pairs/pool.jsonl` to `<state-root>/pairs/pool.jsonl.tmp` and a rename to `pool.jsonl` on the board; about half a gigabyte or less, check the free space first); the M2 board checks of quickstart.md §6–§9 (research.md R14, R16)

### Workstation checks (before the first board check)

- [X] T170 [US5] Workstation check (stop): quickstart.md §2: the operator downloads the four exports and the optional CC0 export from the official downloads page and unpacks them into `<import-state-root>/import/exports/` under the names of contracts/import-state-root.md; record the CC0 archive's member name (research.md R11) in `docs/experiments/<date>-m2-exit.md`
- [X] T171 [US5] Workstation check (stop): quickstart.md §3, the first real import: pass: `pool_size` at least 200; `min_request_gap` at least the crawl delay; every `stored` clip with before and after measures, an after true peak ≤ -1.5 dBTP, and every clip whose gain was not capped at -16 LUFS ± 0.5 LU (SC-011); record the join counts, the content types, final hosts and hop count of the first clips, whether FFmpeg started with the cleared environment (else the variables passed), one `source_url` opened in a browser, and the `dropped` counts by reason (research.md R11, R12, R13, R16) in `docs/experiments/<date>-m2-exit.md`
- [X] T172 [US5] Workstation check (stop): quickstart.md §4, the second run: pass: 0 `request` records for clips whose source is stored, the pool keeps its records (SC-011, SC-010 case 20 on real data); record in `docs/experiments/<date>-m2-exit.md`
- [X] T173 [US5] Workstation check (stop): quickstart.md §5, a replay run with pairs: copy the pool and clips into the director's workstation state root by the step of T169; trigger a development run; pass: `running-orders/<day>.1.json` holds the ident, the news units, one pairs unit of 5 pairs (`pair_japanese` with the Tatoeba gain and the pair pause, then `pair_english`) and the sign-off; the dashboard shows `executor.process pairs` with 5 `speak` spans under it; with the speech host stopped a new run's pairs unit holds Japanese entries only; with the pool file renamed away the running order has no pairs unit (US1, US4); record in `docs/experiments/<date>-m2-exit.md`
- [X] T174 [US5] Delivery gate of US5 part 7a: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T175 [US5] Review gate of US5 part 7a: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the 7a diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T174 runs again (constitution "Review gate for a phase")
- [X] T176 [US5] Commit of US5 part 7a: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected; nothing from the import state root, the exports or the clips); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: deploy files committed; the first import has a pool of at least 200 pairs

---

## Phase 7b: User Story 5 - M2 exit checks on the board (Priority: P5)

**Goal**: the 20 min preparation lead and the new keys in the director's deploy environment, the
copy step, the deploy, then the board checks that plan.md "Exit checks of M2" names, each recorded
in the M2 exit record (plan.md step 7; quickstart.md §6–§9).

**Independent Test**: on the director board, after the import, the copy and the deploy.

**Record rules**: the exit record names machines by role or class only (AGENTS.md 3.1, 3.5, 3.6),
marks each measured value "Internal lab measurement" (5.3), writes times in UTC (2.3), and holds no
address, hostname, account, path, sentence text, contributor name or private project name (rules
3, 4, 5, 6).

### Board checks (stop at each)

- [X] T177 [US5] Board check (stop): in the director's untracked environment file set `LabRadio__Programme__PreparationLead` to 00:20:00 and the three new director keys, before the M2 build starts (contracts/configuration.md "Director host: changed rule and start value"); record in `docs/experiments/<date>-m2-exit.md`
- [X] T178 [US5] Board check (stop): the copy step of `deploy/README.md` (quickstart.md §6): pass: every pool record's clip exists in the director's `audio/`, the pool arrived by rename; record the space the clips use (FR-007, SC-015) in `docs/experiments/<date>-m2-exit.md`
- [X] T179 [US5] Board check (stop): deploy the M2 build per `deploy/README.md`; pass: start-up passes the budget-sum check and the director log shows no start-up error; record in `docs/experiments/<date>-m2-exit.md`
- [X] T180 [US5] Board check (stop): 3 programmes on the room speaker, scheduled or inside the on-air hours (quickstart.md §7): pass: each plays the ident, the news, a pairs unit of 5 pairs (Japanese clip, pause, English) and the sign-off, every entry ended before `hard_out_at`, 3 of 3 (SC-001, US5 scenario 1); the 32 and 44.1 kHz mono WAVs play at their own rate (research.md R15); record in `docs/experiments/<date>-m2-exit.md`
- [X] T181 [US5] Board check (stop): listening check over the 15 Japanese clips of T180, each scored by SC-002: complete (plays from start to end with no word cut off), clearly audible (at the listening position every word is heard with no change of the volume set for the English voice), barely audible (a word is heard only after a volume change); pass: 15 of 15 `played`, at least 14 of 15 complete and clearly audible, 0 of 15 barely audible (SC-002, US5 scenario 2); note whether the 3 s pause suits; record the score per clip in `docs/experiments/<date>-m2-exit.md`
- [X] T182 [US5] Board check (stop): 3 development runs in a row (quickstart.md §8): pass: 15 distinct `pair_id`s over the 3 running orders (SC-003, US5 scenario 3); record in `docs/experiments/<date>-m2-exit.md`
- [X] T183 [US5] Board check (stop): measure one speech WAV from the director's `audio/` on the workstation with the import's measure command (`ebur128=peak=true:metadata=1:dualmono=false`) (quickstart.md §9): pass: an integrated loudness inside the recorded speech range, so the -9 dB Tatoeba gain compares like with like (research.md R13, R16); record in `docs/experiments/<date>-m2-exit.md`
- [X] T184 [US5] M2 exit record `docs/experiments/<date>-m2-exit.md` (redacted, AGENTS.md 5.8): every count of T170 to T183 with its pass threshold, the FFmpeg environment, the content types, final hosts and hop count, the copy and its space
- [X] T185 [US5] Delivery gate of US5 part 7b: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T186 [US5] Review gate of US5 part 7b: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the 7b diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T185 runs again (constitution "Review gate for a phase")
- [X] T187 [US5] Commit of US5 part 7b: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: every board check of M2 is recorded

---

## Phase 8: Polish and cross-cutting concerns

**Purpose**: document drift, notices and licences, the full validation of quickstart.md §1, the
leak check, and the completed M2 exit record with the session count

- [X] T188 [P] Compare `specs/003-japanese-pairs/contracts/*.md` and `specs/003-japanese-pairs/data-model.md` with the code constants (keys, reasons, entry kinds, file layout, exit codes, log fields); list any drift in the implement report for a Spec Kit amendment (AGENTS.md A.1); edit no specification file
- [X] T189 [P] Licences and notices: `THIRD-PARTY-NOTICES.md` lists every package, asset and content source that M2 uses (no new package; the Tatoeba and FFmpeg rows exist; AGENTS.md L.7); `tests/LabRadio.Tests/Fixtures/tatoeba/README.md` states that the fixtures are invented (L.6); `REUSE.toml` covers both new projects and the fixtures (the `**` Apache-2.0 annotation) or gains a row in this commit
- [X] T190 Full validation, quickstart.md §1: `dotnet build -c Release` 0 warnings; `dotnet test -c Release` passes on the workstation with no board, audio device, model server, FFmpeg or network (SC-014), and the counted totals hold: SC-004 15 of 15, SC-005 300 of 300, SC-006, SC-007 9 of 9, SC-008 10 of 10, SC-009 5 of 5, SC-010 30 of 30, SC-013 12 of 12; `reuse lint` passes; the `git ls-files` line of §1 prints nothing (SC-012 part 2, FR-007)
- [X] T191 Scan coverage: one planted-violation Theory row per source scan in `tests/LabRadio.Tests/Conventions/` (test style, test timing, literals, comment references, system clock, sink access) with a path under `src/LabRadio.Shared/` or `src/LabRadio.Pairs.Import/` (or `tests/LabRadio.Tests/Import/` for the test scans) is reported, so the scans cover the new projects (research.md R18)
- [X] T192 Run the leak check of `.githooks/pre-commit` on the staged diff and the pre-commit checklist of AGENTS.md rule 11; stage by explicit path only
- [X] T193 Complete the M2 exit record `docs/experiments/<date>-m2-exit.md`: the M2 session count against the plan of 2 (range 2–3) and the M2 result; pass: recorded, 1 of 1 (SC-015; quickstart.md §10) (depends on T184)
- [X] T194 Delivery gate of Polish: `dotnet build LabRadio.slnx` 0 warnings and `dotnet test` pass; `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` 0 warnings (AGENTS.md A.4, A.7; SC-014)
- [X] T195 Review gate of Polish: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Polish diff, against its tasks in `specs/003-japanese-pairs/tasks.md`, the spec and contract sections they cite and `.specify/memory/constitution.md`; each finding is fixed, recorded as a task in `specs/003-japanese-pairs/tasks.md`, or rejected with a one-line reason in the implement report; then T194 runs again (constitution "Review gate for a phase")
- [X] T196 Commit of Polish: `reuse lint` passes against `REUSE.toml`, `THIRD-PARTY-NOTICES.md` is complete (L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

---

## Dependencies & Execution Order

### Phase dependencies

- Setup (Phase 1) → Foundational (Phase 2): one commit (T031). Phase 2 blocks every story. Inside
  Phase 2 the guards and the move (T012 to T019) come before any new behaviour.
- US1 (Phase 3) needs Phase 2.
- US2 (Phase 4) needs Phase 2 (the shared sender, storage and runner; `PairRecord`) and T068 (US1:
  the shared state-root names); it needs no other US1 task, so it can run beside US1 after T068.
- US3 (Phase 5) needs US1 (the pool reader, the selection and the pairs executor).
- US4 (Phase 6) needs US1 (T071 and T073: the fallbacks and the `content_omitted` rule); it changes
  no production code.
- US5 part 7a (Phase 7a) needs US1 to US4; T171 needs the network and the operator's exports; T176
  commits the deploy files before the first board check.
- US5 part 7b (Phase 7b) needs 7a, the import result of T171 and a deploy.
- Polish (Phase 8) needs 7a for T188 to T192; T193 needs 7b (the board results in the record).

### Within each story

- Tests first and red; fakes and fixtures before the tests that use them.
- Records and settings before stores; stores before executors; executors before the workflow
  builder; the shared library before the import.
- Delivery gate → review gate → done gate again → commit, once per phase.

### Parallel opportunities

- Phase 1: T003 and T007 together; then T009 and T010 together.
- Phase 2: T012, T013 and T014 together; after the move, T020 and the `[P]` contract tests T021,
  T022 and T025 together; then T026 and T027 together.
- US1: T032 and T034 together; the `[P]` test tasks together; then T068, T070 and T072 together.
- US2: T082, T083 and T084 together; the `[P]` test tasks together; then T127 to T134 (the `[P]`
  ones) together.
- US3: T145, T147 and T151 together (three files).
- US4: T157, T158, T160 and T164 together (four files).
- US5 7a: T168 and T169 together; then T170 to T173 in order. 7b: the board checks in order.

---

## Parallel Example: User Story 1

```text
Task: "Generated test clips in tests/LabRadio.Tests/Fakes/TestClips.cs"
Task: "Private-scope state in tests/LabRadio.Tests/Fakes/FakeWorkflowContext.cs"
Task: "SC-004 cases 10 to 12 and pool reader tests in tests/LabRadio.Tests/Pairs/PairPoolTests.cs"
Task: "SC-004 case 2 and selection tests in tests/LabRadio.Tests/Pairs/PairSelectionTests.cs"
```

## Parallel Example: User Story 2

```text
Task: "Export fixtures in tests/LabRadio.Tests/Fixtures/tatoeba/"
Task: "Fake clip server in tests/LabRadio.Tests/Fakes/FakeClipServer.cs"
Task: "Scripted process runner in tests/LabRadio.Tests/Fakes/ScriptedProcessRunner.cs"
```

## Parallel Example: User Story 3

```text
Task: "SC-004 case 1 in tests/LabRadio.Tests/Pairs/PairSelectionTests.cs"
Task: "SC-004 case 4 in tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs"
Task: "SC-005 in tests/LabRadio.Tests/Pairs/PairRotationTests.cs"
```

## Parallel Example: User Story 4

```text
Task: "Speech fault in tests/LabRadio.Tests/Support/ProgrammeRig.cs"
Task: "SC-008 case 5 in tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs"
Task: "Aired after fallback in tests/LabRadio.Tests/Playout/PairsPlayoutTests.cs"
Task: "SC-012 part 1 in tests/LabRadio.Tests/Programme/PairsSpeechTextTests.cs"
```

## Parallel Example: User Story 5

```text
Task: "Director and import keys in deploy/labradio.env.example"
Task: "Lead change, import and copy step in deploy/README.md"
```

---

## Implementation Strategy

### MVP first (US1)

US1 alone airs pairs after the news from a pool placed in the state root by hand, and carries the
M2 MAF lesson (workflow state kept across supersteps). It needs no import: the pool and clips of
its tests are hand-written and generated.

1. Phases 1 and 2 → the shared library under green M1 tests; the contracts know pairs.
2. US1 → a workflow run writes one `RunningOrder` with a pairs unit, or its fallbacks; playout
   airs it.
   **Stop and validate**: `dotnet test`, then a replay run with a hand-placed pool.

### Incremental delivery

1. US2: the import fills the pool from the official exports under the fetch etiquette.
2. US3: the counted rotation cases and the development-run count.
3. US4: the pool failure cases, the pairs-executor failure cases (SC-007) and SC-012 part 1.
4. US5 part 7a: deploy files, the first real import, the workstation replay run.
5. US5 part 7b: the lead change, the copy, the deploy and the board checks.
6. Polish: drift, notices, full validation, leak check, the completed exit record.

---

## Traceability

| Requirement | Tasks |
|---|---|
| FR-001 | T081, T116, T128, T141, T170, T171 |
| FR-002 | T082, T088, T089, T123, T129, T130 |
| FR-003 | T017, T020, T092, T095, T096, T097, T098, T099, T100, T101, T102, T103, T104, T105, T106, T107, T108, T109, T110, T111, T112, T113, T114, T120, T121, T125, T132, T135, T136, T169 |
| FR-004 | T093, T118, T119, T122, T126, T133, T137, T139, T171 |
| FR-005 | T094, T115, T117, T123, T134, T138, T140 |
| FR-006 | T090, T091, T124, T130, T131, T139 |
| FR-007 | T169, T173, T178, T190 |
| FR-008 | T039, T040, T071, T157, T161, T162, T163 |
| FR-009 | T036, T037, T038, T041, T069, T070, T071, T145, T146, T150, T151 |
| FR-010 | T042, T149, T152, T153 |
| FR-011 | T037, T070, T147, T148 |
| FR-012 | T039, T071, T164 |
| FR-013 | T059, T060, T061, T062, T063, T071, T160 |
| FR-014 | T039, T040, T043, T071, T158, T159 |
| FR-015 | T039, T048, T055, T067, T073 |
| FR-016 | T034, T045, T046, T050, T072, T073, T074, T077 |
| FR-017 | T048, T073 |
| FR-018 | T021, T026, T049, T064, T065, T066, T073 |
| FR-019 | T007, T008, T009, T048, T055, T073, T183 |
| FR-020 | T012, T051, T052, T053, T054, T055, T056, T075 |
| FR-021 | T025, T028 |
| FR-022 | T012, T026, T047 |
| FR-023 | T003, T004, T005, T006, T007, T008, T009, T010, T011, T027, T086, T087, T127, T168, T169, T177, T179 |
| FR-024 | T021, T022, T023, T024, T026, T027 |
| FR-025 | T044, T057, T058, T076 |
| FR-026 | T032, T033, T035, T082, T083, T084, T085, T190, T191 |
| SC-001 | T180 |
| SC-002 | T181 |
| SC-003 | T182, T152 |
| SC-004 | T145, T037, T038, T147, T148, T146, T041, T042, T149, T036 (cases 10 to 12), T043, T040, T150 |
| SC-005 | T151 |
| SC-006 | T045, T046 |
| SC-007 | T161, T162, T163 |
| SC-008 | T059, T060, T061, T062, T158, T159, T064, T065, T066 |
| SC-009 | T051, T052, T053, T054, T055 |
| SC-010 | T089, T095, T096, T097, T098, T099, T100, T101, T102, T103, T104, T105, T106, T107, T108, T109, T110, T111, T112, T113, T114, T117, T118, T119, T115, T090, T116 |
| SC-011 | T171, T172 |
| SC-012 | T164, T190 |
| SC-013 | T003, T004, T007, T008, T005, T022, T023, T024, T012, T057, T058, T086 |
| SC-014 | T029, T078, T142, T154, T165, T174, T185, T194, T190 |
| SC-015 | T178, T184, T193 |

The SC-004, SC-008, SC-009, SC-010 and SC-013 rows list one test task per counted case, in the
case order of spec.md (SC-004 15, SC-008 10, SC-009 5, SC-010 30, SC-013 12); in the SC-004 row one
task holds cases 10 to 12. SC-006 has its two parts (3 of 3 slot runs; the withheld pairs result)
and SC-007 its three cases (3 runs each).

---

## Notes

- `cupid:guard` runs before the first edit and `cupid:review` after implement
  (`.specify/extensions.yml`).
- One commit per phase that stands alone, made by its commit task (AGENTS.md A.1, rule 8): staged
  by explicit path, hooks run, never pushed; Setup is committed with Foundational.
- A shared file (`LabRadio.slnx`, `src/LabRadio.Director.Host/DirectorApp.cs`,
  `tests/LabRadio.Tests/LabRadio.Tests.csproj`, `THIRD-PARTY-NOTICES.md`) goes into the first phase
  commit that needs it.
- Nothing from the import state root, the exports, the sources or the clips is ever staged
  (FR-007, AGENTS.md L.5, L.6, 5.8); the hand-written fixtures under
  `tests/LabRadio.Tests/Fixtures/tatoeba/` are the only Tatoeba-format files tracked.
- Board and workstation checks are not part of `dotnet test` (constitution III); their record
  follows AGENTS.md rules 3, 5.3 and 6.

## Phase 9: Convergence

- [X] T197 CRITICAL Write tests/LabRadio.Tests/Shared/Fetch/RobotsPolicyTests.cs test-first with a logged red run: the reply classes of `data-model.md` "robots.txt decision" (200 rules, 204 empty body no restrictions, 404 unavailable, 403 and 451 stop, 429 and 503 server error, a 1xx, and the sender failures `redirect_limit`, `redirect_refused`, `body_too_large`, a timeout and a transport error as unreachable) and the decision on a fake clock (within 12 h of `robots_failed_at` no request; after it the stored rules with a review flag while `robots_good_read.fetched_at` is at most 30 days old, else no request; a capped `Retry-After` that ends later holds every request; a good read clears `robots_failed_at`; an unreachable read leaves it unchanged), expected values as literals (12 h, 30 d, crawl-delay cap 24 h); in tests/LabRadio.Tests/Shared/Fetch/EtiquetteSenderTests.cs add a 204 and a 203 that return their body under the cap and an oversize 2xx that fails `body_too_large` per FR-027, research.md R20 (missing)
- [X] T198 CRITICAL Implement src/LabRadio.Shared/Fetch/RobotsPolicy.cs until T197 passes: policy constants server-error pause 12 h, good-read age limit 30 d, and the crawl-delay cap 24 h moved from src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs:56; reuse `RobotsCache` (`Rules`/`Unavailable`) as the good-read type; make src/LabRadio.Shared/Fetch/EtiquetteSender.cs read the body of any 2xx; update the `FetchExchange.Body` and `RobotsCache` doc comments per contracts/configuration.md, research.md R20 (missing)
- [X] T199 CRITICAL Write tests/LabRadio.Tests/Source/FetchEtiquetteRobotsTests.cs test-first with a logged red run: one test per SC-016 case for the feeds (cases 1–7 and 9–16, 15 of 15) on FeedRig and a fake clock, case 16 through a test-side handler that returns a status 100; update FetchEtiquetteTests.FetchFeedAsync_RobotsUnreachable_DisallowsUntilNextReadAsync (tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs) so robots.txt is read again at each next attempt; in tests/LabRadio.Tests/Source/FetchStateStoreTests.cs add an M1 file without the new fields that reads with them null per SC-016, quickstart.md §1 (missing)
- [X] T200 CRITICAL Make T199 pass in src/LabRadio.Director.Host/Source/FetchStateStore.cs and FetchEtiquette.cs: optional `FetchState` parameters with default null for `data-model.md` Feed fetch state.robots_good_read, .robots_failed_at and .next_request_at; keep the M1 `robots` field as the last read only (rules, unavailable, unreachable) and decide by RobotsPolicy; on a robots.txt 403 or 451 set the M1 `stop_reason`; apply a robots.txt `Retry-After` to `next_fetch_at`; space requests by the rules' `Crawl-delay` (cap 24 h, no floor) through `next_request_at`, written before and after each request; on each feed fetch under stored rules log a warning that names the good-read time and asks for a review of the source; update the class summary per FR-027, contracts/state-root.md (contradicts)
- [X] T201 Write tests/LabRadio.Tests/Import/ClipRobotsTests.cs test-first with a logged red run: one test per SC-016 case for the import (cases 1–11 and 13–16, 15 of 15) on ImportRig and a fake clock, case 8 with exit 75 when no fetch is allowed and exit 69 after a robots.txt 403 or 451, case 7 restarting from the stored `import/fetch/<host>.json`; update ClipFetchPolicyTests.Run_RobotsUnreachable_EndsTheRunWithExit75Async (tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs) to also assert `robots_failed_at`; update tests/LabRadio.Tests/Import/ImportLogTests.cs to the field list of `data-model.md` Import log records.robots and assert a `robots_review` record per SC-016, contracts/import-command.md (missing)
- [X] T202 Make T201 pass: in src/LabRadio.Pairs.Import/Fetch/ClipFetchState.cs optional parameters with default null for `data-model.md` Clip fetch state.robots_good_read and .robots_failed_at; in ClipFetchPolicy.cs decide by RobotsPolicy, under stored rules use their Crawl-delay with the 8 s floor, write `RunStop` `http_403` or `http_451` on a robots.txt 403 or 451, and update the class summary; in src/LabRadio.Pairs.Import/ImportLog.cs a `robots` record with `http_status`, `crawl_delay`, `good_read_at`, `robots_failed_at` and the statuses `rules`, `unavailable`, `stopped`, `server_error`, `stored_rules`, `unreachable` (a log-only enum, so the M1 feed `robots.status` keeps its 3 values), a `robots_review` record and the console warning before each clip request under stored rules; in src/LabRadio.Pairs.Import/ImportRun.cs end with exit 69 after a robots.txt stop and exit 75 after no fetch per FR-003, FR-027, contracts/import-command.md step 6 (contradicts)
- [X] T203 Add Run_UnreadableFetchState_Exits78BeforeAnyRequestAsync to tests/LabRadio.Tests/Import/ImportRunTests.cs: write a truncated `import/fetch/<host>.json`, assert exit 78 and 0 requests; log a red run with the `JsonException` catch in src/LabRadio.Pairs.Import/ImportRun.cs removed, then restore it and rebuild with --no-incremental per FR-003, contracts/import-command.md step 3 (partial)
- [X] T204 Test-first with a logged red run: in tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs add HandleAsync_BudgetEndsBeforeTheChoice_IsOmittedBudgetExhaustedAsync (give tests/LabRadio.Tests/Fakes/FakeWorkflowContext.cs a read hold, advance the fake clock past `PairsBudget`, expect omitted, `BudgetExhausted`, 0 entries and no speak) and keep HandleAsync_FailureBeforeTheChoice_IsOmittedExecutorFailedAsync; in tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs add SC-008 case 10 (pairs omitted `budget_exhausted`, a programme with news) per FR-014, SC-008 case 10 (missing)
- [X] T205 Make T204 pass in src/LabRadio.Director.Host/Workflow/PairsExecutor.cs: before the general catch, catch an `OperationCanceledException` when the budget is cancelled and no pairs are chosen and give `Omitted(SegmentReason.BudgetExhausted)`; check the linked token before `PairSelection.Choose` per FR-014, `data-model.md` Candidate and choice (contradicts)
- [X] T206 Test-first with a logged red run: in tests/LabRadio.Tests/Shared/Fetch/EtiquetteSenderTests.cs an `afterRequest` callback that throws neither hides the caller's cancellation nor replaces the result; then change src/LabRadio.Shared/Fetch/EtiquetteSender.cs so that an in-flight caller cancellation stays the thrown exception per Constitution II (partial)
- [X] T207 Remove the unused `PoolStore.Count` from src/LabRadio.Pairs.Import/Pool/PoolStore.cs per Constitution V (unrequested)
- [X] T208 In an untracked spike under spikes/, measure with the workstation FFmpeg the measure-step stdout length for a generated 60 s mono WAV; if it is over 262144, raise `OutputLimit` in src/LabRadio.Pairs.Import/Audio/FfmpegLoudness.cs; add a tests/LabRadio.Tests/Import/FfmpegLoudnessTests.cs case test-first with a logged red run: a scripted measure output of 60 s of frames in that format is stored, not `measure_failed` per research.md R13 (partial)
- [X] T209 Delivery gate of Phase 9: `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx` with 0 warnings and `dotnet test` passing with the counted totals SC-008 10 of 10 and SC-016 15 of 15 for the feeds and 15 of 15 for the import; `dotnet build LabRadio.slnx -c Release` with the format verify of `Directory.Build.targets` and 0 warnings; `reuse lint`; add a dated addendum (session count, result) to docs/experiments/2026-12-18-m2-exit.md only if the work uses a session after 2026-12-19 per AGENTS.md A.4 and A.7, SC-014, SC-015 (partial)
- [X] T210 Review gate of Phase 9: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Phase 9 diff against T197–T209, FR-003, FR-014, FR-027 and `.specify/memory/constitution.md`; fix each finding, record it as a task or reject it with a one-line reason, then run T209 again per Constitution "Review gate for a phase" (partial)
- [X] T211 Commit Phase 9: stage by explicit path, `git status --short` shows nothing unexpected, `.githooks/pre-commit` runs, message by AGENTS.md 8.7, never push per Constitution "Delivery cadence", AGENTS.md A.1 and rule 8 (partial)

## Phase 10: Convergence

- [X] T212 SC-010 case 29 (Crawl-delay floor) in tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs: move the `[InlineData("3", 8)]` row out of the case 7 Theory `Run_CrawlDelay_SpacesEveryRequestAsync` into its own test, a `Crawl-delay: 3` spaces every clip request by 8 s on the fake clock (literals; the case 7 Theory keeps its other rows) per SC-010 case 29 (partial)
- [X] T213 SC-010 case 28 (changed audio id) in tests/LabRadio.Tests/Import/PoolStoreTests.cs: `Run_AudioIdChanged_ReplacesTheRecordAsync` is the case 28 test; confirm it asserts the old record removed, the new recording fetched and its credit from the new audio id, and add the missing assertion if one is absent per SC-010 case 28 and FR-005 (missing)
- [X] T214 SC-010 case 30 (Crawl-delay cap) in tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs: `Run_CrawlDelayOverADay_SpacesTheRequestsByADayAsync` is the case 30 test; confirm it asserts a `Crawl-delay` over 24 h spaces the clip requests by 24 h on the fake clock per SC-010 case 30 (missing)
- [X] T215 In tests/LabRadio.Tests/Import/ClipFetchPolicyTests.cs assert that the pairs a run does not reach get no `clip` record after robots.txt is read again during the run: extend `Run_RobotsUnreachableOnTheReread_EndsTheRunWithExit75Async` (exit 75) with the `clip` records of the pairs after the first clip, and add the same check for a robots.txt 403 on the re-read (exit 69, `stop_reason` `http_403`); log a red run by removing the early return of src/LabRadio.Pairs.Import/ImportRun.cs (restore and rebuild `--no-incremental`) per FR-003 and FR-026 (partial)
- [X] T216 Delivery gate of Phase 10: `dotnet format LabRadio.slnx`; `dotnet build LabRadio.slnx` with 0 warnings and `dotnet test` passing with the counted total SC-010 30 of 30 in Debug and Release; `reuse lint` per Constitution "Delivery cadence" (partial)
- [X] T217 Review gate of Phase 10: one fresh-context subagent runs `agent-skills:code-review-and-quality` once on the Phase 10 diff against T212–T216, SC-010 cases 28–30, FR-003 and `.specify/memory/constitution.md` "Test style" and "Test timing", and checks the logged red run of T215 per Constitution "Review gate for a phase" (partial)
- [X] T218 Commit Phase 10: stage by explicit path, `git status --short` shows nothing unexpected, `.githooks/pre-commit` runs, message by AGENTS.md 8.7, never push per Constitution "Delivery cadence", AGENTS.md A.1 and rule 8 (partial)
