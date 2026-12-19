# Research: M2 Japanese pairs

Plan research for [spec.md](spec.md). Sources, in the order AGENTS.md 5.7, A.5 and A.6 require:
the local knowledge base (facts given here only as "Internal lab note" or "Internal lab
measurement", rule 5.6; it holds nothing on `StatefulExecutor`, workflow state scope or edges),
the vendored `agent-framework-builder-dotnet` skill (tag `dotnet-1.29.0`,
`references/workflow-builder.md`, `references/observability.md`), the package source
`microsoft/agent-framework` at tag `dotnet-1.29.0` (commit
`05e5fe82a560672d6a04d688e294f5d1732daefc`, `dotnet/src/Microsoft.Agents.AI.Workflows`, with
`PublicAPI/net10.0/PublicAPI.Shipped.txt`), the restored 1.29.0 XML docs, Microsoft Learn, the
official Tatoeba downloads page and export directory (read 2026-12-17), the G2 record
([../../docs/experiments/2026-12-13-g2-tatoeba-join.md](../../docs/experiments/2026-12-13-g2-tatoeba-join.md)),
the M1 exit record ([../../docs/experiments/2026-12-17-m1-exit.md](../../docs/experiments/2026-12-17-m1-exit.md)),
the project research §8.6 ([../../docs/research/lab-radio-research.md](../../docs/research/lab-radio-research.md):
RFC 9309 and the Google crawler robots.txt specification, read 2026-12-19),
and the M1 design and code (`specs/002-first-bulletin/`, `src/`, `tests/` as of the M2 specification commit).
Evidence marks as in M1: **Read** (source read), **Stated** (documentation says), **Inferred**,
**Checked** (a disposable program or command run on the workstation against the pinned package
or FFmpeg 8.1; nothing of it is kept or tracked), **Board check** (verified at M2 exit, plan.md
"Exit checks of M2"). No Tatoeba sentence text, contributor name or lab host is given here.

Decided 2026-12-17 for this plan: the preparation lead 20 min and the pairs budget 2 min (R16);
FR-023 names seven import settings (R16); one new Apache-2.0 shared library for the
source-independent M1 code (R2); lab-radio 2.9.10 "Air time": 5 pairs take about 1 minute (R16).
Decided 2026-12-19 (M2 clarify, lab-radio 2.9.13 §3.2 "Fetch etiquette"): every robots.txt read,
feeds and import, follows the Google crawler robots.txt specification with the radio's stricter
rules (R20); a pairs budget that ends before the choice gives omitted `budget_exhausted` (R5).

## R1. Layout of the change

- **Decision**: two new projects. `src/LabRadio.Shared` (Apache-2.0 class library, R2) and
  `src/LabRadio.Pairs.Import` (Apache-2.0 console, R10–R14). The pairs executor, the stateful
  `RunningOrderExecutor`, the pool reader and the selection stay in `LabRadio.Director.Host`
  (folders `Pairs/` and `Workflow/`). `PairRecord` and the new enum members go into
  `LabRadio.Contracts`. All tests stay in `LabRadio.Tests` (Apache-2.0). No file goes into the
  speech host or its tests.
- **Rationale**: FR-001 forbids a radio host to run the import, so it is its own executable.
  Decision 3 of 2026-12-17: one implementation of the fetch etiquette, storage, strict readers and
  process runner, used by the director and the import. Both new projects reference only
  `LabRadio.Contracts` and each other as needed (L.2: no reference to the speech host).
- **Alternatives**: a command mode of the director host (FR-001; it would ship in the board
  publish folder); a file-based app under `tools/` (cannot carry the 30 counted SC-010 tests with
  fakes); the import referencing the director project (pulls ASP.NET Core routing, MAF and A2A
  into a workstation tool and needs `InternalsVisibleTo`); `<Compile Include>` links of director
  files (internal director types leak into a second assembly).

## R2. Shared library (decision 3 of 2026-12-17)

- **Decision**: `LabRadio.Shared` (`Microsoft.NET.Sdk`, `<FrameworkReference
  Include="Microsoft.AspNetCore.App" />` as `LabRadio.ServiceDefaults` has, so logging,
  `IHttpClientFactory` and configuration need no new package; references `LabRadio.Contracts` for
  `RecordJson`). Public types, three folders:
  - `Storage/`: `AtomicFile`, `JsonLines` and `StateJson`, moved from the director's `Storage/`
    unchanged, plus a whole-file JSONL write through `AtomicFile` and the sweep of `*.tmp` files
    under a root, which the director's start-up cleanup (a hosted service that stays in the
    director with its `.part` sweep) and the import both call.
  - `Fetch/`: `RobotsTxt` (plus `Crawl-delay`, R12), `RobotsCache` and `RobotsStatus`, the
    User-Agent format and product token `LabRadio`, the `Retry-After` reader (delta or date),
    the 24 h `Retry-After` and backoff caps, the doubling step, the stop reasons `http_403` and
    `http_451`, and one sender: a GET with redirects followed by hand (limit, `https` only, same
    host), a body read under a size cap, each request ending at a given timeout on
    `TimeProvider`, and a hook called before every request (robots.txt and each redirect hop
    included) that may wait, count or refuse. Moved out of `FetchEtiquette`, `FetchStateStore`
    and `RobotsTxt`. From FR-027: `RobotsPolicy`, the robots.txt reply classes, the 12 h
    server-error pause, the 30-day age of the last good read and the 24 h crawl-delay cap, used
    by both providers (R20).
  - `Processes/`: `IProcessRunner` and `ProcessRunner`, moved from the director's `Playout/`,
    plus a bounded standard-error capture and per-call bounds (R13).
- What stays per source: the feed provider (director `FetchEtiquette`) keeps its interval, floor,
  jitter, conditional GET, gzip, daily cap, feed parse and its `FetchState` record and file form
  (`source/hosts/<host>.json`, only optional fields added, so a stored stop survives the deploy;
  from FR-027 it also keeps the `Crawl-delay` spacing, with no floor, R20). The clip
  provider (import, R12) keeps the crawl-delay spacing with its 8 s floor, the robots read per run and every 24 h,
  the `audio/*` check, its own state record, and "a stored clip is never requested". Each side
  keeps its own state-root layout type (director `StateRootPaths`, import paths, R14): the two
  layouts share only the `audio/` folder and the pool path `pairs/pool.jsonl`, declared once in
  `LabRadio.Shared` `StateRootLayout`; everything else is per side.
- Order: the move is a refactor under the existing M1 tests (no behaviour change, the M1 test
  suite green before and after, only namespaces and type names change in the tests); then the
  new behaviour (crawl delay, standard-error capture) test-first.
- **Rationale**: constitution VI "one provider per source" with the rules tested; `cupid:guard`
  "never a second way"; FR-003 "as M1 FR-002 to FR-004 apply it".
- **Alternatives**: a second, import-only etiquette (a second implementation of every rule);
  putting the shared code into `LabRadio.ServiceDefaults` (it carries the OpenTelemetry packages
  and host start-up code that the import does not need); `internal` types with
  `InternalsVisibleTo` (a library with two consumers is simpler with public types).

## R3. `RunningOrderExecutor` as `StatefulExecutor<Slots, SegmentResult>` (FR-016, SC-006)

- **Facts (1.29.0)**:
  - Read (`StatefulExecutor.cs`, `StatefulExecutorOptions.cs`; shipped, not `[Experimental]`,
    `PublicAPI.Shipped.txt` lines 506–522): `StatefulExecutor<TState, TInput>(string id,
    Func<TState> initialStateFactory, StatefulExecutorOptions? options = null,
    IEnumerable<Type>? sentMessageTypes = null, IEnumerable<Type>? outputTypes = null, bool
    declareCrossRunShareable = false)` with `HandleAsync(TInput, IWorkflowContext,
    CancellationToken)` returning `ValueTask`; members `StateKey` (= `Options.StateKey ??
    $"{GetType().Name}.State"`), `ReadStateAsync` (read or initialise from the factory),
    `QueueStateUpdateAsync`, `InvokeWithStateAsync`. `StatefulExecutorOptions` has a public
    constructor, `StateKey` and `ScopeName` (`null` = private to the executor id).
  - Read (`ScopeId.cs`): no scope name = a scope private to the executor; a name = shared by
    name (M1's window uses the shared scope `programme`).
  - Read (`InProcessRunnerContext.cs` line 337, `InProcessRunner.cs` line 57,
    `InProcessExecutionEnvironment.cs` lines 49, 58): every run creates a new runner context and
    a new `StateManager`. State is per run and starts empty, also when one `Workflow` object runs
    again.
  - Read (`Execution/StateManager.cs`): writes are queued; a read in the same superstep sees the
    queued value; the queue is published at the end of each superstep (always, also without a
    checkpoint manager) and stays for the rest of the run. From M5 the published state goes
    into each checkpoint.
  - Read (`ConfiguredExecutorBinding.cs`): a factory binding (M1) makes one new instance per
    run; that instance gets both the news and the pairs result.
  - Read (`Executor.cs` lines 263–311, `InProcessRunnerContext.YieldOutputAsync`):
    `context.YieldOutputAsync(x)` throws unless the executor declares `x`'s type as an output
    type, and is dropped when the executor is not in `WithOutputFrom`.
  - Checked (workflow `news → pairs`, `news → ro`, `pairs → ro`, `ro` stateful, factory
    bindings, one `Workflow` run twice): `ro` gets the news result in superstep 3 with empty
    state and the pairs result in superstep 4 with the news slot filled; one output per run; the
    second run starts empty.
- **Decision**: `RunningOrderExecutor : StatefulExecutor<Slots, SegmentResult>(id, () =>
  Slots.Empty, new StatefulExecutorOptions { StateKey = <constant "slots"> }, outputTypes:
  [typeof(ProgrammeOutcome)])`, still bound by a factory and in `WithOutputFrom`. `Slots` is an
  internal record `Slots(SegmentResult? News, SegmentResult? Pairs)` in the director's
  `Workflow/` folder, private scope (no `ScopeName`), so no other executor reads or writes it
  (constitution I). Handler: read the slots, put the message into the slot of its
  `SegmentResult.Kind`, queue the update; when this message filled the last empty slot, build
  and write the `RunningOrder` (R8) and yield the `ProgrammeOutcome`; else return with no output.
  A second result of a filled kind is logged and ignored (first wins), so the build runs once.
  The window read, the ident and sign-off `speak` calls and `Programme:RunningOrderBudget`
  belong to the building call only, so `RunningOrderExecutor` never calls `speak` while the pairs
  executor runs (M1 FR-018, one call at a time). The explicit state key keeps M5 checkpoints
  stable if the class is renamed.
- A slot still empty at run end needs no new code: the run ends with no output, and the M1
  `PreparationRunner` maps "no output" to `workflow_failed` (M1 R4; Read:
  `PreparationRunner.RunAsync`; Checked: a pairs executor that emits nothing ends the run with no
  output and no error event).
- **Rationale**: lab-radio §3.5 "Workflow shape" (M2) names `StatefulExecutor<Slots>` "kept across
  supersteps"; the source confirms per-run state across supersteps (spec assumption on
  `StatefulExecutor`, now Read and Checked; SC-006 tests it). Workflow state, not an instance
  field, is the M2 lesson and what M5 checkpoints carry (skill: keep run-specific state in the
  workflow state APIs).
- **State store without a lock (Read at MAF `dotnet-1.29.0`, Decided 2026-12-17)**:
  `Execution/StateManager.cs` keeps plain `Dictionary` fields without a lock, and a read can
  insert a scope. `InProc/InProcessRunner.cs` starts the deliveries of one superstep one after
  another and awaits them with `Task.WhenAll`, so two executors overlap only after an await
  yields. The pairs executor and the running-order executor make all state calls before their
  first yielding await, so there is no overlap. It becomes a race if a state call moves after an
  awaited call, if executor creation or initialisation becomes asynchronous, or if MAF runs each
  delivery on its own task. Decision: accepted for M2, kept by the comment at the window read in
  the pairs executor; carrying the window in the news result was rejected because it changes the
  `SegmentResult` contract.
- **Alternatives**: `StatefulExecutor<Slots, SegmentResult, ProgrammeOutcome>` returning `null!`
  on the first message (defeats its `notnull` constraint); instance fields (per run too, but not
  workflow state, lost by M5 checkpoints); a shared named scope (other executors could change
  it); `AggregatingExecutor` (yields on every message; the build-once rule moves into a
  delegate); a new `Workflow` per run (not needed).

## R4. Edges and the pairs executor shape (FR-008, FR-016)

- **Facts (1.29.0)**: Read (`WorkflowBuilder.cs` lines 262–474, `PublicAPI.Shipped.txt`
  596–604): `AddEdge(source, target)` is shipped; a second conditionless edge between the same
  two executors throws unless `idempotent: true`. Read
  (`InProcessRunnerContext.SendMessageAsync`, `DirectEdgeRunner`): a sent message is offered to
  every edge of its source and delivered when the target handles its runtime type, so the one news
  result reaches both the pairs executor and `RunningOrderExecutor`. Type routing cannot tell the
  two `SegmentResult`s apart; the edges do, and the slot is chosen by `Kind`. Supersteps: 1
  `select`; 2 `news`; 3 `pairs` and `running-order` (news slot) in parallel; 4 `running-order`
  (pairs slot, build). Read (`Executor.ExecuteCoreAsync`): an exception out of a handler raises
  `ExecutorFailedEvent` and `WorkflowErrorEvent` and ends the run with no output.
- **Decision**: `ProgrammeWorkflow.Build` binds `pairs` (`Executor<SegmentResult,
  SegmentResult>`, factory, id constant `pairs`) and wires `.AddEdge(select, news).AddEdge(news,
  pairs).AddEdge(news, runningOrder).AddEdge(pairs, runningOrder)`, as lab-radio §3.5 names the
  M2 edges. The pairs executor copies the news executor's always-emit shape (R5); its auto-yield
  is dropped (not in `WithOutputFrom`, M1 R2). It takes the news result only as a trigger, of any
  status (FR-008), and reads the window from the `programme` scope as news does.
- **Rationale**: constitution II "every workflow branch emits exactly one result"; three
  `AddEdge` calls state the graph as lab-radio does; M3 replaces `news → pairs` with a fan-out
  and adds the barrier.
- **Alternatives**: `AddFanOutEdge(news, [pairs, runningOrder])` (same delivery, but M3's fan-out
  targets differ, so two direct edges change less in M3); a chain news → pairs →
  `RunningOrderExecutor` with pairs forwarding the news result (both arrive in one superstep:
  loses the M2 lesson and US1 scenario 2); `AddFanInBarrierEdge` (M3).

## R5. Pairs executor (FR-008, FR-012 to FR-015, SC-007, SC-008)

- **Decision**: one handler under `CancellationTokenSource(Programme:PairsBudget, TimeProvider)`
  linked to the run token:
  1. read the window (`programme_id`, `speech_ready`) from workflow state;
  2. read the pool (R7): a missing file, a read error, or a file with lines of which none is
     readable → omitted, reason `pool_unavailable`;
  3. candidates (FR-009): a readable record, `ja_length` ≤ 20 (policy constant), and
     `audio/<audio_key>.wav` present with a valid RIFF size (the M1 check); the count of records
     whose clip is missing or invalid is logged; 0 candidates → omitted, reason `no_candidates`;
  4. airing counts from the as-run reader (R9): scheduled programmes only, or every run in a
     development run (FR-010); choose and order (R6);
  5. speech not ready → fallback, reason `speech_unavailable`, the chosen pairs as Japanese
     entries only;
  6. per chosen pair in air order: `speak` the English text verbatim and download it through the
     M1 `SpeechRendering` (one retry each, M1 FR-018); a failure, or a reply with `seconds` ≤ 0
     or above `Speech:SegmentLimit`, → fallback, reason `english_failed`, the same chosen pairs
     Japanese only (FR-013); budget expiry (an `OperationCanceledException` while the budget token
     is cancelled, checked first) → fallback, reason `budget_exhausted`; the same expiry before the
     choice (steps 1–4) → omitted, reason `budget_exhausted` (FR-014, SC-008 case 10; the code
     at the clarify commit gives `executor_failed` there);
  7. all English rendered → ready: per pair a `pair_japanese` entry then a `pair_english` entry
     (R7);
  8. a caught exception (any type, including an `OperationCanceledException` when neither the run
     token nor the budget token is cancelled) → omitted, reason `executor_failed`, when no choice
     exists yet, else fallback with the chosen pairs, reason `executor_failed`. Only a cancelled
     run token propagates.
  The Japanese text is never sent to the speech agent (FR-012, SC-012). Logs carry the counts,
  the pair ids and the reason; never sentence text or a credit line.
- **Rationale**: lab-radio §3.3 "Segment fallback" (pairs: with speech down, the Japanese audio
  only); §5.2 "Pairs" (stateless, seeded by `programme_id` and the as-run cooldown, so a re-run
  picks the same pairs); the news executor's catch order (M1 R17), which G4 showed is needed for
  an `HttpClient` timeout.
- **Alternatives**: dropping only the failed pair's English (FR-013 makes the whole segment
  Japanese-only); a `speak` of the Japanese text (lab-radio §11.2 forbids it).

## R6. Seeded selection (FR-009 to FR-011, SC-004, SC-005)

- **Facts**: Stated (Microsoft Learn, "Supplemental API remarks for Random"): the `Random`
  algorithm may change across major .NET versions, so the same seed need not give the same
  sequence; `new Random(seed)` therefore fails FR-011 by documentation. `string.GetHashCode` is
  randomised per process. SHA-256 (FIPS 180-4) is in the BCL (`SHA256.HashData`).
- **Decision**: a hash-ranked shuffle, one pure static function of (`programme_id`, candidates
  with their airing counts):
  - `seed = SHA-256(UTF-8(programme_id))`;
  - `rank(pair) = SHA-256(seed ‖ UTF-8(pair_id in invariant decimal form))`, compared as
    unsigned bytes, ascending; ties (none expected) by `pair_id`;
  - group the candidates by airing count; from the lowest count up, take a whole group while it
    fits in the places left; else fill the places from that group in rank order; stop at 5
    (policy constant) or when every candidate is chosen;
  - air order: `ja_length` ascending, then `pair_id` ascending (numeric).
- Tests (constitution "Literals and constants"): one test pins the chosen 5 `pair_id`s in air
  order for a hand-written pool of 12 equal-count pairs and a fixed `programme_id`, as literals
  computed once at test-writing time by an independent tool (`sha256sum` or Python `hashlib`);
  one test pins one `rank` as a literal 64-hex value; SC-004 cases 4 and 5 compare two
  independent calls; case 6 runs a series of ids; SC-005 runs 300 scheduled ids on a fake clock
  and asserts max − min airing count ≤ 1 after each programme (it follows from the group fill:
  the lowest group is always emptied before the next is touched).
- **Rationale**: the rank depends only on the `programme_id` and the pair, never on pool order,
  process, machine or .NET version (FR-011). Ranking by a cryptographic hash gives a uniform
  permutation (Inferred) with no PRNG code.
- **Alternatives**: Fisher–Yates with a hand-written PRNG seeded from the hash (also stable, but
  needs a canonical pre-sort and about 20 lines with their own test vectors); `pair_id` as an
  ordinal string tie-break ("100" before "99").

## R7. Contracts and compatibility (FR-022, FR-024)

- **Facts (M1 code, Read)**: `RecordJson.Options` (snake_case names, string enums,
  `allowIntegerValues: false`, unknown fields ignored); `StateJson.Options` adds
  `RespectNullableAnnotations` and `RespectRequiredConstructorParameters`. Stated (Learn,
  "Required properties"): only non-optional constructor parameters are required. Checked (STJ
  11.0.1): an unknown enum string throws `JsonException` at `$.kind`. `RunningOrderEntry` and
  `SegmentEntry` already carry every field a pair entry needs (`display_text`, `credit`,
  `ref_ids`, `gain_db`, `gap_after`). Playout classifies units as content when they are not ident
  or sign-off; `AsRunReader.PlayedItemIds` and `AiredItemIds` take `ref_ids` of every played
  record whatever the kind.
- **Decision**:
  - `EntryKind` gains `PairJapanese` (`pair_japanese`) and `PairEnglish` (`pair_english`);
    `SegmentKind` gains `Pairs` (`pairs`); `SegmentReason` gains `PoolUnavailable`,
    `NoCandidates`, `EnglishFailed` (`SpeechUnavailable`, `BudgetExhausted`, `ExecutorFailed`
    are reused; its doc changes from "fresh-news failure" to "segment failure"); `AsRunReason`
    gains `ContentOmitted` (`content_omitted`); `NewsOmitted` stays, documented as written by M1
    only (Complexity Tracking). No new field on any M1 record.
  - `PairRecord` (new, positional, all required): `pair_id`, `ja`, `en`, `en_id`, `audio_id`,
    `audio_key`, `seconds`, `ja_length`, `source_url`, `credit`, `text_licence`, `audio_licence`,
    `loudness_lufs`, `true_peak_dbtp`. Ids are `long` (Tatoeba ids are integers); `ref_ids` carry
    the invariant decimal string; the FR-009 tie-break is numeric.
  - Pool file: JSON Lines (`pairs/pool.jsonl`), read with the strict per-line reader (`JsonLines`
    + `StateJson`), so one bad record is skipped and counted (spec edge case); written whole by
    the import and by the copy step (temporary name, rename).
- Compatibility: M2 reads an M1 `RunningOrder` (no M1 member changes; SC-013 case 9 uses a
  hand-written M1-form fixture). M1 reading an M2 `RunningOrder` with pair entries meets an
  unknown kind → `running_order_unreadable` (spec edge case, by the M1 code path). M1 reading an
  M2 as-run log skips `pair_*` and `content_omitted` lines as unreadable; a `content_omitted` day
  is then not terminal to M1, so a rollback on that day could prepare it again (accepted risk,
  plan.md "Risks"; no code).
- SC-013 cases 6–8 are round-trip tests through `RecordJson.Options` and `StateJson.Options` with
  literal JSON.
- **Rationale**: enum members and a new record keep M1 files readable with no migration (FR-022).
- **Alternatives**: a `segment` field on `RunningOrderEntry` (optional, but repeats what the kind
  says); an enum converter that maps unknown names to a fallback (helps only a rebuilt M1); the
  pool as one JSON array (one bad record makes the whole pool unreadable).

## R8. Running order build (FR-016 to FR-019)

- **Decision** (the building call of R3, under `Programme:RunningOrderBudget`, catch-all →
  `running_order_failed` as in M1 R20):
  1. news omitted and pairs omitted → skipped, `content_omitted`, before any ident work, so a
     missing ident cannot change the reason (FR-018, SC-008 case 9);
  2. ident and sign-off as in M1 (rendered when speech is ready, else the phrase index); no ident
     → `ident_unavailable`; no sign-off → left out;
  3. units: 0 ident; the news units of M1 (when news is not omitted); then one pairs unit with
     every pair entry in order (when pairs is not omitted); the sign-off last;
  4. `gain_db` by kind: `pair_japanese` → `Playback:Gain:Tatoeba`; every other kind →
     `Playback:Gain:Speech` (FR-019);
  5. `gap_after`: a `pair_japanese` entry followed by its `pair_english` → `Programme:PairPause`;
     every other entry → `Programme:EntryGap`; the last entry 0 (FR-015).
- **Rationale**: lab-radio §5.4 units ("link + all pairs" from M3; M2 has no link, FR-017);
  §3.3 "Levels" (one gain per source kind).
- **Alternatives**: a unit per pair (lab-radio §5.4 makes all pairs one unit).

## R9. Playout and the as-run reader (FR-020, FR-021)

- **Decision**:
  - Playout classifies a unit by its entry kinds: news unit (`date_line`, `attribution`,
    `news_item`), pairs unit (`pair_japanese`, `pair_english`), ident, sign-off. The M1 rule "a
    broken first news unit skips the later news units" applies to news units only; the pairs unit
    is not skipped by it (FR-020). Before the ident: when neither the first news unit nor the pairs
    unit fits after the ident, the programme gets one programme-level record, `hard_out`. The
    sign-off plays only after a content unit (news or pairs) played. A clip plays from
    `audio/<audio_key>.wav` like speech audio, with the entry's `gain_db`; gaps, lead-in, fit,
    idempotency and restart are M1 R21 unchanged.
  - `AsRunReader.PlayedItemIds` and `AiredItemIds` filter to kind `news_item`, so pair ids never
    enter the news sets. A new `PairAirings(scheduledOnly)` returns, per pair id, the count of
    `ended` records with outcome `played` and kind `pair_japanese` (the English entry carries the
    same id and is not counted): scheduled programmes only, or every run.
- **Rationale**: lab-radio §3.5 "As-run log" ("aired" = `played` under a scheduled
  `programme_id`); a pair aired Japanese-only still counts (FR-013).
- **Alternatives**: counting `pair_english` too (a fallback pair would count less).

## R10. Export files and the join (FR-001, FR-002, SC-010 case 1)

- **Facts** (Tatoeba downloads page and export directory, read 2026-12-17; G2 record):
  tab-separated files, one record per line, no header. `sentences_with_audio` (all languages):
  sentence id, audio id, recording contributor's user name, licence, attribution URL; a sentence
  may have several audio ids. `jpn_sentences` and `eng_sentences`: sentence id, language, text.
  `jpn-eng_links`: two sentence ids per row. The files are `.bz2` (`sentences_with_audio` is a
  `.tar.bz2` with one member). The downloads page states no encoding; G2 read them as UTF-8.
- **Decision**:
  - The operator downloads the four exports from the official downloads page (at most once a week)
    and unpacks them with a bzip2 tool into `<import-state-root>/import/exports/` under fixed names
    (contracts/import-state-root.md). The import reads plain files only.
  - Reading: UTF-8, a leading BOM ignored, `\n` or `\r\n`; a line with the wrong column count is
    skipped and counted per file; a file of which every line is skipped stops the import before
    the first request (a format change).
  - Join (FR-002): a Japanese sentence is kept when (a) it has a recording whose licence matches
    `CC BY <version>` or `CC BY-NC <version>` exactly (an empty licence or any other licence is
    excluded) and whose contributor field is not empty; with several such recordings, the lowest
    audio id; (b) a links row joins it to an id in the English file, read in either column order;
    with several, the lowest English id; (c) its NFC-normalised text has at most 20 Unicode code
    points (policy constant). One pair per Japanese sentence.
  - The run prints and logs the FR-002 counts: Japanese sentences, with a licensed recording,
    linked to English, within the length, pairs.
- **Rationale**: the G2 method, whose count (1,253 pairs) the first import should reproduce;
  per-language files are far smaller than the full `links` and `sentences` exports.
- **Alternatives**: the import decompresses `.bz2` with the already pinned `SharpZipLib`
  (fixtures would need compressed files, and the package moves from a tool into a project);
  the `sentences_detailed` export (adds sentence authors' names, not needed).
- **Not verified**: the column order of the links file and the line ending (the tolerant rules
  make both irrelevant).

## R11. Text licence and the credit line (FR-006, lab-radio §11.3)

- **Facts** (downloads page, export directory): the per-language sentence files carry no licence
  column. Sentences under CC0 are listed in a separate export, `sentences_CC0.tar.bz2` (sentence
  id, language, text, date last modified); the other sentence data is CC BY 2.0 FR.
- **Decision**: a sentence is CC0 only when the CC0 export lists it. A pair's `text_licence` is
  `CC0 1.0` when both its Japanese and its English sentence are listed, else `CC BY 2.0 FR`. The
  CC0 export is an optional fifth input: when absent, every pair is `CC BY 2.0 FR` and the run
  log says so (this never overstates a licence). It is read as four tab-separated columns of
  which only the first, the sentence id, is used; a line with another column count is skipped and
  counted (R10). `audio_licence` is the recording's licence as
  exported. `source_url` is the public sentence URL `<clip host>/en/sentences/show/<pair_id>`,
  built from the configured clip host. `credit` = `Tatoeba, <source_url>; audio: <contributor>,
  <audio_licence>, loudness-normalised; text: <text_licence>`. Credit data stays in the state
  roots; the import log, the console, the director's logs and traces carry no contributor name
  and no sentence text (AGENTS.md 6.1, 6.4).
- **Rationale**: lab-radio §11.3 credit fields; spec assumption on CC0 marking, now answered.
- **Not verified**: the member name and columns of the CC0 export (checked when the operator
  unpacks it); that the sentence URL pattern is current (checked by opening one URL in a browser
  at the first import, quickstart §3).

## R12. Clip fetch policy (FR-003, FR-027, SC-010 cases 2–21)

- **Facts**: the official audio route is `/audio/download/<audio id>` on the Tatoeba host,
  documented on the downloads page beside the audio export. G2 saw one redirect to a
  language-prefixed path, then an MP3 body (20 of 20 clips). robots.txt: group `*`,
  `Crawl-delay: 8`, no `Disallow` on audio or download paths (G2 2026-12-13; re-read 2026-12-17,
  unchanged). `Crawl-delay` is not part of RFC 9309. M1 `RobotsTxt` did not parse it; the shared
  `RobotsTxt` reads the first valid value of the chosen groups as non-negative seconds and flags
  an invalid one (Read, `src/LabRadio.Shared/Fetch/RobotsTxt.cs`).
- **Decision**: one clip provider in the import, on the shared sender (R2):
  - URL `https://<clip host>/audio/download/<audio_id>` (path a constant, host from
    configuration); every request, redirect hops and robots.txt included, goes only to the
    configured host over `https`; a redirect elsewhere or to `http` is refused before any request
    to it (SC-010 cases 9, 13); the redirect limit from configuration (case 10).
  - User-Agent: the shared format `LabRadio/<major.minor.patch> (+<info-url>)` (case 2).
  - robots.txt: read at the start of each run and again before the next request once 24 h have
    passed (cases 3, 4); the group for `LabRadio`, else `*` (cases 5, 6); the replies as R20
    (FR-027): when no fetch is allowed the run ends with nothing more requested (exit 75), and a
    403 or 451 stops the source (exit 69; contracts/import-command.md); a disallowed clip path
    gets no request and the clip is `failed` (retried next run). After a 403 or 451 on a clip
    request each pair not yet fetched is logged `failed`, `source_stopped`, with no request;
    after a robots.txt stop or a run that may not fetch (exit 75) the pairs not reached get no
    clip record, and after exit 75 a later run tries the pairs that are not stored; after a 403 or
    451 stop (clip or robots.txt) the stored stop keeps every later run from any request (exit
    69).
  - Crawl delay: `max(Crawl-delay of the chosen group, 8 s)` (the floor a policy constant, the
    G2 value, so a robots file that drops the line never lowers the pace), capped at 24 h; a
    non-numeric or negative value is ignored with a log line. The next request starts no earlier
    than the end of the previous response plus the delay; this counts every HTTP request to the
    host (case 7); a `Crawl-delay` under 8 s spaces the requests by 8 s (case 29) and one over
    24 h by 24 h (case 30). One request at a time (case 8).
  - Body: status 200 with `Content-Type` `audio/*` (case 12); `Content-Length` above
    `MaxClipBytes` refused before the body, and the body counted while read (case 11); no
    `Accept-Encoding` (no gzip) and no validators (FR-003: each URL is fetched once).
  - Errors: `Retry-After` (delta or date) → the next request waits it, capped at 24 h, raised to
    the crawl delay (cases 14, 15); any other error (status, transport, timeout, size, type,
    redirect) → backoff = `min(max(backoff × 2, 2 × delay), 24 h)`, reset after a success
    (case 16); 403 or 451 → `stop_reason` stored and the run ends (cases 17, 18).
  - State (`import/fetch/<host>.json`, atomic): `stop_reason`, `next_request_at`,
    `backoff_until`, `backoff`, and from FR-027 `robots_good_read` and `robots_failed_at` (R20). `next_request_at` is written before each request (start + delay)
    and after it (end + delay), so a killed run keeps the spacing; a stored stop holds until the
    operator deletes the file (case 19).
  - A clip whose source file is stored is never requested again (case 20); a failed clip leaves
    its pair out of the pool, is logged and is tried by the next run (case 21). A pair whose
    audio id changed loses its old record and its new recording is fetched (case 28; FR-005).
- **Rationale**: lab-radio §3.2 "Fetch etiquette" ("Enclosures": HTTPS, `audio/*`, the configured
  host, once per URL, a size cap) and §4.2 (the daily feed cap does not apply); FR-003.
- **Alternatives**: following the redirect without a second delay (rejected: every request, the
  redirect hop included, waits the crawl delay, lab-radio 2.9.12 §4.2); a mirror or batch audio
  download (none is official).
- **Not verified**: the route's `Content-Type`, whether its redirect stays on the host, and
  `Content-Length`. The import fails closed on a wrong type or another host, and logs the type and
  final host of every clip; SC-011 (the first real import) checks them.

## R13. FFmpeg recipe (FR-004, SC-010 cases 23–25, SC-011)

- **Facts**: Checked (FFmpeg 8.1, synthetic mono and stereo clips of 0.3–3 s, no Tatoeba audio):
  `ebur128=peak=true:metadata=1` with `ametadata=print:file=-` writes per-frame metadata to
  standard output (`lavfi.r128.I` with three decimals, `lavfi.r128.true_peak` linear); the
  summary goes to standard error with one decimal, too coarse for a -1.5 dBTP limit; one linear
  gain from the measure gave -16.000 to -15.998 LUFS on re-measure; a gain capped at exactly
  -1.5 dBTP re-measured at -1.493 dBTP (rounding of the printed value and of `s16`); a 0.3 s clip
  gives -70.0 LUFS (no block above the absolute gate), a 0.5 s clip measures. Stated (EBU R128 /
  BS.1770, Internal lab note): integrated loudness uses 400 ms blocks with a -70 LUFS absolute
  gate. The M1 runner keeps at most 4096 characters of standard output and drops standard error
  (Read).
- **Decision** (FFmpeg as a separate process, an argument list, `-nostdin -hide_banner -nostats
  -loglevel error`, one process per step, files only in `import/work/`):
  1. decode the stored source to `pcm_s16le` WAV (channels and rate kept), with `-f mp3` and
     `-protocol_whitelist file` before `-i` and `-t 60` as an output option; the later steps read
     the WAVs the import wrote and get none of them. Decided 2026-12-18 after a security review:
     a guessed input format would let a served playlist or concat file make FFmpeg read other
     files or URLs, and a crafted MP3 could decode to a very long output; a clip over 60 s is
     cut there, not failed; the limit is a change to the audio besides the downmix, the trim and
     the gain, and steps 4 to 6 and the drop rules below apply to the cut clip. Checked: the first
     import ran this recipe with FFmpeg 8.1.2 on all 1,253 clips (1,251 stored, 2 dropped, 0
     failed; M2 exit record);
  2. read the WAV header in code (channels, rate);
  3. downmix and trim to a mono WAV: for N > 1 channels `pan=mono|c0=<1/N>*c0+…` (equal weights;
     the one stated change besides trim and gain), then `silenceremove` at the start, `areverse`,
     `silenceremove`, `areverse` (threshold -50 dB, 50 ms kept: policy constants);
  4. measure ("before"): `ebur128=peak=true:metadata=1:dualmono=false` with `ametadata=print`;
     parse the last `lavfi.r128.I` and the largest `lavfi.r128.true_peak` (dBTP = 20·log10);
     invariant culture;
  5. gain = `min(-16 - I, -1.6 - TP)`; write `volume=<gain>dB:precision=double`, `pcm_s16le`,
     mono, source rate;
  6. measure the written file ("after") the same way.
  Accept when after-TP ≤ -1.5 dBTP (else drop, `true_peak_over`) and after-I ≥ the loudness
  floor (else drop, `below_floor`). A clip too short or too quiet to measure (no `lavfi.r128.I`
  line, a non-finite value, or I ≤ -70 LUFS) falls under the floor rule and drops as
  `below_floor`. An FFmpeg exit code other than 0, truncated output, or an output WAV whose header
  cannot be read is `measure_failed`. The kept WAV is named
  by its SHA-256 (FR-005); the clip record logs before and after (I, TP), gain, seconds, source
  channel count and rate. A stored source with no WAV is normalised again on each run that is not
  stopped, with no request (lab-radio 2.9.13 §3.3 "Levels", once per stored WAV).
- `dualmono=false` (the filter default, set explicitly) is the setting with which the speech
  WAVs were measured (Internal lab measurement; R16), so the Tatoeba gain compares like with like.
  The exit checks re-measure one speech WAV with this command (plan.md "Exit checks of M2").
- Runner: `ProcessRunner` (shared) gains per-call bounds and a standard-error capture: the
  measure keeps at most 262,144 characters of standard output (about 90 s of 100 ms frames;
  policy constant) and reports truncation; the standard-error capture keeps the last 4,096
  characters (policy constant); the import redacts the whole capture first, then logs its last 512
  characters (policy constant) as `clip.stderr_tail` (data-model.md "Import log records"), so no
  fragment of a path cut at the boundary reaches the log. FFmpeg runs with the runner's cleared
  environment; if FFmpeg does not start that way on the workstation OS, the import passes only the
  variables it needs and the research and exit record name them (quickstart §3). No FFmpeg
  timeout: a hung run ends by Ctrl+C, which kills the process tree; a timeout would be a ninth
  import setting or an unconfigured timeout (constitution IV).
- The sink-access scan's allow-list gains the shared runner file and the import's FFmpeg file
  and composition root: FFmpeg writes files and never opens the sink.
- **Rationale**: lab-radio §3.3 "Levels" (`loudnorm` behaves differently on clips under 3 s);
  FR-004 "no other change than the downmix, the trim and the gain"; the 0.1 dB guard follows the
  -1.493 dBTP re-measure; measuring after the downmix avoids the 3 dB channel-sum difference.
- **Alternatives**: `loudnorm` (rejected by FR-004); parsing the summary block (too coarse);
  `ffprobe` for the channel count (a second program path); `aformat=channel_layouts=mono` (its
  own matrix); metadata to a file (filter-graph escaping of Windows paths); a managed loudness
  library (a new dependency).

## R14. Pool, clips, resumability and the copy step (FR-005, FR-007)

- **Decision**:
  - Clips are stored as `audio/<sha256>.wav` in both state roots, beside the speech WAVs, so a
    `RunningOrder` entry keeps its M1 rule `audio/<audio_key>.wav` and playout needs no
    path rule per kind (FR-020).
  - The import keeps each downloaded source as `import/sources/<audio_id>` (workstation only):
    a stored source is "a clip already stored" (FR-003), and a later run re-normalises from it
    with no request.
  - Run: validate settings; delete `*.tmp` and `*.part` under the import state root; validate the
    inputs; `ffmpeg -version`; join; keep each pool record whose pair still passes FR-002, whose
    join gives the same audio id and whose WAV exists (text, licence and credit fields refreshed
    from the exports), drop the others; a pair whose audio id changed has its new recording
    fetched (FR-005, SC-010 cases 22 and 28); write the pool; then per missing pair, one clip at a time:
    request (body in memory, capped) → checks → source written whole (temporary name, rename) → FFmpeg (R13) → `audio/<sha>.wav` →
    append the clip record to the import log → rewrite the pool whole (temporary name, rename).
    A killed run loses at most the clip in flight. Ctrl+C ends the run after the pool write of
    the last finished clip.
  - Progress: one console line per clip (`n/total`, audio id, result, loudness before and after,
    the time of the next request, an estimate of the time left); no sentence text, no contributor.
  - Copy step (FR-007, `deploy/README.md`): from the workstation, the pool's clips into the
    director's `audio/` (existing names are skipped; names are content hashes), then the pool
    file to `pairs/pool.jsonl.tmp` and a rename to `pairs/pool.jsonl` on the board. Clips first,
    pool last. The director never writes the pool and never fetches from Tatoeba.
- **Rationale**: FR-005 to FR-007; the pool rewrite per clip is under 1 MB and makes a partial
  run a usable pool (Inferred).
- **Alternatives**: a separate clip folder (playout would need a path rule per kind and the M1
  entry rule would change); a pool rewrite every 50 clips (a killed run loses more); not keeping
  sources (a dropped clip would be requested again every run).

## R15. Playback of clips (US1 scenario 3, SC-001, SC-002)

- **Decision**: mono `pcm_s16le` WAV at the source rate, played by the existing `pw-play` path
  with `--volume` = 10^(gain_db/20).
- **Facts**: G2 played the mono MP3 sources at 32 and 44.1 kHz with `pw-play`, 20 of 20; M0 and
  M1 play 24 kHz mono speech WAVs; `pw-play` opens the stream at the file's rate and PipeWire
  converts (Internal lab note).
- **Not verified**: a mono WAV at 32 or 44.1 kHz on the board (spec assumption). SC-001 verifies
  it. If it fails, the import resamples on its last step (one argument); no design change.
- **Alternatives**: resample to 24 kHz at import (a further change of the audio, no failure seen).

## R16. Configuration and numbers (FR-023)

- **Decision**: director keys `LabRadio:Programme:PairsBudget`, `LabRadio:Programme:PairPause`,
  `LabRadio:Playback:Gain:Tatoeba`; the budget-sum check becomes `PreparationLead` >
  `NewsBudget` + `PairsBudget` + `RunningOrderBudget`. Import keys (all required except
  `InfoUrl`): `LabRadio:Import:ClipHost`, `RedirectLimit`, `MaxClipBytes`, `LoudnessFloor`,
  `RequestTimeout`, `FfmpegPath`, `StateRoot`, and the optional `InfoUrl` (Decided 2026-12-17:
  FR-023 names the seven required ones; a missing or invalid value stops the import before its
  first request, names the key, exit 78). Ranges in [contracts/configuration.md](contracts/configuration.md).
  Start values (untracked environment files only; never code defaults):

  | Value | Start | Reason |
  |---|---|---|
  | Preparation lead | 20 min (was 15) | Decided 2026-12-17: 20 > 10 + 2 + 3 = 15 min; 15 min would equal the sum and fail the strict check. A deploy value change only |
  | Pairs budget | 2 min | Decided 2026-12-17. 5 English `speak` calls in sequence: about 8 words is about 2.7 s of audio at 176.1 words a minute (M1 exit record), synthesis at a real-time factor of about 1 (Internal lab measurement), so about 15–20 s plus 5 loopback downloads. Above `Speech:CallBudget` (65 s), so one retried call ends inside it; an exhausted budget gives the Japanese-only fallback, not silence |
  | Pair pause | 3 s | median G2 clip 2.16 s, maximum 3.87 s (G2 record); room to repeat the phrase; a gap over 10 s sounds like a failure. A design choice: the SC-002 listening check reports it; tune the deploy value |
  | Tatoeba gain | -9 dB | stored clips are at -16 LUFS; the speech WAVs measure -24.1 to -25.8 LUFS, median -24.9 (60 stored speech WAVs, FFmpeg `ebur128`, Internal lab measurement); the speech gain is 0 dB and cannot rise; -24.9 - (-16) ≈ -9 dB. The absolute level is set at the sink at deploy; SC-002 checks it |
  | Loudness floor | -22 LUFS | after the capped gain a clip ends at about -1.6 dBTP minus its crest; G2 clips (sample peak minus loudness about 12–17 dB) end at about -13.6 to -18.6 LUFS; -22 drops crests above about 20 dB and keeps 3.4 LU over the worst G2 clip. Relax to -24 (the G2 suggestion) if the first import drops more than a few percent |
  | SC-011 tolerance | ±0.5 LU | Checked deviation at most 0.002 LU; the remaining drift (the -70 LUFS gate, `s16` rounding at large gains) is well inside; below an audible level step (about 1 LU) |
  | Redirect limit | 5 | as `Feed:RedirectLimit` (RFC 9309 asks for at least 5 for robots.txt); G2 saw 1 hop |
  | Clip size cap | 1 MiB | G2 clips 9,195 to 34,138 bytes; equal to `Feed:MaxBodyBytes` and at least the 500 KiB robots.txt minimum of RFC 9309, which this cap also bounds |
  | Request timeout | 30 s | as `Feed:RequestTimeout`; one small clip |
  | Crawl-delay floor | 8 s (policy constant) | the G2 robots.txt value; fixed by lab-radio 2.9.13 §3.2 |

  Values that lab-radio fixes are policy constants (FR-023): 5 pairs, the level filter 20,
  -16 LUFS, -1.5 dBTP. Plan-fixed policy constants: the -1.6 dBTP gain cap,
  the decode input format `mp3`, the protocol list `file` and the 60 s decode limit, the trim threshold and kept edge, the measure output bound of 262,144 characters, the
  standard-error bound of 4,096 characters, the logged standard-error tail of 512 characters and
  the -70 LUFS gate; the M1 etiquette caps (24 h) are reused from the shared library. Fixed by
  lab-radio 2.9.13 §3.2 (FR-027) and shared by both providers: the robots.txt server-error pause
  of 12 h and the 30-day age limit of the last good read; the crawl-delay cap of 24 h moves from
  the import to the shared library (R20). Fixed by lab-radio 2.9.13 §3.2 for the import only: the
  8 s crawl floor. No new key.
- **Air time** (Decided 2026-12-17, lab-radio 2.9.10 "Air time": about 1 minute): per pair the
  clip (median 2.16 s) + pause 3 s + English about 2.7 s + entry gap 0.5 s ≈ 8.4 s; 5 pairs about
  42 s typical, about 58 s with the longest G2 clip and a 12-word English sentence (about 4.1 s), plus the lead-in
  for the unit. The hard-out fit uses `seconds` and gaps and is unaffected.
- **Run time** (estimate; lab-radio 2.9.12 §4.2, Decided 2026-12-17): every request, the redirect
  hop included, waits the crawl delay; with the one hop that G2 saw, a clip is 2 requests, so at
  8 s per request 1,253 clips take 5 h 34 min of waits (about 6 h) and 200 clips (the SC-011
  minimum) about 53 min. The first import's log confirms the hop count. Later runs fetch new
  pairs only.
- **Storage** (estimate from the 20 G2 clips, not measured): `s16` mono is 64,000 B/s at 32 kHz
  and 88,200 B/s at 44.1 kHz; 1,253 clips of about 2.3 s take about 0.2–0.25 GB, at most about
  0.45 GB; the pool file is under 1 MB. The first copy to the board checks the space.
- **Rationale**: constitution IV; lab-radio §12 "Budgets and timeouts".
- **Alternatives**: lead 15 min with a pairs budget under 2 min (not chosen 2026-12-17: little room
  above one retried call of 65 s); a pairs budget of 5 min (a 25 min lead for one rare case).

## R17. Telemetry (FR-025, SC-013 cases 10 and 11)

- **Facts**: M1 starts `prepare_programme` (source `labradio.director`, tag `programme_id`) and a
  logger scope with `programme_id` around `RunStreamingAsync`; `ProgrammeTraceTests` asserts 5
  A2A server spans (date line, attribution, the item, ident, sign-off). Read
  (`Observability/WorkflowTelemetryContext.cs` line 154): each handler call starts
  `executor.process <executor id>` with tag `executor.id`; the executors of superstep 3 are
  siblings under the run span; `Activity.Current` and the logger scope flow through
  `Task.WhenAll`.
- **Decision**: no new telemetry code. `WithOpenTelemetry()` gives `executor.process pairs` (and
  two `executor.process running-order` spans per run); the English `speak` calls go through the
  M1 `SpeechClient`, so their spans are children of the pairs span; logs carry `programme_id` by
  the existing scope. Tests: the trace test with a 5-pair pool expects a span with `executor.id`
  `pairs` under the root and 5 more A2A server spans (10), the 5 English ones under the pairs
  span; a log test finds a pairs-executor line with the run's `programme_id`. The import exports
  no telemetry; its record is the import log.
- **Alternatives**: a custom pairs activity (repeats `executor.process pairs`).

## R18. Tests (constitution III, FR-026)

- **Decision**: all in `LabRadio.Tests`; hand-written fakes, `FakeTimeProvider`, no mocking
  library, no FFmpeg, network, board or audio device. New fakes: `FakeClipServer` (Kestrel
  loopback over HTTPS with a self-signed certificate made in the test, as `FakeFeedServer`:
  robots.txt with groups and `Crawl-delay`, scripted statuses, content types, `Retry-After`,
  redirects to the same host, another host and `http`, oversize bodies; records each request
  with its fake-clock time); `ScriptedProcessRunner` (the fake loudness tool: for each FFmpeg
  step it writes a generated WAV to the output path and returns scripted metadata lines, exit
  codes or truncation); generated test clips (mono and stereo PCM WAVs written by test code).
  Fixtures: hand-written export files in the Tatoeba format and a hand-written pool, with invented
  ids and invented placeholder text, under `tests/LabRadio.Tests/Fixtures/tatoeba/` with a README
  (no Tatoeba sentence, recording or contributor name; AGENTS.md L.6, 6.4). The fake speech
  server records `speak` texts for SC-012. Scan tests: `SinkAccessScanTests` gains the allow-list
  entries of R13; the style, literal, timing, comment and clock scans cover the new projects.
  For FR-027 `FakeClipServer` and the M1 `FakeFeedServer` serve robots.txt as 403, 404, 429 and
  451, a 204 with an empty body, a 1xx, a body over the size cap, a 5xx with and without
  `Retry-After`, an answer that never ends (the timeout on the fake clock), a closed connection,
  and redirects to another host and over the limit.
  One test per counted case of SC-004 to SC-010, SC-013 and SC-016 (once per provider); an NFC test of the length rule runs
  with ICU (constitution IV).
- **Rationale**: constitution "Test style", "Test timing", "Literals and constants".
- **Alternatives**: none.

## R19. Exit checks (US5, SC-001 to SC-003, SC-011, SC-015)

- **Decision**: one M2 exit record, `docs/experiments/<date>-m2-exit.md` (redacted, AGENTS.md
  5.8): the first import's counts and log checks (SC-011), its content types, final hosts and hop
  count, the FFmpeg environment used, the second run's 0 requests; the copy to the board (FR-007)
  and the space used; 3 programmes on the room speaker with the listening check of 15 clips
  (SC-001, SC-002); 3 development runs (SC-003); the re-measure of one speech WAV with the
  import's measure command; the session count against the plan of 2 (range 2–3, lab-radio §8).
- **Rationale**: constitution "Milestone exit"; every unverified fact above names its check here.
- **Alternatives**: none.

## R20. robots.txt replies (FR-027, SC-016)

- **Facts**:
  - Project research §8.6 (Google crawler robots.txt specification, read 2026-12-19): a 4xx other
    than 429 is no robots.txt (no restrictions); 429 and 5xx are server errors: no crawl for 12 h
    while robots.txt is retried, then the last good copy for up to 30 days, with none no crawl;
    a timeout or network error stops the crawl, generally without the cached copy; a 2xx is
    processed as sent; at most 500 KiB is read, the rest ignored; `crawl-delay` is ignored. (Read)
  - RFC 9309 §2.3.1.3: a 4xx is "unavailable", any resource may be accessed; §2.3.1.4: a 5xx or
    network failure is "unreachable", complete disallow; §2.4: a cached copy no longer than 24 h,
    unless the file is unreachable. (Read, project research §8.6)
  - Code at the clarify commit (Read): both providers read only a 200 body, take every 4xx (403, 429, 451 included) as
    no restrictions and a 5xx, transport error, timeout, refused redirect or oversize body as
    unreachable (`src/LabRadio.Director.Host/Source/FetchEtiquette.cs`,
    `src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs`); the feed provider keeps that result
    24 h and sends no feed request, the import ends the run with exit 75; neither keeps a good
    read past a failed one; the import keeps no robots.txt in its fetch state; the feed provider
    does not use `Crawl-delay`, which the shared `RobotsTxt` reads (R12).
- **Decision**: one `RobotsPolicy` in `LabRadio.Shared/Fetch`, used by the feed provider and the
  clip provider:
  - Reply classes: a 2xx with its body within the size cap → good read, `rules` (an empty body:
    no restrictions); a 4xx other
    than 403, 429 and 451 → good read, `unavailable` (no restrictions); 403 or 451 → the source
    stops (`http_403`, `http_451`), as on any request; 429 or 5xx → server error; a timeout, a
    transport error, a robots.txt redirect over the limit or off the host, a body over the size
    cap (stricter than Google's cut at 500 KiB) or any status FR-027 does not name (a 1xx) →
    unreachable: no request but robots.txt, no stored rules, the
    failure period neither starts nor ends.
  - State per host, in both fetch states: `robots_good_read` = the last good read (`fetched_at`,
    `status` `rules` or `unavailable`, `body`); `robots_failed_at` = the time of the first server
    error after it, null when none. A good read replaces `robots_good_read` and clears
    `robots_failed_at`. Both are optional fields (absent = null), so a file written before this
    change reads. The M1 feed field `robots` (the last read) keeps its M1 form and
    records the last read; it no longer decides whether to fetch, `robots_good_read` and
    `robots_failed_at` do (FR-027), and it stays so that an M1 build can read the file (Decided
    2026-12-19, M2 plan); the import state has no `robots` field.
  - After a server error: until `robots_failed_at` + 12 h no request but robots.txt; then the
    rules of `robots_good_read` while it is at most 30 days old, each fetch under them logging the review
    warning (the time of the read; review the source's robots.txt, licence and terms); else no
    request but robots.txt. No "treat as absent" step after 30 days.
  - Reads: a good read holds for 24 h (`RobotsCache.ReadAge`). While `robots_failed_at` is set,
    and after an unreachable read, robots.txt is read at each next attempt: the next feed attempt; for the import the start of
    the next run and the 24 h read within a run (FR-003).
  - A `Retry-After` on a robots.txt reply, capped at 24 h, holds every request, the next read
    included, to its end, as on any request (feeds `next_fetch_at`, import `backoff_until`); when
    it ends after the 12 h it is the later bound.
  - `Crawl-delay` of the chosen group (under stored rules, theirs), capped at 24 h, an invalid
    value ignored with a log line, between any two requests to the host, robots.txt and redirect
    hops included. Feeds: no floor; the spacing persists in a new optional field
    `next_request_at`, written before and after each request as the import does. Import: the 8 s
    floor stays (R12).
  - Import: no fetch allowed after a read → stop reason `robots_unreachable`, exit 75; a 403 or
    451 → `stop_reason` stored, exit 69; pairs not reached get no clip record, except after a
    403 or 451 on a clip request, where each pair not yet fetched is logged `failed`,
    `source_stopped` (R12). Feeds: no fetch
    allowed → no feed request, the next attempt at the normal next fetch or the later
    `Retry-After` end; a 403 or 451 → the M1 stop.
  - 12 h and 30 days are values lab-radio §3.2 fixes: one policy constant each in `RobotsPolicy`,
    no configuration key (constitution "Literals and constants"; FR-023).
- **Rationale**: lab-radio 2.9.13 §3.2 and FR-027; RFC 9309 §2.4 allows the cached copy past
  24 h while robots.txt is unreachable, used inside the 30-day window; within the 12 h and with
  no good read the §2.3.1.4 complete disallow holds; the 403 or 451 stop, the unreachable
  redirect and `Crawl-delay` go further than both sources. One policy for two consumers (R2;
  constitution VI, one provider per source with each rule tested).
- **Alternatives**: rules per provider (two implementations of FR-027); RFC 9309 alone (complete
  disallow on every 5xx with no stored copy: a short outage stalls the source); a timeout as a
  server error (FR-027 uses no stored rules then); configuration keys for 12 h and 30 days
  (lab-radio fixes them); a robots.txt read before every clip request in a failure period (doubles
  the import's requests at the crawl delay).
- Tests: SC-016 on the fake feed and clip servers and a fake clock, 15 of 15 per provider (R18);
  SC-010 stays 30 of 30.
