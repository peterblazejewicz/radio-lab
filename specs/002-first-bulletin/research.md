# Research: M1 first bulletin

Plan research for [spec.md](spec.md). Sources, in the order AGENTS.md A.5 and A.6 require: the
local knowledge base (facts given here only as "Internal lab note" or "Internal lab measurement",
rule 5.6), the pinned packages (decompiled 1.29.0, 11.0.1, 2.15.0 and 1.16.0 assemblies, XML docs,
nuspecs), the upstream repositories at the pinned tags, Microsoft Learn, the vendored
`agent-framework-builder-dotnet` skill, the G3 (20-lead writer measurement) and M0 records in
`docs/experiments/`, and the untracked G3 spike (behaviour only; nothing is copied from it except
where R8 and R11 say so). Evidence marks: **Read** (source read), **Stated** (documentation says),
**Inferred**, **Board check** (verified on the board at M1 exit, plan.md "Board checks").

## R1. Layout of the change

- **Decision**: no new project. The M1 records of FR-042 go into `LabRadio.Contracts`; every
  component goes into `LabRadio.Director.Host` under one folder per component (`Source`,
  `Workflow`, `News`, `Writer`, `Gate`, `Programme`, `Playout`, `Storage`). The M0 `Playback`
  folder moves under `Playout`. Tests stay in `LabRadio.Tests`.
- **Rationale**: constitution I asks for separate components with typed records, not separate
  assemblies; L.2 keeps shared projects for contracts. One project per component adds build
  and reference work with no M1 gain (principle V).
- **Alternatives**: a `LabRadio.Source` and a `LabRadio.Workflow` library (no second consumer in
  M1); the gate in the contracts project (it is director logic, not a contract).

## R2. Workflow shape and executor binding (FR-022, FR-048; lab-radio §3.5 "Workflow shape")

- **Decision**: `Select` (`Executor<PrepareProgramme, SelectedItems>`) → news executor
  (`Executor<SelectedItems, SegmentResult>`) → `RunningOrderExecutor`
  (`Executor<SegmentResult, ProgrammeOutcome>`), built once at host start with
  `new WorkflowBuilder(select).AddEdge(select, news).AddEdge(news, runningOrder)
  .WithOutputFrom(runningOrder).WithName("labradio.programme").WithOpenTelemetry().Build()`.
  Each executor is bound with a factory
  (`Func<string, string, ValueTask<T>>.BindExecutor(id)`), so every run gets new executor
  instances and the `Workflow` object can be reused. Runs go through
  `InProcessExecution.RunStreamingAsync(workflow, start, sessionId: programme_id)`; one run at a
  time (R24).
- **Rationale**: Read (Workflows 1.29.0): an instance binding is shared across runs and blocks
  reuse unless the executor implements `IResettableExecutor`; a factory binding is per run and
  created on first delivery. `Executor<TIn, TOut>` auto-sends and auto-yields its return value
  (`ExecutorOptions` has an internal constructor, so this cannot be changed); only executors in
  `WithOutputFrom` raise `WorkflowOutputEvent`, so the yields of `Select` and news are dropped
  and the run has one output. Three executors give three supersteps.
- **Alternatives**: `AIAgent.BindAsExecutor` for the writer (rejected: one session for the
  executor's life and the `TurnToken` chat protocol, research §9.2); `Executor<TIn>` with
  `[SendsMessage]` (more code, same result); building the `Workflow` per run (works, but the
  factory binding is the MAF lifetime lesson and costs nothing).

## R3. Start message and per-run data (FR-033, FR-037)

- **Decision**: the start message is `PrepareProgramme(programme_id, start_at, hard_out_at,
  speech_ready)`. `Select` writes it once into workflow state as `ProgrammeWindow` (the same
  four fields; `QueueStateUpdateAsync` in the shared scope `programme`); the news executor and
  `RunningOrderExecutor` read it with `ReadStateAsync`. A development run is recognised from its
  `programme_id` form (R23).
- **Rationale**: lab-radio §3.5 "Clocks": workflow state holds `start_at` and `hard_out_at`;
  Read: state written in one superstep is visible from the next, and the default scope is per
  executor, so a named shared scope is needed. Checkpoints (M5) carry state with no change.
- **Alternatives**: closures over the start message in the executor factories (bypasses
  workflow state, which M5 checkpoints need); copying the window into every record (adds
  workflow fields to contract records).

## R4. Typed outcome, backstop and host mapping (FR-033, FR-045, FR-048)

- **Decision**: `ProgrammeOutcome(programme_id, status written | skipped, reason)` is the only
  workflow output. The host reads the event stream: one `WorkflowOutputEvent` with a
  `ProgrammeOutcome` → written: hand the `programme_id` to playout; skipped: record the reason
  through the as-run log service. The backstop is a `CancellationTokenSource(PreparationLead,
  TimeProvider)` created on every start; its registration starts `StreamingRun.CancelRunAsync()`
  without waiting for it (fire and forget), and the host records `preparation_timeout`. The host
  holds the run with `await using`: the disposal waits for the end of the run and releases the
  `Workflow` for the next run. SIGTERM cancels the run the same way and records
  nothing (the restart rule of R23 applies). A stream that ends with no output, or with a
  `WorkflowErrorEvent` or `ExecutorFailedEvent`, is recorded as `workflow_failed` (Decided
  2026-12-15: a programme-level reason of its own; `preparation_failed` keeps its spec meaning,
  the restart run used up).
- **Rationale**: Read (1.29.0, OffThread): the token passed to `RunStreamingAsync` covers only
  the start; the token of `WatchStreamAsync` only stops reading; executors get the run-loop
  token, which only `CancelRunAsync` or `DisposeAsync` cancels; a cancelled run ends quietly.
  `CancelRunAsync` awaits the run loop, so a blocking callback would wait for the run. A run
  takes ownership of the `Workflow` (`Workflow.TakeOwnership` in `InProcessRunnerContext`) and
  gives it back only in `EndRunAsync`, which `StreamingRun.DisposeAsync` calls; a second
  `RunStreamingAsync` on an owned `Workflow` throws `InvalidOperationException`. An
  unhandled executor exception ends the run with `WorkflowErrorEvent` and no output (research
  §9.10).
- **Alternatives**: `Lockstep` execution so the watch token reaches executors (couples the
  backstop to an execution mode); a separate output per skip reason (FR-048 asks for one typed
  outcome).

## R5. Writer client (FR-009, FR-013; lab-radio §3.4, §3.5 "Service lifecycle")

- **Decision**: live mode builds
  `new ChatClient(modelFile, new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint =
  <base>/v1, NetworkTimeout = Timeout.InfiniteTimeSpan, RetryPolicy = new ClientRetryPolicy(0),
  Transport = new HttpClientPipelineTransport(http) }).AsIChatClient()`, where `http` comes from
  `IHttpClientFactory` with `Timeout` infinite. The `IChatClient`
  pipeline is `RecordingChatClient` → adapter (R12). The writer is
  `new ChatClientAgent(chatClient, instructions: <[system] section>, name: "labradio.writer")`
  wrapped with `.AsBuilder().UseOpenTelemetry().Build()`. Each item calls
  `RunAsync(<user message>, session: null, new ChatClientAgentRunOptions(new ChatOptions {
  Temperature = 0, Seed = 42, MaxOutputTokens = Writer:MaxOutputTokens }), token)`: `null`
  makes a new session per item. The retry is project code: one more attempt after
  `Writer:RetryDelay`, only for a timeout (an `OperationCanceledException` whose token is not the
  caller's) or a `ClientResultException` with `Status` 0 (no HTTP response); an HTTP status is a
  writer error. Every attempt runs under the per-item budget
  (`CancellationTokenSource(Writer:ItemBudget, TimeProvider)` linked to the news budget) and
  ends at `Writer:CallTimeout` on `TimeProvider`.
- **Rationale**: Read (M.E.AI.OpenAI 11.0.1 at `dotnet/extensions` `v11.0.1`; OpenAI 2.15.0;
  System.ClientModel 1.16.0): the default retry policy retries 3 times and the default network
  timeout is 100 s, both forbidden by constitution II; a network timeout throws
  `TaskCanceledException` not linked to the caller. Read (Microsoft.Agents.AI 1.29.0): a `null`
  session makes `ChatClientAgent` create a fresh `InMemoryChatHistoryProvider` session; run
  options fill unset fields from agent options; `PersistPartialMessagesOnCancellation` is
  `MAAI001` and is not set. `Seed` and `Temperature` repeat the G3 request (R8). The model id is
  the configured model file name; the server serves one model. Inferred, test-verified: a
  refused connection surfaces as `ClientResultException` with `Status` 0 (a fake-server test
  pins it before the retry rule is written).
- **Alternatives**: a plain `HttpClient` writer as in G3 (no `ChatClientAgent`, the M1 MAF
  lesson); a retry on 5xx (FR-013 says transport error or timeout only).

## R6. Hard output-token cap (FR-009; lab-radio §12 "a hard `max_tokens`")

- **Decision**: three layers, no experimental API. (1) The request sets
  `ChatOptions.MaxOutputTokens`. (2) The model server starts with `--n-predict` equal to
  `Writer:MaxOutputTokens` (deploy, `deploy/README.md`); the server clamps any request above its
  own limit. (3) A board check sends a prompt that asks for a long reply and checks that the
  reply stops at the cap (`finish_reason` `length`, `completion_tokens` equal to the cap).
  Starting value 128 (R28). Decided 2026-12-15: layers (1) and (2) are the cap, enforced by the
  request field and the server-side `--n-predict` set at deploy; no experimental API, no `Patch`.
- **Rationale**: Read (OpenAI 2.15.0): `MaxOutputTokens` maps to `MaxOutputTokenCount`, written
  as `max_completion_tokens`; `max_tokens` comes only from an internal deprecated field. Read
  (llama.cpp master sources, fetched): no `max_completion_tokens` is parsed, so the request
  field may be ignored. Stated (llama.cpp server source, recalled, not yet run): a request whose
  limit exceeds the server's `--n-predict` is clamped with a warning; the board check verifies
  it. 128 tokens at about 20 tokens/s decode (Internal lab measurement) is 6.4 s, below the 8 s
  call timeout, so a runaway reply ends by the cap, not by the timeout.
- **Alternatives**: `ChatOptions.RawRepresentationFactory` with
  `ChatCompletionOptions.Patch.Set("$.max_tokens")` (`SCME0001`, needs `<NoWarn>`; lab-radio §3.5
  forbids an experimental API unless needed); relying on the request field alone (unproven).

## R7. Reasoning check and thinking off (FR-011, FR-044, US6 scenario 1)

- **Decision**: a reply is a writer error when any message content is a `TextReasoningContent`
  with non-blank text, or when `AgentResponse.Text` holds one of the markers `<|think|>`,
  `<|channel>`, `<channel|>`, `<|turn>`, `<turn|>`, `<think>`, `</think>`, `<thinking>`,
  `</thinking>`, `<start_of_turn>`, `<end_of_turn>` (ordinal, case-insensitive). The model server
  starts with `--reasoning off` and `--reasoning-format deepseek` (thoughts, if any, go to
  `reasoning_content`, which the adapter reads). The fixture test of FR-044 runs a
  `ChatClientAgent` over the real adapter against a fake model server whose reply carries
  `reasoning_content`, and expects the writer error. Board check: `/apply-template` with the
  writer's messages and no template arguments, compared with the same request plus
  `chat_template_kwargs: {"enable_thinking": false}`; pass when both renders are byte-identical
  and hold no `<|think|>`; then 10 writer calls with 0 reasoning replies.
- **Rationale**: Read (`OpenAIChatClient.cs` at `v11.0.1`): the non-streaming path reads
  `$.choices[0].message.reasoning_content` through `JsonPatch` and adds `TextReasoningContent`;
  the adapter does this, so no `SCME0001` suppression is needed. Read (M.E.AI.OpenAI 11.0.1):
  `ChatOptions.AdditionalProperties` are not copied into the request, so a per-request
  `enable_thinking` needs an experimental patch; a start flag needs nothing. Internal lab note:
  Gemma 4 GGUFs think by default; `--reasoning off` gave a byte-identical render to the
  per-request argument on one build class; the board's build is not yet checked (Board check).
  The marker list is the G3 reply check.
- **Alternatives**: `--chat-template-kwargs '{"enable_thinking":false}'` (exists, but its render
  was not compared; the board check may switch to it if `--reasoning` is missing on the board
  build); `--reasoning-budget 0` (not verified anywhere).

## R8. Writer prompt file, hash and request layout (FR-010, SC-016)

- **Decision**: `src/LabRadio.Director.Host/Writer/writer-v2-title.txt` is a byte-identical copy
  of the G3 frozen T prompt (the one file the plan directs to be written again from the spike),
  embedded as a resource. `WriterPrompt.Sha256` is the constant
  `08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c`, copied from the G3 record.
  The hash is over the raw resource bytes, before any line-ending change; `.gitattributes` adds
  `src/LabRadio.Director.Host/Writer/*.txt text eol=lf`. Parsing: CRLF→LF after hashing; lines
  before `[system]` are not sent; `[system]` up to `[user]` (trimmed) is the agent's
  `instructions` and becomes the system message; `[user]` (trimmed) with `{title}` replaced is the
  user message. A start-up check verifies the hash (R25). A test with a synthetic title and a
  fake model server pins the request body the adapter sends: exactly two messages, system then
  user, with the parsed texts; `temperature` 0; `seed` 42; the token-cap field; no
  `chat_template_kwargs`; no tools. Its expected values are literals in the test.
- **Rationale**: Read: the spike hashes `File.ReadAllBytes` and replaces CRLF only after the
  hash; its request is system + user, `temperature 0`, `seed 42`, `max_tokens 200`,
  `chat_template_kwargs.enable_thinking=false`, one new message list per item. Recomputed now:
  the spike file hashes to the value above and holds 0 CR bytes. Read (Microsoft.Agents.AI
  1.29.0, M.E.AI 11.0.1): agent instructions reach the adapter as `ChatOptions.Instructions`,
  which becomes a leading system message. Two deliberate differences from G3: thinking off moves
  from the request to the server flag (R7; the board render check proves equal renders), and the
  cap is 128, not 200 (R6; no G3 brief exceeded 25 tokens, Internal lab measurement). Whether the SDK serialises a message
  `content` as a string or as one text part is checked in the test; the server renders both the
  same (Inferred; covered by the render check).
- **Alternatives**: hashing the sent text instead of the file (then the constant could not be
  copied from the G3 record); `-text` in `.gitattributes` (would let a CRLF edit in; `eol=lf`
  normalises it and the hash test still catches any byte change).

## R9. Writer input (FR-008; lab-radio §3.3 "News items")

- **Decision** (Decided 2026-12-15): `WriterInput.Build(item)` sends the title alone (form T).
  The writer input text is the rendered user message: the `[user]` section of the frozen T
  prompt with `{title}` replaced, `Title: <title>` (data-model.md `WriterInput`); the gate's
  source set is the title. The dateline strip and the lead cut are not
  built in M1: they are built only if the G3 counted run picks form F, and the spec is then
  amended. No lead-cut code, test or fixture is planned (SC-016 keeps its source and prompt-hash
  cases).
- **Rationale**: lab-radio §3.3 "News items": the Mainichi leads leave no complete sentence, and
  the frozen T prompt takes `{title}` only (FR-008, FR-010).
- **Alternatives**: sending a cut lead with the T prompt (changes the frozen prompt and its
  hash, FR-010); building the strip and cut unused (dead code).

## R10. Restatement gate (FR-014 to FR-017, SC-003; lab-radio §3.4)

- **Decision**: one `RestatementGate.Check(brief, sourceTexts)` → `GateCheck`, the source name
  and the feed host bound at construction; `GateCheck.ToResult(programme_id, feed_id, at)` makes
  the `GateResult` row that `GateResultLog` appends. Rules run in the order empty, number, name,
  overlap; the first failure is the reported rule and token; the overlap score (longest shared
  run) is always reported.
  - **Normaliser** (shared): NFKC; U+2019, U+2018, U+02BC → `'`; macron fold (decompose, drop
    U+0304, recompose); a word is a run of letters, digits, combining marks, `'`, `.`, `-`; split
    after a dot that follows two or more letters and precedes a letter; split hyphens (each part
    keeps its own capital flag); trim; lower case; strip possessive `'s` and a trailing `'`;
    remove dots; fold month abbreviations to month names.
  - **Numbers**: digits (commas removed, decimals), number words with `and` and scales, `a
    hundred`/`a dozen`, magnitudes (words, `bn`/`mln`-style abbreviations, attached `K`/`M`/`B`,
    lower-case `m`/`b` only after a currency sign), ordinals (suffix and words, as cardinals),
    clock times (kind Time, minutes after midnight; never equal to a plain value). Currency signs
    and unit words are ignored. A bare `one` (no scale, article, unit, `%` or currency) is exempt;
    digit `1` and `first` are not: `first` is 1 and passes only when a source value is 1
    (FR-015). Every non-exempt output value must be a source value of the same kind.
  - **Names**: candidates are capitalised output parts not on the stop list, sentence-initial
    ones included; pass when in the normalised source set (with alias expansion: a row joins the
    source set when one of its forms appears in the source as a run whose first part is
    capitalised). Any output part whose normal form is a non-stop word of the feed's
    `source_name` or its domain (the configured feed host, with and without dots, and its first
    label) fails as `name`, whatever its case and even when it is in the source set.
  - **Overlap**: name forms removed from both sides (they neither count nor break a run); the
    longest common run of normal forms against each source text separately; fail at 8 or more.
  - **Empty**: blank or white-space text.
  - Each result is appended to `gate/gate-results.jsonl` with `programme_id`, `feed_id` and the
    time (FR-017).
- **Rationale**: lab-radio §3.4 and the G3 gate as measured; the behaviour is written again from
  the G3 record and the spec, not copied. The fold needs ICU (constitution IV); a test asserts
  `"Tōkyō"` folds to `"tokyo"` and fails under invariant globalisation.
- **Alternatives**: a stemmer for inflected names (not in lab-radio; G3 drops "Tickets" against
  "Ticket" on purpose).

## R11. Gate and selection data files (FR-005, FR-015, SC-003)

- **Decision**: three tracked, hand-written project files, embedded resources, `#` comment and
  SPDX header lines skipped on load: `Gate/Data/stop-list.txt` (function words, cardinal and
  ordinal number words, weekdays, months, `japan`, `japanese`; no place names), `Gate/Data/
  alias-table.txt` (` = `-separated forms, at least two per row; more than 20 rows or a one-form
  row stops start-up), `Source/Data/wire-credits.txt` (Kyodo, Kyodo News, AP, Associated Press,
  Reuters, AFP, Agence France-Presse, Jiji, Jiji Press, Bloomberg, Yonhap, Xinhua). Their entries
  are the G3 lists, which the gate was measured with; they grow by commit only. The feed's own
  credit (`Mainichi`) is part of the feed definition (R13). Licence: Apache-2.0 project files,
  covered by the existing `**` annotation in `REUSE.toml`; no third-party data.
- **Rationale**: lab-radio §3.2 "Wire copy" and §3.4 name a data file and a 20-row alias limit;
  embedding keeps the director's publish folder self-contained.
- **Alternatives**: files beside the executable (one more deploy step); configuration keys
  (lists are decisions, not machine values).

## R12. Record and replay (FR-038, US5, SC-009)

- **Decision**: two `IChatClient`s. `RecordingChatClient` (live), a `DelegatingChatClient`, passes
  the request to the adapter and appends one line to `replay/writer.jsonl` per answered call.
  `ReplayChatClient` (replay) implements `IChatClient` directly, with no inner client (Read:
  M.E.AI.Abstractions 11.0.1, the `DelegatingChatClient` constructor throws on a null inner
  client); it answers only from that file and never builds the adapter; a missing key throws
  `ReplayMissException`, which the news executor maps to a writer error. Replay key = lower-case
  hex SHA-256 over UTF-8 `<prompt sha256>\n<writer input text>\n<model file name>`. The record
  holds the key, prompt hash, input, reply text, reasoning text (if any), finish reason, model
  file name and time. On load the last record per key wins. The replay key is also the writer
  call's idempotency key: the retry of FR-013 reuses it (the chat route has no key field, so the key is logged and kept in the corpus and
  is not sent to the model server; Decided 2026-12-15). In replay mode the health wait of FR-012 is skipped (no server).
- **Rationale**: the M.E.AI pipeline pattern keeps `ChatClientAgent`, the reasoning check and the
  gate identical in both modes; the key has no `programme_id` or time (FR-038), so two
  preparations from the same items give the same briefs (SC-009).
- **Alternatives**: one file per key (loses the "every prompt and response" history); replay at
  the news-executor level (skips the agent and the adapter path that FR-044 exercises).

## R13. RSS 1.0 reader, item store and `item_id` (FR-001, FR-046, SC-019)

- **Decision**: `FeedReader` loads the body with `XDocument.Load(XmlReader.Create(stream, new
  XmlReaderSettings { DtdProcessing = Prohibit, XmlResolver = null }))`, ignores the content
  type, reads `rss:item` elements in the RSS 1.0 namespace (title, link, description, `dc:date`;
  `sy:updatePeriod` and `sy:updateFrequency` of the channel; `ttl` is RSS 2.0 and is read if
  present), collapses white space and stamps `feed_id`, `source_name` and `fetched_at`.
  `item_id` = `rdf:about`, else `link`, parsed as an absolute URI with scheme and host lower case
  and the fragment removed; an item without one is skipped. The store
  (`source/<feed_id>/items.json`, atomic) merges by `item_id` (first copy kept) and serves
  `LatestItems(feed_id)` and `GetItem(item_id)`. The feed definition `MainichiFeed` holds
  `feed_id` `mainichi-en`, `source_name` `The Mainichi` and own credit `Mainichi`; it references
  the fetch-interval constant of `FetchEtiquette` (R14) and does not hold it; the URL comes from
  configuration (R28). A store that does not parse, or holds a record with a missing required
  field, is renamed aside on any read to `items.json.bad-<yyyyMMddTHHmmssfffZ>` (UTC); one error
  log names its state-root-relative path and the store is empty (FR-041). Reads and merges share
  one lock, so a reader never renames a store that a merge has just written.
- **Rationale**: lab-radio §3.5 "Source" and §4.1: RSS 1.0 served as `text/html`. No RSS 2.0
  path in M1 (spec). The URL is an endpoint (constitution IV); the name, credit and interval are
  decisions of lab-radio §3.2.
- **Alternatives**: `System.ServiceModel.Syndication` (a new package; its RSS 1.0 support is
  partial (Inferred)); hashing the link into a short id as G3 did (FR-001 makes the canonical
  link the id).

## R14. Fetch etiquette provider and per-host state (FR-002 to FR-004, SC-006)

- **Decision**: one `FetchEtiquette` per host, used by the source service for both the feed and
  `robots.txt`. Fixed rule values are policy constants (FR-002, FR-039), one constant each in the
  etiquette type: interval 180 min, floor 30 min, jitter ±10 %, `Retry-After` cap 24 h, backoff
  cap 24 h, 20 requests per UTC day per host, robots cache 24 h. Plan values are configuration
  (R28). Rules:
  - one `SemaphoreSlim(1)` per host; `User-Agent: LabRadio/<major.minor.patch>
    (+<info-url>)`, the version from the assembly version with no `+<commit>` suffix, the
    comment left out when the info URL is unset;
  - `SocketsHttpHandler { AutomaticDecompression = GZip, AllowAutoRedirect = false }` (sends
    `Accept-Encoding: gzip`), the primary handler of a named `IHttpClientFactory` client
    registered in `DirectorApp.cs`; tests change only its
    `SslOptions.RemoteCertificateValidationCallback` (a thumbprint pin of the fake feed server's
    certificate); `HttpClient.Timeout` infinite; each request, headers and body, ends at
    `Feed:RequestTimeout` on `TimeProvider`;
  - redirects followed by hand up to `Feed:RedirectLimit`, only to `https` on the same host;
    another host or a longer chain is an error (no URL that is not a feed); each hop counts
    against the daily cap;
  - body read through a counting stream; more than `Feed:MaxBodyBytes` decompressed bytes is an
    error (FR-004);
  - `If-None-Match` / `If-Modified-Since` from stored validators; 304 leaves the store unchanged;
  - next fetch = last attempt + the interval, where interval = base (180 min) × uniform(0.9, 1.1)
    from an injected `Random`, then clamped to at least the 30 min floor, the feed's `ttl` and
    its `syn` period, so the floors always hold (Decided 2026-12-15);
  - every next-fetch wait (jittered interval, backoff or `Retry-After`) is raised to the largest
    of the 30 min floor, the feed's `ttl` and its `syn` period: the next fetch waits
    max(wait, 30 min, `ttl`, `syn` period) (Decided 2026-12-15; lab-radio §3.2 says "never
    below 30 min" and "honour `Retry-After`" without saying which wins; both are minimums, so
    the largest satisfies all). The 24 h caps apply to `Retry-After` and the backoff before
    the floors;
  - whenever the cap stops an attempt (before its first request, after the robots.txt request
    or after a redirect hop), the next fetch is the later of the next UTC midnight and the normal next fetch
    (attempt time + the jittered interval, raised to the floor, `ttl` and `syn` period), stored
    as `next_fetch_at` (spec Clarifications, fetch cap);
  - `Retry-After` (seconds or HTTP-date) → wait it, capped at 24 h; any other error (status,
    transport, timeout, size, redirect) → double the current interval up to 24 h; reset after a
    success;
  - 403 or 451 → `stop_reason` stored, source stopped, one error log line; kept across restarts
    (cleared only by deleting the host's state file, contracts/state-root.md);
  - the daily count is checked and increased, and the state file written, before each request.
  State: `source/hosts/<host>.json` (atomic). `feed_floor` keeps the larger of the last parsed
  body's `ttl` and `syn` period (0 when absent), so the floors still hold after a 304, an error
  or a restart.
- **Rationale**: lab-radio §3.2 and research §8.6; constitution VI asks for one provider per
  source with a test per rule. The same-host redirect rule keeps the per-host cap and the "only
  feeds" rule true.
- **Alternatives**: `Microsoft.Extensions.Http.Resilience` (retry and backoff policies, but not
  the cap, stop and robots rules; a new package for a part of the job); following redirects to
  other hosts with separate state (no M1 feed needs it; Mainichi does not redirect, research
  §8.6).

## R15. robots.txt (FR-002, SC-006)

- **Decision**: a small own parser of RFC 9309: groups of consecutive `user-agent` lines; the
  group for the product token `LabRadio` (case-insensitive) wins, else `*`; longest matching
  `allow`/`disallow` path wins, `allow` on a tie; `*` and `$` in patterns; comments and unknown
  lines ignored; an empty pattern ignored. Fetched from `/robots.txt` at the feed URL's scheme and
  authority (host and port) under the same etiquette, cached 24 h in the host state. 4xx → no rules (allow); 5xx, transport error or
  timeout → complete disallow until the next read. The feed path is checked before each feed
  request.
- **Rationale**: Stated (RFC 9309, research §8.6): 4xx = unavailable, 5xx = unreachable,
  at most 24 h cache, at least 500 KiB parsed (the size cap's lower bound, R28). About 100 lines;
  no package row (L.7) and no dependency to review.
- **Alternatives**: a robots package (a THIRD-PARTY-NOTICES row and a supply-chain review for a
  short parser).

## R16. Select (FR-005 to FR-007)

- **Decision**: `Select` reads `LatestItems(mainichi-en)` and the aired set (`item_id`s in
  `ref_ids` of `ended` records with outcome `played` under a scheduled `programme_id`, R22); a
  development run reads the played set of all runs instead; drops wire copy (lead dateline place
  or bracketed credit, or a bracketed or dateline credit in the title, matching a wire token as
  a whole word; a bracketed lead credit that is not the own credit), repeats, items older than
  `Feed:MaxItemAge` (from `published_at`, else `fetched_at`, against now) and, for a scheduled
  programme, aired items (a development run drops none, and puts the items that no run has played
  before the played ones); orders by `published_at` (else `fetched_at`) newest first, then by feed
  order; sends at most 8, also when the list is empty; when `FetchState.stop_reason` of the feed
  host (read through `FetchStateStore`) is set, sends an empty list; catches every exception and sends an empty list.
- **Rationale**: lab-radio §3.5 "Item routing". Newest first is the news order for a daily
  bulletin (Inferred); FR-007 asks only for a fixed order.
- **Alternatives**: feed order (equal for Mainichi, which lists newest first (Inferred), but not
  stated by the provider).

## R17. News executor (FR-012, FR-018, FR-019, FR-021, FR-022, FR-024, FR-047)

- **Decision**: one handler under a `CancellationTokenSource(Programme:NewsBudget,
  TimeProvider)`:
  1. speech not ready (R19) → fallback path, reason `speech_unavailable`;
  2. live mode: poll `GET <writer base>/health` every `Writer:HealthPollInterval` until 200 or
     `Writer:HealthWait` → else fallback, reason `writer_unavailable`;
  3. per item in order: writer call (R5) → reasoning check (R7) → `Brief` (host stamps
     `item_id`) → gate (R10); on the first pass, `speak` and download the date line and the
     attribution (a failure → fallback, reason `continuity_failed`); then `speak` and download
     the item (a failure drops it; so does a reply with `seconds` ≤ 0 or above
     `Speech:SegmentLimit`, R19); if the summed `seconds + EntryGap` of date line,
     attribution, kept items and this item is 60 or more, discard it and stop; stop at 5 items;
  4. end: at least 1 item → ready (scheduled run: store the last good bulletin, R18); 0 items →
     fallback, reason `no_items` (empty list) or `all_items_dropped`; budget expiry stops the
     loop and ends as in step 4 with the items done so far, reason `budget_exhausted` when none;
     an `OperationCanceledException` caught while the news-budget token is cancelled is budget
     expiry (the news-budget token is checked first);
  5. a caught exception (any type, including an `OperationCanceledException` when neither the
     run token nor the news-budget token is cancelled) → fallback, reason `executor_failed`.
     Only a cancelled run token propagates.
  The fallback path calls the one last-good-bulletin function (R18), which returns fallback or
  omitted. The date line is "Here is the news from Japan of <weekday>, <month> <ordinal day in
  words>." from `start_at` in the configured zone; the attribution is "From The Mainichi.".
- **Rationale**: lab-radio §3.5 "Workflow shape" and "Item routing"; the cap counts seconds
  known only after `speak`, so an item over the cap is voiced and then discarded (its WAV stays
  cached). G4: a call timeout arrives as an `OperationCanceledException` with the run
  token not cancelled.
- **Alternatives**: estimating seconds from word count before `speak` (FR-021 counts rendered
  seconds); stopping without a result on budget expiry (FR-022 forbids it).

## R18. Last good bulletin (FR-023, FR-024, SC-007)

- **Decision**: `news/last-good-bulletin.json` (atomic) holds `build_time`, `programme_id`,
  date-line text, `source`, the English item texts, `ref_ids` and the rendered news entries
  (`kind`, `audio_key`, `seconds`, display text, credit, `ref_ids`). One function
  `LastGoodBulletin.Resolve(freshFailureReason, now)`: when the file exists, `now - build_time`
  is at most 48 h and every entry's WAV is in `audio/` with a valid RIFF size → `SegmentResult`
  fallback with the stored entries and their own date line; else omitted. Only a scheduled
  run that ends ready writes it. Its `audio_key`s are the pinned set that a later pruning step
  must keep (contracts/state-root.md).
- **Rationale**: lab-radio §3.3 "Segment fallback" and §3.5 (one function, wrapped by the M5
  loader). With the speech host down, the WAVs must already be in the director's state root.
- **Alternatives**: re-downloading on fallback (fails exactly when speech is down).

## R19. Speech readiness, calls, downloads and the phrase index (FR-018, FR-020, FR-047)

- **Decision**: reuse the M0 `SpeechClient` (one retry, same key, `CallBudget`) and
  `AudioDownloader` (`.part`, checks, rename, one retry, never a second `speak`). Readiness at
  the start of preparation: `GET /speech/.well-known/agent-card.json` with the control token on
  the `speech-download` client, ending at `Speech:DownloadTimeout` on `TimeProvider` (the
  client has no timeout of its own); 200 = ready. `phrases/index.json` (atomic) maps a
  continuity text to `{id, seconds}`; every continuity `speak` that ends with a stored WAV updates
  it; a lookup succeeds only when the WAV is in `audio/`. A `speak` reply with `seconds` ≤ 0 or
  above `Speech:SegmentLimit` is a failed `speak` (FR-018): an item drops, a date line or
  attribution gives `continuity_failed`, an ident or sign-off falls back to the phrase index.
- **Rationale**: lab-radio §3.5 "Service lifecycle" and §5.2; the M0 code already implements the
  download rules; the card route needs the token and no new speech route.
- **Alternatives**: a `/health` route on the speech host (a speech-host change for one probe).

## R20. RunningOrderExecutor and the running order file (FR-025 to FR-027, FR-030)

- **Decision**: one handler under `CancellationTokenSource(Programme:RunningOrderBudget,
  TimeProvider)` with a catch-all → `skipped`, `running_order_failed`. News omitted →
  `skipped`, `news_omitted` (before any ident work, so a missing ident cannot change the reason).
  Else the ident and the sign-off: `speak` when speech is ready, else (or on failure) the phrase
  index; no ident → `skipped`, `ident_unavailable`; no sign-off → left out. Entries: index from
  0; unit 0 ident; unit 1 date line, attribution, first item; unit k each further item; last
  unit sign-off; `gap_after` = `Programme:EntryGap` for every entry except the last (0);
  `gain_db` = `Playback:Gain:Speech`. The file `running-orders/<programme_id>.json` is written
  atomically; then the outcome `written`.
- **Rationale**: lab-radio §3.3 "Segment fallback", §5.4 units; the last entry's gap would only
  shorten the fit of the sign-off.
- **Alternatives**: a separate continuity executor (merged in lab-radio 2.8.0).

## R21. Playout (FR-028 to FR-031, FR-045, SC-002, SC-010, SC-019)

- **Decision**: a `BackgroundService` that takes `programme_id`s from an in-process channel
  (one producer: `PreparationRunner` writes the `programme_id` of each `written` outcome, for a
  scheduled and a triggered run alike) and, at start, from every running-order file whose
  programme is not terminal while the programme gate, held from host start, stays held; it releases
  the gate once, when its start-up scan adopts nothing (before its start returns), when the scan
  fails with nothing adopted (the `finally` of `PlayoutService.StartAsync`) or when it has ended
  the adopted programmes (R24). Per programme:
  1. a programme-level record exists → nothing; the file found after `hard_out_at` with no
     record → programme-level `hard_out`; with some records → one `skipped` record per
     unrecorded entry (reasons of step 6 and FR-029, else `hard_out`), no programme-level record;
  2. wait until `start_at` (`TimeProvider`); entries with any record are done (idempotency);
  3. units in order; before each unit: lead-in due when no entry has played in this session or
     the idle gap since the last entry ended (planned gaps included) is at least
     `Playback:IdleGapLimit`; a limit of 0 makes it due before every entry. In the fit sum, the
     lead-in of a later entry of the unit is due when the previous entry's `gap_after` is at
     least `Playback:IdleGapLimit`; fit (FR-029, Decided 2026-12-15): for each entry of the unit,
     playout counts its play limit (lead-in when due + `seconds` + `Playback:Margin`) plus its
     `gap_after`; the unit plays only when now + that sum ≤ `hard_out_at`. No entry can then end
     after `hard_out_at`, player start-up included (about 0.5–0.8 s, Internal lab measurement,
     is inside the margin);
  4. before the ident: when the ident unit plus the first news unit do not fit → programme-level
     `hard_out`; the readiness probe is the lead-in played alone (one `PlayAsync` of the
     `SilenceWav` file with `seconds` = lead-in and `leadIn` zero), limit lead-in + margin;
     `Playback:LeadIn` is at least 0.1 s (M1 range, contracts/configuration.md), so the probe
     always starts the player; a failed probe is retried every
     `Playback:ProbeInterval` until that fit fails → programme-level `sink_unavailable`. Playout
     probes only after the wait for `start_at` of step 2. The probe is not an entry: it writes no
     as-run record and does not count as a played entry in step 3, so the first entry still gets
     its lead-in;
  5. after a played entry: wait `gap_after`; a failed entry (`player_failed`) → the rest of its
     unit `skipped` `unit_incomplete`; then playout keeps probing as in step 4 before each
     remaining unit while some remaining unit fits; when none fits, the remaining entries are
     `skipped` `sink_unavailable`;
  6. when the ident entry does not play (it fails, or is skipped), every remaining entry of the
     programme is `skipped` with reason `ident_unavailable`: news never airs without the ident
     (constitution VI; Decided 2026-12-15);
     a unit that does not fit → each entry `skipped` `hard_out`; a skipped or incomplete first
     news unit → every later news unit skipped with the same reason; the sign-off plays only
     after a content unit played and when it fits, else `skipped` with the content skip's
     reason (`hard_out`, `sink_unavailable`, or `unit_incomplete` after a broken first news
     unit; Decided 2026-12-15);
  7. restart: a unit whose first entry has a record and a later one has none → the rest
     `unit_incomplete`; a unit with no record plays from its start under the fit check;
  8. each play: `IAudioPlayer.PlayAsync(path, seconds, volume, leadIn)` with
     `volume = 10^(gain_db/20)` (`pw-play --volume`) and `leadIn` the lead-in played
     immediately before the entry (`Playback:LeadIn` when due by step 3, else zero). As in M0,
     the player plays the `SilenceWav` file of that length and then the entry, two `pw-play`
     runs inside one call, so one limit covers both and no margin is counted twice. M0's
     combined limit is unchanged (Decided 2026-12-15): the play is ended when it has not
     finished by `leadIn` + `seconds` + `Playback:Margin`, and the margin keeps its M0 meaning.
  `PwPlayPlayer` no longer takes the lead-in length at construction (playout decides per play
  whether it is due) and gains the volume argument;
  `IAudioPlayer`, `IProcessRunner`, `ProcessRunner`, `SilenceWav` and `NoAudioPlayer` move to
  `Playout/`. On SIGTERM the stopping token kills the child and the entry is recorded `failed`,
  `shutdown`, with a non-cancellable write.
- **Rationale**: lab-radio §3.5 "Playout", §5.4; Internal lab note (PipeWire 1.0 source): `pw-play
  --volume` is linear and a negative value becomes 1.0, so gain ≤ 0 keeps the volume in (0, 1].
  The M0 limit rule (lead-in + seconds + margin) bounds a play that hangs when the sink disappears (spec assumption; board
  check).
- **Alternatives**: one `pw-play` per unit with a joined WAV (changes files at air time); keeping
  the M0 fixed lead-in length in the player (the probe and the idle rule decide it per play);
  a separate player call for the lead-in (a second margin, and a gap between the two calls).

## R22. As-run log service (FR-032, FR-006, SC-002)

- **Decision**: `AsRunLog` (singleton, owned by playout; the only writer) appends to
  `as-run/as-run.jsonl` under a lock: one JSON line, `\n`, `Flush(true)`; if the file does not end
  with `\n` (a torn last line), it writes `\n` first. `RecordProgrammeSkip` refuses a second
  programme-level record and refuses one when the programme has entry records (one or the
  other, never both). `AsRunReader` reads the file, skips a line that does not parse (logged),
  tolerates unknown fields, and answers: records of a programme, terminal programmes, played
  `item_id`s of all runs, and aired `item_id`s (played by scheduled programmes only; a development
  id is the day's id plus a sequence number). `scheduled_at` is the programme's `start_at`; `at` is the write time.
- **Rationale**: lab-radio §3.5 "As-run log"; constitution I (one writer). Flushing each line
  keeps the idempotency set true after a power cut (the fsync of `started` is M5).
- **Alternatives**: one file per programme (the reader for "aired" would scan many files).

## R23. Clocks, programme ids and the scheduler (FR-033 to FR-035, SC-008, SC-019)

- **Decision**: `ProgrammeClock` converts the configured local `OnAirStart`, `OnAirEnd` and
  `SlotTime` on a local date to UTC with `TimeZoneInfo.FindSystemTimeZoneById(<IANA id>)` (ICU).
  An invalid local time (DST gap) moves forward by the gap (the difference of the two offsets);
  an ambiguous one (overlap) takes the first occurrence (the earlier UTC instant). The rule
  applies to the slot and to `hard_out_at` (= `OnAirEnd`). `programme_id` = `yyyy-MM-dd` of
  `start_at` in UTC; a development id is `<day's id>.<n>`, n from 1, one more than the highest n
  in the running-order files and as-run records of that day; a triggered run reads and writes no
  preparation counter. The scheduler (a
  `BackgroundService`): for the programme of the current local on-air day, if terminal or a
  running order exists → next day; wait until `start_at - PreparationLead`; take the programme
  gate (R24); `missed_slot` (checked by `PreparationRunner`, for scheduled and triggered runs)
  when now + `PreparationLead` > `hard_out_at - Programme:MinimumLength` (also after
  `hard_out_at`); read `programmes/<programme_id>.preparation.json`: `starts` 2 →
  `preparation_failed`; else write `starts + 1`, then run (R4). Delays use
  `Task.Delay(…, TimeProvider, …)`.
- **Rationale**: lab-radio §3.5 "Clocks" and §12 "Time zone"; ICU is on (constitution IV). The
  counter is written before the run, so a crash during the restart run leaves 2.
- **Alternatives**: `NodaTime` (a package for two conversion rules); a `programme_id` from the
  local date (FR-034 says UTC date of `start_at`).

## R24. Development trigger and the programme gate (FR-037, SC-018, SC-019)

- **Decision**: `POST /control/prepare` (contracts/control-routes.md): control token, loopback
  remote address only (a missing remote address gives 403), refused outside the on-air hours, refused as busy while the programme
  gate is held, that is while a programme is being prepared, waits to air (running order
  written, before `start_at` or before the probe passes) or is airing (FR-037). The gate is one
  in-process lock that starts held at host start; playout releases it when its start-up scan
  adopts nothing (before its start returns) or has ended the adopted programmes. After that it is
  held from the start of a preparation until playout ends the programme (or a skip is recorded);
  a scheduled preparation awaits it. A
  triggered run uses a development id, `start_at` = now and the day's `hard_out_at`, the same
  workflow and playout, and never writes the last good bulletin. `PreparationRunner` owns a
  triggered run's task and links its token to `IHostApplicationLifetime.ApplicationStopping`:
  SIGTERM cancels the run, and the host stop waits for its task (FR-045). `POST /control/prepare` replaces the
  M0 route `POST /control/ident` (Decided 2026-12-15), which is removed: it opens the sink outside playout (FR-031), and M0 named it
  the first part of this trigger (M0 contracts/speech-http.md).
- **Rationale**: FR-037; constitution I (playout is the only component that opens the sink).
- **Alternatives**: keeping `/control/ident` through playout (a second path into the as-run log
  for a non-programme entry).

## R25. Start-up checks (FR-010, FR-030, FR-036, SC-003, SC-016, SC-017)

- **Decision**: options validation (exit 78 through the M0 `StartupExit`) covers every key, the
  budget-sum invariant (`PreparationLead` > `NewsBudget` + `RunningOrderBudget`), a positive
  gain, and the cross-checks of contracts/configuration.md. A first hosted service then runs the
  checks that read data: the prompt hash, the alias table (≤ 20 rows, ≥ 2 forms each), the stop
  list and wire list load, and the clock sync. Clock sync: on Linux, `ITimeSyncProbe` runs
  `timedatectl show --property=NTPSynchronized --value` (output `yes`) every
  `Clock:SyncPollInterval` until `Clock:SyncWait` → else `StartupCheckException`. On other
  operating systems a probe that reports "not checked" and logs the OS name (Complexity
  Tracking). Tests use a fake probe and a fake clock. The hosted service runs before the source
  and the scheduler start, so nothing is scheduled earlier.
- **Rationale**: lab-radio §3.6 "Deploy": a user unit cannot wait for `time-sync.target`.
  `NTPSynchronized` reports the kernel's synchronised flag for timesyncd and chrony alike
  (Inferred from systemd-timedated; Board check). `IProcessRunner` gains one method that returns
  standard output (bounded to the policy constant 4096 characters in `ProcessRunner`, FR-039).
- **Alternatives**: P/Invoke `adjtimex` (native interop for one flag); the timesyncd flag file
  (works only with timesyncd).

## R26. Storage (FR-041, SC-018)

- **Decision**: `AtomicFile.WriteAsync(path, bytes)`: write `<name>.tmp` in the same folder,
  `Flush(true)`, `File.Move(overwrite: true)`; `.tmp` files are deleted at start-up with the M0
  `.part` cleanup. JSON: `System.Text.Json`, snake_case names, string enums in snake_case,
  unknown fields ignored, one options instance per project. JSONL: append, `\n`, `Flush(true)`;
  readers skip an unreadable line. A record with a missing required field is unreadable, read
  through one strict reader; an unreadable JSON file is a whole-file failure, and the item store
  is renamed aside (R13). A test cuts a write (a stream that throws) and finds the old
  file whole; another reads a record with an unknown field.
- **Rationale**: rename is atomic on one POSIX file system (Stated); .NET has no folder fsync, so
  a power cut can lose the rename but not corrupt the file (Inferred; accepted for M1).
- **Alternatives**: SQLite (decided against, lab-radio 2.9.0).

## R27. Telemetry (FR-040, SC-018)

- **Decision**: the director adds the `Microsoft.Agents.AI.Workflows` source to its list (a
  library name, outside the literal rule); the workflow is built `WithOpenTelemetry()`; the
  writer agent uses `UseOpenTelemetry()` (default source already listed; the experimental
  `DefaultSourceName` is not read). The host starts one activity `prepare_programme` (source
  `labradio.director`) tagged `programme_id` around `RunStreamingAsync` and the event loop; the
  run loop starts inside it, so `workflow.session` → `executor.process` → writer `invoke_agent`
  and `chat`, A2A and HTTP spans are its children; `sessionId: programme_id` adds `session.id`.
  Playout starts `air_programme` tagged `programme_id`. Logs: `ILogger.BeginScope` with
  `programme_id` and `OpenTelemetryLoggerOptions.IncludeScopes = true` in `ServiceDefaults`.
- **Rationale**: Read (Workflows 1.29.0): workflow telemetry is off without `WithOpenTelemetry`;
  the run loop is started by `Task.Run` inside `RunStreamingAsync`, so `Activity.Current` and the
  logger scope flow into handlers. A trace carries `programme_id` on its root span.
- **Alternatives**: a baggage-to-tag `BaseProcessor<Activity>` on every span (more code; the
  root tag and `session.id` meet FR-040).

## R28. Configuration and numbers (FR-036, FR-039)

- **Decision**: every new key is required except `LabRadio:Feed:InfoUrl`; ranges and starting
  values are in [contracts/configuration.md](contracts/configuration.md). Starting values
  (the first board deploy's untracked environment file; the tracked sample keeps placeholders,
  AGENTS.md 9.2; never code defaults), each with its reason:

  | Value | Start | Reason |
  |---|---|---|
  | Preparation lead | 15 min | above news + running-order budgets (13 min) with 2 min spare |
  | News budget | 10 min | a normal run is about 1.5 min (8 writer calls at 0.85–1.6 s, 5 `speak` calls of about 12 s at RTF about 1, Internal lab measurement); room for the health wait and retries |
  | Running-order budget | 3 min | two `speak` calls (usually cached) within `CallBudget` plus downloads |
  | Per-item writer budget | 20 s | spec (G3, G4) |
  | Writer call timeout | 8 s | 5× the slowest board call (1.6 s, Internal lab measurement); two attempts plus the delay fit in 20 s; above 6.4 s for 128 tokens |
  | Writer retry delay | 1 s | one short pause before the single retry |
  | Writer max output tokens | 128 | 5× the longest G3 brief (25 tokens, Internal lab measurement) |
  | Writer health wait | 60 s | over 3× the model load time (16.5 s, Internal lab measurement) |
  | Writer health poll interval | 2 s | short against the wait |
  | Speech call timeout / budget | 30 s / 65 s | a 30-word item is about 11 s of audio, synthesised at RTF up to about 1.2 (Internal lab measurement); two attempts |
  | Speech download timeout | 10 s | a WAV of 12 s is under 1 MB on loopback |
  | Feed request timeout | 30 s | one small feed body |
  | Redirect limit | 5 | RFC 9309 asks for at least 5 redirects for robots.txt; one limit for both |
  | Feed size cap | 1 MiB | above the 500 KiB robots.txt minimum of RFC 9309; a 20-item RDF feed is far smaller (Inferred) |
  | Item age limit | 36 h | one day of items plus missed fetches |
  | Clock-sync bound / poll | 5 min / 5 s | boot-time synchronisation normally ends within a minute (Inferred) |
  | Minimum programme length | 2 min | ident (about 4 s, Internal lab measurement) + first news unit (about 20 s) + lead-in, gaps and player start, with margin |
  | Entry gap | 0.5 s | a short pause; 7 news entries cost 3.5 s of the 60 s cap |
  | Probe interval | 30 s | the hard out is the end of the on-air window |
  | Idle-gap limit | 2 s | above one gap plus player start (about 0.5–0.8 s, from the M0 ident timing, Internal lab measurement); the board check may set 0 |
  | Play margin / lead-in | 5 s / 0.7 s | M0 board values; the play limit is lead-in (when due) + seconds + margin, as in M0 |
  | Speech segment limit | 60 s | the 60 s cap of the segment; a longer reply is a failed `speak`; the tracked sample holds the placeholder `<duration>` (AGENTS.md 9.2) |
  | Speech gain | 0 dB | M0: audible only at stream volume 1.0 at the default sink level |

  Budget-sum check: 900 s > 600 s + 180 s = 780 s. Values that lab-radio fixes are policy constants, not keys
  (FR-039; Decided 2026-12-15), one constant each in the owning type: the etiquette values of
  FR-002 (R14), the 48 h fallback age (R18), 5 items and the 60 s cap (R17), 8 items (R16), the
  8-word overlap (R10) and the 20 alias rows (R11).
- **Rationale**: constitution IV; lab-radio §12 "Budgets and timeouts".
- **Alternatives**: code defaults (forbidden by constitution IV and AGENTS.md 9.4).

## R29. Packages and notices (L.7)

- **Decision**: `Directory.Packages.props` adds `Microsoft.Agents.AI.Workflows` 1.29.0 and
  `Microsoft.Extensions.AI.OpenAI` 11.0.1; its transitive `OpenAI` 2.15.0, `System.ClientModel`
  1.16.0 and `System.Memory.Data` 10.0.10 are not pinned (Read: nuspecs). `Microsoft.Extensions.AI`
  11.0.1 comes with `Microsoft.Agents.AI` 1.29.0 since M0 and is not yet listed.
  `THIRD-PARTY-NOTICES.md` already lists Workflows and M.E.AI.OpenAI; the same commit adds rows for
  `OpenAI` 2.15.0 (MIT), `System.ClientModel` 1.16.0 (MIT), `System.Memory.Data` 10.0.10 (MIT) and
  `Microsoft.Extensions.AI` 11.0.1 (MIT), which ship in the director's publish folder. No `<NoWarn>`: every API used is non-experimental (Read: the
  `[Experimental]` attributes of the 1.29.0 and 2.15.0 assemblies).
- **Alternatives**: none.

## R30. Tests (constitution III, FR-043)

- **Decision**: all in `LabRadio.Tests`, hand-written fakes, `FakeTimeProvider`, no mocking
  library. New fakes: `FakeFeedServer` (Kestrel loopback over HTTPS with a self-signed certificate made in
  the test by `CertificateRequest.CreateSelfSigned`, no file; serves the RDF fixture as
  `text/html`, `robots.txt`, scripted statuses, `Retry-After`, validators, redirects, gzip,
  oversize bodies; records requests and headers), `FakeModelServer` (OpenAI-compatible
  `/v1/chat/completions` and `/health`; scripted replies, `reasoning_content`, delays,
  refusals; records request bodies), `FakeTimeSyncProbe`, a scripted `IAudioPlayer`, a hand-written `IWorkflowContext` for
  executor unit tests and a clock pump that advances `FakeTimeProvider` under a bound. Reused:
  `FakeSpeechServer`, `FakeAudioPlayer`, `DirectorTestHost`. Fixtures:
  `tests/LabRadio.Tests/Fixtures/feeds/` with an invented RSS 1.0 feed and a README (no real feed
  item, AGENTS.md L.6, 10.5). Scan tests: the existing `TestStyleTests` and `LiteralRulesTests`
  cover the new code and keys; new `Repository_ProductionCode_ReadsNoSystemClock` (no
  `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow` under `src/`,
  constitution IV) and `Repository_ProductionCode_OnlyPlayoutOpensSink` (`IAudioPlayer` and
  `IProcessRunner` referenced only under `Playout/`, the composition root and
  `Startup/TimedatectlTimeSyncProbe.cs`, constitution I; the probe runs `timedatectl`, not the
  sink; Decided 2026-12-15).
  Contract values (reasons, kinds, statuses, field names) are constants in their owning type;
  contract tests write them as literals. One test per counted clause of SC-002 to SC-019.
- **Rationale**: constitution "Test style" and "Literals and constants"; the two new scans
  enforce rules that M1 makes reachable for the first time.
- **Alternatives**: none.

## R31. Board checks (US6, SC-001, SC-011 to SC-013, SC-015)

- **Decision**: one M1 exit record, `docs/experiments/<date>-m1-exit.md` (redacted, AGENTS.md
  5.8): the thinking-off render comparison and 10 writer calls (R7); the model file name read
  from the server (`GET /v1/models` and `GET /props`, the field that holds the file name is
  recorded); the output-token cap (R6); the speakerphone unplugged during an entry (records
  whether `pw-play` exits non-zero or hangs until the margin); 3 programmes on the room speaker
  with the first-word listening check; K3 on the 20 counted G3 items with `tools/k3-run.cs`; the
  model server's `--help` for `--reasoning`, `--reasoning-format`, `--n-predict`, `-np`, `--api-key`;
  `timedatectl` output on the director board; the session re-estimate.
- **Rationale**: constitution "Milestone exit"; every unverified runtime fact above names its
  check here.
- **Alternatives**: none.
