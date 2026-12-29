# Implementation Plan: M9 More Content

**Branch**: `feature/m9` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/010-more-content/spec.md`

## Summary

Four parts, one for each user story. (1) The feed list takes any number of shows; the choice of the episode becomes a pure
function over the stores and the as-run log, and the candidate walks its list (research.md R1 to R4). (2) Episode files stay in an
archive with a size limit; a hosted service fills a stock after the programme of the day; a stored episode can air again (R5, R6).
(3) The fetch state is kept per feed where it belongs to the feed; audio hosts can be families (R7 to R9). (4) The
writer host gets a second op that translates a Japanese headline, and runs twice, each instance with its own model; the director asks
both, checks both texts and airs one or none (R12 to R17). Its gate was missed; error rate accepted, decided 2026-12-28
([gate record](../../docs/experiments/2026-12-28-m9-japanese-headlines.md)).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`.

**Primary Dependencies**: the M8 set, unchanged versions. No new package. Story 4 uses `EvaluateAsync` and
`LocalEvaluator` of `Microsoft.Agents.AI` 1.29.0, which is referenced already, and a second llama-server
(Hexagon backend) for the first translation model.

**Storage**: files in the state root, as before: optional fields in four records, and episode files that stay
([contracts/records.md](contracts/records.md)).

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `TrackingTimeProvider`; `DirectorTestHost`, `ProgrammeRig`, `PlayoutRig`,
`FeedRig`, `FakeFeedServer`, `FakeClipServer`, extended to several shows and hosts; generated audio.

**Target Platform**: director: linux-arm64, the director board; writer host (Story 4): linux-arm64, the GPU
board and the director board, there beside a model server on the NPU.

**Project Type**: ASP.NET Core hosts; no new project.

**Performance Goals**: a preparation ends within `PreparationLead`; two downloads that hang leave a third of the podcast budget.

**Constraints**: at most 20 requests a day to a host; one download at a time; the archive within its limit at every moment; no
real feed item in tracked files; `dotnet test` with no board, audio device or live model; no real-time limit decides a test.

**Scale/Scope**: 8 to about 20 shows, up to 1,000 records each without a request, 6 new keys, with Story 4 three more (director 1, writer host 2); 45 requirements, 18 criteria. Budget 6
sessions (range 4–9, lab-radio §8). A useful stop is after each story.

## Choices of this plan

Points that the specification leaves to the plan, and those decided during it.

| Point | Choice | Reason |
|---|---|---|
| Time limit of one download | a third of `Programme:PodcastBudget` | two that hang leave time for a stored episode (R3) |
| Episode passed over for its length | not "tried": the omitted reason stays `no_episode`, the log says `too_long` | FR-006 and FR-008 as written |
| Old records without a feed id | count for the first dated show of the list | M8 had one podcast, and it was NHK (R1) |
| Day of the stock count | from the end of the day's programme on | needs no midnight rule (R6) |
| Development run while the stock downloads | refused, `busy` | a cancelled download loses its episode (R6) |
| Failed audio request | holds its host, 404 too | lab-radio §3.2 names no exception; decided 2026-12-27 (R4) |
| Feed blocked by a hold of an earlier day | fetched once after the hold, before the preparation start | nothing was sent that day; decided 2026-12-27 (R7) |
| robots.txt 403 of an audio host | stored as no restrictions, with a flag | a host can later serve a feed; the M8 build can still read the file (R8) |
| Interval of the Japanese feed | 4 h | 17 of 20 requests; at 3 h it is 19 (R9) |
| `status` | schema version 4; 5 with Story 4 | new top-level fields; new `health` and drop fields |
| Episode that fails to play | uses the turn; after two scheduled programmes not chosen again | without it one bad file takes the podcast every day; decided 2026-12-27 (R2) |
| New lasting show | no turn and no stock before the as-run log has a played episode of it | code enforces FR-002, with no setting; decided 2026-12-27 (R2) |
| Number words without a value | fail the translation | FR-038; decided 2026-12-27 (R15) |
| Where the two translations are made and checked | one instance of the writer host for each model, on two boards; the checks and the choice in the director | each host keeps its prompt, corpus and model server on loopback, the director keeps every gate, as since M6; decided 2026-12-28 (R12) |
| Board of the first translation model | the NPU of the director board | the CPU breaks the 7 s limit when the board is busy; decided 2026-12-28 (gate record, section 7) |
| What an instance does | one key, `LabRadio:Model:Role` | ops, prompts and call form always change together; required, so a missing key stops start-up |
| Prompt of the first translation model | token ids from an encoder of its own | the measured form; the package gives other ids (R12) |
| Third model as judge | none | it removed at most two more errors in the gate (R12) |
| The two calls | one after the other, under the present limits of the writer client | at most 315 s of the 600 s news budget (contracts/translate.md) |

Values of the new settings: [contracts/configuration.md](contracts/configuration.md); those of the archive and the
stock (10 GiB, 24 hours, 4 downloads a day) were decided 2026-12-27.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-28 after the placement of Story 4: no principle without a pass or a row in Complexity Tracking.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | lab-radio §8 gives M9 its MAF concepts in part 4 and a listener feature in parts 1 to 3; evaluation in part 4; structured output has no place, because the measured prompts give plain text (R12) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | playout alone opens the sink and writes the as-run log; the choice reads it through `AsRunReader`; the new op is on the writer's route with its token, and its second instance binds loopback only; no route serves an episode; the speech host does not change |
| II. Code first, fail closed | pass | exceptions, Complexity Tracking | code picks show and episode; a model only words or translates a headline, behind the checks, and never judges one; two models are called: Complexity Tracking; an order that cannot be read removes nothing, a store that cannot be read no file that only its records can name; each download has a time limit on `TimeProvider`, which closes the exception of M3 |
| III. Test-first | pass | pass | contract tests of settings, records, routes and the op first; every criterion is a count; the evaluation set runs on recorded answers |
| IV. Determinism, clocks, runtime safety | pass | exceptions, Complexity Tracking | all times on `TimeProvider`; the stock and age rules compare stored instants, listed in the scan's allow-list; the new keys have no default |
| V. Simplicity, milestone discipline | pass | exceptions, Complexity Tracking | no new package, project or interface; one new hosted service; Story 4 follows the measured setup and adds a second model server and a second instance of the writer host; bounded reads of the as-run log stay in M10 |
| VI. Content compliance, licence hygiene | pass | pass | show check before each show; one cap, stop and robots.txt per host for every host met; start-up counts the requests of a day; no model-written Japanese; a notices row for each source; the translation model is MIT; the word list is a separate file with its notice |

## New packages

None. New sources: a `THIRD-PARTY-NOTICES.md` row for each show and, with Story 4, for the Japanese feed, the first translation model
with its tokenizer file, and the word list, in the commit that names it (AGENTS.md L.7). The engine of the NPU server is a public
llama.cpp build with the Hexagon backend, fetched at deploy time with a pinned hash (L.5); the row of llama.cpp names it.

## Project Structure

### Documentation (this feature)

```text
specs/010-more-content/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: configuration.md, records.md, translate.md (Story 4)
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Contracts/              # EpisodeRecord, SegmentEntry, RunningOrderEntry, AsRunEntry: optional fields
                                     # Story 4: WriteEnvelope (op `translate`), WriteEnvelopeCodec, EnvelopeHeader, GateRule
src/LabRadio.Shared/                 # new: the check for Japanese characters; RobotsPolicy.Decide + a parameter
src/LabRadio.Director.Host/
├── Configuration/                   # FeedListSettings, PodcastSettings; new: ArchiveSettings
├── Source/                          # FeedDefinition, FeedReader, EpisodeStore, FeedSourceService, FetchEtiquette,
│                                    #   FetchEtiquetteRegistry, FetchStateStore; new: EnclosureHostRule
├── Podcast/                         # EpisodeChoice, EnclosureDownload; EpisodeRetention becomes EpisodeArchive;
│                                    #   new: EpisodeStock
├── Workflow/                        # PodcastCandidateExecutor, RunningOrderExecutor, PrepareProgramme
├── Programme/                       # DevelopmentTrigger, PreparationRunner
├── Playout/                         # AsRunReader, AsRunLog, PlayoutService
├── Station/, Mcp/                   # FetchHealth, StationStatus, StatusReply, StationTools, history
├── LanPage/, Display/               # local time, "Repeat"
├── Storage/TempFileCleanup.cs       # part files only
└── Story 4: Gate/ (Japanese numbers, name table, translation checks), Source/Data/, News/, Workflow/SelectExecutor, NewsExecutor, Writer/,
                                     #   Configuration/WriterClientSettings, Station/, Mcp/
src/LabRadio.Writer.Host/            # Story 4: op translate, two prompts, Model/ (completion client, encoder), the role

tests/LabRadio.Tests/                # the same folders; Fakes/ and Support/ for several shows and hosts
deploy/                              # labradio.env.example, README.md
```

**Structure Decision**: no new project. The stock is a hosted service of the director, because `ProgrammeGate` and the stores are
there and the state root has one writer.

## Implementation order (for /speckit-tasks)

1. **Setup and foundational**: the show check of the first 4 shows (work of the operator, quickstart §2); the optional record fields
   with contract tests; `AsRunReader` airings; the check for Japanese characters; support code for several shows. **The episode sweep at
   start-up goes in the same commit as the archive (step 3), not before.** Until then one sweep over all shows keeps the file of each show that M3 keeps (R5).
2. **US1 (P1)**: settings (its cases of SC-009), store (FR-012), choice (SC-002, SC-003), candidate loop with the time limit,
   surfaces and gain (SC-004), development run, page time, old records (SC-010). The feed hosts stay unique.
3. **US2 (P2)**: archive (SC-005), replay (SC-006), stock (SC-007), `status` (SC-018 (1), (2)).
4. **US3 (P3)**: fetch state per feed, moved slot, families, robots.txt 403, start-up count (SC-008, the rest of SC-009). The
   check for unique feed hosts goes here.
5. **US4 gate** (quickstart §3), on a spike. It needs no product code and can run beside steps 2 to 4.
6. **US4 (P4)**: first the open measurements on both boards (T107); contract and writer host; numbers and names; selection, phrase and
   bulletin; the evaluation set (SC-014); the 60 recorded answers of the gate through the product, 60 of 60 equal.
7. **Polish**: the documents below, SC-016 to SC-018.
8. **Board phase**, in two parts (decided 2026-12-28), each from a committed build, with fixes of bugs in between: Stories 1 to 3 (quickstart §4 to §6, SC-011, SC-012)
   beside the work on Story 4; then Story 4 (SC-015) and the exit record.

## Tests with no counted case of their own

They go beside the present cases; the sums do not change.

| Test | Beside |
|---|---|
| both downloads hang: each ends at its limit on the fake clock and holds its host, then a stored episode plays | SC-003 |
| 石川 passes as "Ishikawa" by the table; "Ishikawa Prefecture" needs 石川県 in the headline or the other text | SC-014 |
| the encoder: longest and best-scored pieces, bytes for an unknown character, a line break, a special token written in a title stays text | SC-014 |
| `LabRadio:Model:Role` missing or unknown; a tokenizer file missing, with another hash, or set for the role `writer`; `LabRadio:Translator:BaseUrl` missing with the Japanese feed or set without it | SC-014 |
| the first instance or its model server is down: the items from Japanese drop, the English bulletin airs, `status` shows it | SC-014 |
| both instances answer with the same model file: the item drops | SC-014 |
| a play that failed in a development run counts for nothing; an episode that failed twice is no replay and not stock, can be removed, and is not played by a run that names its show | SC-002, SC-005 to SC-007 |
| a lasting show with no played episode gets no stock; a run that names it plays it | SC-002, SC-007 |
| each unread number word fails the text, also in upper case and with the value in the headline | SC-014 |
| before the archive: the sweep of two shows keeps one file of each | SC-003 |
| a refused host: the episode is not marked as requested, is not a download, and is not asked again in this run | SC-003 |
| a second run after two failed downloads sends none | SC-002 (6) |
| an M8 as-run record counts for the first dated show also when it is not the first podcast of the list | SC-010 |
| `?feed=` with an unknown, an empty and a double value: 400, no preparation, the value is not in the reply | SC-003 (11) |
| a running order that cannot be read: nothing removed, no download; a file that no record names goes first, but stays while a store cannot be read | SC-005 |
| start-up with an archive: every episode file stays, part files go | SC-005 |
| an unfinished preparation at start-up: no trim before its programme ended | SC-005 (6) |
| the fill holds the gate: `busy` for a development run, no mute notice | SC-007 |
| no fill that cannot end before the next preparation start | SC-007 (5) |
| a hold that ends before the preparation start delays the fetch, not the day | SC-008 |
| a 404 of a feed: doubled wait up to 24 h, reset by a good fetch | SC-008 (4) |
| a host in upper case, with a final dot, longer than 246 characters, non-ASCII | SC-008 (7), (9) |
| an audio host with a cached 403 that becomes a feed host | SC-008 (14) |
| the pairs import still stops on a robots.txt 403 | SC-008 |
| both ends of each range are valid; the start values together are valid | SC-009 |
| −40 dB and −40 dB together | SC-004 |
| the service order: clean-up before every writer, the stock last | — |

## Changed expectations of the M0 to M8 tests (SC-016)

| Test | Change | By |
|---|---|---|
| `FeedListSettingsTests.Start_TwoPodcastFeeds_…` | two shows are valid | FR-001 |
| `FeedListSettingsTests.Start_ValidList_…`, `Start_EachInvalidFeedValue_…` (same host), `Start_LowerBoundsAndSharedPodcastHost_…` | new fields; one host is allowed; the count of a day | FR-001, FR-026, FR-027 |
| `PodcastSettingsTests` (67108864, 67108865) | the bound is 268435456 | FR-011 |
| `SettingsStartupTests.Start_EachNewSettingMissing_…` | the new keys | FR-042 |
| `EpisodeStoreTests.MergeAsync_KnownEpisode_…`, `MergeAsync_ItemWithoutEnclosure_…`, the theory of skipped enclosures; `FeedReaderTests.Read_Rss20NoTitleOrNoId_…` | URL and size are refreshed; one line per failed check with the number | FR-012 |
| `EpisodeRetentionTests`, most cases; `TempFileCleanupTests.StartAsync_AiredAndUnnamedEpisodeFiles_…`; `StartAsync_TwoShows_…` and `StartAsync_EpisodeStoreLocked_…` of the same class are removed | files stay; start-up has no episode sweep and reads no store | FR-017 |
| `EpisodeChoiceTests`: `Choose_*`, `HandleAsync_FeedSecondsAgainstHardOut_…`, `HandleAsync_StoredFileTooLongOnMeasuredSeconds_…`; `PodcastCandidateExecutorTests.HandleAsync_NewestAiredInScheduledProgramme_…` | the next episode instead of none; `no_episode` instead of `episode_too_long` for a passed-over one | FR-006, FR-008 |
| `PodcastCandidateExecutorTests` and `BranchFaultTests`, `…BodyStallsPastPodcastBudget_…`, now `…BodyStallsPastTheDownloadLimit_…` | a body that stalls ends at a third of the budget as `download_failed`, not `budget_exhausted` | FR-013 |
| `AsRunLogTests.AiredEpisodeIds_…`; one case each of `MuteAiredTests`, `StartedRecordTests`, `CompatibilityTests` that calls it | same episodes, with feed id and time | FR-004, FR-005 |
| `NewsRoutingTests` (three expected orders), `WriterAcrossHostsTests` (fixture `in-process-writer.json`) | the episode entry names its feed | FR-004 |
| `ProgrammeTraceTests`, the line of a complete download and the line of an episode tried | feed id and episode id; `Podcast episode tried: …` instead of `Podcast episode chosen: …` | FR-043 |
| `EpisodeRetentionTests.HandleAsync_TooLongFileAndNewerRecord…` | `no_episode` instead of `episode_too_long` | FR-008 |
| `HostFetchEnclosureTests.DownloadEnclosureAsync_RobotsRefused_…`, row 403 | requested | FR-029 |
| `HostFetchFeedTests`, `FetchEtiquetteTests`, `FetchEtiquetteRobotsTests`, `PodcastFetchScheduleTests`: tests that read the next fetch or the floor | same values, read from the feed's entry | FR-026 |
| `WallClockDeadlineScanTests`, the allowed count of `FetchEtiquette.cs` | 14: the hold times of a 404 or 410 are instants in the fetch state too | FR-026 |
| `PageStateTests.Page_PreparationNotStarted_…`, `Page_PreparationRuns_…` | local time | FR-015 |
| `StatusContractTests`, `FetchHealthTests`, `HistoryTests.HistoryRecord_Fields_…`, `McpTrustTests`, `HistoryErrorTests`, `QuestionToolArgumentTests`, `QuestionToolsTests`, `ToolReplyLeakTests`, `DefaultSinkTests`, `MuteToolTests`, `QuestionErrorTests`, `QuestionFailureTests`, `QuestionTraceTests` | schema version 4, then 5 with Story 4; new fields in the first three | FR-004, FR-024 |
| Story 4: `WriteEnvelopeCodecTests`, `StatusContractTests`, `GateDropRatesTests`, writer card | one more op, two more rules, one more skill, two more fields in `health` | FR-037, FR-038 |
| Story 4: `WriterHostSettingsTests.Start_EachKeyMissing_…` | one more required key, the role | FR-042 |
| Story 4: `DirectorModelScanTests` | `Gate/Data/japanese-names.txt` is exempt by name: two rows hold the name of a company that the scan takes for a model client | FR-039 |
| `DirectorStartTests`, service order | the stock service at the end | FR-023 |
| `StateRootPathsTests.EpisodePart_UrlHash_…`, `EpisodeStoreTests`, `EnclosureDownloadTests`, `TempFileCleanupTests`, helpers of `EpisodeChoiceTests` and `PodcastCandidateExecutorTests`, `StateRootCopy` | a part file is `<url-hash>.part.mp3`, so that the decoder takes it (bug `part-file-not-decoded`) | FR-018 |

`FetchStateStoreTests` and `CompatibilityTests.ReadAsync_FirstBuildHostFileWithStop_…` stay as they are. A test that fails and is not in
this table is a finding, not an expectation to change.

## Exit checks of M9

| Check | Where | How | Pass |
|---|---|---|---|
| Show check | workstation | quickstart §2 | SC-001; 8 shows for SC-011 |
| Japanese headlines gate | **GPU board**, a spike over loopback; review on the workstation | quickstart §3 | SC-013: missed; error rate accepted, decided 2026-12-28 |
| Model servers of Story 4 | **both boards** | quickstart §3, before any code | `write` without the prompt cache: 10 of 10 calls in time; the NPU server beside the radio: 60 of 60 calls in time, memory |
| Delivery gate | workstation | quickstart §1 | SC-002 to SC-010, SC-014, SC-016, SC-018 |
| Update | **director board**; with Story 4 **both boards** | quickstart §4 | unit active, `status` |
| Each show, three programmes, replay, limit, hours | **director board** | quickstart §5, §6 | SC-011, SC-012 |
| Bulletin with Japanese headlines | **both boards** | quickstart §6 | SC-015 |
| Documents, exit record, process table | workstation | quickstart §7 | SC-017 |

## Documents to change

| Document | Change |
|---|---|
| `docs/ideas/lab-radio.md` | §3.2 "Podcasts", "Fetch etiquette" (state per feed and per host); §3.3 "Levels" (show gain), "Segment fallback" (next show, replay, failed play); §3.5 "As-run log" (changed in 3.0.3; compare it with the code); §3.7: the Proposed rows of M9 settled; §5.2 "Contract rules": a failed download tries another episode; §5.4: the optional fields; §8, §9.2: results; §12: M9 topics decided; version and changelog. Story 4: §3.4 the checks of a translation, §5.1 the second model, §5.2 op `translate`, §5.4 the unit of the items from Japanese; §3.5, §3.6, §6 and §7.1 (changed in 3.3.0) compared with the build |
| `docs/research/lab-radio-research.md` | §4.4: each show check with its date; §8.1: the terms of the Japanese feed (read 2026-12-28) |
| `deploy/README.md` | new section 15: update, shows, shared hosts, families, how to clear a stop, archive, stock, log, rollback. Story 4: section 5, the flag `--no-cache-prompt`; section 15, the NPU server and its unit, the second instance of the writer host, the tokenizer file, the order of the update |
| `deploy/labradio.env.example` | the new keys; a second podcast entry; with Story 4 the Japanese feed, `LabRadio__Translator__BaseUrl` and the two writer host keys |
| `THIRD-PARTY-NOTICES.md` | a row for each show and feed |
| `README.md` | status |
| `docs/process-improvements.md` | the M9 column, with the exit record |

## Risks

- **An M8 build deletes the archive** at its start, and those episodes are not requested again. The rollback says to copy them first.
- **Story 4 airs wrong items**: about 3 of 10 (SC-013, accepted). The phrase says that a model translated them; a better local model is an
  open topic (lab-radio §12).
- **The NPU stays blocked** after its server was killed, for example by the system when memory runs out: the Japanese headlines are missing
  until the board is restarted by hand. `status` shows it; the English news goes on. T107 measures the free memory.
- **`write` without the prompt cache reads the whole prompt each time** (R12). T107 measures it against the 7 s limit.
- **A surname that is also a place name passes** (FR-039).
- **The terms of the Japanese feed** allow private use (digital terms read by hand 2026-12-28, research document §8.1). A term forbids a
  change that alters the sense; decided 2026-12-28: private listening only, the error rate is said in the phrase and the documents.
- **Fewer than 8 shows, or fewer than 1,000 hours.** Three large shows carry the hours (specification, Assumptions). The show checks
  start first. This happened: 7 shows, 840.3 hours, accepted 2026-12-29 (SC-011).
- **An audio host that fails** is held for an hour or more, and all its shows with it; other shows and the stock cover that day.
- **A long programme** of up to an hour or more holds the gate; the daily start and `FitAllowance` do not change.
- **The first days**: with an empty archive, two failed downloads still mean no podcast, and only NHK plays until the development runs
  of the new shows are done.
- **The memory of one feed** of 16 MiB, read whole. Feeds of different hosts can be read at once (**Inferred**: about 100 MB
  for a moment).

## Complexity Tracking

The carried rows of the M5, M6 and M8 plans ([../006-resume-and-routing/plan.md](../006-resume-and-routing/plan.md),
[../007-writer-across-boards/plan.md](../007-writer-across-boards/plan.md), [../009-touch-display/plan.md](../009-touch-display/plan.md))
stay, except one: the enclosure GET without a time limit of its own (carried from M3) ends with Story 1. New:

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV: a derived time limit, a third of `PodcastBudget`, instead of a setting | It must always fit the budget. Scope: one download | A setting needs a check against the budget and has no other useful value |
| IV: constants instead of settings: 2 downloads for one preparation, 2 failed plays of an episode, 48 h of the same-story rule; the stop text of the first translation model | All are fixed by the specification (FR-007, FR-006, FR-035) or by the measured setup (FR-037) | Settings that must have one value |
| II: a second model at run time, CAT-Translate 3.3B, in a second instance of the writer host on the director board | The checks compare two translations; one model alone had 35 of 60 wrong (gate record). Scope: op `translate`, the only op of that instance; its texts pass the checks of contracts/translate.md, not `RestatementGate`, which needs an English source | One model with a table of names: 6 of 13 passing texts wrong, and no check saw it |
| II: a known error rate on air, 28 % of the items from Japanese | Accepted, decided 2026-12-28. Scope: these items, after a phrase that names the model translation | No setup measured had fewer than 20 % wrong |
| V: a Unigram encoder of its own in the writer host, for one model | The model needs the ids of its original tokenizer | `Microsoft.ML.Tokenizers` 2.0.0 gave other ids for 60 of 60 prompts (Internal lab measurement, research.md R12); the GGUF vocabulary splits words differently |
| IV: a constant instead of a setting: the stock service looks once a minute | It only delays the start of a download. Scope: `EpisodeStock` | No machine needs another value |
| V: the old top-level `next_fetch_at` and `feed_floor` are still written beside the entries of the feeds | A rollback to M8 must keep the etiquette | Without them the M8 build cannot read the file, because both are required |
