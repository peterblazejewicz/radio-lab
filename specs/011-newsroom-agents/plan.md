# Implementation Plan: M10 Agents

**Branch**: `feature/m10` | **Date**: 2026-12-29 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/011-newsroom-agents/spec.md`

## Summary

Fifteen persona cards become data files that all three hosts read, and a check ties each skill to code (research.md R1 to
R3). The selection step hands its work to three classes, against selections recorded before with the M9 code (R4). The
question stub of M7 goes (R5). The director then reports each piece of work to one in-memory status (R6), and one custom
`AIAgent` without an LLM streams it over AG-UI to a page and to outside agents, which get a read-only token (R7 to R10).
Nothing on air changes. Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`. The page has plain JavaScript
modules, with no build step.

**Primary Dependencies**: the M9 set, unchanged versions; new: AG-UI hosting of MAF ("New packages").

**Storage**: none new. The status lives in memory; the cards are embedded files.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; fake `TimeProvider`; the director in a test server; a real socket for
the two cases that a test server cannot show (a blocked client that is cut, and one at the stop of the host); the scripts of
the page in Jint.

**Target Platform**: linux-arm64, both boards; win-x64 or linux-x64 workstation for development and tests; a current browser
for the page.

**Project Type**: ASP.NET Core hosts; no new project.

**Performance Goals**: a change reaches each stream within 1 s (FR-021).

**Constraints**: the status never delays, changes or ends work of the radio; no fetched text in the stream; no text of a
client in a log, trace or file; no timer and no hosted service in the shared part; `dotnet test` with no board, audio device
or live model; no real-time limit decides a test.

**Scale/Scope**: 15 personas, 20 skills, 8 streams, usually about 400 changes for a programme (estimated); 3 sessions, range 2–4.

No open clarification. Settled by the test of R7: the three AG-UI points in the assumptions of the specification.

## Choices of this plan

| Topic | Choice | Where |
|---|---|---|
| Place and form of the cards | JSON in `LabRadio.Shared`, embedded; every host loads all 15 | R1 |
| Skill check | an attribute with the skill name and the type, one source file in both test projects | R2 |
| End of a piece of work | without an explicit end it failed | R6 |
| Whose failure | a failed result belongs to the persona that made the call; an exception or a cancel fails every open piece | data-model.md |
| A `speak` call cut by a time limit | `voice` fails, `pronunciation` gets its state back (FR-019 before FR-018) | R6 |
| Entries after an ident left out for the hard out | left out because of the hard out, so no failure | R6 |
| Damaged item or episode store | counts as empty, as before; no persona fails | R6 |
| Event of a change | the full states, no delta | R7 |
| Slow client, stop of the director | the connection is cut | R7 |
| Trace of the stream | no span is exported | R8 |
| Data of the page | cards from the server, states through `source.js` | R10 |
| Tests of the page scripts | in `dotnet test`, with a JavaScript engine in managed code | R10 |
| Count of `pronunciation` | the calls that gave a recording. A call that failed later, although every word had phonemes, is undone with its count, because FR-019 gives the persona its former state back, and `waiting` with a count of 1 would contradict itself | data-model.md |
| Name of the agent | `labradio.newsroom` (lab-radio §3.5 "Package pinning") | R7 |

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-29 after Phase 1 design: every row passes or has a row in Complexity Tracking.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M10 teaches a custom `AIAgent` behind AG-UI; the result seen is the page (SC-013). The stream is a surface for outside agents and carries no fetched text (SC-010) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | the parts exchange typed values; working code reports to the status and never reads it; the cards of the speech personas are Apache-2.0 data in `LabRadio.Shared`; nothing references the speech host; the stream takes the two credentials that lab-radio §3.8 names, the new token opens nothing else, the three secrets differ |
| II. Code first, fail closed | pass | pass with the carried exceptions | no LLM in the agent; selection stays code; every branch keeps its one result and its catches |
| III. Test-first | pass | pass | first the recorded selections, the card check, the wire test of the events and the failure paths of the page scripts; then the code. Board check named (SC-014) |
| IV. Determinism, clocks, runtime safety | pass | pass with one exception | the 10 s are measured on the monotonic clock; start times are instants, never subtracted; the token is a required setting with exit code 78; constants instead of settings (Complexity Tracking) |
| V. Simplicity, milestone discipline | pass | pass with one exception | no new project, interface or hosted service; no delta events; the replaceable data part of the page (Complexity Tracking) |
| VI. Content compliance, licence hygiene | pass | pass | no source, fetch rule or aired text changes; a notices row for each new package; hand-written fixtures |
| VII. Groundings, personas, agents | pass | pass | 15 cards from the grounding and the role map, each skill tied to code; the page and the status are equipment, not a persona. Period names stand only in the card files (SC-015) |

## Project Structure

### Documentation (this feature)

```text
specs/011-newsroom-agents/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: persona-cards.md, newsroom-status.md, configuration.md
├── checklists/          # spec quality
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Shared/Personas/               # new
├── PersonaId.cs, PersonaCard.cs            # the 15 ids; card, skill, limit
├── PersonaCards.cs                         # loader and its faults
└── Cards/<id>.json                         # 15 files, embedded

src/LabRadio.Writer.Host/Agent/WriterCard.cs, WriterApp.cs             # skills from the cards; check at the start
src/LabRadio.Speech.Host/Hosting/AgentCardFactory.cs, Program.cs       # the same

src/LabRadio.Director.Host/
├── Source/ItemFilter.cs, JapaneseHeadlines.cs, StoryChoice.cs         # new, from SelectExecutor
├── Newsroom/                               # new
│   ├── NewsroomStatus.cs, PersonaWork.cs   # states, streams; one piece of work
│   ├── NewsroomStatusAgent.cs              # the AIAgent
│   ├── NewsroomRoutes.cs                   # stream, page, scripts, style; the policy and the limit
│   ├── ReadOnlyTokenAuthentication.cs      # bearer scheme
│   ├── NewsroomPage.cs                     # markup with the cards
│   └── Page/source.js, page.js, page.css   # embedded
├── Configuration/ReadOnlyTokenSettings.cs  # new; LanPageSettings.cs shares its least token length
├── Startup/StartupChecks.cs, DirectorApp.cs, LanPage/PageRenderer.cs  # cards, composition, link
├── reports of work: Source/FetchEtiquette.cs, FeedSourceService.cs; Writer/WriterClient.cs; Speech/SpeechClient.cs;
│   Workflow/ (SelectExecutor, NewsExecutor, LastGoodBulletinExecutor, RunningOrderExecutor, PairsExecutor,
│   PodcastCandidateExecutor, SpeechRendering); News/LastGoodBulletin.cs; Podcast/EpisodeArchive.cs, EnclosureDownload.cs;
│   Playout/PlayoutService.cs, AsRunLog.cs; Programme/PreparationRunner.cs
└── removed: Questions/, Mcp/QuestionTools.cs, Configuration/QuestionSettings.cs, five codes of Mcp/ToolErrors.cs

tests/Shared/SkillTests.cs                  # new: attribute and check, compiled into both test projects
tests/LabRadio.Tests/                       # Personas/, Newsroom/, Workflow/RecordedSelectionTests, Fixtures/selections/ (new); Questions/ removed
tests/LabRadio.Speech.Host.Tests/           # card check of the two speech personas, route sweep

deploy/labradio.env.example, deploy/README.md, Directory.Packages.props, THIRD-PARTY-NOTICES.md, documents below
```

**Structure Decision**: one folder by responsibility, as the director has for its other parts. The cards are in
`LabRadio.Shared` because all three hosts read them. The status stays in the director, because no other host reports to it.

## New packages

| Package | Version | Licence | Used by |
|---|---|---|---|
| `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` | 1.29.0-preview.261207.1, that of the present MAF hosting packages | MIT | director host |
| `AGUI.Server`, `AGUI.Abstractions` | 1.0.1 (transitive) | MIT | director host |
| `Microsoft.Agents.AI.Hosting` | 1.29.0-preview.261207.1 (transitive); present in the other hosts, without a notices row of its own | MIT | director host |
| `Jint` | 4.19.0 | BSD-2-Clause | test project |
| `Acornima` | 1.9.3 (transitive, through `Jint`) | BSD-3-Clause | test project |

The packages also bring `Microsoft.Extensions.*` 11.0.0 to the director; the other hosts ship them already (R11). The notices
get a row for this family too.

## Implementation order (for /speckit-tasks)

1. **Foundational**: the 20 recorded selections with their test, on the unchanged M9 code (FR-012). This commit comes before
   any change to the step.
2. **US1, cards (P1)**: loader with its faults, the skill check, the 15 files, the attributes on present tests (new tests
   where a skill has none), agent cards, start-up. SC-001 to SC-003. The cards of `item_filter`, `story_choice` and
   `japanese_headlines` name `SelectExecutor` until US2.
3. **US2, selection by persona (P2)**: the three classes, each test-first; the step; the three cards name the new classes.
   SC-004 to SC-006.
4. **US3, stub removed (P3)**: independent of the others. SC-007.
5. **US4, newsroom status (P4)**:
   1. package with its notices row; wire test of the events, then agent and route with fixed states;
   2. token, policy, limit, size limit, log and trace rules, route sweeps. SC-011;
   3. `NewsroomStatus` with the rules of a piece of work and of the reset, alone;
   4. the reports of the 15 personas, in the order of data-model.md. SC-008;
   5. streams together with a programme, slow and leaving clients, a fault of the status, the stop. SC-009, SC-010, SC-012;
   6. the page: tests of the scripts first, then scripts and routes. SC-013.
6. **Polish**: the documents, the search for period names (SC-015). SC-016, SC-017 part 1.
7. **Board phase**: needs a committed build: quickstart §4 to §6. SC-014, SC-017.

## Tests with no counted case of their own

| Test | Beside |
|---|---|
| an unknown persona id; `id` and file name differ; `number` and `id` differ; a period limit without a source; a callable skill that is no operation | SC-001 |
| the callable skills of a host differ from its operations: the start fails | SC-003 |
| a repeated headline id; a failing store of the first news feed | SC-004, SC-005 |
| undo restores state, time and count; undo after another piece began; a piece that spans a reset; a stopped feed and one that is not due report nothing; a read that ends at the daily cap | SC-008 |
| the writer host is not ready and there is no story: `news_writing` waits; a `speak` call cut by a time limit; audio that cannot be fetched; a last good bulletin that is unreadable or cannot be stored; a damaged episode file; an ident left out for the hard out | SC-008 |
| the 10 s repeat while a change waits: no older state after a newer one | SC-009 |
| an event of a wrong shape is not sent in silence: the wire test reads every event | SC-009 |
| body too large, not JSON, wrong type, in the environment `Development` too; `tracestate` and a query with a marker | SC-011 |
| the agent throws: one line, `RUN_ERROR`, the place is free | SC-012 |
| `source.js`: the stream ends; `RUN_ERROR`; silence of 29,999 ms and 30,000 ms; no answer; 401; an event cut in two parts. `page.js`: a loss marks the states as old, new states take the mark away | SC-013 |

## Changed expectations of the M0 to M9 tests (SC-016)

| Test | Change | By |
|---|---|---|
| `Questions/*` (13 classes), `QuestionSettingsTests`, `QuestionToolsTests`, `QuestionToolArgumentTests`, `QuestionTraceTests`; `QuestionRig`, `QuestionTestWorkflows` | removed | FR-013 |
| `McpToolListTests` | four tools instead of six; the rows and the test of the removed tools go | FR-013 |
| `McpTrustTests`, `SettingsStartupTests` | the cases of the removed tools and settings go; the new token gets its four | FR-013, FR-024 |
| `DirectorStartTests`, service order | without `QuestionSweeper` | FR-013 |
| `DisplayLimitTests`, the case with `POST /control/ask` | another control route | FR-013 |
| `DisplayLimitTests.AddDirector_LogFilters_…` | three log categories as before; `Microsoft.AspNetCore.Http` in place of `Microsoft.AspNetCore.Http.Result`, which it covers | FR-026 |
| `PageEncodingTests.Page_…` (the two that count the links of the page) | the link to the newsroom is on the page too | FR-027 |

Set-up only, with the same expectations: `DirectorTestHost` and `DirectorTestServices` (settings, no sweeper); `FailingClock`
(its values came from the question tests); the places that build `SelectExecutor`, `PlayoutService`, `AsRunLog`,
`EpisodeArchive`, `LastGoodBulletinStore`, `FetchEtiquette` and its registry by hand; `WriterClientRig`.
`AudioRouteTests.EveryRoute_…` takes the new routes from the route list by itself.

A test that fails and is not in this table is a finding, not an expectation to change.

## Exit checks of M10

| Check | Where | How | Pass |
|---|---|---|---|
| Delivery gate | workstation | quickstart §1 | SC-001, SC-003 to SC-012, SC-015, SC-016 |
| Cards against grounding and code | workstation, review | quickstart §2 | SC-001, SC-002 |
| Page | workstation, browser | quickstart §3 | SC-013 |
| Update | **both boards** | quickstart §4 | units active, 4 tools, 3 agent cards |
| Status during a programme | **director board** | quickstart §5 | SC-014 |
| Documents, exit record, process table | workstation | quickstart §6 | SC-017 |

## Documents to change

| Document | Change |
|---|---|
| `docs/ideas/lab-radio.md` | §3.5 "Human input", "LAN trust rule"; §3.8 (built); §5.1 diagram and §5.2 with the status; §5.3 removed; §7.1 (package in the project, `RequestPort` no longer used); §8 M10 row with its sessions; §9.2 (K2 ended, M10 exit settled); §12; version and changelog |
| `docs/grounding/radio-lab-role-mapping.md` | "Today": own classes, cards, status page, four tools |
| `docs/grounding/1940s-radio-newsroom.md` | only where writing a card shows an error |
| `docs/research/lab-radio-research.md` | §10.1: the findings of R7 and R8 on AG-UI, dated |
| `deploy/README.md` | §13 (questions) says that M10 removed them; new section 16: update, token, page, stream, rollback |
| `deploy/labradio.env.example` | the new key; the two question keys go |
| `THIRD-PARTY-NOTICES.md` | "New packages" |
| `README.md` | tools and status |
| `docs/process-improvements.md` | the M10 column, with the exit record |

## Risks

- **Reports in many classes of the air path** (US4 step 4 touches about 17). A report cannot throw or wait, and SC-012
  compares running order and as-run records with and without clients and with a failing status. A wrong report shows a wrong
  state, never a wrong programme.
- **A preview package.** Its handling of the raw event is not a documented contract, and it drops other shapes without an
  error. The wire test shows a change at the next MAF upgrade.
- **`Microsoft.Extensions.*` 11.0.0 in the director** replaces the hosting and options code of the shared framework. The
  other hosts run with it; the whole test suite and the board phase run with it in the director.
- **A client that vanishes without closing** keeps its place until the operating system gives the connection up (R7,
  about 15 minutes, measured). Eight of them would refuse a ninth for that time.
- **The tests of the page scripts use fakes** of `fetch`, clock and page elements, not a browser. SC-013 checks the real one
  by hand; a later change of the scripts needs the same check.
- **Settings before the build**: without the new token the M10 director ends with exit code 78, so the environment file goes
  first.

## Complexity Tracking

The carried rows of the M5, M6, M8 and M9 plans ([../006-resume-and-routing/plan.md](../006-resume-and-routing/plan.md),
[../007-writer-across-boards/plan.md](../007-writer-across-boards/plan.md),
[../009-touch-display/plan.md](../009-touch-display/plan.md), [../010-more-content/plan.md](../010-more-content/plan.md))
stay. New:

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| V: the page gets its data through one part that can be replaced, for an MCP App after M13 (languages) | Decided in lab-radio §3.8 "Newsroom status" and FR-028. Scope: one script file, `source.js`, with one function; no interface, setting or second implementation | One script for data and display: a later MCP App, which cannot open the stream itself, would need the page taken apart |
| IV: constants instead of settings: 8 streams, 10 s, 30 s, 5 s between two tries of the page, 1,024 waiting changes, 16,384 bytes of a request | The first three are fixed by the specification (FR-021, FR-025, FR-027), the others only have to be large or small enough. Scope: `Newsroom/` | Settings that no machine needs with another value |
