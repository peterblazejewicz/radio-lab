# Implementation Plan: M3 Podcast and the full programme

**Branch**: `feature/m3` | **Date**: 2026-12-20 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/004-podcast-full-programme/spec.md`

## Summary

M3 airs the full programme: ident, news, a spoken link and the 5 pairs, a second link and one whole
NHK WORLD RADIO JAPAN English episode, the sign-off. The MAF lesson is the fan-out and the fan-in
barrier: the news executor fans out to the pairs executor and a new podcast candidate with
`AddFanOutEdge`; `AddFanInBarrierEdge([pairs, podcast], running-order)` (the non-obsolete 1.29.0
overload) holds both branch results and releases them in one superstep; the direct news edge stays;
`RunningOrderExecutor` gains a third slot and builds once (research.md R2–R5). Every branch emits
one `SegmentResult`, which K4 proves by fault injection at each branch's dependency boundary (R6).
The source service reads RSS 1.0 and RSS 2.0 through one reader (R8), from an indexed feed list
(R9), with one per-host provider that has a feed path and an enclosure path (R10); the podcast
feed is fetched once per programme day at a lead before preparation (R11) into an episode store
(R12). The candidate chooses the newest fresh episode, checks the fit with one allowance, downloads
the enclosure once under the guards into `episodes/`, and measures it by a libsndfile decode count
(R13–R16). Links are rendered by `RunningOrderExecutor`; playout plays the podcast unit as its own
content unit with the podcast gain (R17, R18). nippon.com becomes the runtime news fallback, barred
from scheduled programmes until its wording check passes (R20, R25). K6 joins the as-run log to the
stored items over 7 simulated days (R21). Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json` (11.0.101, no prerelease);
product target `net10.0`.

**Primary Dependencies**: the M2 set, unchanged (MAF 1.29.0 with `Microsoft.Agents.AI.Workflows`
1.29.0, `Microsoft.Extensions.AI.OpenAI` 11.0.1, A2A layers, `System.Text.Json` 11.0.1 pin,
OpenTelemetry 1.21.0). No new package. libsndfile (LGPL-2.1+) is loaded at run time from the system
through `LibraryImport` in the director only; its notices row exists and changes wording (L.7).

**Storage**: files in the director state root: `episodes/<sha256>.mp3` and `.part`,
`source/<feed-id>/episodes.json`, one item store per news feed, and the per-host fetch state with
one optional field `backoff_until` ([contracts/state-root.md](contracts/state-root.md)). No
database.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `FakeTimeProvider`; hand-written fakes: the
M1 feed server (content type per answer), the M2 clip server as the enclosure server (byte bodies,
client name, robots.txt default), a fake episode meter, an MP3 generated in test code; the M1 and M2
speech, model and player fakes; hand-written RSS 2.0 fixtures on `example` hosts.

**Target Platform**: linux-arm64 director board (CPU, PipeWire, libsndfile from the system,
systemd user units); win-x64 or linux-x64 workstation for development, tests and replay runs; the
GPU board's writer for the nippon.com wording check.

**Project Type**: the M1 ASP.NET Core director host, the M2 shared class library and the
contracts library; no new project.

**Performance Goals**: the podcast branch within its 3 min budget (robots.txt, one download of about 5.3 MB
bounded by the budget, hash and decode; an assumption for the board's download rate and decode time
until the board checks SC-014 and SC-001); the running order within 5 min (four `speak` calls); the
podcast unit about 11 min on air.

**Constraints**: one `SegmentResult` per branch, every exception caught, own budget (II); the
barrier has no timeout, so K4 gates M3 entry; the enclosure once per URL, HTTPS, configured hosts,
`audio/mpeg`, a size cap, the per-host etiquette rules only (VI); the episode as published, gain
≤ 0 (lab-radio §3.3); `TimeProvider` for every wait, schedule and budget, every setting from the
environment, fail closed (IV); playout the only sink opener and as-run writer (I); `dotnet test`
with no board, audio device, model server, FFmpeg, libsndfile or network (III); no experimental
API, no `<NoWarn>`; no real feed item or episode committed (L.5, L.6).

**Scale/Scope**: one programme a day; 3 feeds on 3 hosts plus the enclosure host; about one
episode record and one 5.3 MB file a day; item stores kept 14 days plus the age limit plus 48 h plus the preparation lead; M3 budget
2 sessions (range 2–3, lab-radio §8).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-20 after Phase 1 design (data model and contracts): every row still passes; one
new Complexity Tracking row (II: the enclosure download's time bound); the three rows carried from
M1 and M2 are unchanged.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M3 teaches fan-out and the fan-in barrier with always-emit branches (R2–R6), checked against the pinned 1.29.0 package; the audible result is the full programme with spoken links (SC-001) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | components exchange contract records (`SegmentResult`, `RunningOrder`, `AsRunEntry`, the new `EpisodeRecord`; R19); the source component owns the episode store and the per-host providers, and the candidate changes the store and the files in `episodes/` only through the `EpisodeStore` API and the contract record (R12, R16); the slots stay private workflow state (R5); playout stays the only sink opener and as-run writer and deletes no file; retention is driven by the as-run log (R16); no GPL reference, no new endpoint; speech only over A2A, links rendered by `RunningOrderExecutor` (R17) |
| II. Code first, fail closed | pass | pass with two exceptions (one carried, one new; Complexity Tracking) | code chooses the episode, checks the fit and builds the running order (R13, R17); each branch catches every exception, an internal `OperationCanceledException` included, stops on its budget and emits one result (R4, R6); the download is bounded by the podcast budget token on `TimeProvider` (R14, R22); no retry of an enclosure; an unreadable episode store stops the podcast rather than risk a second request (R12) |
| III. Test-first | pass | pass | tests first for the contracts, the reader (SC-005), the store (SC-006), the choice and fit (SC-007), every enclosure guard (SC-008), the running order (SC-009), playout (SC-010), the feed choice (SC-011), every etiquette rule per provider (SC-012, 51 cases), the start-up checks (SC-018), K4, K5 M3 cases and K6; fakes for feeds, enclosures, meter, speech and player; the MP3 fixture is generated in code (R24); board checks are named (SC-001, SC-014) |
| IV. Determinism, clocks, runtime safety | pass | pass with one exception (carried) | `TimeProvider` for the podcast budget (the download's only time bound), the fetch schedule and its jitter, `Crawl-delay`, `Retry-After` and backoff (R10, R11, R14); schedule instants are listed in the wall-clock scan allow-list (R11); every new value is a required key or a policy constant, with no fallback to the removed M1 keys (contracts/configuration.md); the budget-sum invariant is checked at start-up (R22) |
| V. Simplicity, milestone discipline | pass | pass with two exceptions (carried) | no new project or package (R1); enum members, one record and one optional field (R19); one optional state field (R10); one provider with two entry points, no second sender (R10); one fit allowance (R13); no writer form flag (R9); the FR-004 chain is written only if K4 fails (R7); no LAN page, checkpoints, `AddSwitch` or A2A writer (spec "Not in M3"); the meter seam has a current second implementation (the test fake) |
| VI. Content compliance, licence hygiene | pass | pass | RSS feeds and their enclosures only, no page scraped; one provider per host with a test per rule for each feed and the enclosure host (R10); the enclosure rule of lab-radio §3.2 with the stricter `audio/mpeg` (R14); show, credit, publisher link and terms date from configuration, never from feed text (R12); nippon.com airs only after its wording check and its terms check of G1 (R20, R25); no real item or episode in a fixture (R24); the libsndfile notices row is updated in the same commit (R15) |

## Project Structure

### Documentation (this feature)

```text
specs/004-podcast-full-programme/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: configuration.md, state-root.md, running-order.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/
├── LabRadio.Contracts/              # + EpisodeRecord; SegmentKind, EntryKind, SegmentReason gain members;
│                                    # SegmentEntry and RunningOrderEntry gain optional PublisherLink
├── LabRadio.Shared/
│   └── Fetch/                       # EtiquetteSender: hop predicate, URI to the before-request hook,
│                                    # stream sink with a header content-type check
└── LabRadio.Director.Host/          # csproj: AllowUnsafeBlocks (LibraryImport)
    ├── Configuration/               # FeedListSettings (new, indexed list), PodcastSettings (new),
    │                                # FeedSettings (- Url, - MaxItemAge, + JoinWindow), ProgrammeSettings
    │                                # (+ PodcastBudget, budget sum), PlayoutSettings (+ Gain:Podcast)
    ├── Source/                      # FeedReader (+ RSS 2.0), ItemIds (+ RSS 2.0 id), FeedDefinition (new),
    │                                # FetchEtiquette → per-host provider + registry (feed and enclosure paths),
    │                                # FetchStateStore (+ backoff_until), FeedSourceService (one loop per feed,
    │                                # programme-day schedule), ItemStore (prune, per-feed lookup),
    │                                # EpisodeStore (new: episodes.json and the only writer of episodes/:
    │                                # .part sink, commit by rename, deletes); MainichiFeed removed
    ├── Podcast/                     # new: EpisodeChoice, EnclosureDownload (streams into the store's sink),
    │                                # EpisodeRetention (decides, the store deletes), IEpisodeMeter, SndfileEpisodeMeter
    ├── Workflow/                    # ProgrammeWorkflow (fan-out, fan-in barrier), PodcastCandidateExecutor (new),
    │                                # Slots (+ Podcast, kind routing), RunningOrderExecutor (links, podcast unit,
    │                                # content_omitted over three), SelectExecutor (feed choice), SelectedItems (+ FeedId),
    │                                # NewsExecutor (attribution and gate per feed)
    ├── News/                        # DateLine (attribution per feed)
    ├── Gate/                        # RestatementGate built per feed
    ├── Playout/                     # PlayoutService (podcast unit, link failure, episode path), AsRunReader
    │                                # (+ AiredEpisodeIds), IAudioPlayer and PwPlayPlayer (audioPath)
    ├── Storage/                     # StateRootPaths (+ EpisodeFile, Episodes), TempFileCleanup (+ episodes/*.part
    │                                # and retention at start-up, both through EpisodeStore)
    └── DirectorApp.cs               # registrations: feed list, providers, episode store, meter, candidate

tests/LabRadio.Tests/
├── Contracts/                       # new members, EpisodeRecord, PublisherLink, SC-013 compatibility
├── Source/                          # reader, feed list, store, provider family over three feeds, enclosure host, schedule
├── Podcast/                         # choice and fit, download guards, retention, real meter (skips without libsndfile)
├── Workflow/                        # graph, slots, links, running order, feed choice
├── Programme/                       # BranchFaultTests (K4), backstop and no-send forms
├── Playout/                         # podcast unit, link failure, K5 M3 cases, restart
├── EndToEnd/                        # AsRunJoinTests (K6)
├── Telemetry/                       # branch spans and logs
├── Startup/                         # the 16 settings, gain, budget sum, podcast interval, cross checks
├── Fakes/                           # GeneratedMp3, FakeEpisodeMeter; FakeClipServer and FakeFeedServer options
├── Support/                         # DirectorTestHost: ValidConfig with the feed list and new keys
└── Fixtures/feeds/                  # hand-written RSS 2.0 podcast and nippon.com-shaped feeds, README

deploy/
├── labradio.env.example             # the feed list and the new keys (placeholders); M1 feed keys removed
└── README.md                        # RunningOrderBudget 00:05:00; enclosure host after the first read;
                                     # libsndfile present; episode store repair; podcast gain step;
                                     # rewrite the board file before the first M3 start; keep the M2 file for rollback
THIRD-PARTY-NOTICES.md               # pw-play and libsndfile row: libsndfile loaded at run time by the director
```

**Structure Decision**: the director keeps one folder per component (M2 R1); the podcast logic
is a new `Podcast/` folder plus the executor in `Workflow/`; the episode store and the per-host
providers stay in `Source/`, the source component. All tests stay in the Apache-2.0 test project.
No file goes into the speech host or its tests.

## Implementation order (for /speckit-tasks)

1. Setup and foundational: contract members, `EpisodeRecord` and `PublisherLink` with round-trip
   and compatibility tests (SC-013); the feed list, the new keys, the removed M1 keys, the budget
   sum and the cross checks (SC-018); `FetchEtiquette` split into the per-host provider as a
   refactor under the M1/M2 tests, then `backoff_until`; the sender changes; `StateRootPaths` and
   the `.part` sweep; the deploy sample.
2. US1 (full programme): `Slots` with three kinds; the candidate's always-emit shell and ready path
   on a hand-written store, the fake enclosure server and the fake meter; the fan-out and barrier
   edges; links and the podcast unit in `RunningOrderExecutor`; playout's podcast unit and gains;
   the order runs of US1 scenario 3 (SC-009).
3. US4 part a (K4, the M3 entry gate): `BranchFaultTests` 7 of 7 (SC-002). A fail stops here and
   applies FR-004 (R7) before the rest.
4. US2 (feed and store): RSS 2.0 reader (SC-005), episode store (SC-006), provider family for
   three feeds and the enclosure host (SC-012), the programme-day schedule (SC-017).
5. US3 (choose and fetch): choice and fit (SC-007), enclosure guards (SC-008), libsndfile meter
   and its start-up log (SC-019 case 9), retention (SC-019 cases 1–4 and 10).
6. US4 part b: the segment fallback matrix and playout cases (SC-004, SC-010), the backstop and
   no-send forms.
7. US5 (nippon.com): `Select` feed choice, attribution and gate per feed, nippon.com's `Enabled` (SC-011, the
   SC-016 flag case), `GateResult` rows (SC-019 case 5).
8. US6 part a (workstation): item pruning, per-feed lookup and K6 (SC-003); spans and logs
   (SC-019 cases 6–8); quickstart §1–§5. US6 is delivered as two phases, each with its own gate
   and commit, because the board checks need a deploy of a committed build.
9. US6 part b (board): deploy, quickstart §6–§8 (SC-014, gain, SC-001); M3 exit record. Polish
   comes last: quickstart §1 and §10 (SC-015). The wording check (§9) is recorded when it
   completes; it does not block M3 exit.

## Exit checks of M3

Each is recorded in the M3 exit record (quickstart sections in brackets).

| Check | How | Pass |
|---|---|---|
| K4 | `BranchFaultTests` (§3) | 6 of 6 fault runs and 1 of 1 own-token run (SC-002); else FR-004 recorded |
| K6 | `AsRunJoinTests` (§4) | 7 of 7 days, 10 of 10 joins (SC-003) |
| K5 M3 cases | test suite (§1) | 3 of 3, M1 and M2 cases still pass (SC-004) |
| First real podcast read | board (§6) | 4 of 4 checks; host class, hops, bytes, both durations, rate, decode time recorded (SC-014) |
| Podcast gain | workstation measure (§7) | 1 of 1: integrated loudness and chosen gain recorded before the counted programmes |
| Three full programmes | scheduled or triggered, listening (§8) | 3 of 3 with every unit and every entry before `hard_out_at` (SC-001) |
| nippon.com wording check | gate procedure (§9) | ≥ 14 of 20 pass, ≤ 1 marked; or the count so far (SC-016; not blocking) |
| Process table | count (§10) | 3 of 3 fields (SC-015) |

## Risks

Technical risks and accepted limits:

- **Barrier with no timeout (K4).** A branch that hangs holds the run until the preparation
  backstop; a branch that returns without sending ends the run with no output. Both end the
  programme with silence for the day. K4 and the two form tests (R6) are the check; FR-004 the
  fallback.
- **Workflow state without a lock (carried from M2).** Superstep 3 now runs three handlers; the
  rule "state calls before the first yielding await" covers the candidate (R3). Check: the K4 and
  order runs; a source read at the next MAF upgrade.
- **Enclosure URL after the item moves on (research §13, Q3).** Unknown; the fetch lead keeps the
  URL at most about 43 min old at download. A 404 or 410 spends the URL and omits the podcast for
  the day. SC-014 records it.
- **Enclosure host unknown before the first read.** The first podcast day may be lost while the
  host is configured (quickstart §6).
- **libsndfile on the board.** The decode count and the NHK file's sample rate are verified only
  on the board (SC-014); the fallback is a managed decoder after a §7.1 amendment (R15). A missing
  library omits the podcast with no request.
- **Podcast level.** -9 dB is an assumption until the measure of §7; gain cannot rise above 0 dB,
  so a quieter file is matched only at the sink.
- **Retention against a pending development running order.** The sweep at a candidate start can
  delete a file that is not the newest stored, unaired one (an aired file or an older one) that a
  prepared, not yet aired development running order names; that entry then fails `player_failed` (accepted: development only).
- **Unreadable episode store.** The podcast stops until the file is repaired, by design (R12).
- **First M3 deploy.** It fails if the board's untracked environment file still holds the two old
  feed keys: a set old key stops start-up, also on a cold boot, with exit status 78, and the unit
  stays stopped.
  The file is rewritten to the feed list before the first M3 start (quickstart §6, R9).
- **Rollback to M2.** The M2 build needs the old keys, which stop M3 start-up, so one file cannot
  serve both builds; `deploy/README.md` keeps a copy of the M2 file, and a rollback restores it with
  the M2 build. The spec edge case "rolled back to M2 … `running_order_unreadable`" holds only after
  that restore (R9). No new setting and no fallback.
- **Wording check tools.** The G3 fetch and measurement spikes are disposable (rule 8.10); if
  they are gone, they are written again and pinned in the gate record.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV/II: the clock-sync check runs only on Linux; other operating systems log "not checked" and continue (carried from M1; M3 adds nothing to it) | Workstation runs of the director need a host that starts on Windows; the rule protects board deploys (lab-radio §3.6). Scope: the start-up check only | Failing start-up off Linux blocks workstation runs; a Windows time-service probe adds code for a platform that never airs |
| V: `AsRunEntry.outcome` has the value `muted`, which no path writes before M4 (carried from M1; M3 adds nothing to it) | M1 FR-032 and the M1 spec assumptions define it in the M1 record, so M4 adds no contract change. Scope: one enum value | Leaving it out contradicts the M1 record and changes the contract in M4 |
| V: `AsRunReason` keeps `news_omitted`, which no M3 path writes (carried from M2) | Older as-run records carry it and must stay readable; a programme-level record makes its day terminal for the scheduler and playout. Scope: one enum value | Removing it makes older `news_omitted` lines unreadable, so those days lose their terminal state and their records |
| II: the enclosure GET has no explicit timeout shorter than its branch budget; the podcast budget token on `TimeProvider` is its only time bound (new in M3; R14, R22) | A timeout shorter than the 3 min podcast budget either cuts a normal episode download or adds nothing; a stalled body ends as `budget_exhausted` (K4 case 5). Scope: the one enclosure GET of the podcast candidate; feed and robots.txt requests keep `Feed:RequestTimeout` | `Feed:RequestTimeout` (30 s) is too short for the episode; a separate download timeout setting below the budget adds a setting (FR-031, SC-018) and no failure mode that the budget does not already end |
