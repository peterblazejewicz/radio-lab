# Radio-lab Constitution

This constitution holds the architecture, engineering and test invariants. It does not
restate AGENTS.md; it cites its rules by ID. Values (package versions, budgets, encodings,
feeds) live in the decision document [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md)
("lab-radio") and are cited by section.

## Purpose

The radio is a vehicle. The outcome is hands-on skill with Microsoft Agent Framework (MAF)
.NET: agents, workflows, A2A and MCP, on real lab boards (lab-radio §1, §3.1 "North star").
The product serves one listener persona, a JLPT N5–N4 learner, listening first.

The project recreates the personas of a 1940s BBC newsroom as agents, along one chain:
groundings > personas > agents (principle VII).

The project is not a radio operator and offers no service. One individual runs this software at
home to re-create how radio operators worked in the past, with MAF and agentic AI driving a
personal, local broadcast. The words "station", "broadcast", "programme" and "on air" name that
re-creation. Use is private and non-commercial: programmes and fetched content MUST NOT leave the
home network. An agent outside the radio can pass on what it reads, so a surface for such agents
carries no fetched text: no headline, no title, no sentence pair. The MCP tool `history`, which
returns feed links, is an exception until it leaves MCP in M11 (non-stop radio). The repository
and the site publish source and documentation, never a programme; they hold third-party data only
as AGENTS.md L.6 allows. A design that serves a public audience is out of scope.

Decision rule: when two designs meet the specification, choose the one that exercises the
current milestone's MAF concept. A feature that teaches no MAF, recreates no persona and serves
no listener need is cut (lab-radio §10).

## Core Principles

### I. Boundary-First Architecture, GPL Isolation and Endpoint Trust (NON-NEGOTIABLE)

- Selection, wording, validation, continuity, voicing and playout are separate components.
  They exchange typed records from the shared contracts project (lab-radio §5.4). A component
  MUST NOT read or change the state of another component except through its contract.
- The licence boundary is AGENTS.md L.1–L.3. No project except the speech host references the
  GPL G2P package or the speech host. Other hosts call speech only over A2A, with the envelope
  of lab-radio §5.2 and the encoding of lab-radio §3.5 ("Envelope encoding"). Apache-2.0 tests
  use a fake A2A speech server.
- Playout, an `IHostedService` in the director host, is the only component that opens the
  audio sink (`pw-play`). From M11 (non-stop radio) the audio output agent, which is not part of
  the radio, is the only component that sets mute and level of that sink at run time; it opens no
  audio stream, and the radio plays on without it. Playout owns the single in-process as-run log
  service, which is the only writer of the as-run log; other in-process callers record a
  programme-level skip only through that service. Playout is idempotent by (`programme_id`,
  `entry_index`) (lab-radio §3.5, "Playout", "As-run log").
- No host reads the state root of another host by path. Audio moves by `id` (lab-radio §5.2).
- Every endpoint is a trust boundary from M0 (lab-radio §3.5, "LAN trust rule", "LAN page
  sign-in"). Every endpoint requires a credential; only the sign-in page and its POST are open.
  Each endpoint accepts only the credentials that lab-radio §3.5 names for it, and no two
  credentials have the same value. The control bearer token opens the A2A, MCP and control HTTP
  endpoints of the radio, agent cards and display routes included. The sign-in cookie opens the
  pages for the browser, with their data and audio. A read-only token opens only the read-only
  surfaces for agents outside the radio, never a route that changes state. The audio output agent
  has a token of its own. No token appears in a URL, and no URL is signed (lab-radio §10). Each
  host binds only the addresses that its environment gives; unset means loopback. The speech host
  binds loopback only in v1, and display routes refuse a non-loopback remote address.

Rationale: each slice is testable alone; the GPL process boundary keeps the rest of the
repository Apache-2.0; no endpoint depends on the LAN for its security.

### II. Code First, LLM Only for Judgment, Fail Closed

- Deterministic code owns orchestration (a MAF `Workflow` of typed executors), fetching,
  filtering, selection, clocks, continuity, playout and validation. Only the LLM agents that
  lab-radio §3.5 names call a model at run time (today the writer and the translators, behind
  A2A). Code checks first; a model may reject a text that passed, and never approves or corrects
  one.
- Every text that a model writes for air passes a gate, which is code, before air:
  `RestatementGate` for a story, `TranslationGate` for a translation. A failing item is
  dropped. It is never rewritten, and a gate drop is never retried (lab-radio §3.4).
  The speech agent's expansion of written forms before G2P (lab-radio §3.3 "Pronunciation")
  changes reading order and spelling, never a value, and is not a rewrite.
- The v1 cuts of lab-radio §10 hold, among them: no handoff, swarm framework or LLM planner;
  no `Workflow.AsAIAgent` for typed workflows; no `AsAIFunction` for audio; no A2A tasks.
- Every workflow branch emits exactly one result. It catches its own exceptions, including an
  `OperationCanceledException` that does not come from the run's token, and stops on its own
  budget, so no join of branches waits forever (lab-radio §3.5, "Workflow shape"; gate K4).
- Every agent HTTP call has an explicit configured timeout, applied on `TimeProvider` and shorter
  than its branch budget; the transport's own timeout is infinite.
  The 100 s default is never used. Retries and idempotency keys follow lab-radio §3.5
  ("Service lifecycle") and §5.2.

Rationale: the LLM work is small and unreliable; code keeps the programme correct when it fails.

### III. Test-First (NON-NEGOTIABLE)

- Red, green, refactor. A failing test exists before the production code for: contracts (A2A
  envelopes; MCP tools from M4; persona cards and status events from M10), `RestatementGate` and
  its normalisation (NFKC, macron fold), `TimeProvider` rules (clocks, budgets, hard out), and
  every failure and fallback path.
- Every acceptance criterion and gate is a counted measure with a pass threshold
  (AGENTS.md 1.3), for example "pass: 6 of 6 runs reach `RunningOrderExecutor`".
- `dotnet test` needs no board, no audio device and no live model: fakes, a fake
  `TimeProvider` and recorded replays (lab-radio §7.2). A check that needs a board is a named
  board check in its milestone, not part of `dotnet test`.
- Fixtures are hand-written or redacted; no real feed item is committed (AGENTS.md L.6, 6.4,
  10.1–10.3).

Rationale: the radio runs unattended on boards; local tests are the only cheap evidence.

### IV. Determinism, Clocks and Runtime Safety

- All time comes from `TimeProvider`: clocks, budgets, retries, expiry sweeps and the hard out.
  Production code MUST NOT read `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now` or
  `DateTimeOffset.UtcNow`, and every delay or timeout takes the injected `TimeProvider`.
- An elapsed time (a wait, a timeout, an idle gap, an age within one process) is measured on
  the monotonic clock: `TimeProvider.GetTimestamp` and `GetElapsedTime`. A wall-clock deadline
  (`GetUtcNow()` plus a duration) or a wall-clock difference (`GetUtcNow()` minus a stored
  `GetUtcNow()`) is allowed only for an instant on the air schedule, or one kept in a state file
  or record across restarts. A time sync steps the wall clock, and a step must neither end nor
  lengthen a wait. Scope: production code. Exclusions: tests and test support code (they run on
  a fake `TimeProvider`); schedule and persisted instants, listed per file with a finding count
  in the scan's allow-list. Example: `long started = time.GetTimestamp(); … if
  (time.GetElapsedTime(started) >= clock.SyncWait)`. Counter-example: `DateTimeOffset deadline =
  time.GetUtcNow() + clock.SyncWait;`. Enforcement: a source-scan test fails on a wall-clock
  instant followed by `+`, by `Add…(`, or by `-` and a plain name, outside the allow-list
  counts.
- Playout never starts a unit that cannot end by `hard_out_at`. Silence is an acceptable
  outcome and is logged as skipped with a reason (lab-radio §3.3, §5.4; gate K5).
- Every machine value, endpoint, credential, state root, gain and timeout comes from the
  environment or untracked configuration (AGENTS.md 3.8, 7.2, 9.1, 9.4). A missing required
  value or any invalid value stops start-up. No lab or machine value has a literal default.
  Only a setting that lab-radio marks optional may be unset: the bind address (unset means
  loopback, §3.5 "LAN trust rule") and the User-Agent info URL (unset means omitted, §3.2
  "Fetch etiquette").
- Hosts run with ICU. `InvariantGlobalization` is never set, because the gate's NFKC and macron
  folds fail silently without ICU; a test covers the fold (lab-radio §3.6, "Deploy").

Rationale: a fake clock makes every timing rule testable; fail-closed configuration keeps lab
values out of the repository.

### V. Simplicity and Milestone Discipline

- Each change is the simplest design that meets the current milestone's specification. No
  abstraction, package or extension point for a later milestone. `cupid:guard` and
  `cupid:review` are mandatory hooks (AGENTS.md A.5).
- Each milestone teaches one main MAF concept and ends with a result that can be heard or seen
  (lab-radio §8). A record is added in the milestone that first uses it (lab-radio §3.5,
  "Handoff records").
- Code and contracts use modern broadcast terms (`RunningOrder`, `AsRunEntry`, continuity,
  playout, ident). Period role names never appear in code: no identifier, contract field, log
  line or comment (AGENTS.md W.3; lab-radio §10). They appear on the persona cards, on the pages
  that show a card, in documents and in illustrations.

Rationale: Purpose, inside a fixed session budget.

### VI. Content Compliance, Fetch Etiquette and Licence Hygiene (NON-NEGOTIABLE)

- Access follows lab-radio §11.1: RSS feeds, feed-linked resources, official APIs and official
  downloads only. HTML is never scraped.
- The fetch etiquette of lab-radio §3.2 is enforced in code by one provider per source, with
  per-host fetch state kept in the state root. Each etiquette rule (interval floor, conditional
  GET, `Retry-After` and backoff, stop on 403 or 451, daily cap, robots.txt) has a test.
- Language on air follows lab-radio §11.2: only human-made Japanese airs verbatim; no
  model-written Japanese; the static ident discloses the synthetic voice.
- A new source airs only after its terms check (lab-radio §3.2, "Content gates"). Excluded
  publishers stay excluded (lab-radio §11.3).
- Licence hygiene is AGENTS.md L.4–L.7.

Rationale: the radio exists only within the terms of its sources.

### VII. Groundings, Personas, Agents

- The grounding (`docs/grounding/`) gives the 1940s role, the persona adapts it, the agent does
  the work. The grounding does not decide scope: lab-radio §8 says which persona is built, and
  when.
- **Adaptation.** A persona keeps the mechanics of the 1940s role; its context may change, for
  example another desk, another direction of translation, or a day in place of a week. The
  grounding marks each rule as period, with its source, or as project.
- **Agent.** Every persona has one agent, also when its work is purely mechanical; an agent may
  run as several instances. An agent is one persona with a name, one responsibility, stated
  limits, at least one skill, and a card. An LLM agent calls a model. A tool agent calls none,
  and another process calls it. A mechanical agent is code inside its host; it needs no
  `AIAgent`, no endpoint and no process of its own. An agent can change its kind; its card stays.
- **Persona first.** New work of the newsroom names its persona before it is specified. When
  none fits, the grounding is extended first.
- **Card.** One card file for each persona is the only source for the status page, the A2A cards
  and the site. Each skill names code that runs. Each limit is marked period or project, and a
  limit that no code enforces says so.
- **Outside agents.** An agent outside the radio does no work of the radio. It can read the
  surfaces made for it and control the audio output.
- Scope: product code under `src/`, and the card files. Exclusions: tools that run offline,
  tests, deployment, and the building with its equipment (start of a run, checkpoints, pages,
  displays, the audio output agent). Example: the component that chooses and orders the stories
  has a modern class name and the card of the Duty Editor. Counter-example: a new step of the
  news path that no card names. Enforcement: a test ties each skill on each card to code;
  "persona first" by review only.
- Transition: this principle applies from the specification of M10 (agents). M10 brings the code
  of M0–M9 into line, as an exception to "Rule introduction" (Governance). A persona whose work
  has no code yet gets its card together with that code.

Rationale: recreating the newsroom is the purpose; a role that only illustrates exercises no MAF.

## .NET and MAF Technical Standards

- **SDK and target.** `global.json` pins the SDK version and its roll-forward policy, with no
  prerelease; no project overrides it. Product projects target `net10.0` (LTS; MAF ships
  `net10.0` assets). C# only; no Python product code (lab-radio §10).
- **Test platform.** Microsoft.Testing.Platform, as `global.json` sets it.
- **Test style.** The convention of microsoft/agent-framework `dotnet/AGENTS.md`. Test classes
  are `public sealed`. Test method names follow `Subject_Condition_Expected` in PascalCase
  segments, with the `Async` suffix on a method that returns `Task` or `ValueTask`. Every test
  method has the comments `// Arrange`, `// Act` and `// Assert`, separated by blank lines, or
  `// Arrange & Act` or `// Act & Assert` when one expression covers two phases. Fakes are
  hand-written; no mocking library (principle V; the upstream rule names Moq). A source-scan
  test in the Apache-2.0 test project fails on a missing comment or a name outside the pattern.
- **Test timing.** A test never assumes how fast I/O or the CPU is: no real-time limit decides
  whether a test passes. A wait in a test ends on its condition or on a signal from the code
  under test (a completed task, a written record); its only bound is the test's cancellation
  token, which the test platform cancels at its session timeout. Time inside the code under
  test comes from a fake `TimeProvider`; a test proves that something did not happen by
  advancing fake time past the point where it would have happened, not by waiting in real time.
  A full run on a slow or busy volume made correct code fail on fixed real-time limits. Scope:
  tests and test support code in both test projects. Exclusions: a test of a timeout of the code
  under test that runs on a fake `TimeProvider`; the poll interval of a condition wait (it
  changes speed, not the verdict); the session timeout of the test platform, and the
  long-running-test report that names a test still running without failing it. Example:
  `await rig.WaitForRunningOrderAsync(TestContext.Current.CancellationToken);`
  Counter-example: `await task.WaitAsync(TimeSpan.FromSeconds(30), ct);`, or a condition wait
  that fails after 10 s on a stopwatch. The source-scan test fails in test code on a `Wait`,
  `WaitAsync`, `WaitOne`, `Join`, `ForceFlush` or `Shutdown` with a time argument, on
  `CancelAfter`, on a `CancellationTokenSource` with a time and no `TimeProvider`, on
  `Task.WhenAny` with a `Task.Delay`, on a finite `Timeout =`, and on any `Stopwatch`.
- **Literals and constants.** In production code a contract value (configuration key, error
  code, reason, wire field name, text format, validation check) is declared once, in the type
  that owns it: a value as a constant, a check as a method. Before one is written, in production
  or test support code, the repository is searched for its meaning, not only its text, and the
  existing one is used, also when a plan or a task spells the value out. A literal's second use
  promotes it to a constant. Example: `SpeechEnvelopeCodec.IsValidId(key)`. Counter-example: a
  second `^[0-9a-f]{64}$` in a route. Formats and checks are enforced by review only. Distinct
  contract values with equal text (for example a service name and an activity source name) stay
  separate constants. This bullet covers this project's own contract values, in production code
  and in tests; a name that belongs to a library (for example an upstream telemetry source name)
  is outside it. A test that pins a contract (key name, error code, limit, wire format) never
  takes its expected value from production code, so a changed constant fails it: it writes the
  value as a literal, declared once per test class as a test-local constant when it is used more
  than once. Test support code that only feeds configuration or input (test hosts, factories,
  configuration builders) uses the production constant. Expected numbers are exact: integer
  arithmetic from named whole parts (for example `44 + (7 * 4800)`), never a cast of a
  floating-point expression. The source-scan test fails on a cast of an expression with a
  decimal literal in a test (the form of an inexact expected value); a cast that computes test
  input from named values, such as a sample count for a fake, is allowed. It also fails on a
  configuration key literal in test support code, and on a configuration key literal declared
  more than once in production code.
- **Comments.** A code comment (line or XML doc comment) states behaviour, a reason or a
  constraint in its own words. It cites no planning or governance document: no identifier or
  file name of a spec, plan, research, data model, contract, quickstart or task list
  (`FR-nnn`, `SC-nnn`, `US<n>`, `R<n>`, `T<n>`, `research.md`, a section sign), and no
  reference to lab-radio, AGENTS.md or this constitution (a section, a rule number, a gate or
  check id such as `G1`–`G4` or `K<n>`). These identifiers restart in each feature and
  documents are renumbered, so a reference goes stale or names the wrong requirement; the
  trace from requirement to code is the task list and the git history. Scope: production
  code, tests and test support code, including project and embedded data files under `src/`
  and `tests/`, both licences. Exclusions: documents (Markdown under `docs/`, `specs/` and
  `deploy/`), SPDX headers, vendored files, string literals, and the names of public
  standards and upstream documents (RFC 9309, ISO 8601, an upstream package's
  documentation). Example:
  `/// Deletes leftover temp files under the state root at start-up, before any state writer starts.`
  Counter-example: `/// Temp-file sweep (FR-015, FR-041, research.md R12).` The source-scan
  test fails on such a reference in a `.cs` comment; project and data files are checked by
  review.
- **Code style.** `.editorconfig` is the single source for formatting, naming, analyser
  severities and SPDX header templates (IDE0073, with the GPL-3.0-or-later templates for the
  speech host and its tests). No project file lowers a severity set there.
  `EnforceCodeStyleInBuild` is on, so `dotnet build` enforces it.
- **Build properties.** `Directory.Build.props` sets `Nullable` enable,
  `TreatWarningsAsErrors` true, `AnalysisLevel` latest-recommended and NuGet audit on, for
  every project.
- **Packages.** Central Package Management with exact versions in `Directory.Packages.props`.
  MAF packages move in lock-step and the three A2A layers are pinned together (lab-radio §3.5,
  "Package pinning"; §7.1). A `<NoWarn>` entry lists exact IDs with a version comment, only in
  the project that needs it, never in `Directory.Build.props`.
- **API verification.** AGENTS.md A.3 and A.6.
- **Publish.** Self-contained linux-arm64 folders, not single-file. The speech host's publish
  folder holds no `espeak-ng-data` (lab-radio §3.6; an M0 check).
- **Observability.** From M0, every host exports OpenTelemetry traces and logs over OTLP to
  the standalone Aspire dashboard on the workstation (lab-radio §7.2). A host does not fail or
  block when the dashboard is unreachable. Resource attributes follow AGENTS.md 10.4; secrets
  follow AGENTS.md 7.4.

## Development Workflow and Quality Gates

- **Spec Kit.** AGENTS.md A.1, A.2 and A.5: one feature directory under `specs/` per milestone
  (001 = M0).
- **Fact-check of a draft.** The project skill `spec-fact-check` runs once after
  `/speckit-specify`, `/speckit-clarify` and `/speckit-plan` (mandatory hooks in
  `.specify/extensions.yml`), in a fresh-context subagent (the `fact-checker` agent). It corrects only the files that the
  step wrote, only where a higher document of the authority order is unambiguous, and lists
  every correction. A conflict between spec and plan, or with a higher document, is reported
  for a decision and never corrected. Every hardware or runtime fact that is not yet verified
  is marked as an assumption, with the task that verifies it. One pass per run of a Spec Kit
  step: no second check after the corrections.
- **Constitution Check.** Each `plan.md` lists principles I–VII with a pass, or a Complexity
  Tracking row (Governance).
- **Debug order.** Local with fakes and replays; then a local process against remote agents;
  the board last (lab-radio §7.2).
- **Done gate for a task.** The build and test steps of the gate pass (AGENTS.md A.4): a build
  with zero warnings and `dotnet test`.
- **Commit gate.** `reuse lint` passes (part of `scripts/verify.sh`, the delivery gate of a
  phase); `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7);
  the leak check passes (AGENTS.md 8.3, rule 11).
- **Review gate for a phase.** Before a phase is staged, the `phase-reviewer` agent (fresh
  context, read-only) reviews the phase diff once with `agent-skills:code-review-and-quality`,
  against the phase's tasks,
  the spec and contract sections those tasks cite, and this constitution. For each changed
  argument, constant and branch it asks whether a test fails when it changes. One pass: no
  second review after the fixes; the done gate runs again instead. Each finding ends fixed in
  the phase, recorded as a task in `tasks.md`, or rejected with a one-line reason in the
  implement report. Only a correctness, contract or constitution finding blocks the commit. A
  finding that needs a rule change is recorded, not fixed in the phase (Governance, "Rule
  introduction"). The reviewer may ask the `advisor` agent only about an important decision in
  the phase (a pivot from the plan, an architecture change, a contract change); the advisor
  gives an opinion and does no review work.
- **Delivery cadence.** `/speckit-implement` commits each phase that stands alone (Setup with
  Foundational, then each user story, then Polish) after its delivery gate passes: the done
  gate, the review gate, the commit gate and the leak hook. It stages by explicit path, writes
  the message by AGENTS.md 8.7, creates no branch and never pushes (AGENTS.md A.1, rule 8). It
  makes no commit when the plan, the tasks or the implement input says so. A hook failure stops
  the run.
- **Milestone exit.** Every board check and gate that lab-radio §8 and §9.2 name for the
  milestone passes its counted criterion. A missed gate does not block the exit when a dated
  decision accepts the measured result; the gate record and the exit record state the result and
  its scope.

## Governance

- **Authority order.** AGENTS.md (security, privacy, licences, git, writing) → this
  constitution (architecture, engineering and test invariants) → lab-radio (v1 decisions) →
  `specs/*/spec.md` and `plan.md` → vendored skills (AGENTS.md A.6). On a conflict the higher
  document wins, and the lower one is corrected in the same change or the higher one is
  amended.
- **Values by reference.** A change to a cited lab-radio section that keeps the principle's
  meaning needs no amendment. A change that alters the meaning needs one.
- **Exceptions.** A deviation from principle II, IV, V or VII is recorded in the feature's
  `plan.md` Complexity Tracking table: the principle, the reason, the scope and the simpler
  alternative that was rejected. No exception waives a rule that a principle cites from
  AGENTS.md. Principles I, III and VI take no exceptions; they change only by a MAJOR
  amendment.
- **Rule introduction.** A new or amended engineering rule states, in the same change, its
  scope (production code, tests, test support code), its exclusions, one example and one
  counter-example, and its enforcement (a scan test, or review only). The same change brings
  existing code into line. Outside a blocking defect, the rule findings of a milestone are
  collected into one amendment at milestone exit.
- **Compliance review.** `spec-fact-check` checks each specify, clarify and plan draft;
  `/speckit-plan` runs the Constitution Check before research and after design;
  `/speckit-analyze` reports a conflict with this constitution as critical; the review gate
  checks each phase before its commit; `cupid:review` checks principle V after each implement.
- **Amendments.** Made with `/speckit-constitution` and recorded as "Decided" with a UTC date
  (AGENTS.md 1.1). Semantic versioning: MAJOR for a principle removed or redefined, MINOR for
  a principle or section added or materially expanded, PATCH for wording and clarifications.

**Version**: 2.0.1 | **Ratified**: 2026-12-13 | **Last Amended**: 2026-12-29
