# Implementation Plan: M4 MCP and station controls

**Branch**: `feature/m4` | **Date**: 2026-12-23 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/005-mcp-station-controls/spec.md`

## Summary

M4 puts four MCP server tools on the director host: `status`, `history`, `mute`, `unmute`. The MAF
lesson is server tools in front of a hosted service that stays a hosted service: the official MCP
C# SDK (`ModelContextProtocol.AspNetCore` 2.4.0, the version MAF 1.29.0 pins) serves stateless
Streamable HTTP at `/mcp` behind the existing control-token check (research.md R1, R2). Mute is a
speaker-output control in playout: a mute control bound to the programme that holds the programme
gate, kept in `playout/mute.json` while on, that runs `wpctl set-mute @DEFAULT_AUDIO_SINK@ 1|0`
through the player seam and replies after the command has ended; playout does not change, the
control mutes the sink again before each entry, and mute leaves the as-run log alone: each entry
is recorded by its M1 outcome, as without mute (R4, R5). `status` reads one resolver of
the current programme, the gate's holder and phase, playout's published state, the speech and
model-server probes of M1, the per-host fetch state and the 7-day gate drop rates (R6–R8);
`history` pages the in-process as-run reader with an opaque, validated continuation (R9). The LAN
page is server-rendered HTML behind a cookie scheme of its own (HttpOnly, SameSite=Strict, no
`Secure`, persisted data-protection keys, token-hash claim, a rate limiter on `TimeProvider`), with
a strict CSP and a same-origin `<audio>` element per speech or Tatoeba entry (R10–R12). The
director binds loopback plus a configured address list (R3). Five carried refactors change no
counted expectation but one (R14). FR-029 and SC-013 are already built (R15). Research:
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json` (no prerelease); product target
`net10.0`.

**Primary Dependencies**: the M3 set, unchanged, plus `ModelContextProtocol.AspNetCore` 2.4.0
(Apache-2.0; pulls `ModelContextProtocol` and `ModelContextProtocol.Core` 2.4.0), director host
only. ASP.NET Core 10 shared framework for cookie authentication and data protection (no new
package). The implement step adds the pin to `Directory.Packages.props` and the notices row
(L.7).

**Storage**: files in the director state root: `playout/mute.json`,
`programmes/<programme_id>.segments.json` (Q1), `keys/` (data-protection key ring), two optional
fields in `source/hosts/<host>.json` ([contracts/state-root.md](contracts/state-root.md)). No
database.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `FakeTimeProvider`; the director
`WebApplicationFactory` test host; an MCP test client from `ModelContextProtocol.Core` 2.4.0 over
the test server's handler (no socket); the scripted player (a play held until the test releases
it, each sink-mute call recorded and scripted), `PwPlayPlayer` over the fake process runner for the
`wpctl` arguments, fake speech and model servers; hand-written state roots (running orders, as-run lines, fetch
state, `GateResult` JSONL, WAV files); HTML read through the `data-` attributes of
[contracts/lan-page.md](contracts/lan-page.md).

**Target Platform**: linux-arm64 director board (PipeWire, systemd user unit); win-x64 or
linux-x64 workstation for development and tests.

**Project Type**: the existing ASP.NET Core director host; no new project.

**Performance Goals**: `mute` and `unmute` reply once the sink command has ended, within
`LabRadio:Playback:SinkControlTimeout` (SC-001, a board check);
`status` within the larger of the two configured probe timeouts; page and history replies read
small local files.

**Constraints**: the control token on every MCP and control route, the cookie on the page and its
audio only, constant-time compares (I); no exception text, address, host name, path or token in a
reply or log (FR-004, AGENTS.md 7, 10); `TimeProvider` for the sink-command timeout, the sign-in window and the
cookie ticket (IV); playout stays the only sink opener and as-run writer (I); no programme-level
record from mute (FR-012); `dotnet test` with no board, audio device, network or real MCP client
(III); no change in the GPL speech host.

**Scale/Scope**: one director, one operator client at a time, a few LAN browsers; four tools;
four page routes; M4 budget 3 sessions (range 3–4, lab-radio §8). Contingency cut (lab-radio §8
"Budget"): US4 and the audio parts of FR-017, SC-003 and SC-004 drop; the exit record states it.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-23 after Phase 1 design (data model and contracts): every row passes; one new
Complexity Tracking row (IV: data-protection key rolling on the framework clock); four carried rows
stay (the unused `muted` value among them: mute does not write it, decided 2026-12-23).

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M4 teaches MCP server tools with the pinned SDK (R1, R2), checked against its 2.4.0 source; the result seen and heard is mute on the room speaker and the programme text on the LAN page (SC-001, SC-002) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | MCP behind the control-token policy only, the page and audio behind the cookie policy only, sign-in open (R2, R10); constant-time compares; no token in a URL; the director binds loopback plus the configured list, the speech host stays loopback, the trigger keeps its loopback check (R3); mute is a playout component that runs the sink command through the player seam and writes no as-run record (R5); status reads other components' state only through their readers (`FetchStateStore`, `GateResultLog`, `AsRunReader`, `RunningOrderStore`, the segment file through its writer's type) (R6–R8); nothing references the speech host |
| II. Code first, fail closed | pass | pass with one carried exception (Complexity Tracking) | no LLM in any tool; every tool catches into a fixed code (R2); the two status probes reuse their configured timeouts, no literal timeout (R6); a mute file that does not parse is off (no automatic muting) |
| III. Test-first | pass | pass | contract tests first for the tool list, annotations, reply fields and error codes (SC-005, SC-006); mute cases on a fake clock, a fake sink command and a fake player (SC-003, 26 cases); trust cases (SC-004, 19); page, state and audio cases on hand-written state roots (SC-007 to SC-009); start-up cases (SC-010); board checks named (SC-001, SC-002) |
| IV. Determinism, clocks, runtime safety | pass | pass with one new and one carried exception | the sink-command timeout runs on `TimeProvider`; mute changes no as-run outcome, so no time comparison or change counter decides one (R5); the sign-in window on `GetTimestamp` (R10, not the framework limiter, which reads the system clock); the cookie handler and the MCP transport take the injected `TimeProvider`; the 7-day window is one listed wall-clock subtraction on persisted instants (R7); every new value is a required key with no code default, the bind list optional as lab-radio allows (R13) |
| V. Simplicity, milestone discipline | pass | pass | one package; no new project; the gate records its holder instead of a second tracker (R4); one resolver for status and page (R8); no page script; no CSS; no `started` records, checkpoints, display button or replay (spec "Not in M4"); Q1 adds one file only because the spec needs data that no record holds |
| VI. Content compliance, licence hygiene | pass | pass | the page shows the Tatoeba line with both licences, the feed source, the podcast credit and link and the Kokoro credit (FR-022); the enclosure is never served (FR-025); fixtures are hand-written with no real contributor (AGENTS.md 6.4); the MCP packages are Apache-2.0 with a notices row (L.7); fetch etiquette code changes by refactor only (R14) |

## Project Structure

### Documentation (this feature)

```text
specs/005-mcp-station-controls/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: mcp-tools.md, lan-page.md, configuration.md, state-root.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Director.Host/          # csproj: + ModelContextProtocol.AspNetCore
├── Configuration/                   # LanPageSettings, McpSettings (new); DirectorSettings (+ BindAddresses,
│                                    # + SinkControlTimeout)
├── Mcp/                             # new: StationTools (four tools), StatusReply, HistoryPage, HistoryCursor,
│                                    # ToolErrors (codes), ToolLog
├── Station/                         # new: CurrentProgramme (resolver), StationStatus (assembles status),
│                                    # GateDropRates, FetchHealth
├── LanPage/                         # new: LanPageRoutes, LanPageAuthentication (scheme, policy, claim check),
│                                    # SignInLimiter, PageRenderer, SecurityHeaders
├── Playout/                         # MuteControl, MuteStore, PlayoutState (new); PlayoutService
│                                    # (re-apply per entry); IAudioPlayer, PwPlayPlayer,
│                                    # NoAudioPlayer (+ SetSinkMuteAsync); AsRunReader (+ Records)
├── Programme/                       # ProgrammeGate (+ Hold, Current, end notice); PreparationRunner (Hold calls)
├── Workflow/                        # RunningOrderExecutor (+ segment file; number-words comment); SegmentSummaryStore
├── Source/                          # FetchEtiquetteRegistry (download loop), FetchEtiquette (no registry, no clock),
│                                    # FeedSourceService (passes the podcast-day start), FetchStateStore (+ 2 fields)
├── Speech/                          # SpeechReadiness (+ SpeechHealth)
├── Writer/                          # ModelServerHealth (+ ProbeOnceAsync)
├── Podcast/                         # EnclosureDownload (calls the registry; second check removed)
├── Storage/                         # StateRootPaths (+ Mute, Segments, Keys)
└── DirectorApp.cs                   # MCP server, cookie scheme, data protection, policies, bind list, routes
src/LabRadio.Shared/
├── Fetch/                           # EtiquetteSender (one request record)
├── Processes/                       # ProcessRunner (exit wait after kill)
└── Storage/                         # JsonLines (+ skipped-line count)

tests/LabRadio.Tests/
├── Mcp/                             # tool list and annotations, status schema and cases, history, trust, logs
├── Playout/                         # Mute*Tests (SC-003), PwPlayPlayerTests (+ sink command), K5 cases with mute
├── LanPage/                         # sign-in, cookie, rate limit, page content, states, CSP, audio
├── Station/                         # resolver, drop rates, fetch health
├── Startup/                         # the six settings, bind list, equal tokens, loopback default
├── Source/                          # HostFetchEnclosureTests (the one changed expectation)
├── Fakes/                           # held play and sink-mute script; wpctl starts apart; MCP test client
└── Support/                         # DirectorTestHost: new keys; remote-address start-up filter

deploy/
├── labradio.env.example             # the new keys (placeholders)
└── README.md                        # bind list; LAN page token; keys folder; board-only real fetches
THIRD-PARTY-NOTICES.md               # + ModelContextProtocol packages 2.4.0 row
Directory.Packages.props             # + ModelContextProtocol.AspNetCore 2.4.0
```

**Structure Decision**: one folder per component, as M2 and M3: `Mcp/` holds the tool surface
only, `Station/` the read-side assembly shared by `status` and the page, `LanPage/` the page and
its sign-in, mute inside `Playout/` because playout owns the sink. All tests stay in the
Apache-2.0 test project; no file goes into the speech host or its tests.

## Implementation order (for /speckit-tasks)

1. Setup and foundational: the package pin and notices row; the settings and start-up checks
   (SC-010); the bind list (FR-003); the gate holder and phases (R4); `SpeechHealth`,
   `ProbeOnceAsync`, `AsRunReader.Records`, the counted JSONL read, the two fetch-state fields,
   the segment file (FR-030), the exit wait after kill; the MCP endpoint with the four tool
   shells and the trust cases 1, 2 and 18 (SC-004; cases 3 and 19 need the page cookie and run in
   US3); FR-029 trace check. The five carried refactors run in Polish under the M0–M3 tests, with
   the one changed expectation in the commit of refactor 2 (SC-011).
2. US1 (mute, P1): the sink command on the player seam and its timeout key; `MuteStore`,
   `MuteControl` and the gate's end notice; playout's re-apply per entry, the M1 outcomes
   unchanged by mute (FR-012, FR-031), start-up apply; the mute and unmute tools;
   SC-003 cases 1–23, 25 and 26 (case 24 with US3 and US4).
3. US2 (watch, P2): the resolver, `status` (SC-005) and `history` (SC-006).
4. US3 (page, P3): cookie scheme, sign-in, rate limit, data protection, headers, renderer, states
   (SC-004 cases 4, 6, 8, 10–16; SC-007; SC-008; SC-003 case 24 page part).
5. US4 (audio, P4; contingency cut): playlist and audio route (SC-009; SC-004 cases 5, 7, 9;
   SC-003 case 24 audio part).
6. Polish: `deploy/` changes, quickstart §1–§3; then the board phase: deploy, SC-001 and SC-002
   (quickstart §4–§5), the M4 exit record with the process table (SC-012). As in M3 the board
   checks need a committed build, so they are their own phase with its own gate.

## Exit checks of M4

| Check | How | Pass |
|---|---|---|
| Delivery gate | `scripts/verify.sh` (quickstart §1) | build, every test, `reuse lint`; SC-003 26, SC-004 19, SC-005 26, SC-006 11, SC-007 13, SC-008 7, SC-009 7, SC-010 9, SC-013 4 |
| Refactors | quickstart §1 and the diff of the M0–M3 tests | 5 of 5, 1 changed expectation (SC-011) |
| Mute on the board | MCP client with the control token (§4) | 3 of 3 mute and 3 of 3 unmute mid-entry, one unmute in the podcast episode, heard at once; records by FR-012 (SC-001) |
| Page from the LAN | second LAN machine (§5) | 1 of 1 programme, text equal; 1 speech and 1 Tatoeba clip play (SC-002) |
| Process table | count (§6) | 3 of 3 fields (SC-012) |

## Risks

- **Real MCP clients and the bearer header** (spec Assumptions): not verified for a coding agent
  or a desktop client; checked by the MCP calls of SC-001. A client that cannot send a header
  cannot use M4; no query-string token is offered (lab-radio §10).
- **Sink mute on a running stream** (spec Assumptions): that `wpctl set-mute` silences a running
  `pw-play` at once and restores it at once is not verified on the board; checked by the
  listening checks of SC-001.
- **`wpctl` exit status** (research.md R5): the manual gives non-zero on failure; the board's
  WirePlumber 0.4 is not checked, also with no default sink; T120 checks it. If it exits 0 with no
  sink, the re-apply before the next entry mutes the returned sink.
- **Configured sink and default sink**: `pw-play` plays to the configured sink by name
  (`LabRadio:Playback:Sink`), mute acts on the default sink (FR-010). They are the same device
  only while the configured sink is the default sink, which `deploy/README.md` sets up; T120
  checks it.
- **Wrong bind address on the board** (assumption, inferred in research R3): Kestrel is expected
  to fail start-up with an exception, not exit 78, when a listed address is valid but not on the
  machine; the unit then restarts by its policy. A start-up test that binds an address the machine
  does not have verifies it; `deploy/README.md` names the check.
- **Unencrypted key ring**: `keys/` holds the cookie keys in clear in the state root; anyone who
  reads the state root can forge a cookie for the page (read-only text and audio). Accepted for v1
  (TLS and stronger page trust are after v1).
- **Mute file write failure**: mute acts at once but does not survive a restart; the tool says so
  with `state_not_saved`. A failed removal at `unmute` is retried at each entry boundary and after
  the gate release; a restart before a retry succeeds turns mute on again for the rest of the same
  programme only (FR-011).
- **Content played while muted counts as aired**: an entry played with mute on is recorded
  `played` (FR-012, FR-031), so its ident meets the ident rule and its item, pair or episode
  counts as aired for `Select`, the pairs cooldown and podcast freshness, also when no one heard
  it. Decided in lab-radio 2.9.18 (mute controls the
  room speaker only, not the content).

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV/II: the clock-sync check runs only on Linux; other operating systems log "not checked" and continue (carried from M1; M4 adds nothing to it) | Workstation runs of the director need a host that starts on Windows; the rule protects board deploys (lab-radio §3.6). Scope: the start-up check only | Failing start-up off Linux blocks workstation runs; a Windows time-service probe adds code for a platform that never airs |
| V: `AsRunReason` keeps `news_omitted`, which no M4 path writes (carried from M2) | Older as-run records carry it and must stay readable; a programme-level record makes its day terminal. Scope: one enum value | Removing it makes older lines unreadable, so those days lose their terminal state |
| V: `AsRunEntry.outcome` has the value `muted`, which no path writes (carried from M1; M4 adds nothing to it: mute leaves the as-run log alone, decided 2026-12-23) | M1 FR-032 and the M1 spec assumptions define it in the M1 record. Scope: one enum value | Removing it changes the M1 contract for a value that no record holds |
| II: the enclosure GET has no explicit timeout shorter than its branch budget; the podcast budget token is its only time bound (carried from M3; the refactor of R14 keeps it) | A shorter timeout cuts a normal download or adds nothing. Scope: the one enclosure GET | A separate download timeout setting adds a setting and no failure mode the budget does not end |
| IV: the data-protection key ring rolls its keys on the framework's own clock, not the injected `TimeProvider` (new in M4; R10) | Cookies must survive restarts (FR-020), which needs the framework key ring; it has no time-provider option. Scope: key creation and expiry dates only; the cookie ticket's expiry uses the injected `TimeProvider` | A custom key manager or ticket format adds security code that the framework already provides; keys roll every 90 days and expired keys still decrypt, so a clock step cannot end a cookie early |
