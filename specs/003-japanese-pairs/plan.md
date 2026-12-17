# Implementation Plan: M2 Japanese pairs

**Branch**: `feature/m2` | **Date**: 2026-12-17 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/003-japanese-pairs/spec.md`

## Summary

M2 adds 5 Japanese/English Tatoeba pairs after the news. `RunningOrderExecutor` becomes a
`StatefulExecutor<Slots, SegmentResult>` with a private state scope: the news result arrives one
superstep before the pairs result, the slots keep it across supersteps, and the `RunningOrder` is
built once when both slots are filled (the M2 MAF lesson). A stateless pairs executor, on the
edges news → pairs → `RunningOrderExecutor` beside news → `RunningOrderExecutor`, chooses 5
pairs by a seeded mix (SHA-256 rank seeded by `programme_id` within the least-aired group of the
as-run cooldown), voices the English through the M1 speech client, and falls back to Japanese
clips only. Playout airs the pairs as one unit with the Tatoeba gain and the pair pause. An
offline import console on the workstation joins the official exports, downloads each clip once
under the full fetch etiquette (robots.txt `Crawl-delay`, persisted fetch state), normalises it
with FFmpeg (one capped gain toward -16 LUFS, measured before and after) and writes the pool and
clips; a documented copy step takes them to the director. The source-independent M1 code (fetch
etiquette core, atomic store, strict readers, process runner) moves first, as a refactor under the
M1 tests, into one shared library that the director and the import both use. Exit: 3 programmes
with pairs on the room speaker, 3 distinct development runs, the first real import. Research:
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json` (11.0.101, no prerelease);
product target `net10.0`.

**Primary Dependencies**: the M1 set, unchanged (MAF 1.29.0 with `Microsoft.Agents.AI.Workflows`
1.29.0, `Microsoft.Extensions.AI.OpenAI` 11.0.1, A2A layers, `System.Text.Json` 11.0.1 pin,
OpenTelemetry 1.21.0). The new projects use the `Microsoft.AspNetCore.App` shared framework. No
new package. FFmpeg is a separate process on the workstation only (its notices row exists).

**Storage**: files. Director state root: `pairs/pool.jsonl` and clips in `audio/`
([contracts/state-root.md](contracts/state-root.md)). Import state root: exports, fetch state,
import log, sources, pool and clips ([contracts/import-state-root.md](contracts/import-state-root.md)).
No database.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `FakeTimeProvider`; hand-written fakes:
clip server (HTTPS, robots.txt, redirects, statuses), scripted process runner as the fake loudness
tool, M1 speech server and player; generated test clips; hand-written export and pool fixtures
with invented ids and placeholder text.

**Target Platform**: linux-arm64 director board (CPU, PipeWire, systemd user units) for the
director; win-x64 or linux-x64 workstation for the import, development, tests and replay runs.

**Project Type**: the M1 ASP.NET Core director host plus a shared class library and an offline
console tool.

**Performance Goals**: pairs within the 2 min pairs budget (typical about 15–20 s of synthesis
plus downloads); the pairs unit about 42 s on air (at most about 58 s); the first full import
about 6 hours at the 8 s crawl delay (research.md R16).

**Constraints**: one pairs `SegmentResult` per run, every exception caught, own budget (II);
human Japanese only, no Japanese to the speech agent (VI); the import under the full fetch
etiquette with a test per applicable rule (VI); `TimeProvider` for all time, every setting from
the environment, fail closed (IV); playout the only sink opener (I); `dotnet test` with no
board, audio device, model server, FFmpeg or network (III); no experimental API, no `<NoWarn>`.

**Scale/Scope**: one programme a day; 5 pairs from a pool of about 1,253; about 0.2–0.45 GB of
clips; M2 budget 2 sessions (range 2–3, lab-radio §8).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M2 teaches workflow state kept across supersteps (`StatefulExecutor<Slots, SegmentResult>`, private scope, build once; R3) and plain edges (R4); the audible result is 5 human-voiced pairs after the news |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | components exchange contract records (`PairRecord`, `SegmentResult`; R7); the slots are private workflow state; no GPL reference added, no project references the speech host; speech only over A2A, audio by `id`; playout stays the only sink opener and as-run writer; FFmpeg in the import writes files only and is named in the sink-scan allow-list (R13); the import is not a host, and the director receives its output only by the operator's copy step (R14); no new endpoint |
| II. Code first, fail closed | pass | pass with one exception (Complexity Tracking, IV/II row) | code chooses the pairs (seeded mix, R6) and builds the running order (R8); the pairs executor catches every exception, including an internal `OperationCanceledException`, stops on `PairsBudget` and emits one result (R5); the import's every request ends at `RequestTimeout` on `TimeProvider` (R12); no retry beyond M1's one `speak` and one download retry. Exception: M1's clock-sync check fails closed on Linux only; elsewhere it logs "not checked" and continues, unchanged (M1 plan, Complexity Tracking) |
| III. Test-first | pass | pass | tests first for the contracts, the selection (literal expected ids from an independent tool), the slots, every fallback, every applicable etiquette rule (27 import cases), the FFmpeg parse and gain rules; fakes for the clip server, the loudness tool, speech and player; no Tatoeba sentence, recording or contributor name in a fixture (R18) |
| IV. Determinism, clocks, runtime safety | pass | pass with one exception | `TimeProvider` for the budget, crawl delay, backoff and `Retry-After` (R5, R12); every new value is a required key or a policy constant (contracts/configuration.md); the seed is SHA-256 of `programme_id`, never `Random` (R6); ICU on for the NFC length rule. Exception: M1's clock-sync check on Linux only, unchanged (M1 plan, Complexity Tracking) |
| V. Simplicity, milestone discipline | pass | pass with two exceptions (both in Complexity Tracking) | one new record, enum members only, no new field (R7); no new package; two new projects, each with a current need: the import cannot run in a radio host (FR-001), and the shared library has two consumers now and replaces a second implementation (Decided 2026-12-17, R2); no links, barrier, checkpoints or `AddSwitch` (spec "Not in M2"). Exceptions: `AsRunEntry.outcome` keeps `muted`, which no path writes before M4 (carried from M1), and `news_omitted` stays as a value that no M2 path writes (Complexity Tracking) |
| VI. Content compliance, licence hygiene | pass | pass | official downloads and the official audio route only, no page scraped (R10, R12); one clip provider on the shared etiquette core with a test per applicable rule; the daily cap and conditional GET do not apply to the import (lab-radio §4.2 and §3.2 "Enclosures"; spec FR-001, FR-003); only human Japanese on air, verbatim, and no Japanese to the speech agent (SC-012); credits per lab-radio §11.3 (R11); the Tatoeba and FFmpeg notices rows exist; nothing from the import is tracked (FR-007) |

## Project Structure

### Documentation (this feature)

```text
specs/003-japanese-pairs/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: configuration.md, state-root.md, import-state-root.md, import-command.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
LabRadio.slnx                        # + LabRadio.Shared, LabRadio.Pairs.Import

src/
├── LabRadio.Shared/                 # Apache-2.0, new; FrameworkReference Microsoft.AspNetCore.App; references LabRadio.Contracts
│   ├── Storage/                     # AtomicFile (+ *.tmp sweep), JsonLines (+ whole-file write), StateJson: moved from the director;
│   │                                # StateRootLayout (new: audio/ and pairs/pool.jsonl, shared by both state roots)
│   ├── Fetch/                       # RobotsTxt (+ Crawl-delay), RobotsCache, RobotsStatus, UserAgent, RetryAfter, Backoff,
│   │                                # StopReasons, EtiquetteSender (redirects by hand, size cap, timeout, before-request hook)
│   └── Processes/                   # IProcessRunner, ProcessRunner (+ per-call bounds, standard-error capture): moved from Playout/
├── LabRadio.Contracts/              # + PairRecord; EntryKind, SegmentKind, SegmentReason, AsRunReason gain members
├── LabRadio.Director.Host/          # references LabRadio.Shared
│   ├── Configuration/               # ProgrammeSettings: PairsBudget, PairPause, budget sum; PlayoutSettings: Gain:Tatoeba
│   ├── Storage/                     # StateRootPaths (+ PairPool); the moved types removed
│   ├── Source/                      # FetchEtiquette (feed policy on the shared sender), FetchStateStore, FeedReader, ...
│   ├── Pairs/                       # PairPool (strict reader, candidates), PairSelection (seeded mix, air order)
│   ├── Workflow/                    # ProgrammeWorkflow (+ pairs, edges), PairsExecutor, Slots,
│   │                                # RunningOrderExecutor (StatefulExecutor; units, gains, gaps, content_omitted)
│   ├── Playout/                     # PlayoutService (news and pairs units), AsRunReader (kind filter, PairAirings)
│   └── DirectorApp.cs               # registrations
└── LabRadio.Pairs.Import/           # Apache-2.0, new console; FrameworkReference Microsoft.AspNetCore.App;
    │                                # references LabRadio.Contracts, LabRadio.Shared; workstation only, never published
    ├── Program.cs, ImportApp.cs     # composition root, exit codes
    ├── Configuration/               # ImportSettings (seven required keys, InfoUrl)
    ├── Exports/                     # ExportReader (tolerant TSV), PairJoin (FR-002, NFC length), TextLicence
    ├── Fetch/                       # ClipFetchPolicy (crawl delay, robots per run and 24 h, audio/*, stop, backoff), ClipFetchState + store
    ├── Audio/                       # FfmpegLoudness (recipe, metadata parse, gain), WavHeader
    ├── Pool/                        # PoolStore (refresh, whole-file write), PairCredit
    ├── ImportRun.cs                 # per-clip unit of work, progress, Ctrl+C
    └── ImportLog.cs                 # import log records

tests/LabRadio.Tests/                # Apache-2.0; + references LabRadio.Shared, LabRadio.Pairs.Import
├── Shared/                          # moved storage, robots, sender and runner tests; + Crawl-delay, standard-error capture
├── Contracts/                       # + PairRecord, pair entries, pairs SegmentResult, content_omitted
├── Pairs/ Workflow/ Playout/        # selection cases, pool reader, slots, pairs executor, fallbacks, pairs unit;
│                                    # Playout/M1RunningOrderTests.cs (M1-form RunningOrder)
├── Import/                          # join, etiquette cases, FFmpeg parse and gain, pool refresh, resume, write scope
├── Conventions/                     # SinkAccessScanTests: allow-list + shared runner, import FFmpeg file and composition root
├── Fakes/                           # + FakeClipServer, ScriptedProcessRunner, generated test clips
├── Support/                         # DirectorTestHost: ValidConfig gains the three keys; PairPoolSeed (pool written in code); import test settings
└── Fixtures/tatoeba/                # hand-written export files, invented ids, placeholder text, README

deploy/
├── labradio.env.example             # + PairsBudget, PairPause, Gain__Tatoeba; budget-sum comment; an import section
└── README.md                        # + PreparationLead 00:20:00 before the M2 deploy; the pool copy step; about half a gigabyte of clips
```

**Structure Decision**: the director keeps one folder per component (R1); the pairs logic is a
new `Pairs/` folder plus executors in `Workflow/`. The import is its own console project because
FR-001 forbids a radio host to run it. The shared library holds only code that both use now
(R2). All tests stay in the Apache-2.0 test project. No file goes into the speech host or its
tests.

## Implementation order (for /speckit-tasks)

1. Setup and foundational: the shared library and the move of storage, fetch core and process
   runner, as a refactor with the M1 suite green before and after (no behaviour change); the
   sink-scan allow-list; contract members and `PairRecord` with round-trip tests (SC-013 cases
   6–9); the three director keys and the budget-sum check (SC-013 cases 1–5); the as-run reader's
   kind filter and `PairAirings`.
2. US1 (pairs after the news): pool reader and candidates, the selection, the pairs executor's
   ready path and fallbacks, `Slots` and the stateful `RunningOrderExecutor`, the edges, the
   pairs unit with gains and gaps, playout's news and pairs units, the M1 tests whose fresh runs
   now end `content_omitted`, the trace and log tests (SC-004 cases 2, 3, 7, 8 and 10–14, SC-006,
   SC-008 cases 1–4 and 7–9, SC-009, SC-013 cases 10–11).
3. US2 (import): settings (SC-013 case 12), export reader and join, text licence and credit,
   `Crawl-delay`, the clip policy and its state, the runner's standard-error capture and bounds,
   the FFmpeg recipe on the scripted runner, pool refresh, resume, log and console (SC-010, 27 of
   27).
4. US3 (rotation): the development-run count (FR-010) and the remaining counted selection cases
   (SC-004 cases 1, 4, 5, 6, 9 and 15; SC-005).
5. US4 (pool failures and failure cases): missing and unreadable pool, the airing count after a
   fallback, the pairs-executor failure cases, no Japanese to speech (SC-008 cases 5–6, SC-007,
   SC-012 part 1).
6. US5 part a (deploy files and workstation checks): environment sample, `deploy/README.md`
   (lead change, copy step), quickstart §2–§5 including the first import (SC-011). US5 is
   delivered as two phases, each with its own gate and commit, because the board checks need a
   deploy of a committed build.
7. US5 part b (board): copy, deploy, quickstart §6–§9; M2 exit record (SC-001 to SC-003).
   Polish comes last: it runs quickstart §1 and §10 and completes the exit record (SC-015),
   because it needs the board results.

## Exit checks of M2

Each is recorded in the M2 exit record (quickstart sections in brackets).

| Check | How | Pass |
|---|---|---|
| First import | workstation run (§3) | ≥ 200 pairs; `min_request_gap` ≥ crawl delay; before and after measures on every stored clip; after-TP ≤ -1.5 dBTP; uncapped clips -16 ± 0.5 LU (SC-011); content type, final host, hop count and FFmpeg environment recorded |
| Second import | rerun (§4) | 0 requests for stored clips (SC-011) |
| Copy step | `deploy/README.md` (§6) | every pool clip on the board; pool replaced by rename; space recorded |
| Three programmes | scheduled or triggered, listening (§7) | 3 of 3 with ident, news, 5 pairs, sign-off before the hard out (SC-001); 15 of 15 clips played, ≥ 14 of 15 clear, 0 barely audible (SC-002) |
| Clip rates | first programme (§7) | 32 and 44.1 kHz mono WAVs play (spec assumption) |
| Development runs | 3 triggers (§8) | 15 distinct pairs (SC-003) |
| Speech-level method | measure one speech WAV (§9) | inside the recorded speech range with `dualmono=false` |
| Session count | count (§10) | recorded against 2 (range 2–3), 1 of 1 (SC-015) |

## Risks

Technical risks and accepted limits:

- **Workflow state without a lock (assumption, Decided 2026-12-17).** Read (1.29.0
  `StateManager`): plain dictionaries, no lock; in superstep 3 the pairs executor reads the window
  while `RunningOrderExecutor` adds its private scope. The pairs executor writes no state, so the
  assumption is that a concurrent read and one write at these sizes cannot fail. Checks: a source
  read of the 1.29.0 state store storage during implementation, reported for a Spec Kit amendment
  of research.md R3; the
  SC-006 slot runs (3 of 3); and a new source read at the next MAF upgrade.
- **M1 rollback (accepted).** An M1 build skips `content_omitted` and `pair_*` as-run lines; a
  day skipped `content_omitted` is then not terminal to M1, so a rollback on that day could
  prepare it again. An M2 running order makes M1 record `running_order_unreadable`. No code.
- **Audio route redirect.** Not recorded by G2: if the redirect leaves the configured host, every
  clip fails `redirect_refused` (fail closed). Decide after the first import; the clip host is
  one setting.
- **Run time.** Every request, the redirect hop included, waits the crawl delay, so the first
  full import takes about 6 h (lab-radio 2.9.11 §4.2, Decided 2026-12-17; research.md R16). The
  first import's log confirms the hop count.
- **FFmpeg environment.** A fully cleared environment may not start FFmpeg on the workstation OS
  (quickstart §3 records the outcome).
- **Clip WAV rates on the board.** 32 and 44.1 kHz mono WAVs are not yet played on the board; the
  fallback is a resample at import (research.md R15).
- **Levels.** The -9 dB Tatoeba gain and the 3 s pause are design values; SC-002 is the check.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV/II: the clock-sync check runs only on Linux; other operating systems log "not checked" and continue (carried from M1; M2 adds nothing to it) | Workstation runs of the director need a host that starts on Windows; the rule protects board deploys (lab-radio §3.6). Scope: the start-up check only | Failing start-up off Linux blocks workstation runs; a Windows time-service probe adds code for a platform that never airs |
| V: `AsRunEntry.outcome` has the value `muted`, which no path writes before M4 (carried from M1; M2 adds nothing to it) | M1 FR-032 and the M1 spec assumptions define it in the M1 record, so M4 adds no contract change. Scope: one enum value | Leaving it out contradicts the M1 record and changes the contract in M4 |
| V: `AsRunReason` keeps `news_omitted`, which no M2 path writes | FR-018: older as-run records carry it and must stay readable; a programme-level record makes its day terminal for the scheduler and playout. Scope: one enum value | Removing it makes older `news_omitted` lines unreadable, so those days lose their terminal state and their records |
