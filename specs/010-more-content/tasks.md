---

description: "Task list for M9 more content"
---

# Tasks: M9 more content

**Input**: Design documents from `specs/010-more-content/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md),
[contracts/](contracts/), [quickstart.md](quickstart.md)

## Rules

**Start condition**: the files of `specs/010-more-content/` and `docs/ideas/lab-radio.md` 3.0.3 are committed before the first task; that
commit and the test counts of the branch are in the implement report. Before the code of Phase 7: lab-radio 3.3.0 and the changed files
of this folder are committed.

**Tests**: MANDATORY (constitution III, test-first). A test task comes before the code task it covers; each test fails before its code,
and its red run is logged. A compile error for a member that the code task adds counts as red; the log names the member. A counted case
that passes when written is named as such in the log, and a mutant shows once that it can fail. `dotnet test` needs no board, audio
device or live model. "Test style", "Test timing", "Literals and constants" and "Comments" of the constitution apply.

**Every task**: `cupid:guard` runs before the first edit; each MAF, A2A and .NET API is checked against the pinned package (AGENTS.md
A.3, A.6); no package, project or interface that plan.md does not name; SPDX headers (L.4); time through `TimeProvider`, a new stored
instant goes into the allow-list of `WallClockDeadlineScanTests`; one declaration per contract value, contract tests use literals; no
requirement, criterion, task or research id in code; no lab value, real feed item, headline or episode in a tracked file (FR-044);
`dotnet format LabRadio.slnx` before staging (A.7).

**Counted cases**: each case of a criterion has its own test or Theory row and is named in one task, by its number in the
specification. The maps are at the end.

**Changed expectations**: a changed expectation of an M0 to M8 test belongs to a row of plan.md "Changed expectations"; any other one
stops the task and is reported. No test is skipped between phases.

**(stop)**: the task needs the operator or a board. It says what it waits for and starts only after that. No restart or deploy from the
preparation lead to the sign-off of the daily programme. A board is free when no preparation, programme, development run or stock
download runs on it and no other work uses it. The board rules are this paragraph and the stop rule of quickstart.md §4.

**Gate, review and commit**: the last three tasks of a phase are those of the constitution ("Delivery cadence", "Review gate for a
phase"). Nothing is pushed.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel once its dependencies are done (no file shared with an open task); at most 3 workers
- **[Story]**: US1 (a different show from day to day), US2 (archive and replay), US3 (shared and changing hosts), US4 (Japanese
  headlines, optional)

Short paths: `Director/` is `src/LabRadio.Director.Host/`, `Tests/` is `tests/LabRadio.Tests/`.

---

## Phase 1: Setup and Foundational

**Purpose**: the record fields, the airings with their feed, one shared check and the test support for several shows. One commit.

- [X] T001 [P] Wire tests with literal JSON in `Tests/Contracts/HandoffRecordTests.cs` and `Tests/Contracts/EpisodeRecordTests.cs`: `feed_id` on the three records and `replay` on two of them, last and absent when null; `feed_bytes`; a record of M8 without them is read (contracts/records.md) (FR-004, FR-022, FR-041)
- [X] T002 `src/LabRadio.Contracts/SegmentResult.cs`, `RunningOrder.cs`, `AsRunEntry.cs`, `EpisodeRecord.cs`: the optional fields. Rules: data-model.md `SegmentEntry.feed_id`, `SegmentEntry.replay`, `RunningOrderEntry.feed_id`, `RunningOrderEntry.replay`, `AsRunEntry.feed_id`, `EpisodeRecord.feed_bytes`. T001 passes (FR-004, FR-012, FR-022)
- [X] T003 [P] Check for Japanese characters, tests first in a new `Tests/Shared/Text/JapaneseCharactersTests.cs` (Han, Hiragana, Katakana, half-width Katakana, 々; none for Latin letters with macron, digits and punctuation), then a new `src/LabRadio.Shared/Text/JapaneseCharacters.cs` (research.md R11) (FR-001)
- [X] T004 Tests in `Tests/Playout/AsRunLogTests.cs`: the last airing by feed id and episode id, only from `ended`/`played` records of scheduled programmes; equal episode ids of two feeds stay apart; a record without a feed id counts for the feed that the caller names; the scheduled programmes in which an episode ended as `player_failed`, not those of development runs; the feeds with a played episode of any run. The calls in `MuteAiredTests.cs`, `StartedRecordTests.cs` and `Tests/Contracts/CompatibilityTests.cs` follow (research.md R1, R2) (FR-002, FR-004 to FR-006)
- [X] T005 `Director/Playout/AsRunReader.cs`: airings, failed plays and the shows that have played replace `AiredEpisodeIds`, its callers in `Podcast/`, `Storage/` and `Workflow/` follow with no other change; `AsRunLog.cs` and `PlayoutService.cs` write the feed id of the entry (data-model.md "Turn and airings": `EpisodeAiring`). T004 passes (FR-002, FR-004 to FR-006)
- [X] T006 Test support for several shows, with no changed test: `Tests/Support/DirectorTestHost.cs` (`AddFeedList`), `FeedRig.cs`, `EpisodeStoreSeed.cs`, `ProgrammeRig.cs`, `FeedBodies.cs`, and enclosure routing for each host in `Tests/Fakes/FakeFeedServer.cs` and `FakeClipServer.cs`; a helper writes the play of a show into the as-run log, development runs included; the feeds and the audio are hand-written or generated (FR-002, FR-044)
- [X] T007 Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T008 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the phase diff once against its tasks, the sections they cite and the constitution; each finding is fixed, recorded as a task in `specs/010-more-content/tasks.md`, or rejected with a one-line reason in the implement report; after a fix T007 runs again
- [X] T009 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete; staged by explicit path; message by AGENTS.md 8.7; `.githooks/pre-commit` runs; never pushed

**Checkpoint**: User Story 1 can start.

---

## Phase 2: Entry checks

**Purpose**: the shows and the Japanese feed are checked early, beside the code. No product code; the results go into documents of later
phases.

- [X] T010 Check tool under `spikes/`, untracked: reads one feed (size, number and hours of episodes, stated sizes, every audio host) and sends one HEAD for the newest episode, redirects included, under the full fetch etiquette (quickstart.md §2) (FR-002)
- [X] T011 (stop) SC-001: quickstart.md §2 for Japanese with Teppei and Noriko, Kanami Sensei (JLPT N5), Japan Eats! and Sumo Kaboom. It waits for the operator, who reads the terms and hears 3 episodes of each show. A show that fails, or that needs Story 3, is replaced by the next one of `docs/research/lab-radio-research.md` §4.4. Pass: at least 4 shows (FR-002)
- [X] T012 [P] (stop) Quickstart.md §3, step 1: the terms of the Japanese feed of The Mainichi, read by the operator and recorded with the date in the state root; T091 puts the result into `docs/research/lab-radio-research.md`. A term that forbids the use drops Phases 6 and 7 (FR-032)

---

## Phase 3: User Story 1 - A different show from day to day (Priority: P1) 🎯 MVP

**Goal**: each day another show plays, and link, page, display, credit and gain are those of the show.

**Independent Test**: three shows with hand-written feeds, fake hosts and a fake clock over seven programme days.

### Tests first

- [X] T013 [P] [US1] SC-009, 12 of 20, in `Tests/Source/FeedListSettingsTests.cs`, `Tests/Director/PodcastSettingsTests.cs` and `Tests/Startup/SettingsStartupTests.cs`: gain, kind, age limit of a dated show and records per show, each missing and invalid; Japanese characters in title and in publisher; an age limit on a lasting show; one URL twice. Both ends of each range; two shows are valid; the start values of contracts/configuration.md are valid together. The rows FR-001, FR-011 and FR-042 of plan.md "Changed expectations" change here (FR-001, FR-010, FR-011, FR-016, FR-042)
- [X] T014 [P] [US1] SC-003 (10) and SC-018 (5), (6) in `Tests/Source/EpisodeStoreTests.cs` and `FeedReaderTests.cs`: title, length and stated size are refreshed, the URL only before the request; one line for each failed check with its number; every requested record stays and the newest N others (FR-012)
- [X] T015 [P] [US1] SC-002 (1) to (5), (7) to (11) and SC-003 (1), (2), (7), (8), (9) in `Tests/Podcast/EpisodeChoiceTests.cs`, on the pure function: order of the shows, and the reason for each show passed over, each value of data-model.md `Candidate.reason`. Beside them: a failed play of a development run does not count; a run that names a show plays it also when it has no played episode, but not an episode that failed twice (research.md R2) (FR-002, FR-005, FR-006, FR-011, FR-016)
- [X] T016 [P] [US1] SC-003 (3) to (6) and SC-002 (6) in `Tests/Workflow/PodcastCandidateExecutorTests.cs`. Beside them: both downloads hang, each ends at its limit on the fake clock, then a stored episode plays; a refused host leaves the episode unmarked, is no download and is not asked again; a second run after two failed downloads sends none; the omitted reason of FR-008. The log names each show passed over, the episode and its kind: SC-018 (4) for a new and a stored episode (research.md R3) (FR-006 to FR-008, FR-013, FR-043)
- [X] T017 [P] [US1] `Tests/Podcast/EnclosureDownloadTests.cs` and `Tests/Source/HostFetchEnclosureTests.cs`: a download at its time limit is a failed request and holds its host; a stop of the director does not; a body over 64 MiB and within the new limit is stored; a lost episode gives one log line (research.md R3, R4) (FR-007, FR-011, FR-013)
- [X] T018 [P] [US1] `Tests/Podcast/EpisodeRetentionTests.cs` and `Tests/Storage/TempFileCleanupTests.cs`: the sweep over two shows keeps one file of each, at the start and at a preparation (research.md R5 "Before Story 2") (FR-017)
- [X] T019 [P] [US1] SC-004 in a new `Tests/Programme/ShowSurfacesTests.cs`: link, page, display, credit, publisher link and gain for two shows, 12 of 12, with values of the configuration, not of an old record; −40 dB and −40 dB together. In `Tests/LanPage/PageStateTests.cs`: the next start in local time in winter and in summer time, 2 of 2 (FR-009, FR-010, FR-015)
- [X] T020 [P] [US1] SC-003 (11) in `Tests/Programme/DevelopmentTriggerTests.cs`: a named show, its episode aired or not; `feed` unknown, empty or twice gives 400 `unknown_feed`, no preparation, and the value is not in the reply (contracts/records.md) (FR-014)
- [X] T021 [P] [US1] SC-018 (7) in `Tests/Source/FeedSourceServiceTests.cs`: several podcast feeds, each fetched once a programme day; one that fails or is late delays neither the preparation nor another feed (FR-003)
- [X] T022 [P] [US1] SC-010, 4 of 5, in `Tests/Contracts/CompatibilityTests.cs`: a running order, an as-run log and an episode store with its file of the M8 build; an NHK episode that aired is not new, also when NHK is not the first podcast of the list (research.md R1) (FR-004, FR-041)

### Implementation

- [X] T023 [US1] `Director/Source/FeedDefinition.cs`, `Director/Configuration/FeedListSettings.cs` and `PodcastSettings.cs`. Rules: data-model.md `Show.url`, `Show.kind`, `Show.gain`, `Show.max_item_age`, `Show.show_title`, `Show.publisher`; keys: contracts/configuration.md. The check for unique feed hosts stays until T062. `ProgrammeRig` then starts its as-run log with a development play of each lasting show (moved from T006: the kind of a show exists only from here). T013 passes (FR-001, FR-010, FR-011, FR-016, FR-042)
- [X] T024 [P] [US1] `Director/Source/EpisodeStore.cs` and `FeedReader.cs`: data-model.md `EpisodeRecord.feed_bytes`, `EpisodeRecord.enclosure_url`, the number of records, one line per failed check. T014 passes (FR-012)
- [X] T025 [US1] `Director/Podcast/EpisodeChoice.cs` as a pure function that gives the ordered candidates and the reasons, without replays (research.md R2, R3; data-model.md `Candidate.kind`, `Candidate.reason`). T015 passes (FR-002, FR-005, FR-006)
- [X] T026 [US1] `Director/Podcast/EpisodeRetention.cs` and `Director/Storage/TempFileCleanup.cs`: one sweep over all shows. T018 passes (FR-017)
- [X] T027 [US1] `Director/Podcast/EnclosureDownload.cs` and `Director/Source/FetchEtiquette.cs`: the time limit of one download on `TimeProvider`, a third of `ProgrammeSettings.PodcastBudget`, and its outcome for the host. T017 passes (FR-007, FR-013)
- [X] T028 [US1] `Director/Workflow/PodcastCandidateExecutor.cs`: the walk over the candidates, at most 2 downloads for one preparation across its runs, refusals, reasons and log. T016 passes (FR-006 to FR-008, FR-013, FR-043)
- [X] T029 [US1] `Director/Workflow/RunningOrderExecutor.cs` (link, publisher link, gain and feed id of the show), `Director/LanPage/PageRenderer.cs` and `LanPageRoutes.cs` (local time by `ProgrammeClock.LocalTime`). T019 and T022 pass (FR-004, FR-009, FR-010, FR-015)
- [X] T030 [US1] `Director/Programme/DevelopmentTrigger.cs`, `PreparationRunner.cs` and `Director/Workflow/PrepareProgramme.cs`: the named show, checked before the gate is taken. T020 passes (FR-014)
- [X] T031 [US1] `Director/Source/FeedSourceService.cs`: one loop for each podcast feed. T021 passes (FR-003)
- [X] T032 [US1] The result of T011: each show check with its date in `docs/research/lab-radio-research.md` §4.4 and a row for each show in `THIRD-PARTY-NOTICES.md` (AGENTS.md L.7, 6.1) (FR-002, FR-045)
- [X] T033 [US1] Delivery gate of User Story 1 with `scripts/verify.sh` (as T007)
- [X] T034 [US1] Review gate of User Story 1, findings in `specs/010-more-content/tasks.md` (as T008)
- [X] T035 [US1] Commit of User Story 1 with a complete `THIRD-PARTY-NOTICES.md` (as T009)

**Checkpoint**: a useful stop; shows take turns, each episode file goes after air.

---

## Phase 4: User Story 2 - Archived episodes (Priority: P2)

**Goal**: episodes stay up to a limit, a stock grows after the programme, and a stored episode can air again.

**Independent Test**: a small limit, a fake host and a fake clock; read removed files, episodes on air and the request log.

### Tests first

- [X] T036 [P] [US2] SC-009, 6 of 20, in a new `Tests/Startup/ArchiveSettingsTests.cs` and in `SettingsStartupTests.cs`: storage limit, stock hours and stock downloads a day, each missing and invalid; both ends of each range (contracts/configuration.md) (FR-018, FR-023, FR-042)
- [X] T037 [P] [US2] SC-005 (1) to (9) in a new `Tests/Podcast/EpisodeArchiveTests.cs`, which replaces `EpisodeRetentionTests.cs`; the total size, part file included, is read after every step. Beside them: an order that cannot be read stops removals and downloads; a file that no record names goes first, but stays while a store cannot be read; an episode that failed twice goes before the aired ones; each removal is logged with its reason (contracts/records.md "Log lines") (FR-017 to FR-019)
- [X] T038 [P] [US2] `Tests/Storage/TempFileCleanupTests.cs`: at the start every episode file stays and part files go (FR-017, FR-018)
- [X] T039 [P] [US2] SC-006 (1) to (4) and (7) in `Tests/Podcast/EpisodeChoiceTests.cs` and `Tests/Workflow/PodcastCandidateExecutorTests.cs`; (5) in `Tests/LanPage/PageContentTests.cs` and (6) in `Tests/Display/DisplayStateTests.cs`. Beside them: an episode that failed twice is no replay; in `DevelopmentTriggerTests.cs`, a named show plays an episode that aired in a scheduled programme (moved from T020: until T043 the sweep deletes its file, FR-014). The log says `replay`: SC-018 (4) for a replay (FR-006, FR-020 to FR-022, FR-043)
- [X] T040 [P] [US2] SC-007 (1) to (7) in a new `Tests/Podcast/EpisodeStockTests.cs`. Beside them: no download that cannot end before the next preparation start; `busy` for a development run and no mute notice; the lowered limit is trimmed also when the stock is off, and not before the programme of an unfinished preparation ended; a show with no played episode gets no download, and an episode that failed twice is not stock. In `Tests/Director/DirectorStartTests.cs`: the stock service starts last (research.md R2, R5, R6) (FR-002, FR-018, FR-023)
- [X] T041 [P] [US2] SC-018 (1), (2), (3) in `Tests/Mcp/StatusContractTests.cs`: schema version 4, `archive`, `shows` with the lost episodes and with `has_played` false, then true after a development run; `feed_id` in `Tests/Mcp/HistoryTests.cs`; the version in the four other classes that plan.md "Changed expectations" names. SC-018 (8) in `Tests/LanPage/AudioRouteTests.cs`: no route serves an episode file (FR-013, FR-024, FR-025)

### Implementation

- [X] T042 [US2] New `Director/Configuration/ArchiveSettings.cs`, registered in `Director/DirectorApp.cs`. T036 passes (FR-018, FR-023, FR-042)
- [X] T043 [US2] `Director/Podcast/EpisodeRetention.cs` becomes `EpisodeArchive.cs` with "make room" and "remove dated files that are done"; `Director/Storage/TempFileCleanup.cs` loses its episode sweep in the same change. Rules: data-model.md "Archive" (`Archive.used size`, `Archive.protected`, `Archive.order of removal`, `Archive.dated shows`). T037 and T038 pass (FR-017 to FR-019)
- [X] T044 [US2] Replays at the end of the candidates in `Director/Podcast/EpisodeChoice.cs`; room before each download in `Director/Workflow/PodcastCandidateExecutor.cs`; the mark in `RunningOrderExecutor.cs`, `Director/LanPage/PageRenderer.cs` and `Director/Display/DisplayStateBuilder.cs`. T039 passes (FR-018, FR-020 to FR-022, FR-043)
- [X] T045 [US2] New `Director/Podcast/EpisodeStock.cs`, registered last in `Director/DirectorApp.cs`; data-model.md `Archive.stock`. T040 passes (FR-002, FR-018, FR-023)
- [X] T046 [US2] `Director/Mcp/StatusReply.cs`, `StationTools.cs`, `HistoryPage.cs` (it gives `feed_id` since T005, because a test compares its fields with those of `AsRunEntry`; the version changes here) and `Director/Station/StationStatus.cs`. `has_played` comes from the shows that have played in `AsRunReader`. T041 passes (contracts/records.md) (FR-013, FR-024)
- [X] T047 [US2] Delivery gate of User Story 2 with `scripts/verify.sh` (as T007)
- [X] T048 [US2] Review gate of User Story 2, findings in `specs/010-more-content/tasks.md` (as T008)
- [X] T049 [US2] Commit of User Story 2 with a complete `THIRD-PARTY-NOTICES.md` (as T009)

**Checkpoint**: a useful stop; the archive holds its limit and a failed download costs no podcast.

---

## Phase 5: User Story 3 - Shows that share hosts or change them (Priority: P3)

**Goal**: several feeds on one host and audio hosts that change, under the full fetch etiquette.

**Independent Test**: two feeds on one fake host, a host family and the robots.txt answers; read the request log and the fetch state.

### Tests first

- [X] T050 [P] [US3] SC-008 (1) to (6), (14) and (19) in `Tests/Source/HostFetchFeedTests.cs`; (15) for a feed host in `FetchEtiquetteRobotsTests.cs`. Beside them: the wait after a 404 doubles up to 24 h and a good fetch resets it; a cached 403 of an audio host that becomes a feed host. The FR-026 row of plan.md "Changed expectations" changes here, in `FetchEtiquetteTests.cs` and `PodcastFetchScheduleTests.cs` too (FR-026, FR-029)
- [X] T051 [US3] SC-008 (17) and (18) in `Tests/Source/PodcastFetchScheduleTests.cs`, after T050; a hold of an earlier day that ends before the preparation start delays the fetch, one that ends later loses the day; a failed or late fetch is not repeated that day (research.md R7) (FR-003, FR-030)
- [X] T052 [P] [US3] SC-008 (7) to (13) and (16), and (15) for an audio host, in `Tests/Source/HostFetchEnclosureTests.cs`; a new `Tests/Source/EnclosureHostRuleTests.cs`: upper case, a final dot, more than 246 characters, a non-ASCII name (research.md R8) (FR-028, FR-029)
- [X] T053 [P] [US3] `Tests/Shared/Fetch/RobotsPolicyTests.cs`: a 403 with and without the new parameter; the pairs import still stops, in `Tests/Import/ClipFetchPolicyTests.cs` (FR-029)
- [X] T054 [P] [US3] SC-009, the last 2 of 20, in `Tests/Source/FeedListSettingsTests.cs`: more than 20 scheduled requests to one host, a family with one label; exactly 20 is valid; two shows on one host are valid (research.md R9) (FR-027, FR-028, FR-042)
- [X] T055 [P] [US3] SC-010, the fifth case, in `Tests/Contracts/CompatibilityTests.cs`: a fetch state of the M8 build with its stop, wait, count and validators; a file of this build has every field that the M8 build requires (FR-031, FR-041)
- [X] T056 [P] [US3] `Tests/Station/FetchHealthTests.cs`: last request and outcome of the feed itself on a shared host; a family shows the worst state of its hosts (FR-024)

### Implementation

- [X] T057 [US3] `Director/Source/FetchStateStore.cs`: data-model.md `FetchState.feeds` with `next_fetch_at`, `feed_floor`, `gone_interval`, `last_programme_day`, `last_request_at`, `last_outcome`, and `FetchState.robots_forbidden`. T055 passes (FR-026, FR-031)
- [X] T058 [P] [US3] `src/LabRadio.Shared/Fetch/RobotsPolicy.cs`: the parameter for an audio-only host. T053 passes (FR-029)
- [X] T059 [US3] `Director/Source/FetchEtiquette.cs` and `FetchEtiquetteRegistry.cs`: entries per feed, 404 and 410, the shortest interval of the host, providers on demand, robots.txt 403, the log of a redirect to another host, the feed id in every line about a fetch of a feed (also in `FeedSourceService.cs`). T050 passes (FR-026, FR-029)
- [X] T060 [US3] `Director/Source/FeedSourceService.cs`: the programme day of the last request, a stored time outside the window, a hold of an earlier day. T051 passes (FR-003, FR-030)
- [X] T061 [US3] New `Director/Source/EnclosureHostRule.cs`, used by `FeedDefinition.FailedEnclosureCheck`, `EpisodeStore`, `EpisodeChoice` and each hop of `Director/Podcast/EnclosureDownload.cs` (data-model.md `Show.enclosure_hosts`). T052 passes (FR-028)
- [X] T062 [US3] `Director/Configuration/FeedListSettings.cs`: families, the count of a day; the check for unique feed hosts goes. T054 passes (FR-026 to FR-028)
- [X] T063 [US3] `Director/Station/FetchHealth.cs`. T056 passes (FR-024)
- [X] T064 [US3] Delivery gate of User Story 3 with `scripts/verify.sh` (as T007)
- [X] T065 [US3] Review gate of User Story 3, findings in `specs/010-more-content/tasks.md` (as T008)
- [X] T066 [US3] Commit of User Story 3 with a complete `THIRD-PARTY-NOTICES.md` (as T009)

**Checkpoint**: a useful stop; Stories 1 to 3 are complete without Story 4.

---

## Phase 6: Japanese headlines gate (entry of User Story 4)

**Purpose**: SC-013 on a spike. It changes no product code and can run beside Phases 3 to 5, after T012. **Missed; error rate accepted,
decided 2026-12-28:** Phase 7 builds the setup that T070 measured.

- [X] T067 [US4] Spike under `spikes/`, untracked: prompt, schema, name table, number and name rules, review sheet; the feed comes from the fetch spike of G3. Look at the titles of one fetch: do they mark wire copy? If not, stop for a decision (quickstart.md §3, steps 2 and 4; research.md R14 to R17) (FR-032, FR-033)
- [X] T068 [US4] (stop) Quickstart.md §3, step 3, on the GPU board with the spike of `spikes/`: a prompt with the line "Answer with a JSON object." gives the schema, 5 of 5, 0 with thinking. It waits until the board is free and no preparation is due. A miss goes to a decision (FR-037)
- [X] T069 [US4] (stop) Quickstart.md §3, step 4, the stop point: at least 20 development headlines through the spike of `spikes/`, with passes and with drops for each rule and each word. **Fewer than 16 of 20 (80 %): no freeze; it waits for a decision** on the prompt, the rules or the end of the story; a change of the names rule changes FR-038 first. Then prompt, schema, table and rules are frozen by SHA-256 (FR-032) **Result 2026-12-28:** 13 of 18, stop point missed; decided: one more attempt with two models, a name airs when both agree, target 8 of 20 and 0 wrong; frozen after two rehearsals
- [X] T070 [US4] (stop) SC-013: quickstart.md §3, steps 5 and 6: 20 own headlines, none used in T069, once through the frozen spike on the GPU board; review of each passing item by the operator. Pass: at least 14 of 20; 0 passing items with a wrong claim, name or number; 20 of 20 calls within 20 s. The gate record `docs/experiments/<UTC date>-m9-japanese-headlines.md` holds counts and hashes, no headline; it goes into the next phase commit (FR-032) **Result 2026-12-28: missed,** 12 of 20 pass, 2 of them wrong. The marks are those of a language model, not of the operator. Error rate accepted, decided 2026-12-28: Phase 7 and T102 run

---

## Phase 7: User Story 4 - Japanese headlines in English (Priority: P4, optional)

After Phase 5. The setup is the frozen one of the [gate record](../../docs/experiments/2026-12-28-m9-japanese-headlines.md): where a rule here and the
spike differ, the spike decides, and the difference is a finding.

**Goal**: items that exist only in Japanese follow the English items, translated by two models on two boards and checked by code.

**Independent Test**: the evaluation set on recorded answers; a bulletin from hand-written feeds with a fake writer.

### Tests first

- [X] T109 [US4] (stop) Before any code of this phase: the terms of the digital service of The Mainichi read by hand, and a decision whether a translation with the accepted error rate keeps the term on the sense of the article (research §8.1). A term that forbids the use ends the story. The result with its date goes into `docs/research/lab-radio-research.md` (FR-032, FR-045) **Result 2026-12-28:** private use is allowed; decided: private listening only, the error rate stays accepted
- [X] T107 [US4] (stop) Quickstart.md §3, the part before any code: on the GPU board 10 `write` calls with `--no-cache-prompt`, 10 of 10 within 7 s (`LabRadio:Model:CallTimeout`); on the director board the NPU server beside the running services of the radio, the 60 headlines, 60 of 60 calls within 7 s, at least 0.5 GB of memory available at every reading, 0 processes ended for lack of memory, stopped with SIGTERM only. Temporary measurements under the board rules; each waits until its board is free and no preparation is due. The counts go into the gate record under `docs/experiments/`; a miss goes to a decision. Speed and verdicts on the NPU are measured already (gate record, sections 6 and 7). The part on the director board runs after T098, so that the memory is that of the M9 build; the part on the GPU board at any time that its board is free. Server command and engine: gate record, section 7; headlines and token ids: section 5 (FR-032, FR-037)
- [X] T071 [P] [US4] `Tests/Contracts/WriteEnvelopeCodecTests.cs`: literal JSON of a `translate` request and of its reply with one text, an empty `text`; `unsupported_op` under op `write` as the reply to `translate`; `write` stays byte-equal; the two new gate rules in `HandoffRecordTests.cs` (contracts/translate.md) (FR-037, FR-038)
- [X] T072 [P] [US4] `Tests/WriterHost/`: `WriterServiceTests.cs`, `WriterPromptTests.cs`, `WriterRoutesTests.cs`, `WriterStartupTests.cs`, `WriterHostSettingsTests.cs`; the role in `Tests/Support/WriterTestHost.cs` and `WriterHostRig.cs`: the request of each role as a literal (contracts/translate.md "Two instances of the writer host"; `Tests/Fakes/FakeModelServer.cs` gets `/completion`); the hash of each prompt; the prompt of the first model without sections is taken whole and untrimmed, a chat prompt without them still stops start-up; a cut answer and one with reasoning of the second model as an empty text; one corpus line for a call and its replay; the role missing and unknown; the tokenizer file missing, with another hash, and set for `writer`; `unsupported_op` for `write` with the role `translator`; the skills on the card of each role; the token on the op. An answer of the first model that ends at the token cap gives an empty text. (FR-037, FR-042)
- [X] T073 [P] [US4] New `Tests/Gate/JapaneseNumbersTests.cs`: each number form of FR-038, 1億2000万円, 1.2兆円, 三人, 3割, 午後3時, 午後3時半, 正午, 3時間, 27年 as 27 and as 2027, 27年間 as 27 only; no value in 三菱, 千葉, 九州, 万博, 四日市; the lists of counters and exceptions are not empty (research.md R15) (FR-038)
- [X] T074 [P] [US4] New `Tests/Gate/JapaneseNamesTests.cs`: the form of the table, longest first with no overlap (東京都, 京都), 石川 gives "Ishikawa", 石川県 "Ishikawa Prefecture", every word of "Bank of Japan"; in `Tests/Conventions/DirectorModelScanTests.cs`, a row with the name that the scan refuses is clean in `Gate/Data/japanese-names.txt` and a violation in another data file (FR-038, FR-039)
- [X] T075 [P] [US4] New `Tests/Gate/TranslationGateTests.cs`: each check of contracts/translate.md in its order; each unread number word, also in upper case and with its value in the headline; a name from the other text, from the table, from the common words, split and joined; an institution in one text only, both ways; the choice: first, second, none, and the rule of the first text in the `GateResult`, with `overlap_score` 0; the lists of institution words, unread number words and common words are not empty; `RuleDrops` in `Tests/Station/GateDropRatesTests.cs` and `Tests/Mcp/StatusContractTests.cs` (FR-038)
- [X] T076 [P] [US4] `Tests/Source/FeedListSettingsTests.cs` (role `news_japanese`), `FeedSourceServiceTests.cs` (its interval under the shared cap) and `Tests/Workflow/SelectFeedChoiceTests.cs`: SC-014, bulletin cases 3 to 5 and 7 (same story in the bulletin, 47 h, 49 h, a section that is not allowed); the list of allowed sections is unique and not empty; the new role is no link of the fallback chain (FR-033 to FR-035)
- [X] T077 [US4] After T075 (both change `StatusContractTests.cs`). `Tests/Workflow/NewsExecutorTests.cs`, `RunningOrderExecutorTests.cs` and `Tests/News/LastGoodBulletinTests.cs`: SC-014, bulletin cases 1, 2 and 6 (English and Japanese items, no English item left, the phrase missing); the unit of the phrase; 5 items and 60 s in all. `Tests/Writer/WriterClientTests.cs`: the first instance, then the second, with the present limits; the second is not asked after an empty first text; one instance down, `unsupported_op` and one `model_file` in both replies each drop the item only. `Tests/Startup/SettingsStartupTests.cs`: `LabRadio:Translator:BaseUrl` missing with the Japanese feed, set without it. `Tests/Mcp/StatusContractTests.cs`: `translator` and `translator_model_server`, null without the feed, and schema version 5, also in the other classes of its row in plan.md (contracts/records.md). The second fake writer host: `Tests/Fakes/FakeWriterServer.cs`, `Tests/Support/WriterClientRig.cs`, `ProgrammeRig.cs`, `DirectorTestHost.cs` (FR-024, FR-034, FR-036, FR-037, FR-042)
- [X] T078 [US4] SC-014: new `Tests/Gate/HeadlineEvaluationTests.cs` and `Tests/Fixtures/headlines/` with at least 30 hand-written headlines, recorded answers of both models and expected verdicts (`first`, `second`, `drop:<rule>`): at least 2 for each check and each number form, and one each for "half", "dozens" and "noon", all three with the rule `number`; `EvaluateAsync` with `LocalEvaluator` on recorded responses; each item and the number of items is asserted (research.md R13; `REUSE.toml` covers the folder) (FR-040, FR-044)
- [X] T105 [P] [US4] New `Tests/WriterHost/UnigramEncoderTests.cs` with a small hand-written tokenizer file: best-scored pieces, spaces, bytes of an unknown character, a line break, a special token of the template as one id and the same text inside a title as plain text (research.md R12) (FR-037)

### Implementation

- [X] T079 [US4] `src/LabRadio.Contracts/`: `WriteEnvelope.cs` (the op constant `translate`; the factories take the op; payload and result types are those of `write`), `WriteEnvelopeCodec.cs`, `EnvelopeHeader.cs` (more than one supported op), `GateResult.cs`. Rules: data-model.md `WriteEnvelope`, `GateRule.japanese_text`, `GateRule.institution`. T071 passes (FR-037, FR-038)
- [X] T106 [US4] New files in `src/LabRadio.Writer.Host/Model/`: the Unigram encoder over `tokenizer.json`, and the `IChatClient` for `/completion` of llama-server. T105 passes. A completion that ends at the token cap is reported as cut. (FR-037)
- [X] T080 [US4] `src/LabRadio.Writer.Host/`: `Agent/WriterService.cs`, `WriterAgent.cs`, `WriterCard.cs`, `Model/WriterPrompt.cs`, `Configuration/ModelSettings.cs`, `WriterApp.cs`, the project file and the two prompt files under `Model/` with the frozen bytes (`.gitattributes` covers them): the role with its ops, prompts and call form. The prompt loader gets the expected hash and the form, with sections or the whole file as the template (contracts/translate.md; research.md R12). T072 passes. Names in the product: `translate-first.txt` (from `translate-b.txt`) and `translate-second.txt` (from `translate-a.txt`), sources and hashes in the gate record, section 5; no line end is added at the end of the first (FR-037, FR-042)
- [X] T081 [P] [US4] New `Director/Gate/JapaneseNumbers.cs`; `Gate/Data/number-counters.txt` with the frozen bytes and `number-exceptions.txt` with the changes decided on 2026-12-28; `GateData.cs` and the project file. T073 passes. Source and hashes of the frozen files: gate record, section 5 (FR-038)
- [X] T082 [US4] After T081 (both change `GateData.cs` and the project file). New `Director/Gate/JapaneseNames.cs`, `Gate/Data/japanese-names.txt` with the frozen rows and the rows decided on 2026-12-28 (FR-039) (data-model.md `NameRow.japanese`, `NameRow.english`), exempt by name in `Tests/Conventions/DirectorModelScanTests.cs`. A review of every row: 0 rows that break FR-039, the last part of SC-014. T074 passes. Source and hashes of the frozen files: gate record, section 5 (FR-039)
- [X] T083 [US4] After T082. `Director/Gate/`: the checks and the choice for a translation pair, `institution-words.txt` and `unread-number-words.txt` with the frozen bytes and `common-words.txt` with the changes decided on 2026-12-28; the last one beside the build output, not compiled in, with its README, `REUSE.toml` entry, `LICENSES/` text and row in `THIRD-PARTY-NOTICES.md` (AGENTS.md L.6, L.7); `Director/Station/GateDropRates.cs`. T075 passes. Source and hashes of the frozen files: gate record, section 5. Rules: data-model.md `GateResult.overlap_score` (0 for a translation). `REUSE.toml`: `SPDX-FileCopyrightText = "The SCOWL authors, see LICENSES/LicenseRef-SCOWL.txt"`, `SPDX-License-Identifier = "LicenseRef-SCOWL"`; the names of the holders stand only in that file, with the notices that sizes 10 to 35 need and no contact details; README and notices row name the work and its public URL (AGENTS.md 6.2) (FR-038, FR-039)
- [X] T084 [US4] After T083 (project file). `Director/Configuration/FeedListSettings.cs`, `Director/Source/FeedSourceService.cs`, the section filter with `Source/Data/japanese-sections.txt`, `Director/Playout/AsRunReader.cs`, `Director/Workflow/SelectExecutor.cs` and `SelectedItems.cs` (data-model.md `SelectedItems.from_japanese`). T076 passes. Source and hashes of the frozen files: gate record, section 5 (FR-033 to FR-035)
- [X] T085 [US4] `Director/Writer/WriterClient.cs` and `WriterReadiness.cs`, `Director/Configuration/WriterClientSettings.cs`, `Director/DirectorApp.cs`, `Director/Workflow/NewsExecutor.cs`, `RunningOrderExecutor.cs`, `Director/News/DateLine.cs`, `Director/Station/StationStatus.cs`, `Director/Mcp/StatusReply.cs`, `StationTools.cs` (schema version 5): the calls to both instances, the phrase and its unit, the state of the added instance. T077 and T078 pass (FR-024, FR-034, FR-036, FR-037, FR-040, FR-042)
- [X] T086 [US4] SC-014: the recorded answers of the 60 headlines of T070 through the product checks, on the workstation, from the state root: 60 of 60 verdicts equal, the same text chosen; the token ids of the 60 prompts equal those of the original tokenizer, 60 of 60. The result goes into the gate record under `docs/experiments/`. A difference is a fault of the code, not of the record (research.md R17). Recorded answers and verdicts: gate record, section 5 (FR-032, FR-037, FR-038)
- [X] T087 [US4] `THIRD-PARTY-NOTICES.md`: the rows of the Japanese feed, of the first translation model and of llama.cpp (the public build with the Hexagon backend, without the name of its publisher, AGENTS.md 3.7) compared with what is built, the word "planned" removed (AGENTS.md L.5, L.7) (FR-045)
- [X] T108 [US4] The documents of plan.md for Story 4: `docs/ideas/lab-radio.md` §3.4, §5.1, §5.2 and §5.4 as built, §3.5, §3.6, §6 and §7.1 compared with the build; `deploy/README.md` section 5 (`--no-cache-prompt` in the server command) and section 15 (the NPU server: engine and model with pinned hashes, access through the group that owns the NPU device nodes, the stop rules of quickstart.md §4; the second instance of the writer host with `deploy/systemd/labradio-writer.service`; the tokenizer file; both writer hosts before the director; rollback); `deploy/labradio.env.example`; `README.md`, the status. The unit of the NPU server is a text block in section 15, as the model server of the GPU board has no unit file here; no new file in `deploy/systemd/`. Section 12: `LabRadio__Model__Role` and `LabRadio__Model__TokenizerFile` in the settings table; the fallback on the director board needs its own unit name, install folder, state directory and port beside the instance of role `translator`. Section 15: the first paragraph, `schema_version` 5 and the board check of Story 4. The release of the engine, its URL and hash stay in the untracked environment file of the board (AGENTS.md 3.7) (FR-042, FR-045)
- [X] T088 [US4] Delivery gate of User Story 4 with `scripts/verify.sh` (as T007)
- [X] T089 [US4] Review gate of User Story 4, findings in `specs/010-more-content/tasks.md` (as T008)
- [X] T090 [US4] Commit of User Story 4 with a complete `THIRD-PARTY-NOTICES.md` (as T009)

---

## Phase 8: Polish

SC-017 has 9 parts: the 6 documents here, the 3 parts of the exit record in T103. T092 to T094 cover Stories 1 to 3; T108 adds Story 4. Content: plan.md "Documents to change".

- [X] T091 (stop) Quickstart.md §2 for more shows, those that need Story 3 included, until at least 8 passed and their feeds state at least 1,000 hours together (one show failed later: 7 shows, 840.3 hours, accepted 2026-12-29). It waits for the operator. Results in `docs/research/lab-radio-research.md` §4.4, rows in `THIRD-PARTY-NOTICES.md`: 2 of 9. The terms reading of T012 with its date goes into the research document too (FR-002, FR-032, FR-045)
- [X] T092 [P] `docs/ideas/lab-radio.md`: the sections that plan.md names, the Proposed rows of M9 settled, version and changelog: 1 of 9 (FR-045)
- [X] T093 [P] `deploy/README.md` (shows and the first development run of a new one, families, the shortest news interval, archive, stock, how to clear a stop, rollback with the copy of `episodes/`) and `deploy/labradio.env.example` (every new key, two podcast entries, placeholders only): 2 of 9 (FR-042, FR-045)
- [X] T094 [P] `README.md`, the status: 1 of 9 (FR-045)
- [X] T095 SC-016: delivery gate of Polish with `scripts/verify.sh` (as T007; quickstart.md §1); the only changed expectations since M8 are the rows of plan.md; 0 real feed items, headlines or episodes in tracked files. Passed on 2026-12-28 without Story 4; it runs again after T090 (FR-044)
- [X] T096 Review gate of Polish, findings in `specs/010-more-content/tasks.md` (as T008). Done on 2026-12-28 without Story 4; it runs again after T095
- [X] T097 Commit of Polish with a complete `THIRD-PARTY-NOTICES.md` (as T009). It runs twice: with the documents of T091 to T094 and of Story 4 before T098 and the code of Phase 7, and again after T096

---

## Phase 9: Board and exit record

Two parts (decided 2026-12-28). T098 to T101 need only the committed build of Stories 1 to 3 and run before or beside Phase 7. T110 and
T102 need the second commit of T097 and follow the convergence and the review of the whole branch (`cupid:review`, the mandatory
hook after implement).

- [X] T098 (stop) `specs/010-more-content/quickstart.md` §4, steps 1 to 3 and 5, on the director board with the build of Stories 1 to 3; copies for the rollback, `episodes/` included, are kept. It waits until the board is free. Publish from a clean checkout of the last commit before the code of Phase 7 (`git worktree add <folder> <commit>`), not from the working tree; the exit record names the commit (FR-018, FR-024, FR-041)
- [X] T099 (stop) SC-011, first part (7 of 8 shows, miss accepted 2026-12-29): `specs/010-more-content/quickstart.md` §5, one development run for each of at least 8 shows, gain by ear. It waits for the operator in the room and takes as long as the episodes; it can be spread over several days. It starts after the first daily fetch of the new feeds; a show joins the turn when its run has played (FR-002, FR-009, FR-010, FR-014)
- [X] T100 (stop) SC-012: `specs/010-more-content/quickstart.md` §6, steps 1 and 2: 3 programmes, each with another show, development runs included, and the stock after a scheduled programme. The boards may be updated in between (FR-003, FR-005, FR-023)
- [X] T101 (stop) SC-011, the rest: `specs/010-more-content/quickstart.md` §6, steps 3 to 5: replay with 0 requests, the limit in 3 of 3 runs, 1,000 hours (hours missed, accepted 2026-12-29). The airings are prepared as §6 says; no wait for programmes (FR-018, FR-020 to FR-022)
- [X] T110 [US4] (stop) `specs/010-more-content/quickstart.md` §4 with step 4: the writer host of the GPU board, the NPU server and the second instance of the writer host, then the director. After T097 (FR-024, FR-037, FR-042)
- [X] T102 [US4] (stop) SC-015: `specs/010-more-content/quickstart.md` §6, step 6, with a development run after T110 (FR-034, FR-036)
- [X] T103 SC-017, exit record `docs/experiments/<UTC date>-m9-exit.md` in its 3 parts: the redacted results of T011, T012, T091, T070 with its accepted error rate, T086, T095, T098 to T102, T107 and T110; the carried topics (slug, severity, reason); the process table (sessions against the plan of 6, range 4–9; late-task share; escaped defects). Also the M9 column of `docs/process-improvements.md`. Also `docs/ideas/lab-radio.md` §8 and §9.2 (the results of the Content gate, version and changelog) and the status in `README.md` (FR-045)
- [X] T104 Delivery gate, review gate and commit of `docs/experiments/<UTC date>-m9-exit.md` (as T007 to T009)

---

## Maps

### Requirements

| Requirement | Tasks |
|---|---|
| FR-001 (any number of shows) | T003, T013, T023 |
| FR-002 (show check) | T004, T005, T006, T010, T011, T015, T025, T032, T040, T045, T091, T099 |
| FR-003 (one fetch a day) | T021, T031, T051, T060, T100 |
| FR-004 (feed id and episode id) | T001, T002, T004, T005, T022, T029 |
| FR-005 (turn) | T004, T005, T015, T025, T100 |
| FR-006 (candidate order) | T004, T005, T015, T016, T025, T028, T039 |
| FR-007 (failed download) | T016, T017, T027, T028 |
| FR-008 (omitted reason) | T016, T028 |
| FR-009 (surfaces) | T019, T029, T099 |
| FR-010 (gain) | T013, T019, T023, T029, T099 |
| FR-011 (size limits) | T013, T015, T017, T023 |
| FR-012 (store) | T002, T014, T024 |
| FR-013 (requested once) | T016, T017, T027, T028, T041, T046 |
| FR-014 (named show) | T020, T030, T099 |
| FR-015 (local time) | T019, T029 |
| FR-016 (dated or lasting) | T013, T015, T023 |
| FR-017 (files stay) | T018, T026, T037, T038, T043 |
| FR-018 (storage limit) | T036, T037, T038, T040, T042, T043, T044, T045, T098, T101 |
| FR-019 (order of removal) | T037, T043 |
| FR-020 (replay) | T039, T044, T101 |
| FR-021 (replay counts as airing) | T039, T044, T101 |
| FR-022 ("Repeat") | T001, T002, T039, T044, T101 |
| FR-023 (stock) | T036, T040, T042, T045, T100 |
| FR-024 (`status`) | T041, T046, T056, T063, T077, T085, T098, T110 |
| FR-025 (archive not served) | T041 |
| FR-026 (feeds on one host) | T050, T057, T059, T062 |
| FR-027 (requests of a day) | T054, T062 |
| FR-028 (host families) | T052, T054, T061, T062 |
| FR-029 (robots.txt 403) | T050, T052, T053, T058, T059 |
| FR-030 (moved programme time) | T051, T060 |
| FR-031 (M8 fetch state) | T055, T057 |
| FR-032 (entry gate) | T012, T067, T069, T070, T086, T091, T107, T109 |
| FR-033 (Japanese feed, wire copy) | T067, T076, T084 |
| FR-034 (place in the bulletin) | T076, T077, T084, T085, T102 |
| FR-035 (same story) | T076, T084 |
| FR-036 (phrase) | T077, T085, T102 |
| FR-037 (two translations) | T068, T071, T072, T077, T079, T080, T085, T086, T105, T106, T107, T110 |
| FR-038 (gate rules) | T071, T073, T074, T075, T079, T081, T083, T086 |
| FR-039 (name table) | T074, T082, T083 |
| FR-040 (evaluation set) | T078, T085 |
| FR-041 (old records) | T001, T022, T055, T098 |
| FR-042 (settings stop start-up) | T013, T023, T036, T042, T054, T072, T077, T080, T085, T093, T108, T110 |
| FR-043 (log of the choice) | T016, T028, T039, T044 |
| FR-044 (hand-written test data) | T006, T078, T095 |
| FR-045 (documents) | T032, T091, T092, T093, T094, T087, T103, T108, T109 |

### Success criteria

| Criterion | Cases by task |
|---|---|
| SC-001 (show check) | T011 |
| SC-002 (turns) | T015: 1–5, 7–11; T016: 6 |
| SC-003 (choice) | T015: 1, 2, 7, 8, 9; T016: 3–6; T014: 10; T020: 11 |
| SC-004 (surfaces) | T019: 12 and 2 |
| SC-005 (archive) | T037: 1–9 |
| SC-006 (replay) | T039: 1–7 |
| SC-007 (stock) | T040: 1–7 |
| SC-008 (hosts) | T050: 1–6, 14, 19; T052: 7–13, 15, 16; T051: 17, 18 |
| SC-009 (settings) | T013: 12; T036: 6; T054: 2 |
| SC-010 (records) | T022: 4; T055: 1 |
| SC-011 (content gate) | T099: shows; T091 and T101: hours; T101: replay, limit |
| SC-012 (three programmes) | T100 |
| SC-013 (Japanese headlines gate) | T070 |
| SC-014 (Story 4 rules) | T078: the set; T086: the 60 recorded answers; T076: bulletin 3–5, 7; T077: bulletin 1, 2, 6; T082: review of the rows |
| SC-015 (Story 4 on the board) | T102 |
| SC-016 (earlier tests) | T095 |
| SC-017 (documents, exit record) | T092: 1; T091: 2; T093: 2; T094: 1; T103: 3; T087 and T108 add Story 4 |
| SC-018 (operation) | T041: 1, 2, 3, 8; T016 and T039: 4; T014: 5, 6; T021: 7 |

### Tests with no counted case (rows of plan.md, in order)

| Row | Task |
|---|---|
| both downloads hang | T016, T017 |
| 石川 and "Ishikawa Prefecture" | T074 |
| the encoder | T105 |
| the role, the tokenizer file, `LabRadio:Translator:BaseUrl` | T072, T077 |
| the first instance or its model server down | T077 |
| one model file in both replies | T077 |
| a failed play of a development run; an episode that failed twice | T004, T015, T039, T037, T040 |
| a lasting show with no played episode | T004, T015, T040 |
| each unread number word | T075 |
| the sweep of two shows | T018 |
| a refused host | T016 |
| a second run after two failed downloads | T016 |
| an M8 record when NHK is not first | T022 |
| `?feed=` unknown, empty, double | T020 |
| an unreadable order; a file that no record names | T037 |
| start-up with an archive | T038 |
| an unfinished preparation at start-up | T040 |
| the fill holds the gate | T040 |
| no fill that cannot end in time | T040 |
| a hold that ends before the preparation start | T051 |
| a 404 of a feed, doubled and reset | T050 |
| odd host names | T052 |
| a cached 403 of a host that becomes a feed host | T050 |
| the pairs import still stops on a 403 | T053 |
| ends of the ranges; the start values together | T013, T036, T054 |
| −40 dB and −40 dB | T019 |
| the service order | T040 |

## Dependencies & Execution Order

- Phase 1: T001 → T002 → T004 → T005 → T006; T003 beside them.
- Phase 2: T010 → T011; T012 at any time. Only Phase 6 and T091 wait for it.
- Phase 3 after T009. The tests side by side; then T023 first; T024 beside it; T025 → T026 → T027 → T028 → T029 → T030; T031 after T023.
  T032 after T011.
- Phase 4 after T035: T042 → T043 → T044 → T045 → T046. T043 is one change: a build that keeps the start-up sweep deletes the archive.
- Phase 5 after T049: T057 and T058 → T059 → T060; T061 after T059; T062 after T061; T063 after T057.
- Phase 6 after T012, beside Phases 3 to 5: T067 → T068 → T069 → T070.
- Phase 7 after T066 and T070: T109 → T107 before any code (the director board part before T106); then the tests, T077 after T075; T079; then two lines side by side,
  T106 → T080 (writer host) and T081 → T082 → T083 → T084 (director); T085 after T080 and T084; T086 after T080 and T085; T087 and T108 after
  T086; then T088 → T089 → T090.
- Phase 8 after T090; T092, T093 and T094 ran before Phase 7. T091 can start after T066 and must end before T097. Phase 9: T098 → T099 → T100 → T101
  after T066 and the commit of the deploy documents, beside Phase 7; the director board part of T107 after T098;
  T110 → T102 after T097; then T103 → T104.
- User Stories 2 and 3 use the settings and the choice of User Story 1. User Story 3 does not need User Story 2, but they share files, so they run
  one after the other.
- All tests are one assembly: a test compiles when the types of the others exist. Workers side by side join before the red run is
  logged; a setting key in `Support/` or `Fakes/` is always the constant (a scan test checks it).

## Parallel examples (at most 3 workers)

- Phase 1: T001 (records) and T003 (Japanese characters).
- US1: T013 (settings), T014 (store), T015 (choice); then T016, T017, T019; then T018, T020, T021; T022 when one is free.
- US2: T037 (archive), T040 (stock), T041 (status); then T036, T038, T039.
- US3: T050 (feeds), T052 (audio hosts), T054 (settings); then T053, T055, T056.
- US4: T071, T072, T105; then T073, T074, T075; then T076, T077; code T106 → T080 beside T081 → T082. Polish: T092, T093, T094.

## Implementation Strategy

MVP: Phases 1 to 3, a different show each day. Each phase is a commit of its own with a green gate, and a stop after each story is
useful. The operator's checks (T011, T012) and the gate of Phase 6 start early, because they decide which shows play and what
Phase 7 builds. A board gets a build only by T098, by T110 and by an update that fixes a bug; temporary measurements under the board rules (T068, T070, T107) are allowed. A cut of scope is decided separately; the first one is User Story 4.

## Phase 10: Convergence

- [X] T111 Treat an episode store that cannot be opened as `store_unreadable` in `Director/Workflow/PodcastCandidateExecutor.cs`, as `status` does, so that the other shows play; an executor test with a malformed and a locked store per SC-003 (8) (partial)
- [X] T112 Pass over a stored episode file whose bytes do not match its SHA-256 or that cannot be opened, with one log line, in `Director/Workflow/PodcastCandidateExecutor.cs` and `Director/Source/EpisodeStore.cs`, with tests; the log line in `deploy/README.md` per spec.md "Edge Cases", missing or damaged file (partial)
- [X] T113 Leave out "region" and "nuclear power plant" at the end of a name too, in `Director/Workflow/SelectExecutor.cs`, with a test row for each per FR-035 (partial)
- [X] T114 Correct the edge case of a writer host that is down or older in `specs/010-more-content/spec.md`: what airs and what `status` shows per `contracts/translate.md` (contradicts)
- [X] T115 [P] A row for the English feed of The Mainichi in `THIRD-PARTY-NOTICES.md` section 3 per AGENTS.md L.7 (missing)

## Phase 11: Convergence

- [X] T116 Read a store that cannot be opened as an unreadable one in `Director/Podcast/EpisodeArchive.cs`, so that the other shows still download: files that no readable record names stay. The stock keeps its look a minute later, so a store that is locked for a short time does not end its day. The `store` case of `Tests/Podcast/EpisodeArchiveTests.cs` changes; an executor test in which the other show's episode was never requested; the line in `deploy/README.md` per SC-003 (8) and spec.md "Edge Cases", store of one show (partial)
- [X] T117 Fetch a podcast feed once after a hold that its own read of robots.txt got, when no request for the feed was sent that day and the hold ends before the preparation start, in `Director/Source/FetchEtiquette.cs` and `FeedSourceService.cs`; a loop test with 429 and `Retry-After` on robots.txt, and one with a hold that ends too late per FR-030 (partial)
- [X] T118 Leave out "strait", "ocean", "trough", "canal", "mountains", "expressway" and "metropolitan area" at the end of a name too, in `Director/Workflow/SelectExecutor.cs`, with a row for each in `Tests/Workflow/SelectFeedChoiceTests.cs` per FR-035 (partial)
- [X] T119 Delete at start-up also a part file with the name of earlier builds (`<url-hash>.part`) in `Director/Source/EpisodeStore.cs`, with a case in `Tests/Storage/TempFileCleanupTests.cs`; the comments of `Director/Storage/TempFileCleanup.cs` name both forms per spec.md "Edge Cases", crash in the middle of a download (partial)
- [X] T120 [P] A row for the new part file name in `specs/010-more-content/plan.md` "Changed expectations": `StateRootPathsTests`, `EpisodeStoreTests`, `EnclosureDownloadTests`, `TempFileCleanupTests` and the helpers of `EpisodeChoiceTests` and `PodcastCandidateExecutorTests` per SC-016 (missing)
- [X] T121 [P] A row in `Tests/Gate/TranslationGateTests.cs`, `Choose_UnknownName_DropsAsName`: "Ishikawa Prefecture" fails with `name` when the headline has 石川 only and the other text lacks it per plan: "Tests with no counted case" (partial)
- [X] T122 [P] Correct `deploy/README.md` section 15: the Japanese headlines are installed and the unit of the NPU server has run; compare the unit text with the installed one per FR-045 (contradicts)

## Phase 12: Convergence

- [X] T123 Close T104, which is ticked although its last complete run of `scripts/verify.sh` failed and nothing is committed: 1 of 5213 tests, `AirAsync_MuteOnFromBeforeAir_PlaysAsWithMuteOffAsync` in `Tests/Playout/MuteTests.cs`, was denied access when it created `as-run/` in its new state root; 36 of 36 repeats of the class passed. Find the cause, or add this sighting to the topic `as-run-in-use-at-cleanup` of the exit record; then a complete run that passes, its counts in the record, and the commit of the closing documents. Runs last per SC-016 (partial)
- [X] T124 Correct the closing documents by the findings of their review: in `docs/experiments/2026-12-29-m9-exit.md` the topics `crawl-delay-over-limit`, `own-refusal-holds-host`, `number-forms` and `host-state-fails-status`, the builds that T098 asks for, the counts of the two convergence reviews, a topic for the memory of the model server over time, and the open items from M5 to M7; the state of the content gate in `specs/010-more-content/spec.md`; the notes at T091 and T101; the status in `README.md`; the robots.txt check of a new audio host in `deploy/README.md`; Japan Eats! in `docs/research/lab-radio-research.md` §4.4 per SC-017 (partial)
- [X] T125 [P] Leave out "sea" at the end of a name too, in `Director/Workflow/SelectExecutor.cs`, with a row for "South China Sea" in `Tests/Workflow/SelectFeedChoiceTests.cs`; "Red Sea" then also matches "Red", which only drops a headline per FR-035 (partial)
- [X] T126 [P] Say in FR-030 of `specs/010-more-content/spec.md` that a hold that the feed's own read of robots.txt got gives one more fetch a day, as research.md R7 says per FR-030 (contradicts)
- [X] T127 [P] State in `deploy/README.md`, at the log line "robots.txt holds <id> a second time", and in the class comment of `Director/Source/FetchEtiquette.cs` (moved by the branch review to `Director/Source/FeedSourceService.cs`, which keeps the count) that a restart during the second hold allows one more attempt; the feed itself still gets at most one request a day per FR-030 (partial)
- [X] T128 [P] State the exception in FR-007 of `specs/010-more-content/spec.md`: after a restart, the downloads of a show whose store cannot be read do not count toward the 2 of a preparation. To count them as reached would stop the other shows, against SC-003 (8) per FR-007 (contradicts)
- [X] T129 [P] Narrow the row "the episode store of one show" in `deploy/README.md`: when files must go because the storage limit was lowered, and a store cannot be opened at the first look after the programme, no stock download starts until the next programme has ended or a restart per FR-018 and FR-023 (partial)

## Phase 13: Convergence

- [X] T130 CRITICAL: check each redirect hop of a feed against the robots.txt rules in use, in `Director/Source/FetchEtiquette.cs`: today only the first URL is checked, so a redirect on the same host to a disallowed path is requested. The audio download checks each hop already (`FetchEtiquetteRegistry.cs`). A refused hop gets no request, and the feed waits as after a disallowed path. Test first in `Tests/Source/HostFetchFeedTests.cs`, for a news feed and a podcast feed. The pairs import has the same gap for the redirect of a clip (`src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs`): not in M9, so it becomes a carried topic in `docs/experiments/2026-12-29-m9-exit.md`, whose counts of tests, tasks and convergence runs follow per Constitution VI and lab-radio §3.2 "robots.txt" (partial)
- [X] T131 [P] Look for part files of both forms in the two assertions "no part file left" of `Tests/Workflow/PodcastCandidateExecutorTests.cs` (`HandleAsync_FreshUnrequestedEpisode_…`, `HandleAsync_BodyStallsPastTheDownloadLimit_…`): `*.part` does not match `<url-hash>.part.mp3`, so they cannot fail; a mutant that keeps the part file shows once that they can per plan: "Changed expectations", part file name (partial)
- [X] T132 [P] Correct two comments: `Director/Configuration/ProgrammeSettings.cs`, `PodcastBudgetKey` (one download ends at a third of the budget; the budget is not its only time bound), and `Director/Startup/StartupChecks.cs`, the summary and the parameter `gateData` (the lists for the Japanese headlines stop start-up too) per plan: Complexity Tracking, a third of `PodcastBudget` (contradicts)
