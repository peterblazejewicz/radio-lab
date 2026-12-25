# Implementation Plan: M6 Writer across boards

**Branch**: `feature/m6` | **Date**: 2026-12-25 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/007-writer-across-boards/spec.md`

## Summary

A new executable, the writer host, takes over the frozen prompt, the model call, the reasoning check and the
replay corpus from the director. It serves one A2A operation, `write`, from a custom `AIAgent` in front of the
`ChatClientAgent` of M1 (research.md R1, R2), handles one call at a time and answers every failure as a typed error
(R4, R6). The director calls it as it calls `speak`: address from configuration, item budget, one retry, no redirect
(R5). One health request gives the state of the writer host and of the model server (R8). A resumed run and a retry may be
answered from the corpus, any other call asks the model server (R7). Three shared rules move so that the hosts share one
declaration: the bind list, the base-URL check and the registration of the control token (R9). The host is a system
service on the GPU board; the model server then listens on loopback (R11). Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`.

**Primary Dependencies**: the M5 set, unchanged versions; the A2A packages and `Microsoft.Extensions.AI.OpenAI`
now also or only in the writer host. No new package.

**Storage**: `replay/writer.jsonl` in the writer host's own state root; no database.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `FakeTimeProvider`; `FakeWriterServer` for the director,
`FakeModelServer` for the writer host, both hosts in one process for the joined tests.

**Target Platform**: linux-arm64: the director board and the GPU board (system unit); win-x64 or linux-x64
workstation for development and tests.

**Project Type**: ASP.NET Core hosts; one new project, `src/LabRadio.Writer.Host`.

**Performance Goals**: each writer call within the 20 s item budget (SC-001, SC-002); at least 0.5 GB of memory available
on the GPU board with the host running.

**Constraints**: the request to the model server stays byte-equal in its content (SC-003); `speak` keeps its wire form;
`dotnet test` with no board, network or live model; no real-time limit decides a test; only the speech host references
the GPL package (L.2).

**Scale/Scope**: one caller, at most 8 items per preparation; M6 budget 2 sessions (range 2–3, lab-radio §8). No
contingency cut; if time runs out the writer host stays on the director board: quickstart §7 is
skipped and the model server keeps its LAN address.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-25 after Phase 1 design: every row passes; one new Complexity Tracking row (V: the new project); the
carried rows of M5 stay.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M6 teaches an LLM agent behind A2A across boards on the pinned packages (R1, R2, R6); the result heard is a programme with news written on the other board (SC-009) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | control token on every route, card and health included; the host binds loopback and the configured addresses; no address from a card, a reply or a redirect (R5); the writer host references no speech assembly; the agent is written from the contract, not from GPL code (R2) |
| II. Code first, fail closed | pass | pass with one carried exception | the gate stays on the director and reads the title it sent; every reply or fault has one result (data-model.md); the news step emits one result; nothing falls back to a live call in `replay` mode |
| III. Test-first | pass | pass | contract tests of `write`, health and settings first; failures 8, resume 6, status 5, settings 32, boundary 8, request form 2; board checks named |
| IV. Determinism, clocks, runtime safety | pass | pass with carried exceptions | limits on `TimeProvider`; every machine value from the environment; seed, temperature and prompt unchanged and pinned by test |
| V. Simplicity, milestone discipline | pass | pass with one new and the carried exceptions | one project, no package; moved classes keep their form; nothing of M7 or M8 |
| VI. Content compliance, licence hygiene | pass | pass | only the public title crosses the boards; the corpus stays in the untracked state root; the notices follow the moved package |

## Project Structure

### Documentation (this feature)

```text
specs/007-writer-across-boards/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: write.md, configuration.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Contracts/
├── EnvelopeHeader.cs                # new, internal: what write and speak share
├── SpeechEnvelopeCodec.cs           # calls it; public surface unchanged
└── WriteEnvelope.cs, WriteEnvelopeCodec.cs, WritePayload.cs, WriteResult.cs, WriteError.cs,
    WriteErrorCode.cs, WriterHealthReply.cs            # new
src/LabRadio.Shared/Configuration/SettingParser.cs     # + the base-URL check
src/LabRadio.ServiceDefaults/
├── Authentication/                  # the scheme without data protection
├── Configuration/                   # + bind list and its Kestrel step, + the public base URL key
└── Telemetry/                       # + the agent extension that never captures text
src/LabRadio.Writer.Host/            # new
├── Program.cs, WriterApp.cs
├── Agent/                           # WriterAgent, WriterService, WriterCard
├── Configuration/                   # ModelSettings, WriterHostSettings
├── Model/                           # moved: WriterPrompt, ReasoningCheck, writer-v2-title.txt;
│                                    # new: ModelFaultChatClient, ModelServerProbe
└── Replay/                          # moved: ReplayCorpus, RecordingChatClient, ReplayChatClient
src/LabRadio.Director.Host/
├── AgentCalls.cs                    # what the speech and the writer client share
├── Writer/                          # WriterClient, WriterReadiness (new); the rest moves out
├── Configuration/WriterClientSettings.cs, DirectorSettings.cs
├── Workflow/NewsExecutor.cs
├── Station/StationStatus.cs, Mcp/StatusReply.cs, Mcp/StationTools.cs
└── DirectorApp.cs, Startup/StartupChecks.cs, Storage/StateRootPaths.cs
src/LabRadio.Speech.Host/            # shared key, base-URL check, agent telemetry
.gitattributes                       # the prompt's new path

tests/LabRadio.Tests/
├── Contracts/                       # WriteEnvelopeCodecTests
├── WriterHost/                      # moved tests of the writer; agent, service, routes, settings, trace (new)
├── Writer/                          # WriterClientTests, WriterReadinessTests (new)
├── Fakes/FakeWriterServer.cs        # new
└── Support/                         # WriterTestHost (new); DirectorTestHost, ProgrammeRig, TestSettings, ReplaySeed
tests/LabRadio.Speech.Host.Tests/    # the refused public base URLs of the speech host

deploy/
├── systemd/labradio-writer.service  # new
├── labradio.env.example             # the writer host's part
└── README.md                        # M6: unit, settings, order of the update, rollback
```

**Structure Decision**: the writer host has folders by responsibility, as the speech host. The director keeps `Writer/` for
its side of the call. All tests stay in the Apache-2.0 test project, but the
settings cases of the speech host, which stay in its own (L.2).

## Implementation order (for /speckit-tasks)

1. **Foundational**: `write` contract and header helper (R3); shared bind list, base-URL check, key, token registration
   and agent telemetry (R9, R6). The hosts of M5 use the moved parts at once; nothing is written twice.
2. **US1, the news is written on the GPU board (P1)**: three parts that meet at the contract: (a) the writer host with
   agent, service, moved writer, routes, card, health and settings; (b) the director's client, readiness and settings with
   `FakeWriterServer`; (a) and (b) run in parallel, and (c) starts when both pass the contract tests. (c) the switch:
   the in-director writer goes, the rigs move, the joined tests and the trace run.
   `allow_recorded` is sent from here on, so that
   the resume tests of M5 pass at this commit; no test is skipped between phases. SC-003, SC-006, SC-007, SC-013 (1) to (6).
3. **US2, a writer that is down costs only the fresh news (P2)**: the eight failure cases through the news step and the
   workflow; `health.writer` and schema version 3. SC-004, SC-010.
4. **US3, an interrupted preparation asks for nothing twice (P3)**: kill and resume across both hosts, restart of the writer
   host, lost reply, a corpus that cannot be written, `replay` mode. SC-005.
5. **Polish**: unit file, environment sample, `deploy/README.md`, notices, README status. SC-012 part 1, SC-013 (8).
6. **Board phase**: needs a committed build: quickstart §3 to §7, the exit record.

## Changed expectations of the M0 to M5 tests (SC-011)

| Test | Change | By |
|---|---|---|
| tests of the classes that move | namespace and set-up; same assertions | FR-001 |
| `Writer/WriterAgentTests`, `ModelServerHealthTests`, `Director/WriterSettingsTests` | split between the two hosts; a poll asks the writer host; the moved keys are refused | FR-001, FR-011, FR-017 |
| `Fakes/McpTestClient`, `Programme/ResumeTests` (the secrets that no reply and no record may hold) | without the model server's key, which the director does not have | FR-001, FR-017 |
| `Workflow/NewsExecutorTests` (the corpus that cannot be written) | the text is used; the bulletin does not end | FR-013 |
| `Workflow/ReplayPreparationTests`, `Support/ReplaySeed`, `EndToEnd/ReplaySeedTests`, `Writer/ReplayChatClientTests` (two `replay` runs) | the corpus is on the writer host | FR-012, FR-014 |
| `Startup/StartupChecksTests` (the prompt) | on the writer host | FR-003 |
| `Mcp/StatusHealthTests`, `StatusContractTests`, `McpTrustTests`, `HistoryErrorTests`, `ToolReplyLeakTests`; `Playout/MuteToolTests` | schema version 3; `health.writer` | FR-016 |
| `Telemetry/ProgrammeTraceTests`, `EndToEnd/FirstBulletinEndToEndTests` | the writer's spans come from the writer host | FR-019 |
| `Workflow/NewsExecutorTests` (titles through the frozen prompt) | the title in the call on the director; the prompt in the request on the writer host | FR-003, FR-007 |
| `Director/DirectorSettingsTests` (a query and a fragment dropped) and the public base URL of the speech host | refused | FR-018 |

## Exit checks of M6

| Check | How | Pass |
|---|---|---|
| Delivery gate | quickstart §1 | build, every test, `reuse lint`; SC-003 to SC-007, SC-010, SC-011, SC-013 (1) to (6) and (8) |
| GPU memory, finished host | quickstart §3 | SC-001, second run |
| Same writer | quickstart §4 | SC-002: 20 of 20 in time, 20 of 20 keys, 20 of 20 gate verdicts |
| A dropped call frees the model server | quickstart §4 | the call after an abandoned one takes no longer than the slowest of the 20 |
| Fresh news from the GPU board; one trace | quickstart §5 | SC-009 part 1, SC-008 |
| Writer host stopped | quickstart §6 | SC-009 part 2; `status` shows `unreachable` |
| Model server on loopback | quickstart §7 | SC-013 (7) |
| Exit record, process table | quickstart §8 | SC-012 |

## Risks

- **Rollback**: with the model server on loopback an M5 director cannot reach it, so its address goes back first
  (quickstart §9, deploy guide). After a rollback the M5 director uses its old corpus.
- **Memory of the finished host**: measured with a disposable host so far; the second run decides.
- **A caller that vanishes with no packet** (cable, power): the call lives until the host's limit; the next call waits for
  the lock until then.
- **The model server keeps working after a dropped connection**: not verified; the board check above. If so, the next call is
  late by at most one output limit.
- **Values on two boards**: no host can check that its limits fit the other's; the deploy guide states the relations.
- **The control token is on a second board**: one token for all hosts, as lab-radio §3.5 has it; a token per hop is not in M6.
- **A power loss on the GPU board** can cut the last corpus line; it is skipped and counted, and that request asks the model
  again.

## Complexity Tracking

The carried rows of the M5 plan ([../006-resume-and-routing/plan.md](../006-resume-and-routing/plan.md)) stay. New:

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| V: a new project, `LabRadio.Writer.Host` | The milestone is a writer that runs on another board | A mode of the director's executable would carry playout, feeds and the page to the GPU board |
