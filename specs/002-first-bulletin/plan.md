# Implementation Plan: M1 first bulletin

**Branch**: `feature/m1` | **Date**: 2026-12-15 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/002-first-bulletin/spec.md`

## Summary

M1 adds the first programme to the director host: a source hosted service that fetches the
Mainichi English RSS 1.0 feed under the fetch etiquette (own robots.txt parser, per-host state in
the state root); a MAF `Workflow` of three typed executors bound by per-run factories (`Select` →
news executor → `RunningOrderExecutor`) started by a preparation clock with a typed start message
and ending in one typed `ProgrammeOutcome`; a writer `ChatClientAgent` over the OpenAI adapter
and the GPU board's model server, called with a new session per item, a hard output-token cap
(request field plus server `--n-predict`) and a reasoning check; the code `RestatementGate` with
the G3 rules and data files; record and replay as `IChatClient`s (recording as a `DelegatingChatClient`); `speak` and downloads
through the M0 client; a last good bulletin and a phrase index for fallbacks; a playout hosted
service that owns the sink, the lead-in, the gain, the hard out and the single as-run log writer;
a development trigger that replaces the M0 ident route. Exit: K5 (hard out and as-run) in
`dotnet test`, 3 programmes on the room speaker, the board checks below and K3 (pronunciation
front end) on the 20 counted G3 items. Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json` (11.0.101, no prerelease);
product target `net10.0`.

**Primary Dependencies**: M0 set (MAF 1.29.0, A2A layers, `System.Text.Json` 11.0.1 pin,
OpenTelemetry 1.21.0) plus `Microsoft.Agents.AI.Workflows` 1.29.0 and
`Microsoft.Extensions.AI.OpenAI` 11.0.1 (transitive `OpenAI` 2.15.0, `System.ClientModel`
1.16.0, `System.Memory.Data` 10.0.10; `Microsoft.Extensions.AI` 11.0.1 comes with
`Microsoft.Agents.AI` since M0). No RSS, robots, time-zone or resilience package.

**Storage**: files in the director's state root: atomic JSON and append-only JSONL
([contracts/state-root.md](contracts/state-root.md)); no database.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `FakeTimeProvider`; hand-written fakes:
feed server, model server (OpenAI-compatible), speech server (M0), player, time-sync probe; a
hand-written RSS 1.0 fixture.

**Target Platform**: linux-arm64 director board (CPU, PipeWire, systemd user units); the GPU
board's model server (llama.cpp CUDA backend, Jetson-class) over the LAN; win-x64 or linux-x64
workstation for development, tests and replay runs.

**Project Type**: ASP.NET Core service host (the director) with hosted services and a code
workflow; shared contracts library.

**Performance Goals**: a preparation within the news budget of 10 min and the running-order
budget of 3 min (typical about 1.5 min: writer calls 0.85–1.6 s, speech RTF about 1, Internal lab
measurement); every writer call within 20 s (SC-013); no entry ending after `hard_out_at`.

**Constraints**: the writer is the only LLM, and every brief passes the gate (II); one
`SegmentResult` per branch, every exception caught (II); `TimeProvider` for all time (IV);
playout the only sink opener and as-run writer (I); fetch etiquette in code (VI); `dotnet test`
with no board, model server or audio device (III); no experimental API, no `<NoWarn>`.

**Scale/Scope**: one programme a day, one feed, at most 8 writer calls and 5 items per
programme; M1 budget 4 sessions (range 3–5, lab-radio §8).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M1 teaches a `Workflow` of typed executors (factory bindings, workflow state, typed output, `WithOpenTelemetry`) and a `ChatClientAgent` with a new session per item (R2–R5); the bulletin on the room speaker is the audible result |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | components exchange contract records (FR-042); no GPL reference added; speech only over A2A, audio by `id` (R19); playout the only sink opener, the M0 ident route removed, scan test (R21, R24, R30); one as-run writer (R22); the trigger needs the control token and a loopback remote address (R24) |
| II. Code first, fail closed | pass | pass | code owns fetch, selection, gate, clocks, playout; every executor catches its own exceptions and stops on its own budget (R17, R20); explicit writer, feed and health timeouts shorter than their budgets, SDK retries 0, one project retry (R5); gate drops never retried (R10) |
| III. Test-first | pass | pass | tests first for the gate, normalisation and ICU fold, clocks, budgets, hard out, every fallback and etiquette rule; fakes for feed, model, speech, player and clock; hand-written fixtures, no feed item committed (R30) |
| IV. Determinism, clocks, runtime safety | pass | pass with exceptions | `TimeProvider` for budgets, delays, backstop, schedule and air clock (R4, R23); every machine or deploy value from configuration, fail closed (contracts/configuration.md); the values lab-radio fixes (fetch-etiquette durations and caps, the 48 h fallback age, 5 items, 60 s cap, 8 items, 8-word overlap, 20 alias rows) are policy constants, one constant each in the owning type, not keys (FR-039); ICU on. Exceptions: `HttpClient.Timeout` and `NetworkTimeout`; clock-sync check on Linux only (Complexity Tracking) |
| V. Simplicity, milestone discipline | pass | pass with one exception | no new project or package beyond the two MAF/M.E.AI ones; own robots parser; no checkpoints, `AddSwitch`, `started` records, links or RSS 2.0 (spec "Not in M1"). Exception: the `muted` outcome value (Complexity Tracking) |
| VI. Content compliance, licence hygiene | pass | pass | one etiquette provider per source with a test per rule and per-host state (R14, R15); RSS only, no article page; own items only (R16); the ident discloses the synthetic voice and gates the programme (R20); notices rows for the new transitive packages (R29) |

## Project Structure

### Documentation (this feature)

```text
specs/002-first-bulletin/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: configuration.md, state-root.md, control-routes.md, writer-request.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
.gitattributes                       # + src/LabRadio.Director.Host/Writer/*.txt text eol=lf
Directory.Packages.props             # + Microsoft.Agents.AI.Workflows 1.29.0, Microsoft.Extensions.AI.OpenAI 11.0.1
THIRD-PARTY-NOTICES.md               # + OpenAI 2.15.0, System.ClientModel 1.16.0, System.Memory.Data 10.0.10, Microsoft.Extensions.AI 11.0.1

src/
├── LabRadio.Contracts/              # Apache-2.0
│   ├── FeedItem.cs, Brief.cs, GateResult.cs, SegmentResult.cs (+ SegmentEntry)
│   ├── RunningOrder.cs (+ RunningOrderEntry), AsRunEntry.cs
│   └── RecordJson.cs                # shared JSON options for the records (snake_case, string enums, unknown ignored)
├── LabRadio.ServiceDefaults/        # Apache-2.0: telemetry logs gain IncludeScopes
└── LabRadio.Director.Host/          # Apache-2.0
    ├── DirectorApp.cs               # composition root: new services, sources, routes; ident route removed
    ├── Configuration/               # DirectorSettings + ProgrammeSettings, FeedSettings, WriterSettings, PlayoutSettings (Populate + validator each)
    ├── Startup/                     # StartupChecks (hosted, first), ITimeSyncProbe, TimedatectlTimeSyncProbe, UncheckedTimeSyncProbe
    ├── Storage/                     # AtomicFile, JsonLines, StateRootPaths, TempFileCleanup (with M0 .part cleanup)
    ├── Source/                      # FeedSourceService (hosted), FetchEtiquette, FetchStateStore, RobotsTxt, FeedReader, ItemIds, ItemStore, MainichiFeed
    │   └── Data/wire-credits.txt    # embedded
    ├── Gate/                        # RestatementGate, TextNormaliser, NumberRule, NameRule, OverlapRule, GateData, GateResultLog
    │   └── Data/stop-list.txt, alias-table.txt   # embedded
    ├── Writer/                      # WriterPrompt, writer-v2-title.txt (embedded), WriterAgent, WriterInput, ReasoningCheck,
    │                                # RecordingChatClient, ReplayChatClient, ReplayCorpus, ModelServerHealth
    ├── News/                        # DateLine, LastGoodBulletin (store + the one Resolve function), PhraseIndex
    ├── Workflow/                    # ProgrammeWorkflow (builder), PrepareProgramme/ProgrammeWindow, SelectedItems, ProgrammeOutcome,
    │                                # SelectExecutor, NewsExecutor, RunningOrderExecutor, RunningOrderStore
    ├── Programme/                   # ProgrammeClock, ProgrammeIds, PreparationScheduler (hosted), PreparationRunner (run + backstop),
    │                                # PreparationCounter, ProgrammeGate, DevelopmentTrigger (route)
    ├── Playout/                     # PlayoutService (hosted), UnitFit, AsRunLog (only writer), AsRunReader,
    │                                # IAudioPlayer, PwPlayPlayer (+ volume, lead-in length per call), NoAudioPlayer, IProcessRunner, ProcessRunner, SilenceWav
    └── Speech/                      # M0 SpeechClient, AudioDownloader + SpeechReadiness
                                     # removed: Ident/ (IdentService, /control/ident), Playback/ (moved to Playout/)

tests/LabRadio.Tests/                # Apache-2.0
├── Contracts/                       # round-trip and unknown-field tests per record
├── Source/ Gate/ Writer/ News/ Workflow/ Programme/ Playout/ Storage/ Startup/
├── Conventions/                     # + ReadsNoSystemClock, OnlyPlayoutOpensSink scans
├── Fakes/                           # + FakeFeedServer, FakeModelServer, FakeTimeSyncProbe, ScriptedAudioPlayer
├── Support/                         # DirectorTestHost: ValidConfig gains every M1 key (production constants)
└── Fixtures/feeds/                  # invented RSS 1.0 feed (RDF), README (no real feed item)

deploy/
├── labradio.env.example             # + every M1 key with placeholders
└── README.md                        # + model server flags, M1 board checks, removal of the ident check
```

**Structure Decision**: M1 stays in the existing projects (R1): records in the contracts
project, one folder per component in the director host, tests in the Apache-2.0 test project. No
file goes into the speech host or its tests.

## Implementation order (for /speckit-tasks)

1. Setup and foundational: packages and notices; contract records and round-trip tests;
   `Storage`; settings, validators and start-up checks (budget sum, gain, clock sync);
   `IncludeScopes`; the as-run log service and reader; `Playback` → `Playout` and the removal of
   the M0 ident route; the two new scan tests.
2. US1 (prepare through the workflow): writer input, gate and data files, prompt and writer
   agent over a fake model server, reasoning check (FR-044), the prompt-hash and alias-table
   start-up checks, item store, `Select`, news executor, phrase index, the last good bulletin
   written by a scheduled run that ends ready, `RunningOrderExecutor`, workflow and typed
   outcome, one-trace test.
3. US2 (air): playout loop with fit, probe, units, gain, restart and shutdown; K5 cases.
4. US3 (source): reader and `item_id`, robots parser, etiquette provider, state file,
   cold-boot fetch; the 14 etiquette cases.
5. US4 (schedule and fallbacks): programme clock and DST, scheduler, counter, backstop, the last
   good bulletin resolved as the news fallback, development trigger and gate; an end-to-end test
   of one triggered programme.
6. US5 (record and replay): recording and replay clients, corpus, replay-miss case.
7. US6 part 8a (deploy files and workstation checks): environment sample, model server flags,
   `deploy/README.md` board checks; quickstart §1–§2 on the workstation. Polish follows 8a.
8. US6 part 8b (board): the model server flag check, deploy, then the other checks of quickstart
   §3–§9; M1 exit record.

## Board checks of M1

Each runs after deploy and is recorded in the M1 exit record (quickstart sections in brackets).

| Check | How | Pass |
|---|---|---|
| Model server flags | `--help` on the board build (§3) | `--reasoning`, `--reasoning-format`, `--n-predict`, `-np`, `--api-key` exist; if `--reasoning` is missing, use `--chat-template-kwargs` and repeat the render check |
| Thinking off | `/apply-template` without and with `enable_thinking=false` (§3) | byte-identical renders, no `<|think|>` |
| Reasoning replies | 10 writer calls (§3) | 0 of 10 with reasoning content (SC-011) |
| Model file | `/v1/models` and `/props` (§3) | file name equals `LabRadio:Writer:ModelFile`, 1 of 1 |
| Output-token cap | one long-reply request (§4); request field `MaxOutputTokens` plus server `--n-predict` | stops at the cap, `finish_reason` `length` |
| Clock sync | `timedatectl` and the start-up log (§5) | synchronised; check passed before scheduling |
| Three programmes | scheduled or triggered, listening (§6) | 3 of 3 whole before the hard out (SC-001); writer calls within 20 s (SC-013); first words audible (SC-015) |
| Sink lost during an entry | unplug the speakerphone (§7) | entry `failed`/`player_failed` within its play limit (lead-in when due + seconds + margin); rest of unit `unit_incomplete`; `pw-play` behaviour recorded |
| K3 re-run | `tools/k3-run.cs` on the 20 counted G3 items (§8) | 0 words without phonemes; 20 of 20 whole (SC-012) |
| Session re-estimate | count and re-estimate (§9) | recorded, 1 of 1 |

## Risks

Technical risks:

- **Token cap.** The adapter sends `max_completion_tokens`, which the server may ignore; the
  hard cap rests on `ChatOptions.MaxOutputTokens` plus the server's `--n-predict`, not yet run
  on the board build (§4 check).
- **Thinking-off flag.** `--reasoning off` was compared only on another build class; the board
  render check decides.
- **Sink loss mid-entry.** Not tested in M0; the margin bounds a hang (§7 check).
- **G3 counted run.** The writer form T and the gate stay provisional until it runs; K3 needs its
  20 items before M1 closes. If F is picked, the dateline strip and the lead cut are built then
  and the spec and FR-010's prompt change; M1 builds neither.
- **Clock-sync probe.** `timedatectl` needs the system bus from a user unit (§5 check).
- **Rename durability.** No folder fsync in .NET; a power cut may lose the last rename but not
  corrupt a file.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV: `HttpClient.Timeout` (feed, health, writer) and `OpenAIClientOptions.NetworkTimeout` (writer) do not take `TimeProvider` | Constitution II and lab-radio §3.5 require an explicit timeout shorter than the budget on every agent client; the SDK's 100 s default must be replaced. Scope: these clients only; budgets use `TimeProvider` tokens | Only a `TimeProvider` token leaves the 100 s default in force (forbidden by II); only the client timeout makes budgets untestable with a fake clock |
| IV/II: the clock-sync check runs only on Linux; other operating systems log "not checked" and continue | Workstation replay runs of the director (quickstart §2) need a host that starts on Windows; the rule protects board deploys (lab-radio §3.6). Scope: the start-up check only | Failing start-up off Linux blocks workstation runs; a Windows time-service probe adds code for a platform that never airs |
| V: `AsRunEntry.outcome` has the value `muted`, which no M1 path writes | FR-032 and the spec assumptions define it in the M1 record, so M4 adds no contract change. Scope: one enum value | Leaving it out contradicts the spec's record and changes the contract in M4 |
