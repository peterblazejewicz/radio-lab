# Implementation Plan: M8 Touch Display with Readings

**Branch**: `feature/m8` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/009-touch-display/spec.md`

## Summary

Three parts. (1) The offline import gets a command `readings`: an analyser proposes, a closed table replaces the two
classes that it gets wrong, code sets each reading over its kanji, and a local model rejects wrong ones; the parts go
into the pool (research.md R1 to R5). (2) The director holds a cue beside its playout state and gives the whole present
state, mute and unmute on three loopback routes (R6, R7); before each change of the sink's mute it checks that the
default sink is that of playout (R12). (3) A new program on the director board asks for the state every 250 ms, draws it
without a desktop and has one mute button (R8 to R10). Running order and as-run log do not change. Research:
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`.

**Primary Dependencies**: the M7 set, unchanged versions; three direct packages in `src/` and one in the tests, see "New
packages".

**Storage**: an optional field in the pool of the state root; one more record in the import log. The display program
stores nothing.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `TrackingTimeProvider`; `DirectorTestHost`, `PlayoutRig`,
`ImportRig` with a fake analyser and `FakeModelServer`; `Avalonia.Headless` for the screen (R13).

**Target Platform**: director and display program: linux-arm64, the director board; import: the workstation.

**Project Type**: ASP.NET Core host, console command, and one new application, `LabRadio.Display`.

**Performance Goals**: an entry is drawn at most 500 ms after its `started` record (FR-017); a change over MCP shows
within 1 s.

**Constraints**: display and director share no file; no text or token in a log, trace, URL or argument; no display
request can delay playout; `dotnet test` with no board, display, audio device or live model; no real-time limit decides
a test.

**Scale/Scope**: 1,251 pairs (Internal lab measurement), 42 table rows, 3 routes, 6 display settings, one display. M8
budget 3 sessions (range 2–3, lab-radio §8). M8 is the stretch milestone; a useful stop is after User Story 2.

## Decided points

Points that the plan left open, decided 2026-12-27 (specification, "Clarifications").

| Point | Decision | Effect on the plan |
|---|---|---|
| Number word given whole (FR-004) | an ordinary word; the judge sees it, except 十分, 一月 and 何分 | a list of four words, 人気 with them; no rule that finds such words |
| Log of a failed sink check (FR-026) | a warning line before the error line of M4 | only `PwPlayPlayer` changes; the result type stays |
| 500 ms while the display is away (FR-017, SC-014) | not counted | the exit check leaves out and lists the entries that start during its stop and its replug |
| Text that does not fit at the least size (FR-015) | cut at its end with "…" | in the one text control; no limit at the director |
| Refusal, error status, unreadable reply (FR-016) | no answer | one path in the client; the reason is logged once per loss |
| Outcome that changes nothing (FR-019) | the reported state, no message | no more text |
| Look at the rows before the pool run (SC-005): 44 then, 42 after it | once, by two models: the judge of the gate record and the local model of FR-005 | a task before the tests of the table; a doubted row is removed or narrowed, and a row that FR-004 names goes to a decision first |

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-27 after Phase 1 design: no principle without a pass or a row in Complexity Tracking. One reading of
a rule is open to review: "Observability".

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M8 is the stretch milestone with no MAF concept (lab-radio §8); the result seen is text in step with the sound (SC-014) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | token, loopback and a bound on each route (R7); the display knows only the routes and has no key for the state root; playout alone calls the sink (R12); no radio host and not the display references the analyser (SC-017 (7)) or the speech host |
| II. Code first, fail closed | pass | pass with the carried exceptions | the judge is a model at import, off the radio, and can only remove a reading; a failed check, a failed join or an unreadable pool gives less, never a guess; each HTTP call has a configured time-out on `TimeProvider` |
| III. Test-first | pass | pass | contract tests of routes, records, table and settings first; every criterion is a count; what needs a board is a named check |
| IV. Determinism, clocks, runtime safety | pass | exceptions, Complexity Tracking | all times on `TimeProvider`; six and four required settings, no default; five numbers are constants |
| V. Simplicity, milestone discipline | pass | exceptions, Complexity Tracking | no interface of our own, no DI container or generic host in the display, no XAML; one project and four direct packages are new |
| VI. Content compliance, licence hygiene | pass | pass | no request to the clip source; the text of the sentence does not change; the credit of the reply names the change; the dictionary notice lies beside the pool; notices rows in the commit that adds each item |

**Reading of "Observability"** (.NET and MAF Technical Standards: "every host exports OpenTelemetry traces and logs over
OTLP"). The display program is taken as a client, not as a host: it serves no endpoint and logs to its standard output,
which the unit manager keeps (FR-024, Decided 2026-12-26). The rule names hosts only, so this plan claims a pass. If the
review reads "host" as every long-running program of the radio, this is a deviation that the constitution does not allow
through Complexity Tracking; then the program needs a seventh setting and the exporter, or the constitution needs a
clarifying amendment first.

## New packages

Principle V and AGENTS.md L.7: each direct package with its reason; `THIRD-PARTY-NOTICES.md` gets the rows in the same
commit.

| Package | Version | Licence | Project | Why nothing present does it |
|---|---|---|---|---|
| `DotNetG2P.MeCab` | 1.10.0 | Apache-2.0 | `LabRadio.Pairs.Import` | readings need a morphological analyser; it is the one that passed the readings gate |
| `Avalonia.LinuxFramebuffer` | 12.2.2 | MIT | `LabRadio.Display` | draws and takes touches without a desktop; .NET has nothing for it |
| `Avalonia.HarfBuzz` | 12.2.2 | MIT | `LabRadio.Display` | text shaping; the framebuffer platform sets none |
| `Avalonia.Headless` | 12.2.2 | MIT | `LabRadio.Tests` | layout, pixels and touch in a test with no display |

Transitive, resolved at (the central file pins the direct packages only): `DotNetG2P` 1.10.0 (Apache-2.0); `Avalonia`, `Avalonia.Skia`,
`Avalonia.Remote.Protocol` and, in the tests, `Avalonia.Fonts.Inter` 12.2.2 (it embeds the font Inter: its notices row names the font and its licence, checked in the upstream repository); `Avalonia.BuildServices` 12.0.0 (build
only); `MicroCom.Runtime` 0.11.7; `SkiaSharp` and its native assets 3.119.4; `HarfBuzzSharp` and its native assets
8.3.1.3 (packages: MIT). The two native libraries carry notices of their own: Skia itself is BSD-3-Clause, and the
notices rows name it. From the system, not shipped: Mesa, `libdrm`,
`libevdev`, `libfontconfig` and a font with Japanese.

Data: the naist-jdic dictionary (R5), fetched, never committed. Fixture: the font subset "LabRadio Test Glyphs"
(OFL-1.1, R13), with `LICENSES/OFL-1.1.txt`, `REUSE.toml`, a README and a notices row (AGENTS.md L.6, L.7).

**Build telemetry.** `Avalonia.BuildServices` runs a task before each compile that sends build data. An empty target
`AvaloniaStats` in the tracked `Directory.Build.targets` replaces it. It goes in **before the first build that restores
the package**, as the first task; a test reads the file and fails without the line. The environment variable of the
package is no substitute: each shell can forget it.

## Project Structure

### Documentation (this feature)

```text
specs/009-touch-display/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: display-routes.md, configuration.md, readings-record.md, readings-table.md
├── checklists/          # spec quality and content checklists
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Contracts/              # new: ReadingPart, CueEvent, DisplayState, DisplayEntry, DisplayMuteReply
                                     # changed: PairRecord
src/LabRadio.Shared/                 # ExitCodes + 69; the station name, the key and the length check of the control
                                     # token move here
src/LabRadio.Pairs.Import/
├── Program.cs                       # + the argument
├── Readings/                        # new
│   ├── ReadingsApp.cs, ReadingSettings.cs, ReadingsRun.cs
│   ├── SentenceWords.cs             # words and the closed table
│   ├── ReadingAlignment.cs          # parts
│   └── ReadingJudge.cs, judge-prompt.txt
└── PoolStore, ImportLog, ImportPaths   # keep readings; the record; the notice path
src/LabRadio.Director.Host/
├── Display/                         # new: the routes; the state
├── LanPage/PageRenderer.cs          # the station name from LabRadio.Shared
├── Playout/                         # PlayoutCue (new); PlayoutService, AsRunLog, MuteControl, PwPlayPlayer
├── Pairs/PairPool.cs                # + Find
└── DirectorApp.cs                   # routes, limiter, two log categories
src/LabRadio.ServiceDefaults/        # HostSettings: the token key and its check from LabRadio.Shared
src/LabRadio.Display/                # new, Apache-2.0
├── Program.cs, DisplaySettings.cs
├── DisplayDevices.cs                # finds and watches output and touch panel
├── DirectorClient.cs                # 250 ms loop, touches
├── Screen.cs                        # pure function: input to screen
└── DisplayApp.cs, ScreenView.cs, ReadingText.cs

tests/LabRadio.Tests/
├── Import/, Contracts/, Pairs/, Playout/, Programme/, Questions/, Shared/   # new and changed tests
├── Conventions/, Deploy/, Licensing/   # rules of the packages, the manifests, the unit file, the build telemetry
├── Display/                         # new: routes, screen, client, devices, layout
├── Fakes/, Support/                 # FakeAudioPlayer, FakeModelServer (+ /v1/models), ImportRig, a headless session
└── Fixtures/fonts/                  # the test font and its README

tools/fetch-assets.cs                # + tar.gz
deploy/readings-assets.json, deploy/systemd/labradio-display.service   # new
Directory.Build.targets, Directory.Packages.props, LabRadio.slnx, REUSE.toml, LICENSES/OFL-1.1.txt, .gitattributes
```

**Structure Decision**: the display is a project of its own, because it runs beside the director and must not hold
playout, feeds or the state root. It references `LabRadio.Contracts` and `LabRadio.Shared` only;
`LabRadio.ServiceDefaults` would bring MAF and the exporter, so the key of the control token moves to `LabRadio.Shared`,
where both sides read it. Readings are a folder of the import, not a project: same state root, same operator.

## Implementation order (for /speckit-tasks)

1. **Setup and foundational**: first the telemetry target; then packages, notices, the display project with its
   settings (SC-013) and its search for output and touch panel with exit code 69, tests first, the shared records, the moved token key, `tar.gz` and the second manifest, the test font.
2. **Early board check** (quickstart §2): a minimal window on that project shows Japanese text and takes a touch; the
   window is a spike and is not tracked. The read of the pool is timed. Nothing of the screen is built before (1) and (2) of it pass; a miss goes to a
   decision before the tasks that build on that step. It needs the director board for about an hour, no committed build.
3. **US1, readings (P1)**: alignment (SC-004), table (SC-005), judge (SC-006), command, log and records (SC-007), then
   the run over the pool (SC-002, SC-003). It does not depend on step 2. Before the table's tests, the look at its rows.
4. **US2, the display follows the programme (P1)**: cue (SC-009), state route with its trust rules and content (SC-008,
   SC-010), client loop and screen function, then the drawing (SC-018), the log line of a drawn entry.
5. **US3, touch (P2)**: the check of the default sink first (FR-026), the two routes, the button and its message
   (SC-011).
6. **US4, the radio does not notice (P2)**: isolation (SC-012), limits and clauses (SC-017), loss of a device, the unit
   file.
7. **Polish**: the documents below. SC-015, SC-016.
8. **Board phase**, needs a committed build: quickstart §4 and §5. SC-014, exit record.

The tests of trust and settings come with the code that they pin, so SC-008 is complete with US3.

## Tests with no counted case of their own

They go beside the present cases; the sums do not change.

| Test | Beside |
|---|---|
| no font with Japanese: start-up ends with 78 and one line; the 12 of SC-013 stay settings only | SC-013 |
| the lost connection wins over the 5 s message and over the button; with `Muted` true too | SC-011, SC-017 (1) |
| a state that left before the reply of a touch does not change the button | SC-011 |
| both ends of each range are valid; a well-formed output or link that is not found gives 69 | SC-013, SC-017 (8), (9) |
| the screen or the panel goes away while the program runs; a frame that is not drawn within 5 s, on the fake clock; an error of the library | SC-017 (8), (9) |
| the display project and each radio host have no analyser in their resolved packages; the target `AvaloniaStats` is empty | SC-017 (7) |
| the text of the closed table: 何か月 and 何か国 are no 何 read alone; one case outside each condition of a row (3分の1, 二人 before a noun, 何時 before です, 13月, 3階) | SC-005 |
| a sentence with a space; a sentence that the table alone reads makes no request | SC-004, SC-006 |
| a kanji outside the basic plane (𠮟) is one character: aligned when it has a reading, else `no_reading` | SC-002, SC-004 |
| the log line of a touch, without the token and a text | SC-008 |
| an answer that is invalid once and valid the second time; a wrong model name 78; no server 75; a server lost in the run 75; a pool line that does not parse 78, file unchanged | SC-006 |
| a changed sentence loses its readings in the normal import | SC-007 (6) |
| the pool is read once per cue, also when it is missing and with requests at once; parts that do not join give no readings | SC-010 |
| the host reads the pool once in the background when it starts; the start does not wait for it | FR-017 |
| the next start on a day of a clock change; a development run does not count | SC-010 |
| a 2,000-character text is whole in the reply and cut at its end with "…" on the screen; a 600-character text is whole on the screen; no cut inside a part with a reading (R11) | SC-010 (14) |
| `inspect` with exit code, without a node name, without an id, that does not start, that hangs; a sink whose name begins with that of playout | SC-011 (18) |
| a text is drawn whole: every rectangle inside its control; no break inside a part with a reading; an equal state draws no frame | SC-018 |
| the unit file: restart rules, 78, 143, its own environment file, no order after the director | SC-017 |
| the format of both asset manifests; the SHA-256 of the judge prompt | SC-002 |

## Changed expectations of the M0 to M7 tests (SC-015)

| Test | Change | By |
|---|---|---|
| `Playout/PwPlayPlayerTests.SetSinkMuteAsync_EachValue_StartsWpctlOnTheDefaultSinkAsync` (2 cases) | the command names the checked id, not the alias; the `inspect` before it is expected too | FR-026 |
| `Playout/MuteToolTests`: `Mute_DuringAnEntry_MutesTheSinkAndLeavesThePlayerRunningAsync`, `Unmute_DuringAnEntry_UnmutesTheSinkAndTheEntryEndsNormallyAsync`, `Mute_FileWriteFails_RepliesStateNotSavedWithTheStateAsync` | the same argument | FR-026 |
| `Programme/ResumeTests.PrepareScheduledAsync_RefusedWithMuteOn_EndsMuteAsync` (3 cases) | the same argument | FR-026 |
| `Director/DirectorStartTests.AddDirector_ProductionRegistration_StartsCleanUpBeforeEveryStateWriterAsync` | the list of hosted services has the read of the pool at the start, after `PlayoutService`; it writes nothing, and the order that the test guards stays | FR-017 |

Set-up only, same expectation:

| Test | Change | By |
|---|---|---|
| `Questions/QuestionLimitTests.PostAsk_NineRequestsAtOnce_RefusesExactlyOneAsync` | waits for a framework line, so it sets that category back to Information | FR-024 |
| `Fakes/FakeAudioPlayer` | answers `inspect` with the configured sink, apart from the counted sink commands | FR-026 |
| `Support/PlayoutRig` | gives `PwPlayPlayer` the logger of the rig, not a null logger | FR-026 |
| `Deploy/AssetManifestFormatTests` | runs over both manifests; the least number of hashes is per file | FR-001 |
| `Support/HostTestConfig` | the telemetry of a test host goes to a local listener, not to a closed port, which Windows takes 2 s to refuse | speed of the tests |
| `Support/ProgrammeRig` | its end waits for a preparation that the test cut off, before the state root is deleted | speed of the tests |

A run of the present tests on a copy with these changes showed no other failure; three slow classes were stopped before
their end, so the full gate of the phase decides.

## Exit checks of M8

| Check | Where | How | Pass |
|---|---|---|---|
| Delivery gate | workstation | quickstart §1 | build, every test, `reuse lint`; SC-004 to SC-013, SC-015, SC-017, SC-018 |
| Picture and touch, unplug and replug, sink by id | **director board** | quickstart §2 | its eight steps |
| Readings of the pool | workstation, live model | quickstart §3 | SC-002, SC-003; before the run, the look at the table rows of SC-005 |
| Update of the director, display unit | **director board** | quickstart §4 | both units active |
| One full programme, replug, reboot | **director board** | quickstart §5 | SC-014 |
| Documents, exit record, process table | workstation | quickstart §6 | SC-016 |

SC-001 passed at entry.

## Documents to change

| Document | Change |
|---|---|
| `docs/ideas/lab-radio.md` | §3.5 "Mute": the check of the default sink; §4.2 "Readings": table in code, judge; §5.2: row for the display program, the display routes at the director; §5.4: `readings` in `PairRecord`, `CueEvent` as built; §6: own unit; §7.1: the packages; §9.2: the readings gate passed; §11.3: "readings added"; §12: "display write path" decided; version and changelog |
| `docs/research/lab-radio-research.md` | §5.6: the notices of the dictionary have a part of the UniDic Consortium |
| `deploy/README.md` | new section 14: publish of the display program (`dotnet publish src/LabRadio.Display -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/display`), copy and execute bit; readings run, copy of the notice with the pool, display unit, access of its account to card, GPU and input devices, how to find the output's driver name, the device link and the scale. Section 10: a default sink that is not that of playout now gives `sink_control_failed`; read it after a replug and a reboot |
| `deploy/labradio.env.example` | a block for the six keys of the display, which go into their own file on the board, and one for the four of the command |
| `THIRD-PARTY-NOTICES.md` | rows of "New packages", dictionary and font; the two rows that call the analyser a candidate go |
| `README.md` | status |
| `docs/process-improvements.md` | the M8 column, with the exit record |

## Risks

- **No picture on the director board.** Everything of the display part rests on the early check. The readings and the
  routes stay useful without it.
- **The return after a replug depends on the graphics driver**, not on this program. The 60 s of FR-021 are checked
  twice, before the build and at the exit.
- **A judge that rejects right readings** makes the display poorer, not wrong. The gate saw 0 of 40 (Internal lab measurement).
- **A row of the table with an exception that nobody knew** teaches a wrong reading, and the judge does not see it. Two
  models look at each row before the pool run (SC-005), and SC-003 samples shown readings of both sources.
- **A cue in the first moments of a process** can meet the slow first read of the pool: about 550 ms (**Inferred**), above
  the 500 ms of FR-017. The director reads the pool once when it starts, and a programme starts long after that.
- **The pool is a file copied by hand.** Display and director stay right with an old one: no readings.
- **The rollback** to the M7 build needs no change of the pool.
- **A very long text** loses its end on the screen (FR-015); the voice speaks all of it.

## Complexity Tracking

The carried rows of the M5 and M6 plans ([../006-resume-and-routing/plan.md](../006-resume-and-routing/plan.md),
[../007-writer-across-boards/plan.md](../007-writer-across-boards/plan.md)) stay. New:

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| V: a new project, `LabRadio.Display` | FR-013 asks for a program of its own; a fault of a graphics library must not end playout | Drawing in the director puts native graphics code and its faults into the process that plays the radio |
| V: a UI library with native parts (`Avalonia.LinuxFramebuffer`, `Avalonia.HarfBuzz`; `Avalonia.Headless` in the tests) | Drawing Japanese text with readings and taking a touch without a desktop | A browser needs a compositor and a way to give it the token; direct native calls to DRM, fonts and shaping are far more code |
| V: an analyser package (`DotNetG2P.MeCab`), import only | FR-001 | A reading from the language model alone was not gated; a hand-made list does not cover 2,264 words (Internal lab measurement) |
| V: a second asset manifest | The speech host embeds `deploy/assets.json`; the dictionary must not reach it | One file changes what the speech host embeds and fetches for data that it does not use |
| IV: constants instead of settings: question interval 250 ms, 5 s while the connection is lost, and message time 5 s | All are fixed by the specification (FR-013, FR-019). Scope: `LabRadio.Display` | Three more settings that must have one value |
| IV: constants instead of settings: device check each 1 s, limit of 5 s for a drawn frame | They bound the detection of a lost device inside the 60 s of FR-021; no machine needs another value. Scope: `LabRadio.Display` | Settings that nobody can choose better; FR-023 fixes the set at six |
| IV: a constant instead of a setting: 4 display requests at once | One state request, one touch, two spare. Scope: the limiter of the three routes | A value that is too low breaks the button without an error at start-up |
