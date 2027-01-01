# Implementation Plan: M11 Non-stop Radio

**Branch**: `feat/m11` | **Date**: 2026-12-30 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/012-non-stop-radio/spec.md`

## Summary

A timetable in the configuration gives the blocks of a day (research.md R2, R3). Each block has a workflow run of its own; two can run
beside the block on air, and a register keeps what each one chose, also over a restart (R1, R4, R5). Playout becomes one loop over the day that
closes every gap with recorded material and writes down what stays silent (R9 to R12). The operator pauses the broadcast for
development runs (R6). News, page, display and newsroom follow the blocks (R15, R16), an audio output agent of its own takes over mute and
level (R17, R18), and stories join the fill when their terms allow it (R20). Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`. The page has plain JavaScript modules, with
no build step.

**Primary Dependencies**: the M10 set, unchanged versions. `ModelContextProtocol.AspNetCore` moves from the director to the audio output
agent; the display gets `ModelContextProtocol.Core` ("New packages").

**Storage**: files in the state root, as before (data-model.md, "Files in the state root of the director"); one small file of the audio
output agent in a folder of its own.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; fake `TimeProvider`; whole windows in `dotnet test` with a scripted player and
file stores in a temporary folder; the scripts of the page in Jint.

**Target Platform**: linux-arm64, both boards; win-x64 or linux-x64 workstation for development, tests and the import; a current browser for
the page.

**Project Type**: ASP.NET Core hosts, one display program, one import tool; new: one host, the audio output agent.

**Performance Goals**: at most 10 s between two entries (FR-022); the next `started` record within 60 s of a stop (SC-020); ready within 60 s
with the logs of a year (SC-011); a change of mute on the display within 1 s (FR-042).

**Constraints**: the fill sends no request and waits for no speech; two preparations share no story, pair or episode; at most 20 requests to
a host on a UTC day; the audio output agent never delays what airs; `dotnet test` with no board, audio device or live model (FR-051); no
real-time limit decides a test.

**Scale/Scope**: a window of 14 hours, about 14 blocks and 840 as-run records a day (estimated); 54 requirements, 26 criteria; 8 sessions,
range 6–11.

No open clarification. What only the board or a reading by hand can show is in research.md R21, each with its check.

## Choices of this plan

| Topic | Choice | Where |
|---|---|---|
| Id of a block | `yyyy-MM-ddTHHmm`, local | R2 |
| Form of the timetable | an indexed list; a repeat names the start of its block | R3 |
| Choices of a running preparation | in memory, and in `choices.json` beside its checkpoints | R4 |
| Two at once | two places, taken by one loop in the order of air | R5 |
| Development blocks | times fixed from the request; no fill before the first one is ready | R6 |
| Memory of dropped items | the log of the check results; development runs count; `StoryChoice` leaves them out | R7, R15 |
| Calls to the writer and the translator | one at a time for each host, as for speech; the time limits start with the turn | R5 |
| Workflow graph | that of M5; a block without a part gets `not_planned` from its step | R8 |
| NHK bulletin | chosen by the episode step, placed before the pairs | R8 |
| Margin | 5 s; at most 10 s are valid | R9 |
| Ident missing | human recordings one at a time; news next once it has played | R10 |
| Links of run-time fill | only from recordings that are there | R11 |
| Run-time fill | a running order of its own for each block, indexes from 100,000 | R11 |
| Start of a silence after a crash | write time of `playout/on-air`, touched every 10 s while an entry plays | R12 |
| Stock with an empty timetable | none | R13 |
| Dry run | `--dry-run` of the director program | R14 |
| `status` route | `GET /control/status`, schema version 6 | contracts/control-routes.md |
| Number of the persona 16 in code | `PersonaId.Timetable`, id `timetable` | data-model.md |
| State of the audio output agent | a file of its own: time of the mute, level | R17 |
| Mute state on the display | a question every 500 ms | R18 |
| Clean-up of running orders | every id, so those of M1 to M10 too; the update keeps a copy | R19 |
| Story recordings | WAV at the loudness of the pair clips, outside the limit of the archive | R20 |

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-30 after Phase 1 design: every row passes or has a row in Complexity Tracking.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass, one step open | several runs at once with their own sessions, checkpoints and recovery are the MAF concept; the result is heard through the whole window. The exception for `history` ends: the text of the constitution changes in its own Spec Kit step, in the Polish phase (FR-052) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | playout alone opens the sink and writes the as-run log; run-time fill goes through it. The audio output agent has one token of its own, reads no file of the radio and, when M11 ends, alone sets mute and level. Until Story 4 the director keeps its mute (FR-015; lab-radio §12 "M11 specification topics"); no board ever has both. "From M11" in the constitution means from the build that brings the agent (decided 2026-12-30); the FR-052 step corrects its text. The clean-up of the speech host lies in its GPL project and knows nothing of the director |
| II. Code first, fail closed | pass | pass with the carried exceptions | timetable, choice, reservation and fill are code; no new model call; every step keeps its one result, also `not_planned`; a text that a check dropped does not come back |
| III. Test-first | pass | pass | contracts of records, routes, settings and tools first; the kill-and-resume runs, the 3 windows and the 10 faults are counted; board checks are named (SC-018 to SC-020) |
| IV. Determinism, clocks, runtime safety | pass | pass with one exception | planned starts, silences over a restart and ages of files are instants of the schedule or of a file, listed in the scan's allow-list; waits run on the monotonic clock; each new key is required and stops start-up; constants: Complexity Tracking |
| V. Simplicity, milestone discipline | pass | pass with one exception | the graph, the stores and `UnitFit` stay; no database, no new interface, no parent workflow; the new project and the MCP client: Complexity Tracking |
| VI. Content compliance, licence hygiene | pass | pass | fill sends no request; start-up and dry run count the requests of a day; the terms of the story host are read by hand before any fetch; redirects follow robots.txt; a notices row for each new package and for the stories |
| VII. Groundings, personas, agents | pass | pass | the 16th card comes with the timetable; fill, pause and recovery belong to `continuity`, the supply to `recordings`. The audio output agent is equipment, not a persona. Period names stand only in the card files, and there is no time signal (FR-048) |

## Project Structure

### Documentation (this feature)

```text
specs/012-non-stop-radio/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: configuration.md, control-routes.md, records.md, station-surfaces.md, audio-output-agent.md
├── checklists/          # spec quality
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Contracts/                     # AsRunEntry, RunningOrder, RunningOrderUnits, SegmentResult, DisplayState (changed);
                                            # StoryRecord, SpeakerState (new)
src/LabRadio.Shared/
├── Storage/JsonLinesTail.cs                # new: reads what was added since
├── Configuration/SettingParser.cs          # local time (changed); what director and agent both read (Story 4)
└── Personas/PersonaId.cs, Cards/timetable.json and the changed cards

src/LabRadio.Director.Host/
├── Configuration/TimetableSettings.cs      # new; ProgrammeSettings, FeedListSettings, DirectorSettings, ArchiveSettings (changed)
├── Programme/
│   ├── Timetable.cs, Block.cs              # new: blocks of a day; ids in ProgrammeIds.cs
│   ├── BroadcastControl.cs                 # new: broadcast, pause, development run; ControlRoutes.cs
│   ├── Reservations.cs                     # new
│   ├── PreparationScheduler.cs, PreparationRunner.cs, ProgrammeClock.cs, DevelopmentTrigger.cs   # changed
│   ├── StateCleanup.cs, DryRun.cs          # new
│   └── removed: ProgrammeGate.cs
├── Workflow/                               # PrepareProgramme, the steps, SegmentSummaryStore, RunningOrderStore (fill order)
├── Continuity/FillChoice.cs, StationPhrases.cs   # new
├── Playout/
│   ├── PlayoutService.cs                   # the loop over the day
│   ├── BlockPlayer.cs, BlockAir.cs, BlockOrders.cs, GapFiller.cs, SilenceRecorder.cs   # new
│   ├── AsRunIndex.cs                       # new, in the place of AsRunReader.cs
│   └── removed in Story 4: MuteControl.cs, MuteStore.cs, the sink commands of PwPlayPlayer.cs
├── Gate/GateResultIndex.cs                 # new; GateResultLog (changed)
├── News/, Speech/, Writer/, Storage/       # changed: locks, turns of the calls, paths
├── Podcast/                                # EpisodeChoice, EpisodeStock, EpisodeArchive (changed)
├── Source/                                 # ItemFilter, StoryChoice, FeedSourceService, FetchEtiquette, FetchStateStore (changed)
├── Stories/StoryStore.cs                   # new
├── Station/StationDay.cs                   # new, in the place of CurrentProgramme.cs; StationStatus.cs with StatusReply
├── Display/, LanPage/, Newsroom/           # changed
└── removed in Story 4: Mcp/

src/LabRadio.AudioOutput.Host/              # new: settings, token scheme, sink commands, state file, unmute time, four tools
src/LabRadio.Display/                       # SpeakerClient.cs (new); settings, screen
src/LabRadio.Pairs.Import/                  # command `stories`; redirect check; limits as parameters
src/LabRadio.Speech.Host/                   # last use of a file, clean-up (GPL-3.0-or-later)
src/LabRadio.ServiceDefaults/Authentication/ControlTokenAuthenticationHandler.cs   # the "refused" line

tests/LabRadio.Tests/, tests/LabRadio.Speech.Host.Tests/
deploy/systemd/labradio-audio-output.service, deploy/labradio.env.example, deploy/README.md
```

**Structure Decision**: folders by responsibility, as before; `Continuity/` is new because the preparation and playout share the choice of
the fill. The audio output agent is a project of its own because it is a program of its own, outside the radio (FR-038).

## New packages

| Package | Version | Licence | Used by |
|---|---|---|---|
| `ModelContextProtocol.AspNetCore`, with `ModelContextProtocol` and `ModelContextProtocol.Core` | 2.4.0, unchanged | Apache-2.0 | audio output agent; no longer the director |
| `ModelContextProtocol.Core` | 2.4.0, now pinned directly | Apache-2.0 | display program (client) |

It brings one more file into the display: `Microsoft.Extensions.AI.Abstractions` 10.11.0 (MIT, transitive). The notices name 11.0.1 for the
other hosts, so its row gets both versions, in the same commit (AGENTS.md L.7). The stories get a row with Story 5.
`Directory.Packages.props` gets the direct pin, and its label "director host only" changes.

## Implementation order (for /speckit-tasks)

0. **Entry**: hours of the stock on the board, recorded; below 21 the M10 build gets 10 downloads a day (quickstart §2). The result
   does not stop the build.
1. **Foundational**. SC-023 but its ids. Record fields and enum values with their contract tests; locks for the files and the hosts that two
   runs share; `JsonLinesTail`, `AsRunIndex` and `GateResultIndex` in the place of the whole reads, with no change of what airs.
2. **US1, blocks (P1)**. SC-002 to SC-007, SC-026, the ids of SC-023, mute part of SC-018.
   1. timetable, ids, clock, checks at start-up; card and class of persona 16;
   2. reservations; choice of several episodes; repeat; `not_planned`; the workflow for a block;
   3. two preparations; resume; kill runs with two sessions;
   4. playout from block to block, mute without a programme, records for blocks that passed;
   5. pause, resume, development run; 6. clean-up in both hosts.
3. **US2, no silence (P2)**. SC-008 to SC-012, dry run of SC-001. Phrases; choice of the fill; planned fill; run-time fill, late and failed
   blocks, missing ident; sink; silence; stock; dry run; then the 3 windows and the 10 faults.
   **Board**: update, Stock gate, pause, six blocks (quickstart §3 to §5). A useful stop.
4. **US3, news (P3)**. SC-013, SC-014. Dropped and reserved items; last good bulletin; NHK in the place of the news; fetch for each news block;
   phrase index.
5. **US4, surfaces (P4)**. SC-015 to SC-019. `StationDay`, page, display, block of a persona; status route; the audio output agent, alone; the
   display as its client; only then the removal of `/mcp`, the mute routes and `MuteControl`, so no build is without a mute.
   **Board**: quickstart §6 to §8.
6. **US5, stories (P5)**. SC-021. Terms first; then redirect check, import, store, fill.
7. **Polish**: milestone ids in comments; documents; cards against the code (SC-022); constitution through its own step; exit record. SC-024,
   SC-025.

Each phase leaves a build that runs. Between US1 and US2 a gap is silent and logged as skipped; that build does not go to the board.

## Tests with no counted case of their own

| Test | Beside |
|---|---|
| two entries with the same index form; an unknown field of an entry; a timetable value with an empty text and entries | SC-002 |
| a block that has no time on the day of the clock change | SC-002 |
| a choice file that is damaged: the block starts its choices again; a choice file without a checkpoint | SC-004 |
| a third block that is due waits and then starts in its order; the second start of a running id is refused | SC-005 |
| a checkpoint folder of a block that is no longer in the timetable, or that has another definition there, is deleted; a written running order after a change of the timetable | SC-005, SC-007 |
| a block with nothing to play has no ident; the last one has ident and sign-off | SC-009 |
| two writers at once on the check results, the phrase index, the last good bulletin and one speech file | SC-005 |
| two calls at once to the speech host, the writer host or the translator: the second waits, and its time limits start with its turn | SC-005 |
| a tail read over a torn line, an unfinished line, a line that cannot be read and a file that got shorter | SC-011 |
| a pause file that cannot be read holds the broadcast; a development-run file that cannot be read | SC-026 |
| no pool of pairs: the clean-up removes no audio file | SC-007 |
| a running order in the state root that is damaged: its block is filled | SC-009 |
| a crash in a long episode: the silence starts at the last touch of `playout/on-air` | SC-009 |
| the dry run with a damaged episode store, and with an episode that states no length | SC-001 |
| the state tool while the sink command hangs; two calls at once | SC-019 |
| the set time on the two days of the clock change | SC-019 |

## Changed expectations of the M0 to M10 tests (SC-024)

| Test | Change | By |
|---|---|---|
| `ProgrammeSettingsTests` | the slot stops start-up; the rule of `MinimumLength` against the lead | FR-007, R5 |
| `DirectorSettingsTests` | 10 s in the place of 30 s as the highest margin; without the time limit of the sink commands (Story 4) | R9, FR-042 |
| `ArchiveSettingsTests`, `FeedListSettingsTests` | 60 downloads a day are valid; a dated show counts once for each news block | FR-025, FR-006 |
| `ProgrammeClockTests`, `PreparationSchedulerTests`, `PreparationRunnerTests`, `PodcastFetchScheduleTests` | blocks in the place of the slot; two runs; fetches for each news block; in `PodcastFetchScheduleTests` a wait of 1 h in place of 2 h, because playout waits for the start of the block | FR-002, FR-010, FR-031 |
| `ProgrammeGateTests` | removed with the class | FR-010 |
| `DevelopmentTriggerTests`, `ResumeTests`, `KillAndResumeTests` | blocks, resume of a development run, new refusals; a refused block keeps the mute of its day; a start after a counted one is too late only at the end of the block minus `MinimumLength` | FR-010, FR-015, FR-016 |
| `PlayoutServiceTests`, `PlayoutRestartTests`, `StartUpScanTests`, `HardOutTests`, `CrashRestartTests`: the cases with a failed ident, a lost sink, a probe before the start, a sign-off, a free gate, nothing that fits, or a start after the hard out | FR-017, FR-018, FR-021, FR-023, and the reads of FR-024 | FR-053 |
| `PairsPlayoutTests`, `PodcastPlayoutTests`, `PlayoutCueTests`, `StartedRecordTests`, `M1RunningOrderTests`, `M2RunningOrderTests`: the cases with a sign-off, a lost sink, or nothing that fits | the sign-off airs also after a failed unit and at most 60 s before the end; probes to the end of the window; silence records | FR-018, FR-022, FR-023 |
| `FailureCaseTests`, `BranchFaultTests`, `NewsRoutingTests`, `LastGoodBulletinTests`, `RunningOrderExecutorTests`, `PodcastCandidateExecutorTests`: the cases that end without content, without an ident, with one episode, with an aired bulletin, with a sign-off in each programme, or with earlier requests | planned fill; a running order without the ident; several episodes; no bulletin that has aired; sign-off in the last block only; downloads counted in the choice file | FR-003, FR-018, FR-019, FR-021, FR-030 |
| `FailureCaseTests`: every item dropped; `NewsExecutorTests`: a workflow state that cannot be read; `AsRunJoinTests`: the last good bulletin | Story 3: a dropped item stays out of the choice, so each run of the case starts without the check results; the loader of the last good bulletin reads its block from the state, so the state fails for the news executor only; a bulletin that has aired does not come back, so the block of the first day does not air | FR-029, FR-030 |
| `PairsFailureCaseTests`: the case with free pairs; `ProgrammeWorkflowTests`, `ReplayPreparationTests`: the cases with two runs over the same items | planned fill takes the pairs; the second run does not get what the first one holds or a check dropped | FR-011, FR-019, FR-029 |
| `ResumeTests`: the two cases that compare the pairs of a resumed block; `KillAndResumeTests`: the days with kills | planned fill follows: the pairs are compared without it, and an entry of fill may repeat what an earlier block has aired | FR-019, FR-020 |
| `PlayoutReportTests`: the case without an ident | the running order is written without the ident, and its other lines are counted | FR-018, FR-021 |
| `PlayoutReportTests`: the cases of a failed entry, of an ident that has not played and of an unreadable running order; `PersonaStatesTests`: the time of the last record; `MuteTests`: the calls of two blocks; `BroadcastControlTests`: the start of the block after one with nothing left to play; `DevelopmentTriggerTests`: the pairs of three blocks | Story 2: the ident is tried again, the rest of the block airs, and a block without a readable running order stays on air for its fill; the sign-off only in the last minute of the last block; no probe between two blocks; at most 60 s early; planned pairs are counted without fill | FR-017, FR-018, FR-019, FR-021, FR-023 |
| `CrashRestartTests`, `KillAndResumeTests`, `StartUpScanTests`, `PlayoutRestartTests`, `PlayoutServiceTests`, `BroadcastControlTests`, `PreparationRunnerTests`, `PreparationSchedulerTests`, `AsRunJoinTests`: the cases that compare all records of a block | Story 2: the records of silences are left out of the comparison; the rest of the sequence is the same | FR-022 |
| `MuteRestartTests`, `DisplayStateTests`, `DisplayIsolationTests`, `StatusContractTests`, `SpeechReportTests`: the set-up only; `PlayoutReportTests`: the end times of the case with entries that would end after the hard out | Story 2: playout reads the as-run log and stays on air to the last minute of a block, so a test waits for its look or pauses the broadcast; the time of the sign-off is kept free | FR-018, FR-019, FR-024 |
| `PlayoutReportTests`, `PersonaStatesTests`: the count of the as-run record | Story 2: one more for each record of a silence | FR-022 |
| `RecordingReportTests`, `NewsroomWireTests`, `PageScriptTests`, `HistoryTests` | Story 2: only the test data changes (the time of the earlier record, the date, the timetable), so that no silence of an earlier day is left to record | FR-022 |
| `PreparationCounterTests`: the case with a free gate | no gate | FR-010 |
| `EpisodeChoiceTests`, `EpisodeStockTests`, `EpisodeArchiveTests` | turn of the shows with replays inside the show; no dated reserve; stock between preparations, its downloads counted for each UTC day; protection until the repeat | FR-003, FR-025, FR-026 |
| `HostFetchFeedTests`, `CompatibilityTests`: the cases with `last_programme_day` | `last_fetch_for` in its place | FR-031 |
| `HandoffRecordTests`: the last members of the enums | the new members follow them (Phase 1) | FR-001, FR-020 |
| `MuteTests`, `MuteAiredTests`, `MuteRestartTests`, `MutePlayoutRulesTests`, `MuteStateTests`, `PageMuteTests` | Story 1: the mute ends with the broadcast day. Story 4: removed; their rules for the sink move to tests of the agent | FR-015, FR-042 |
| `MuteToolTests`, `DefaultSinkTests`, `DisplayMuteTests`, `PwPlayPlayerTests` (the four of the sink's mute) | Story 4: removed or moved to the agent | FR-037, FR-042 |
| `MuteToolTests`, `DefaultSinkTests`, `DisplayMuteTests`, `DisplayStateTests`, `NextStartTests`, `DisplayLeakTests`: the cases of a mute between two blocks, of its end, and of `can_mute` | Story 1: a mute is possible during the whole broadcast day and ends with it or with the development run | FR-015 |
| `NextStartTests`, `PageStateTests`, `PlayoutReportTests`: the cases with the slot or the gate | Story 1: the start of the next block, none with an empty timetable; the log can be read by playout first | FR-002, FR-007, FR-012 |
| `PlayoutCueTests`: the case of a block that fails | Story 1: the failure is reported and playout goes on. Story 2: with the same block, up to its end | FR-012, FR-019 |
| `PlayoutServiceTests`: the case of a block that fails; `PlayoutReportTests`: a `started` record that cannot be written, a fault before the start; `StartedRecordTests`: a record that cannot be written | Story 2: a failure gives the block back, so a second try comes at once and later ones after the probe interval | FR-019, FR-022 |
| `DevelopmentTriggerTests`: the starts of three blocks | Story 2: a block of a development run follows the one before it up to 60 s early too | FR-017 |
| `PlayoutServiceTests`, `FirstBulletinEndToEndTests`: the cases of a development run; `EpisodeStockTests`: the set-up of a development run | Story 1: a development run has blocks, its reply names them, and with a timetable it needs a pause | FR-016, FR-054 |
| `HistoryTests`, `HistoryErrorTests`, `McpToolListTests`, `McpTrustTests` | Story 4: removed; the list of tools and the trust cases come again for the agent; the search for the old question moves to `QuestionStubScanTests`, the search for secrets in the log of the pages to `SignInTests` | FR-037 |
| `StatusContractTests`, `StatusHealthTests`, `StatusPlayoutTests`, `StatusProgrammeTests`, `StatusSegmentsTests`, `ToolReplyLeakTests`, `ShowSurfacesTests` | the route in the place of the tool; blocks; from Story 4 a failure gives 500 without a body, and the cases of `history` and of a mute are gone | FR-037, FR-042 |
| `CurrentProgrammeTests`, `PageStateTests`, `AudioRouteTests`, `DisplayStateTests`, `NextStartTests`, `ScreenTests`, `DirectorClientTests`, `DisplayRecordTests`, `DisplayIsolationTests` | block on air, next block, paused; no mute from the director; from Story 4 `StationDayTests` in the place of `CurrentProgrammeTests`, a state without a next start is valid, and the cases of a touch are in `SpeakerClientTests` | FR-033, FR-034, FR-042 |
| `PersonaCardsTests`, `PersonaStatesTests`, `PlayoutReportTests`, `NewsroomRequestTests` | 16 personas; field `block`; new resets | FR-035, FR-036, FR-047 |
| `FeedReportTests`, `NewsReportTests`, `RecordingReportTests`, `SpeechReportTests`, `NewsroomLeakTests`, `NewsroomStreamTests`, `NewsroomIsolationTests`, `NewsroomTrustTests`, through `Support/NewsroomChanges.cs` | six fields of a persona; persona 16 can work at start-up | FR-035, FR-036 |
| `PreparationRunnerTests`: the case with another run; `PersonaStatesTests`: the cases of the start of a preparation and of a restart | Story 4: a preparation resets the personas 2 to 9 and 12 to 15 that do not work, also beside another run; after a restart persona 16 works | FR-036 |
| `NewsroomRequestTests`: the line of a refused token, the case of a text in `history` | Story 4: the line ends with "request refused."; the case is removed with the tool | FR-037, FR-043 |
| `BroadcastControlTests`, `PreparationRunnerTests`, `ResumeTests`: the cases with a mute; `PlayoutReportTests`: the row with a mute | Story 4: removed, because the director has no mute | FR-042 |
| `DryRunTests`: the row of `HistoryMaxPageSize` | Story 4: removed with the setting | FR-037 |
| `RecordingReportTests`: the counts with several stored episodes; `NewsReportTests`: the attribution that is not indexed | several episodes in a block; the spoken line airs | FR-003, FR-032 |
| `RouteSweepTests` (director) | Story 4: `/mcp` is gone | FR-037 |
| `SinkAccessScanTests` | the classes that may name the sink | FR-042 |
| `AsRunJoinTests`, `FirstBulletinEndToEndTests`; `WriterAcrossHostsTests` with its fixture | ids and ends of blocks; joins with the fill order | FR-008, FR-021 |
| `NewsroomStatusTests`, `NewsroomPageTests`, `PageScriptTests`, `NewsroomWireTests` | 16 personas; from Story 4 the block and the new resets | FR-035, FR-036, FR-047 |
| `McpSettingsTests` | Story 4: removed with the setting | FR-037 |
| `SettingsStartupTests`: the rows of the slot, of `HistoryMaxPageSize` and of `SinkControlTimeout` | the slot stops the start; from Story 4 the other two have no effect | FR-007, FR-037, FR-042 |
| `ScreenViewTests`, `DisplayLeakTests`, `DisplayLimitTests`: the cases with mute | Story 4: mute from the agent | FR-042 |
| `ControlTokenAuthenticationTests`: the cases of the "refused" line | Story 4: written by the challenge | FR-043 |
| `ProgrammeEndTests`, `AsRunLogTests`: the cases of a programme-level record | it stands beside records of fill; a silence record ends nothing | FR-021, FR-022 |

Set-up only, with the same expectations: `DirectorTestHost`, `PlayoutRig`, `ProgrammeRig`, `StationRig`, `NewsroomRig`, `DirectorStartTests`
(service order; from Story 4 `DayLayout` is the last one), `DirectorTestServices` (the new background services), `CheckpointStoreTests` (the
choice file in the folder), `PeriodNameScanTests` (the constant of the name without a card, the paths of the exempt files) and the places
that build the changed classes by hand or call a reader that an index replaces. From Story 4 also `FeedSourceServiceTests`,
`SpeechClientTests` and `KillAndResumeTests` (no sink command of the director), `DeviceLossTests` (two clients of the display),
`WriterClientTests`, `EpisodeArchiveTests`, `EnclosureDownloadTests`, `HostFetchEnclosureTests` and `LastGoodBulletinTests` (calls that take the
reports of a block), `DirectorSettingsTests` (`BindAddressList` reads the bind addresses), `ImportSettingsTests` and `WriterStartupTests` (helpers that move to
`Support/`). In every class two changes are set-up: the literal id of a scheduled programme, `yyyy-MM-dd`, becomes the id of a block, and a
test that airs an episode beside news gets a lasting show, because the default one is dated. The first task of each story lists the single
cases of these classes that it changes. A test that fails and is in no row is a finding, not an expectation to change.

## Exit checks of M11

| Check | Where | How | Pass |
|---|---|---|---|
| Delivery gate | workstation | quickstart §1 | the criteria named there |
| Stock gate | **director board** | quickstart §2, §3 | SC-001 |
| Pause and development run | **director board** | quickstart §4 | SC-026 |
| Overlap gate | workstation | in the delivery gate | SC-005 |
| Full day gate, simulated | workstation | in the delivery gate | SC-008, SC-009 |
| Full day gate, board; start with a year of logs | **director board** | quickstart §5 | SC-020, SC-011 |
| Speaker | **director board** | quickstart §6 | SC-018, SC-019 |
| Routes, surfaces | **director board** | quickstart §7, §8 | SC-015 to SC-017 |
| Stories | workstation, **director board** | quickstart §9 | SC-021 |
| Documents, exit record, process table | workstation | quickstart §10 | SC-022, SC-025 |

## Documents to change

| Document | Change |
|---|---|
| `docs/ideas/lab-radio.md` | §3.2 (cadence, podcasts, fetches), §3.3 (missing ident), §3.5 (clocks, service lifecycle: one call at a time to the writer and the translator too, as-run log, mute, trust rule), §3.7 (Proposed rows settled; pause), §3.8, §5.1, §5.2, §5.4, §7.1 (MCP packages: who uses them), §8, §9.2, §12; version and changelog |
| `docs/grounding/radio-lab-role-mapping.md` | persona 16 built; surfaces; audio output agent |
| `docs/grounding/1940s-radio-newsroom.md` | §6: no time signal |
| `docs/research/lab-radio-research.md` | §9.11 overlapping runs (R1); MCP client and tools (R18); terms of the story host |
| `deploy/README.md` | timetable, dry run, pause, audio output agent, status route in the checks, copies before the update, that all tokens differ |
| `deploy/labradio.env.example` | the keys of contracts/configuration.md |
| `THIRD-PARTY-NOTICES.md` | "New packages"; the stories |
| `README.md` | the radio plays all day; the agent |
| `.specify/memory/constitution.md` | Purpose, the exception for `history`; Principle I, "From M11" and the MCP endpoint of the radio, so a MAJOR version; only through `/speckit-constitution` |

`docs/process-improvements.md` gets the M11 column with the exit record.

## Risks

- **Playout and preparation change together.** The parts that air today are rewritten in US1 and US2. The foundational phase changes no
  behaviour, US1 keeps the unit rules, and the 3 windows with their 10 faults run in `dotnet test`. The M10 build stays on the board until US2
  has passed.
- **Speech while the radio plays** on one board is not measured. SC-020 finds failed entries; if there are some, preparations move into long
  entries, which needs a decision.
- **Late choice of an earlier block.** A repeat reads the running order of its block when it is prepared; a failure after that is not known
  yet. The play then fails or the unit is skipped, and fill closes the gap.
- **Two news blocks close together** share the items: the first one holds up to 8 until its running order is written, so the second may
  have fewer. The dry run cannot show it.
- **A pair pool that turns over in about 18 days**, faster with much fill by pairs: known and accepted in the specification.
- **21 hours before the first update of the board.** From an empty stock the M10 build needs about 3 to 13 days at 10 downloads a day
  (episodes of 10 to 43 minutes, calculated). Only the board tasks wait for it.
- **Settings and build change together**: the M10 build needs the slot, the M11 build refuses it. The update swaps both and keeps
  the copies for the way back.
- **The default output after an unplug** is another device. The agent compares the name before every change; the check is quickstart §6 (6).
- **Session budget**: the first cut is the extra NHK fetches (FR-031), then nothing else of Stories 1 and 2; Stories 3 to 5 can each wait.

## Complexity Tracking

The carried rows of the M5, M6, M8, M9 and M10 plans ([../006-resume-and-routing/plan.md](../006-resume-and-routing/plan.md),
[../007-writer-across-boards/plan.md](../007-writer-across-boards/plan.md), [../009-touch-display/plan.md](../009-touch-display/plan.md),
[../010-more-content/plan.md](../010-more-content/plan.md), [../011-newsroom-agents/plan.md](../011-newsroom-agents/plan.md)) stay. New:

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| V: a new project and systemd unit, `LabRadio.AudioOutput.Host` | Decided in lab-radio §3.8 "Audio output agent": it is not part of the radio, which plays on without it. Scope: four tools, one state file | Routes in the director: mute would end with the director, and FR-042 forbids it |
| V: an MCP client package in the display program | The agent speaks only MCP (FR-038), and the button calls it (FR-042). Scope: `SpeakerClient.cs` | MCP messages built by hand: a copy of the protocol to maintain |
| V: the old mute stays for three stories and changes once before it goes | FR-015: no build is without a mute, and the agent comes in part 4. Scope: `MuteControl.cs` | The agent first: the MAF concept of the milestone would wait for it |
| IV: constants instead of settings: 10 s between two touches of `playout/on-air`, 8 days of whole records, 2 s between two looks at the sink, 500 ms between two questions of the display | They only have to be short or long enough for FR-013, FR-022, FR-040 and FR-042. Scope: one constant each | Settings that no machine needs with another value |
