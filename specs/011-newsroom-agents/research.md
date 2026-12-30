# Research: M10 Agents

Phase 0 of [plan.md](plan.md). Facts about the code were read in the M9 code (tag `m9`). Facts about AG-UI come from a
disposable test on the workstation with the versions of plan.md, "New packages" (**measured**: Internal lab measurement),
compared with Microsoft Learn. **Read** marks a fact from the package source or documentation that no run showed,
**inferred** a conclusion. Director paths are relative to `src/LabRadio.Director.Host/`.

## The three open points of the specification

| Point | Result (measured) |
|---|---|
| A browser page reads the stream with the sign-in cookie | Yes: `fetch` with `POST` and a stream reader, an HttpOnly and SameSite=Strict cookie, the headers of the LAN page: 0 violations. `EventSource` cannot be used: it sends `GET`, which gets 405 |
| A stream stays open for hours, and its place is free soon | 28 minutes, 169 snapshots, gaps of 10.00 to 10.02 s; nothing ended it. **Inferred** for hours: no timer was found. A place was free 4 ms after the client left. Not measured: a client that vanishes without closing (R7) |
| The package keeps no session unless told to | Yes: two runs with one thread id saw nothing of each other. A registered `AgentSessionStore` changes that, so none is registered |

## R1. Card files (FR-001 to FR-008)

- **Decision**: 15 JSON files in `src/LabRadio.Shared/Personas/Cards/`, embedded there, with one loader and typed records
  beside them. Each host loads all 15 at its start.
- **Rationale**: all three hosts reference `LabRadio.Shared`; the speech personas' cards stay Apache-2.0 because they lie
  outside the GPL folders (`REUSE.toml`). JSON needs no package, and the site can read the files from the repository.
  Embedded, a card cannot be missing on a board without failing the tests first.
- **Alternatives**: under `docs/grounding/` (product data in a documentation folder); YAML (a new package); a file beside the
  program (one more thing to deploy); only the cards that a host needs (a rule for one line of code less).
- The ids are modern terms and an enum, `PersonaId`, so no period name is needed in code (FR-030).

## R2. Tie between skill and code (FR-005)

- **Decision**: a test attribute with the skill name and `typeof(component)`; a check compares cards, product types and tests
  by reflection. Attribute and check are one source file, `tests/Shared/SkillTests.cs`, compiled into both test projects.
- **Rationale**: `typeof` makes a renamed class fail the build or the check. The speech part must run in the project of the
  speech host (AGENTS.md L.2); a linked Apache-2.0 file needs no reference between the test projects and no second copy.
- **Alternatives**: a list of test names in the card (test names in data that the site publishes); a shared test library (a
  project for one file).
- **Limit**: that the test really runs the component is a point of review.

## R3. Agent cards of the hosts (FR-007)

- **Decision**: `WriterCard` and `AgentCardFactory` take id, name and description of a skill from the cards that name their
  host and are callable. The start fails when these are not the operations that the host serves.
- **Rationale**: the contract tests pin names, ids and binding, not texts, so they pass unchanged.

## R4. Selection by persona (FR-009 to FR-012)

- **Decision**: three classes in `Source/`: `ItemFilter`, `JapaneseHeadlines`, `StoryChoice`, singletons with typed results;
  `SelectExecutor` keeps the window state, the loop over the news feeds, the two catches and the log line (data-model.md,
  "Selection").
- **Order of the filters**: today repeats, age and aired come before the section of a headline; after the split the section
  comes first. The result is the same, because a store holds each id once (`ItemStore.MergeAsync` keeps the first copy) and
  the other filters look at one item at a time.
- **Recording**: 20 inputs and their results are recorded with the M9 code in the foundational phase, whose commit comes
  before the commit of the split. The inputs go through `SelectExecutor`, as the present tests build it.
- **Resume**: the workflow, its executors and the type `SelectedItems` stay, so the checkpoint form does not change; a
  checkpoint of another build is not used anyway (`BuildStamp.Current`).
- **Alternatives**: three executors (changes the workflow, against FR-010); a common interface (nothing uses it).

## R5. Removal of the question stub (FR-013, FR-014)

- **Decision**: the folder `Questions/`, `QuestionTools`, `QuestionSettings`, five codes of `ToolErrors` and their tests go;
  nothing outside uses them. Unread keys have no effect by themselves. `FailingClock` and `ThrowingLoggerProvider` of the
  tests stay: the status part needs both kinds of fault (SC-012 (5)).
- `RequestPort` is no longer used; lab-radio §7.1 is corrected.

## R6. Where the states come from (FR-018 to FR-020)

- **Decision**: one singleton, `NewsroomStatus`, that the working code tells about each piece of work: begin, add, fault,
  done, undo, fail (data-model.md, "Piece of work"). A piece that ends without `done` or `undo` **failed**.
- **Rationale**: time limits, cancels and unexpected faults leave the code as exceptions. A piece that counts as done when it
  ends would show them as `done`; with failure as the default, a forgotten case shows too much failure, not too little.
- **Alternatives**: states derived from the workflow events of MAF (they see executors, not the 15 personas, and no feed,
  stock or playout); from the spans (telemetry would become a function of the radio); each class with a state of its own (15
  places for one rule).

Points in the code that decide a detail:

| Point | Decision |
|---|---|
| `FetchEtiquette.AttemptAsync` returns early when a feed is not due or its host stopped | the piece begins after that check, so a start of the director shows no false read, and the wait for another request of the host is not work |
| `NewsExecutor` returns `writer_unavailable` before any `write` call, and before it looks for stories | `news_writing` fails there, but only when there are stories |
| `PreparationRunner` asks the speech host once at the start; without an answer no `speak` call is made | `voice` fails there, not in the check itself, which `status` uses too |
| a failed `speak` call | `SpeechCallResult` gets the error code of the reply, so `SpeechRendering.RenderAsync`, the only caller, can tell a word without phonemes from every other failure. It also covers the transfer of the audio, because a recording that did not arrive was not received |
| a `speak` call cut by a time limit | `voice` fails and `pronunciation` gets its state back: FR-019 is the special rule for this call, FR-018 the general one. The piece of `pronunciation` is tentative (data-model.md), so the call site needs no `try` for it |
| faults that a class catches itself: `LastGoodBulletinStore.ResolveAsync`, `EpisodeArchive`, `PairPool.Read` | reported from inside, or returned to the caller; their logs and results do not change |
| `ItemStore` and `EpisodeStore` with a damaged file | count as empty, as before; no persona fails, `status` and the log say it |
| an ident left out for the hard out makes every later entry `ident_unavailable` | the cause is the hard out, so this is no failure; `PlayoutService` keeps the reason of the ident |
| entries of a programme that the start-up scan ends (`interrupted`, or its time has passed) | no piece: they belong to the time before the start |
| the bulletin ends at its time limit with items done | `bulletin` is done: the present code airs what it has |
| both translators report the same model file | both calls gave a text, so `translation` is done; the log names the fault |
| the stock of episodes looks once a minute | a piece only when it downloads or removes |
| the preparation of a programme | the reset is at the one place that all three kinds of start pass, in `PreparationRunner.RunAsync` |

- **No timer and no hosted service** in the part: tests with a tracked clock see every timer, and the start order stays.
- **A piece that spans a reset** keeps the persona `working` but adds nothing to the new count.

## R7. The stream (FR-015, FR-021 to FR-026, FR-029)

- **Decision**: `MapAGUIServer("/newsroom", context => …)` builds one `NewsroomStatusAgent`, a custom `AIAgent` with the name
  `labradio.newsroom` (the package refuses an agent without a name), for each request, with the shared `NewsroomStatus` and
  the means to cut this connection. `AddAGUIServer()` is called; no session store is registered.
- **State events** (measured): only a `StateSnapshotEvent` as the raw representation of the `ChatResponseUpdate` **inside**
  the `AgentResponseUpdate` is sent. Set on the outer update, or as `DataContent` without a mapping, the event is dropped
  with no error. A contract test on the wire is therefore the first test.
- **Snapshots, no deltas**: a full state is 1.7 KB (measured), a programme usually makes about 400 changes (estimated), so about 0.7
  MB for a programme on the LAN. A client then needs no patch code, and each event is complete. Alternative: `STATE_DELTA`,
  which the protocol advises for small changes of a large state; this one is small.
- **Order**: subscribe and publish share one lock, so a stream starts exactly between two changes. Three clients, 1,000
  changes: same sequence (measured).
- **Sign of life**: after 10 s without an event the agent looks at its queue first. A waiting change is sent; when none
  waits, the states of the last event are the present ones (FR-021) and are sent again. Reading the shared part instead could
  overtake a waiting change, and the client would then go back in time.
- **Slow client**: a client that does not read blocks the agent in the package's write, so the end of its queue alone frees
  nothing (23 s, measured). Therefore the overflow aborts the connection (`HttpContext.Abort`), outside the caller of the
  status. The place was free at once, and the other client got every change (measured). The abort is taken back when the run
  ends, so that it cannot meet a later request of the same connection.
- **1,024 waiting changes**: more than a programme usually makes. A preparation can make more, because an episode whose path
  `robots.txt` disallows gives two changes and is not counted as a download: 2,002 with 1,000 such episodes. In that measurement a client that read got
  all of them, because the file work between the changes gives it time.
- **Stop of the director**: an open stream holds the stop until its time limit (6 s of 6 s in the test) unless it watches
  `ApplicationStopping`, and a blocked one also then (measured). So the stop cuts every stream at once. Alternative: a clean
  `RUN_FINISHED` first, then the cut after a wait (one more timer for an end that the page treats the same).
- **A blocked client in quiet time** holds its place for about 5 minutes, until Kestrel's own limit (311 s, measured).
  Accepted: the limit is host-wide, and 8 places leave room. A client that vanishes without closing is given up by the
  operating system after 14 min 32 s (Internal lab measurement, 2026-12-30, quickstart §5).
- **Places**: the rate limiter that the display routes already use, with a policy of its own (8, no queue), after the
  authorization. The place is held for the whole stream (measured); a ninth client gets 429.

## R8. What a client sends (FR-026)

| Way into the radio | Measured | Decision |
|---|---|---|
| messages, tools, state | reach the agent | the route drops them before the package converts the request; the agent reads nothing of a request |
| thread and run id | come back in the first event, to that client only | left: the protocol asks for it |
| a large body | up to 30,000,000 bytes | limit of 16,384 bytes on the route: 413 |
| a body that does not parse | 400, empty; in the environment `Development` its text comes back and is logged | `RouteHandlerOptions.ThrowOnBadRequest` false in every environment |
| an unknown role in a message | in a Debug line of `Microsoft.AspNetCore.Http` | that category logs from Warning on; the rule replaces the one for `Microsoft.AspNetCore.Http.Result`, which it covers as a prefix |
| the query | in the request lines of the hosting diagnostics | filtered already |
| the headers `traceparent` and `tracestate` | on the request span, which the director exports | the request span of this route is not exported: its `Recorded` flag is removed, as in `DisplayRoutes.GetState`, but before the authentication, so that a refused request leaves no span either. The trace id and the parent id of `traceparent` were also on each exported log line of the request (measured), so its lines get the ids of a new trace, which is not exported; the routing comes after this, because it logs too. Left: in the environment `Development` the exception page of the framework comes first, so the line of a fault that leaves the route could still have them (read, not measured) |
| run and thread id in the span of the package | only when its source is subscribed | it is not |
| a message or tool that the package cannot convert | an exception that holds the text of the client | the route keeps only thread and run id, before the package converts the request |
| an unknown `charset` of the content type | the framework fails with an exception that holds it | the route drops the parameters of the content type, before the routing; the type stays, because the routing refuses a wrong one |

The agent logs its own failures by type, because the package sends `RUN_ERROR` and logs nothing (measured).

## R9. Credentials (FR-022 to FR-024)

- **Decision**: a bearer scheme of its own for `LabRadio:ReadOnlyToken`, and one policy for the route that names this scheme
  and the cookie scheme. No other policy names the new scheme, so every other route refuses the token.
- The control-token handler is not reused: it logs a warning for a request without a bearer token, which is every request of
  the page.
- The three secrets are compared with each other at the start, as two are today (`LanPageSettings`).
- No sweep over all routes exists today. SC-011 brings one for each host from `EndpointDataSource`; that of the speech host
  is in its own test project.
- **Alternative**: the page token as a bearer token (one secret for two rights, against lab-radio §3.8 "Credentials").

## R10. The page (FR-027, FR-028)

- **Decision**: the server writes the 15 cards into the page; two small scripts add the states. `source.js` holds everything
  about the stream, `page.js` everything about the display. Plain JavaScript modules, embedded, each with a route under
  `/page`, so that the strict headers apply unchanged.
- **Rationale**: no second data route for the cards; no build step for scripts; the replaceable part is one file. Local time
  comes from `Intl.DateTimeFormat` with the zone of the programme, which the server writes into the page.
- **Alternatives**: the AG-UI client package for JavaScript (a bundler and packages for about 60 lines); a page that loads
  itself again (against FR-027).
- **Tests of the scripts**: `dotnet test` runs both files in Jint, a JavaScript engine in managed code, with a fake `fetch`,
  clock and page elements. Constitution III wants a failing test first for each failure path, and the scripts hold four: the
  stream ends, 30 s of silence, the director does not answer, 401. Measured with a draft of `source.js`: all four, and an
  event cut in two parts, gave the same result as designed, with the fake clock at 29,999 ms and 30,000 ms. **Inferred** for
  `page.js`; its first test shows it. Alternatives: `node --test` as in `site/` (the gate would need Node, a change of
  AGENTS.md A.4); the browser alone (against constitution III).
- A fake does not show a real browser, so SC-013 stays (quickstart §3).

## R11. Packages

- `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` brings `AGUI.Server`, `AGUI.Abstractions` and `Microsoft.Agents.AI.Hosting`.
  No present version changes; no audit warning; 0 warnings with warnings as errors and in a self-contained linux-arm64
  publish (measured; not run on that platform).
- `Microsoft.Agents.AI.Hosting` also brings `Microsoft.Extensions.*` 11.0.0 to the director (hosting, logging, options,
  configuration and their families) in place of those of the shared framework. The writer hosts and the speech host already
  ship them through `Microsoft.Agents.AI.Hosting.A2A`, on both boards.
- Test project only: `Jint` 4.19.0 (BSD-2-Clause) with `Acornima` 1.9.3 (BSD-3-Clause); no audit warning.
- Licences of the packages of the director (read in the packages): MIT, all of them. Copyright: AG-UI Protocol 2025;
  Microsoft Corporation.
- No experimental diagnostic is raised, so no `<NoWarn>`.
