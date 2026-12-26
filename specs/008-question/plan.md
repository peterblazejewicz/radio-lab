# Implementation Plan: M7 Question

**Branch**: `feature/m7` | **Date**: 2026-12-26 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/008-question/spec.md`

## Summary

The director gets one more workflow: a request port and an end executor, one session per question, with no checkpoint (research.md
R1). The host owns everything around it: a control route starts the stub question (R7), one class holds the open and the closed
questions behind one lock and is the only path to a session (R3), a hosted service on the injected clock ends expired questions
and all sessions at the host stop (R4, R5), and two MCP tools list and answer (R6). Nothing in the preparation, the gate or playout
changes. A carried bug, redirects of the speech calls, is fixed first as work of its own (R9). Research: [research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`.

**Primary Dependencies**: the M6 set, unchanged versions. No new package.

**Storage**: none; questions live in memory.

**Testing**: xUnit v3 on Microsoft.Testing.Platform; `TrackingTimeProvider`; `DirectorTestHost` with `McpTestClient`; test
workflows through the registered factory (R8).

**Target Platform**: linux-arm64, the director board; win-x64 or linux-x64 workstation for development and tests.

**Project Type**: ASP.NET Core host; no new project.

**Performance Goals**: an expired question ends within one sweep interval (SC-001).

**Constraints**: elapsed time on the monotonic clock; no answer text in a log, trace, file, reply or exception; no effect on a
preparation or a programme; `dotnet test` with no board, network or live model; no real-time limit decides a test.

**Scale/Scope**: 8 places, 64 closed questions, one stub question; M7 budget 1 session (range 1–2, lab-radio §8). M7 is the second
contingency cut of lab-radio §8; a cut is decided separately.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Re-checked 2026-12-26 after Phase 1 design: every row passes; no new Complexity Tracking row; the carried rows of M5 and M6 stay.

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M7 teaches a request port whose expiry the host manages (R1 to R4); the result seen is a question that is answered or expires (SC-009) |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | control token on the route and both tools, loopback for the route; no state of the programme is read or changed; nothing references the speech host |
| II. Code first, fail closed | pass | pass with the carried exceptions | no LLM in the path; each question that is closed gives one line, and the stop gives one line for the sessions that it ends (data-model.md); the sweep ends the wait for an answer (lab-radio §5.3); the start of a session and the way from the response to the output have no limit of their own, because the workflow does no I/O (R2), and the host stop ends them too |
| III. Test-first | pass | pass | contract tests of route, tools and settings first; K2 9, boundary 4, race 220, errors 13, trust 6 and 1, isolation 7, settings 6, observation 6; board check named |
| IV. Determinism, clocks, runtime safety | pass | pass with the carried exceptions | lifetime by `GetTimestamp` and `GetElapsedTime`, sweep by `PeriodicTimer` on `TimeProvider`; two required settings with no code default |
| V. Simplicity, milestone discipline | pass | pass with the carried exceptions | no project, package or interface; one stub question; no store, no spoken question, no page button |
| VI. Content compliance, licence hygiene | pass | pass | the text is the project's own and does not air |

## Project Structure

### Documentation (this feature)

```text
specs/008-question/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: questions.md, configuration.md
├── checklists/          # spec quality, human-input contract
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/LabRadio.Director.Host/
├── Questions/                       # new
│   ├── Question.cs, Answer.cs       # the records; Question holds the stub
│   ├── QuestionWorkflow.cs          # port, end executor, name, telemetry
│   ├── QuestionEndExecutor.cs       # takes the wrapped response, tags its span, gives the answer
│   ├── PendingQuestions.cs          # sessions, closed list, the lock, the one send, ask, answer, list, sweep, stop
│   ├── QuestionSweeper.cs           # hosted service: periodic sweep, then the stop
│   └── QuestionTrigger.cs           # POST /control/ask
├── Mcp/QuestionTools.cs             # new: pending_questions, answer
├── Mcp/ToolErrors.cs                # + five codes
├── Configuration/QuestionSettings.cs   # new
└── DirectorApp.cs                   # settings, services, route, tools; the redirect fix

tests/LabRadio.Tests/
├── Questions/                       # new: workflow, expiry, race, errors, limit, isolation, stop, route
├── Mcp/                             # QuestionToolsTests (new), McpToolListTests, McpTrustTests
├── Startup/SettingsStartupTests.cs  # + the six settings cases
├── Telemetry/QuestionTraceTests.cs  # new
├── Director/, Programme/            # the redirect tests of the bug fix; DirectorStartTests, QuestionSettingsTests (new)
├── Fakes/FakeSpeechServer.cs        # + a redirect answer (bug fix)
└── Support/                         # QuestionRig, test workflows (new); DirectorTestHost, DirectorTestServices

deploy/labradio.env.example, deploy/README.md, README.md, docs/ideas/lab-radio.md
```

**Structure Decision**: one folder by responsibility, as the director has for its other parts. The two records stay in the director: no
other host reads them. The tools get a class of their own, because `StationTools` takes the services of the station.

## Implementation order (for /speckit-tasks)

1. **Bug fix `speech-calls-follow-redirects`**, before and apart from the feature: assessment corrected, tests red, fix, bug test
   report, review, one commit. It is bug work, so no requirement of the specification names it.
2. **Foundational**: records, settings (SC-007), workflow with its end executor, test rig and test workflows.
3. **US1, a question is answered or expires (P1)**: `PendingQuestions` with ask, answer, list and sweep, the hosted service with
   the end of all sessions at the stop, route, tools, lines and tags. SC-001, SC-002, SC-003, SC-008. A test of the trust rules
   (SC-005) and of an error (SC-004) comes with the code that it pins, so the part of both for the route and the tools is here.
4. **US2, a wrong answer or caller changes nothing (P2)**: the other errors, the limit, the failed sessions, the search for sent
   texts. SC-004 and SC-005 complete.
5. **US3, the programme does not notice (P3)**: isolation, a sweep that fails, the replies and lines of the host stop. SC-006.
6. **Polish**: environment sample, deploy guide, README, lab-radio (§3.5, and §5.3: start and time of asking in the record, how a
   question ended with `failed` among it, 8 places). SC-010, SC-011 part 1.
7. **Board phase**: needs a committed build: quickstart §3 to §5. SC-009, SC-011 part 2.

The host ends its sessions at the stop from US1 on; the replies and lines of the stop are in US3.

## Tests with no counted case of their own

They go into the present cases; the sums do not change.

| Test | Beside |
|---|---|
| a new request after the stop has begun: 503, no session; an id that the stop ended: `unknown_question`; the line at the stop of a closed question whose session has not ended; a request that appears after the stop has begun: 503, counted once; a session that ends during the stop; a stop that fails | SC-006 (4) |
| the stop line with the number 0 | SC-006 (4) |
| a place is free after an answered, an expired and a failed question; an expired question before its sweep holds its place; nine requests at once give one refusal | SC-004 (12) |
| `question_failed` at the send, and later, with the error line and the release of the session at once; `answered` or `expired` that becomes `failed`; an open question whose session fails; a failure whose id has left the closed list | SC-004 (6) |
| a cancelled `answer` leaves the question open or closed, never half | SC-003 |
| the 65th closed question pushes out the first | SC-004 (2) |
| a session that ends with no request | SC-004 (13) |
| an empty and a very long argument | SC-004 (4), (9) |
| the ends of both ranges are valid | SC-007 |
| a send that throws in a sweep: one line, and the others end | SC-006 (3) |
| the seconds left with a part of a second are rounded up; an empty list | SC-008 (4) |
| the session is released after each end: its span has ended; the end executor's span is in the asking trace, not in the answering one | SC-008 (2) |
| the workflow alone: the stub, one request, the answer as the output, the id on the span of the end executor, no span with the choice, no agent, no checkpoint; each test workflow once | SC-008 (2) |

## Changed expectations of the M0 to M6 tests (SC-010)

| Test | Change | By |
|---|---|---|
| `Mcp/McpToolListTests` | six tools instead of four; two more rows of marks | FR-017 |
| `Director/DirectorStartTests` | the list of the director's hosted services holds the sweeper too | FR-007 |
| `Support/DirectorTestHost` | two more settings in the valid configuration | FR-015 |
| `Support/DirectorTestServices` | leaves the sweeper out unless a test opts in (R4) | FR-007 |

## Exit checks of M7

| Check | How | Pass |
|---|---|---|
| Delivery gate | quickstart §1 | build, every test, `reuse lint`; SC-001 to SC-008, SC-010 |
| A question on the workstation | quickstart §2 | answered and expired, one trace each |
| A question on the director board | quickstart §4 | SC-009: 3 of 3 |
| Documents, exit record, process table | quickstart §5 | SC-011 |

## Risks

- **A question answered just before a failure of its session**: the client has `accepted`, the log says `failed`, and a later call gets
  `question_failed`. The reply promises the hand-over only (contracts/questions.md).
- **A MAF upgrade** can change what a send does to a session that has ended. The tests of SC-003 and SC-004 (6) show it.
- **Settings before the build**: an M7 build with no `LabRadio:Question:*` ends start-up with exit 78, so the environment file goes
  first (quickstart §3). An M6 build ignores both keys.

## Complexity Tracking

The carried rows of the M5 and M6 plans ([../006-resume-and-routing/plan.md](../006-resume-and-routing/plan.md),
[../007-writer-across-boards/plan.md](../007-writer-across-boards/plan.md)) stay. No new row.
