# Research: M3 Podcast and the full programme

Plan research for [spec.md](spec.md). Sources, in the order AGENTS.md 5.7, A.5 and A.6 require:
the local knowledge base (it holds no note on fan-in barriers, RSS 2.0 enclosures, the NHK feed
or MP3 duration; the two facts used from it are marked "Internal lab note" or "Internal lab
measurement", rule 5.6), the vendored `agent-framework-builder-dotnet` skill (tag
`dotnet-1.29.0`, `references/workflow-builder.md`), the pinned package
`Microsoft.Agents.AI.Workflows` 1.29.0 (the `net10.0` assembly from the NuGet cache, decompiled;
the type files match `microsoft/agent-framework` at tag `dotnet-1.29.0`,
`dotnet/src/Microsoft.Agents.AI.Workflows/`, which project research §9.10 read), Microsoft Learn
(`System.ServiceModel.Syndication` formatters, P/Invoke source generation), the libsndfile
public header and MP3 reader (`libsndfile/libsndfile`, `include/sndfile.h`,
`src/mpeg_decode.c`), the G1 to G3 records and the M1 and M2 exit records under
[../../docs/experiments/](../../docs/experiments/), project research §2.1, §8.1–§8.6 and §9.10,
and the M1 and M2 design and code (`specs/002-first-bulletin/`, `specs/003-japanese-pairs/`,
`src/`, `tests/` as of the M3 specification commit). Evidence marks as in M2: **Read**,
**Stated**, **Inferred**, **Checked** (a disposable program or command on the workstation;
nothing of it is kept or tracked), **Board check** (verified at M3 exit, plan.md "Exit checks of
M3"). No feed item text, episode audio or lab host is given here.

Decided 2026-12-20 for this plan: the start values of R22; one fit allowance setting (R13);
episode files in `episodes/` (R16); no lock in `RunningOrderExecutor` (R5); the publisher link as
one optional entry field (R19); retention by an as-run-driven sweep (R16); libsndfile decode count
for the measured seconds (R15); the indexed feed list with no fallback to the M1 keys (R9).

## R1. Layout of the change

- **Decision**: no new project and no new package. The podcast candidate, the episode store, the
  per-host provider, the meter and the feed list go into `LabRadio.Director.Host` (folders
  `Workflow/`, `Source/`, `Podcast/`, `Configuration/`); `EpisodeRecord` and the new enum members
  go into `LabRadio.Contracts`; the sender changes in `LabRadio.Shared/Fetch`. Tests stay in
  `LabRadio.Tests`. No file goes into the speech host or its tests (L.1–L.3).
- **Rationale**: the podcast candidate is a director executor and the episode store belongs to
  the director's source component (lab-radio §5.1, §5.2); constitution V (no project without a
  current need).
- **Alternatives**: a podcast library project (one consumer); `System.ServiceModel.Syndication`
  (R8).

## R2. MAF fan-out and fan-in barrier at 1.29.0 (FR-001 to FR-003, SC-002)

- **Facts (Read, decompiled 1.29.0)**:
  - `WorkflowBuilder.AddFanOutEdge(ExecutorBinding source, IEnumerable<ExecutorBinding> targets)`
    (plus a label overload and a typed `targetSelector` overload). With no selector every target
    that can handle the runtime type gets the message (`FanOutEdgeRunner`).
  - `WorkflowBuilder.AddFanInBarrierEdge(IEnumerable<ExecutorBinding> sources, ExecutorBinding
    target[, string? label])`. The overload `(ExecutorBinding target, params
    IEnumerable<ExecutorBinding> sources)` is `[Obsolete]`; under `TreatWarningsAsErrors` a call to
    it fails the build (CS0618). There is no `AddFanInEdge`. Doc comment: "Messages will be held
    until every source executor has generated at least one message, then they will be streamed to
    the target executor in the following step."
  - No `[Experimental]` on `WorkflowBuilder`, the edge methods, `Executor`, `StatefulExecutor`,
    `WorkflowErrorEvent` or `ExecutorFailedEvent`; M3 needs no `<NoWarn>`.
  - Barrier (`Execution/FanInEdgeState.cs`, `FanInEdgeRunner.cs`): an `Unseen` set of source ids
    and a pending list, under a lock. When `Unseen` is empty the whole list is released and
    `Unseen` resets to all sources. The release happens inside the last source's
    `SendMessageAsync`; the held messages go into the next superstep's queue of the target. One
    runner per edge and per run context, so barrier state is per run. `ReflectEdges()` lists the
    edge once under each source.
  - Consequences: a second message from a source before the other source sends is released with
    the batch; a message sent after the release waits for a new round and is never delivered in a
    run where the other source sends once; a source that never sends holds the barrier for the
    rest of the run.
  - Delivery (`InProc/InProcessRunner.cs`): one delivery task per receiver, awaited with
    `Task.WhenAll`; inside one receiver the queue is drained one envelope after another, one handler
    call each. The two held results reach `RunningOrderExecutor` as two sequential handler calls
    in one superstep, on one instance.
  - Failures (`Executor.cs`, `Execution/MessageRouter.cs`): `RouteMessageAsync` catches every
    exception, `OperationCanceledException` included, as a raised exception;
    `ExecuteCoreAsync` adds `ExecutorFailedEvent` and throws; the superstep runner turns it into
    `WorkflowErrorEvent`, which ends the run with no output. A cancelled run token ends the run
    loop quietly. A run with no queued message halts idle at once; a held barrier is not a pending
    request.
- **Decision**: build with `AddFanOutEdge(news, [pairs, podcast])` and
  `AddFanInBarrierEdge([pairs, podcast], runningOrder)` (the non-obsolete overload), keep
  `AddEdge(select, news)`, `AddEdge(news, runningOrder)`, `WithOutputFrom(runningOrder)`,
  `WithName` and `WithOpenTelemetry`; remove the M2 edges news → pairs and pairs →
  `RunningOrderExecutor`. The workflow is built once (singleton) with factory bindings, as M2.
- **Rationale**: lab-radio §3.5 "Workflow shape" (M3 row); the spec assumption on the barrier
  holds at 1.29.0, now Read; K4 tests it.
- **Alternatives**: `AgentWorkflowBuilder.BuildConcurrent` (agents with chat messages, not typed
  executors); `[MessageHandler]` executors with the source generator (the skill's preference; M1
  and M2 use `Executor<TIn,TOut>` and `StatefulExecutor` through `RouteBuilder`, no generator
  package).

## R3. Supersteps and the news edge (FR-001, FR-003, US1 scenario 3)

- **Facts (Read, R2; M2 R4)**: superstep 1 `select`; 2 `news`; 3 `pairs`, `podcast` and
  `running-order` (news slot) in parallel; 4 `running-order` twice (pairs and podcast, in the
  order the branches sent), the second call builds. Each branch is one handler call, so the
  release is always in superstep 4 and the news result always arrives one superstep earlier.
- **Decision**: superstep 3 now runs three handlers over the lock-free state store (M2 R3). The
  M2 rule "every state call before the first yielding await" extends to the podcast candidate:
  one window read as its first statement, no later state call, with the same code comment as the
  pairs executor.
- **Order test**: to force "pairs first", the fake enclosure server holds its reply on a gate
  the test opens after it sees `ExecutorCompletedEvent` of `pairs` on the stream; assert one
  `RunningOrder` and the invocation order News, Pairs, Podcast, the last two in one superstep.
  The reverse order gates the speech fake.

## R4. Podcast candidate executor (FR-002, FR-010, FR-015, FR-032)

- **Decision**: `PodcastCandidateExecutor : Executor<SegmentResult, SegmentResult>`, factory-bound,
  id `podcast`, not in `WithOutputFrom`. The input is a trigger only, of any status and any kind
  (so the FR-004 chain can trigger it with the pairs result). Shape as `PairsExecutor`: a
  `CancellationTokenSource(Programme:PodcastBudget, TimeProvider)` from the handler start, linked
  to the handler token; `catch (OperationCanceledException) when (the run token is cancelled)`
  rethrows (no result); a budget cancel gives omitted `budget_exhausted`; every other exception,
  an internal `OperationCanceledException` included, gives omitted `executor_failed`. One log line
  per result. Steps: window read; retention sweep (R16); store read; choice (R13); fit pre-check;
  download (R14); measure (R15); fit check on the measured seconds; ready result. The candidate
  makes no `speak` call, so the M1 rule of one `speak` at a time holds while pairs and podcast run
  in parallel.
- **Rationale**: constitution II (every branch emits one result); the same shape as two shipped
  branches; `SegmentResult` is one concrete type, so `CanHandle` on the fan-in edge and later
  checkpoints work.
- **Alternatives**: `Executor<SegmentResult>` with `SendMessageAsync` (two paths to forget the
  send); a trigger type of its own (a new type on the news executor's send list, and it breaks the
  FR-004 reuse).

## R5. Three slots, build once (FR-003)

- **Decision**: `Slots(SegmentResult? News, SegmentResult? Pairs, SegmentResult? Podcast)`, key
  `slots`, private scope, unchanged. `Fill` switches on `Kind` with one arm per kind (today every
  kind that is not pairs goes to the news slot, so a podcast result would count as a second news
  result) and returns null for a filled slot (first wins, logged); an unknown kind is logged and
  ignored. The handler builds when the message filled the last empty slot, so the build runs once.
  No lock: the two held results are two sequential handler calls on one instance (R2), and each
  call reads the state that the earlier call queued (M2 R3).
- **Duplicates**: a second news result can come only on the direct edge; a second branch result
  only if it was sent before the other branch's first send (R2). The duplicate rule is tested at
  unit level with `FakeWorkflowContext`, as `RunningOrderSlotsTests`.
- **Alternatives**: a per-instance `SemaphoreSlim` (guards a concurrency that the pinned package
  does not have); an `AggregatingExecutor` (yields on every message).

## R6. K4: always-emit by fault injection (FR-002, SC-002)

- **Decision**: one test class `tests/LabRadio.Tests/Programme/BranchFaultTests.cs` on
  `ProgrammeRig` and a fake clock. Each case runs `InProcessExecution.RunStreamingAsync(workflow,
  window, sessionId: programmeId, ct)` and watches the stream, as `FailureCaseTests` does, and
  counts: `ExecutorInvokedEvent` of `running-order` by result kind (one News, one Pairs, one
  Podcast); `WorkflowErrorEvent` and `ExecutorFailedEvent` (0); one `WorkflowOutputEvent`. Faults
  sit at the branch's dependency boundary and reach the branch's own catch:

  | Branch | Fault | Source | Result |
  |---|---|---|---|
  | pairs | exception | the speech fault handler (`InvalidOperationException`) | `executor_failed` |
  | pairs | timeout | speech `Hang`, fake clock past `PairsBudget` | `budget_exhausted` |
  | pairs | internal OCE | a logger of the pairs category that throws `OperationCanceledException` (the M2 failing-logger pattern; the speech client absorbs a speech-side OCE) | `executor_failed` |
  | podcast | exception | a `DelegatingHandler` on the enclosure client that throws `InvalidOperationException` | `executor_failed` |
  | podcast | timeout | the fake enclosure server stalls the body; fake clock past `PodcastBudget` | `budget_exhausted` |
  | podcast | internal OCE | the handler throws `OperationCanceledException` with no token cancelled (the form of an `HttpClient` timeout) | `executor_failed` |

  The download step maps only its own outcomes (status, type, size, its own timeout token) to
  `download_failed`; an `OperationCanceledException` from no known token passes to the
  executor's catch, so the K4 case tests that catch. The other branch and the news run normally.
- **Own-token run (1 of 1)**: both branches stalled (speech `Hang`, enclosure stall, each waited
  on its fake's signal), then the watch token is cancelled and `CancelRunAsync` is called. Assert:
  no branch `ExecutorCompletedEvent` with a `SegmentResult`, no `running-order` call with a
  branch result, no output, no file under `running-orders/`, no branch result log line.
- **Edge case forms** (spec "barrier never releases", see Notes): a hanging branch ends at the
  preparation backstop, `preparation_timeout`; a branch that returns without sending ends the run
  idle with no output, `workflow_failed`. One `PreparationRunner` test each, outside the K4 count.
- **Graph test**: `ProgrammeWorkflowTests` asserts the distinct edges: Direct select → news,
  FanOut news → [pairs, podcast], Direct news → running-order, FanIn [pairs, podcast] →
  running-order.

## R7. Sequential fallback (FR-004)

- **Decision**: if K4 fails, only `ProgrammeWorkflow.Build` changes: `AddEdge(select, news)`,
  `AddEdge(news, pairs)`, `AddEdge(pairs, podcast)`, `AddEdge(news, runningOrder)`,
  `AddEdge(pairs, runningOrder)`, `AddEdge(podcast, runningOrder)`. Records and results stay the
  same because pairs and podcast take any `SegmentResult` as a trigger and `RunningOrderExecutor`
  routes by kind. The budget-sum check changes with it to lead > news + pairs + podcast + running
  order. No switch and no dead code in M3; the decision goes into the M3 exit record.
- **Alternatives**: a chain that forwards upstream results (new list type, changed records); a
  build-time flag for both graphs (code for a path not taken).

## R8. Feed reader: RSS 1.0 and RSS 2.0 (FR-005, SC-005)

- **Facts**: Stated (Microsoft Learn): `System.ServiceModel.Syndication` has `Atom10FeedFormatter`
  and `Rss20FeedFormatter` only, no RSS 1.0 (RDF); `itunes:duration` and `enclosure` length are
  loose extensions there. Read: `FeedReader.Read` uses `XDocument` with `DtdProcessing.Prohibit`
  and no resolver, reads `rss:item`, `dc:date`, `rdf:about`, channel `ttl` and the `sy:` period.
  Checked (.NET SDK 11.0.101): `DateTimeOffset.TryParse(text, InvariantCulture,
  AssumeUniversal)` reads `Sat, 12 Dec 2026 09:00:00 +0900`, `... GMT` and a form with no weekday
  or seconds; it fails on named zones (`EST`, `JST`) and on a weekday that does not match the
  date.
- **Decision**: one reader, `FeedReader.Read`, dispatching on the root element: `rdf:RDF` goes
  to the M1 code unchanged; `rss` goes to a new RSS 2.0 branch; the content type is never read.
  RSS 2.0 rules: title and `description` (the lead) with white space collapsed as M1; `link`;
  `guid`; `pubDate` through the M1 date helper, with no weekday removal: a weekday that does not
  match the date makes the date unreadable (a failure leaves it empty); the first `enclosure` (`url`, `type`, `length` as `long?`);
  `itunes:duration` matched by local name and the iTunes namespace, digits only: `ss`, `mm:ss`
  (seconds 0–59), `hh:mm:ss` (minutes and seconds 0–59); zero, fraction, more than three parts or
  more than 24 h give empty. `item_id`: the trimmed `guid`, else the link; an absolute http(s)
  value gets scheme and host lower case and the fragment removed; a `guid` that is not a URL is
  kept trimmed; a link that is not an absolute http(s) URL gives no id. An item with no title or
  no id is skipped and logged with the failed check, no item text. The channel floor: `ttl` and
  the `syn` period of the `rss/channel` element through the M1 helpers, unchanged
  (`sy:updatePeriod` default daily, divided by `sy:updateFrequency` default 1, 0 when both are
  absent or the period is unknown); `Floor` is the larger of the two, as M1. `FeedItem` is
  unchanged; the reader returns `FeedDocument(Items, Floor, Enclosures)`, the enclosures keyed by `item_id`. The
  M1 `ItemIds.Canonical` stays as it is, so stored Mainichi ids do not change. Markup in a
  `description` is kept as text: nippon.com airs titles only and the podcast never reaches the
  writer.
- **Tests**: the 10 SC-005 cases on hand-written feeds; case 3 compares the new reader's output
  with the M1 expected items of `Fixtures/feeds/feed.rdf`; case 10 is the M1 floor test on an RSS
  2.0 body, for `ttl` and for the `syn` period with its defaults.
- **Alternatives**: the Syndication package for RSS 2.0 (two readers, one package, the extension
  code anyway; M1 R13 rejected it on the same ground); `XmlSerializer` types.

## R9. Feed list (FR-006, FR-026, FR-031)

- **Decision**: an indexed list `LabRadio:Feeds:<n>:*` (environment form
  `LabRadio__Feeds__0__Id`), read by `FeedListSettings.Populate` in the existing style (failures
  name the key, never the value; `AddSettings<T>` with `ValidateOnStart`). Per feed: `Id`
  (`[a-z0-9-]{1,32}`, a folder name), `Url` (absolute https), `SourceName`, `Role` (`news` or
  `podcast`), `MaxItemAge`. News feeds: `Interval`, `WireDrop`, `OwnCredit` (required when
  `WireDrop` is true). The runtime fallback news feed (the news feed after the first in list
  order: nippon.com) also carries `Enabled` (required there; a set `Enabled` on Mainichi or the
  podcast feed stops start-up). Podcast feed: `FetchLead`, `EnclosureHosts:<m>` (bare lower-case
  host names, exact match), `ShowTitle`, `Publisher`, `Credit`, `PublisherLink` (https),
  `TermsCheckedOn` (ISO 8601 date); no `Interval` (its schedule is the programme day, R11; a set
  `Interval` is a start-up error, SC-018). For the floors and the doubled backoff of the provider
  the podcast feed's interval is one programme day, 24 h, a policy constant (FR-006). The podcast
  feed's `MaxItemAge` is the episode age limit.
- Cross checks: unique ids; unique hosts among feeds (the feed schedule fields are per host); at
  least one news feed; at most one podcast feed; at least one enclosure host per podcast feed. The
  feed host and an enclosure host may be equal; then they share one provider, one state file and
  one daily cap (R10).
- **Migration**: `LabRadio:Feed:Url` and `LabRadio:Feed:MaxItemAge` move into feed 0 (`Id`
  `mainichi-en`, the M1 constant, so `source/mainichi-en/items.json`, the host file and the stored
  `feed_id`s stay valid). No fallback to the old keys (constitution IV: no second way); a set old
  key stops start-up with a message that names the new key. `MainichiFeed` constants become feed
  values; the attribution "From <source name>." is built per feed. `deploy/labradio.env.example`
  and `deploy/README.md` change in the same task (placeholders only, AGENTS.md 9.2).
- **Deploy and rollback**: a set old key stops start-up, also on a cold boot, so the board's
  untracked environment file is rewritten to the feed list, with both old keys removed, before
  the first M3 start; otherwise start-up fails with exit status 78 and the systemd unit stays
  stopped (quickstart §6). The M2
  build needs the old keys, and an M3 file stops M3 start-up when they are set, so the two files
  cannot be one: `deploy/README.md` keeps a copy of the M2 environment file, and a rollback to M2
  restores it with the M2 build. The spec edge case "rolled back to M2 … `running_order_unreadable`"
  holds only after that restore. No new setting and no fallback (constitution IV).
- **Writer form**: the only writer form in the code is T (`WriterInput` sends the title alone,
  Read), so nippon.com needs no form flag (FR-028); SC-011 case 6 tests it.
- **Alternatives**: `IConfiguration.Bind` with attributes (no per-key failure text); feed ids as
  section names (a hyphen breaks environment file names); a JSON feed file (a second
  configuration channel).

## R10. Per-host provider: feed path and enclosure path (FR-007, SC-012)

- **Facts (Read)**: `FetchEtiquette` serves one feed from `FeedSettings.Url` with a static
  interval; `NextFetchAt` carries the schedule and every `Retry-After` and backoff hold; any
  failed exchange without `Retry-After` doubles `CurrentInterval`; `EtiquetteSender` follows
  redirects by hand on the same host, reads the body into memory under a cap, and calls a
  before-request hook. `FetchState` lives in `source/hosts/<host>.json`.
- **Decision**: `FetchEtiquette` becomes a per-host provider, one instance per lower-case host
  from a small registry, with two entry points:
  - `FetchFeedAsync(feed, endBy)`: every M1/M2 rule (schedule, floors, jitter, validators,
    gzip, robots.txt, `Crawl-delay`, cap, stop, `Retry-After`, backoff) with the feed values
    passed in.
  - `DownloadEnclosureAsync(url, sink, markRequested)`: per-host rules only: User-Agent, one
    request at a time, the shared daily cap, robots.txt with `Crawl-delay`, `Retry-After`, doubled
    backoff, stop on 403 or 451. No interval, floor, jitter, validators or gzip (a separate named
    client without automatic decompression, so `Content-Length` is the raw body).
- State (FR-024): one new optional field `backoff_until` (absent = null), set by every
  `Retry-After` or backoff, feed or enclosure, and cleared by a 200 or a 304. The feed path keeps reading `next_fetch_at` (never
  earlier than `backoff_until`); the enclosure path reads `stop_reason`, `backoff_until`,
  `next_request_at` and the cap only, so a download within 30 minutes of a feed fetch on the same
  host is not delayed (SC-012 case 51). On an enclosure-only host `current_interval` starts at 30
  min, so backoff runs 1 h, 2 h, … 24 h. On the podcast feed's host `current_interval` starts and
  resets at 24 h (R9), so a doubled backoff stays at its 24 h cap; an enclosure host equal to that
  host shares it.
- Sender changes (`LabRadio.Shared/Fetch/EtiquetteSender`): a `hopAllowed` predicate (default:
  same host, so feeds, robots.txt and the import behave as today); the before-request hook gets the
  URI about to be sent, so a hop to another configured host goes through that host's provider;
  an optional stream sink with a content-type check on the headers before the body; the existing
  `Content-Length` pre-check and running byte count stay.
- Enclosure path order: stop → `source_stopped`, no request; `backoff_until` in the future →
  `download_failed`, no request (waiting minutes inside a 3-minute budget is pointless); robots.txt
  read when due; disallowed → no request, URL not marked requested, `download_failed`; cap reached
  → no request, not marked, `download_failed`; `Crawl-delay` spacing waited on `TimeProvider`
  under the budget token; `markRequested` (R12); GET. Outcomes as a feed request: 403 or 451
  stop; `Retry-After` sets `backoff_until`; another failure doubles the backoff; a 200 resets it.
- **Tests**: SC-012 cases 1–14 become one parameterised family over the three feed definitions
  (Mainichi RDF, nippon.com RSS 2.0, the podcast RSS 2.0 on its schedule): the existing
  `FetchEtiquetteTests`, `FetchEtiquetteRobotsTests`, `FetchLimitsTests` move to the provider;
  jitter is checked against the interval, or the fetch lead for the podcast (R11); the podcast
  feed's cases 2–4 (floors) and 10 (doubled backoff) use its 24 h interval. Enclosure
  cases 1–8 and case 51 are new, on `FakeClipServer`, modelled on `ClipFetchPolicyTests`.
- **Alternatives**: a separate enclosure policy with its own state file (breaks the shared daily
  cap, a second robots.txt implementation); moving the whole orchestration into `LabRadio.Shared`
  (a larger refactor of working M2 code).

## R11. Podcast feed fetch timing (FR-008, SC-017)

- **Decision**: the source service runs one loop per configured feed. News feeds keep the M1
  interval loop. The podcast feed's loop, per programme day: `prepStart` =
  `ProgrammeClock.Day(day).StartAt − Programme:PreparationLead` (the value
  `PreparationScheduler` waits for); the loop waits for the stored `next_fetch_at` when it is
  not before the day's earliest window start (`prepStart − FetchLead × 1.1`); otherwise it draws
  `fetchAt` = `prepStart − FetchLead + FetchLead × 0.1 × u`, `u` uniform in [−1, 1] from the
  injected `Random`. Wait on `TimeProvider` in steps of at
  most 24 h, then one `FetchFeedAsync(feed, endBy: prepStart)` call, whatever its outcome, then
  the next day. A start inside [`fetchAt`, `prepStart`) with no attempt that day fetches at once;
  after `prepStart` nothing that day (cold boot gives `no_episode`).
- "Once per day across a restart": after every outcome the provider writes `next_fetch_at` =
  the next day's `fetchAt`, never earlier than `backoff_until` or now plus the floor (30 min,
  `ttl`, `syn`); with the 24 h interval of R9 a floor moves the next fetch only when a `ttl` or
  `syn` period exceeds 24 h. A restart then reads not due. No new field.
- "Ends before preparation": each request of the fetch (the robots.txt read included) is sent
  only when its earliest send time (now, `next_fetch_at`, `backoff_until`, `next_request_at`)
  plus `Feed:RequestTimeout` is before `endBy`; else nothing more is sent that day (not due, no
  request). A sent request is bounded by `Feed:RequestTimeout`, so the fetch ends before the
  preparation starts. SC-017 case 3 covers both a send held past `endBy` by `Retry-After` and a
  send that would end after it. The 30-minute lead leaves about 27 minutes of slack for
  robots.txt, `Crawl-delay` and two 30 s requests.
- Instants are schedule instants on `ProgrammeClock` results; the wall-clock scan allow-list
  count of the file changes with the task (constitution IV).
- **Alternatives**: firing from `PreparationScheduler` (a hung fetch delays preparation); a new
  "fetched today" file (`next_fetch_at` already persists it).

## R12. Episode store (FR-009, SC-006)

- **Decision**: `EpisodeStore` in `Source/`, file `source/<feed-id>/episodes.json`
  (`{"episodes":[...]}`), atomic writes, one lock, a singleton shared by the source service and
  the candidate. On each podcast feed read: an item with an enclosure whose URL is HTTPS, whose
  host is a configured enclosure host and whose type is `audio/mpeg` (case-insensitive,
  parameters ignored) is stored as an `EpisodeRecord` keyed by `episode_id` = `item_id`; show
  title, credit, publisher link and `terms_checked_on` come from the feed configuration. A stored
  record is changed by a later read only in `feed_seconds` and `title`. A skipped item logs the
  failed check (`no_enclosure`, `not_https`, `type_not_mpeg`, `host_not_configured`) and the
  enclosure host (none for `no_enclosure`), never the query string. The candidate writes only `requested_at` (before the
  GET, R14), `sha256` and `seconds` (after the measure), through the store's methods.
- An unreadable `episodes.json` is not renamed aside (the `ItemStore` pattern): that would lose
  the requested marks and allow a second request for a URL. It stops the merge and the podcast
  (`no_episode`, logged unreadable) until the file is repaired (`deploy/README.md`). Records are
  not pruned in M3 (about one a day; the mark must outlive the file).
- **Rationale**: constitution I: the source component owns the store; the candidate changes it
  only through the store's API and the `EpisodeRecord` contract, as `Select` reads `ItemStore`.
- **Alternatives**: a candidate-owned download file (two files for one record); renaming an
  unreadable file aside (breaks "once per URL").

## R13. Episode choice and fit check (FR-010, FR-011, FR-016, SC-007)

- **Decision**: eligible = an `EpisodeRecord` with age (by `published_at`, else `fetched_at`)
  within the podcast feed's `MaxItemAge`, and either a stored file (`sha256` set and
  `episodes/<sha256>.mp3` present) or `requested_at` null. For a scheduled programme, also not
  aired: not in `AsRunReader.AiredEpisodeIds()` (`ended`, `played`, kind `episode`, scheduled
  `programme_id` only). A development run skips only the aired check; the age limit and "never
  request a URL twice" hold. Choose the newest by `published_at`, else `fetched_at`, then
  `episode_id` ordinal; none → `no_episode`.
- Fit (plan reading of FR-011): one setting, `Podcast:FitAllowance`, covers the units before the
  podcast, the podcast link and its margin and gap, the episode's margin and gap, and the
  sign-off; the rule is `start_at + FitAllowance + seconds ≤ hard_out_at`, `seconds` =
  `feed_seconds` before a download and the measured seconds after. The link and sign-off lengths
  are not settings and are not rendered until `RunningOrderExecutor` runs, so one allowance
  carries them and the count of FR-031 stays 16. Start 180 s: lead-in, ident and gap 5.2 s; news
  up to 60 s; pairs link and 5 pairs at most about 61 s; player start-up about 6 s (about 20
  entries); podcast link unit overhead about 17 s; about 149 s plus 20 % slack. Playout's unit
  fit check stays the final rule.
- Idempotency: the rule is deterministic and the feed is read once per programme day before
  preparation, so a restart or second run of a `programme_id` chooses the same record and reuses
  its file with no request (SC-007 case 9). A record of the chosen id per programme was rejected
  (state for a case with no known trigger).
- **Alternatives**: two allowance settings (17 settings, against FR-031 and SC-018); a phrase
  index lookup in the candidate (couples it to continuity, misses an unrendered phrase).

## R14. Enclosure download (FR-012, SC-008)

- **Decision**: pre-checks with no request: `https`, no user info, default port, host in the
  configured enclosure hosts; a stopped host → `source_stopped`. Then the enclosure path of R10;
  `markRequested` sets `requested_at` by an atomic store write before the GET, so a crash after
  the send still counts as requested. GET with `hopAllowed` = https and host in the enclosure
  hosts, `Podcast:EnclosureRedirectLimit`, the radio's User-Agent, no `Accept-Encoding`, no
  validators; headers and body are bounded by the podcast budget token on `TimeProvider` (the
  client's own timeout is infinite; no separate download timeout). Accept only status
  200 and media type `audio/mpeg` on the headers, else no body read. Reject a `Content-Length`
  over `Podcast:MaxEnclosureBytes` before the body; `EnclosureDownload` streams into a sink that
  `EpisodeStore` gives (`episodes/<sha256 of the URL>.part`), through `IncrementalHash` with a byte
  count, rejecting at cap + 1; at the end it requires bytes = `Content-Length` when one was sent,
  and `Flush(true)`. Any failure asks `EpisodeStore` to discard the `.part` (in `finally`) and
  gives `download_failed`; a 404 or 410 also counts as requested. No retry. At start-up the
  temp-file sweep calls `EpisodeStore` to delete every `episodes/*.part`.
- **Tests**: the 14 SC-008 cases on `FakeClipServer` with its request log (case 13: a robots.txt
  disallow; case 14: an enclosure host at its daily cap, seeded in the host file; both 0 requests,
  `requested_at` null, `download_failed`): a byte-body option,
  a configurable path prefix, a parameterised client name, a robots.txt default without
  `Crawl-delay`. A second host for redirect cases: the fake's certificate carries the loopback IP
  and `localhost`, so a hop from one to the other is a different host.
- **Alternatives**: `Range` resume (one try per URL, lab-radio §5.2); a second sender class (a
  second redirect loop); `AutomaticDecompression` (changes the `Content-Length` meaning).

## R15. MP3 duration from decoded audio (FR-013)

- **Facts**: lab-radio §7.1 names libsndfile (1.1 or later) for MP3 decode and for the measured
  podcast duration. Read (`src/mpeg_decode.c`): `SF_INFO.frames` comes from `mpg123_length`, a
  metadata value, with a full scan only when that is unknown; so `frames` is not a decode.
  Stated (Microsoft Learn): `LibraryImport` source generation needs `<AllowUnsafeBlocks>` in the
  project (SYSLIB1062). Internal lab note: the director board's `pw-play` plays MP3 through
  libsndfile (G2, MP3 at 32 and 44.1 kHz). Checked (FFmpeg on the workstation): hand-built
  silent MPEG frames decode without error; a header estimate and a decode differ by tens of
  milliseconds on a 10 s file.
- **Decision**: a seam `IEpisodeMeter.MeasureAsync(path, ct)` returning sample rate, channels and
  seconds, or null when unreadable. Production: `SndfileEpisodeMeter`, `LibraryImport` against
  `libsndfile.so.1` (`sf_open` read mode, `sf_readf_short`, `sf_close`; `SF_INFO` = int64 frames,
  int samplerate, channels, format, sections, seekable), a `SafeHandle` for the `SNDFILE*`. It
  decodes the whole file in chunks of 8,192 frames and counts decoded frames: seconds = frames /
  rate; `SF_INFO.frames` is logged beside it. A failed open, rate or channels ≤ 0, 0 frames or an
  exception gives null → the file is deleted, `episode_unreadable`. Availability is probed at
  start-up and logged; the podcast is optional, so a missing library does not stop start-up, and
  the candidate then omits `episode_unreadable` before any request (no URL is spent).
  `AllowUnsafeBlocks` is set in the director project only. `THIRD-PARTY-NOTICES.md`'s row for
  `pw-play` and libsndfile changes from "not linked" to "loaded at run time from the system by the
  director" in the same commit (L.7); nothing is shipped (L.5).
- **Tests**: a `FakeEpisodeMeter` for executor tests, also in its unavailable form (SC-007 case
  12: `episode_unreadable` with 0 requests on the fake server's log); a start-up test with the
  library absent: one log line names it and the host starts (SC-019 case 9); one
  `SndfileEpisodeMeterTests` on a generated MP3 that calls `Assert.Skip` when the library cannot
  load (always on win-x64). The
  board proof is SC-014 (measured against `feed_seconds`, the `frames` cross-check, decode time).
- Fallback trigger: if the board's libsndfile cannot open the NHK file, the implementation (not
  the seam) changes to a managed decoder (NLayer, MIT), after an amendment of lab-radio §7.1
  through clarify.
- **Alternatives**: NLayer now (departs from §7.1, a different decoder from the player); an own
  frame-header scan (not a decode); `ffprobe` or `soxi` as a process (a board install, header
  length only); `itunes:duration` (forbidden by FR-013).

## R16. Episode files and retention (FR-012, FR-013, FR-016, SC-019 cases 1–4 and 10)

- **Decision**: files in `episodes/<sha256>.mp3` in the director state root, apart from `audio/`
  (the phrase index and the RIFF check assume WAV); `StateRootPaths.EpisodeFile(sha256)`.
  `EpisodeStore` is the only code that writes, renames or deletes a file in `episodes/`: it gives
  the `.part` sink, commits a measurable `.part` by renaming it (an existing target has the same
  content: the part is deleted), and deletes on request; the file is never changed. Playout resolves an `episode` entry through
  `EpisodeFile`, every other kind through `AudioFile`.
- Retention: `EpisodeRetention` decides from the as-run log (the contract between playout and
  the candidate, FR-025), at each candidate start and in a start-up step beside the temp-file
  sweep. It keeps only the file of the newest episode, in choice order, whose file is stored and
  that is not in `AiredEpisodeIds()` (cases 2 and 3; a development run's plays do not count as
  aired), and asks `EpisodeStore` to delete every other file: an aired one (case 1) and an older
  not-aired one when a newer episode with a stored file has not aired (case 4). The start-up
  sweep also deletes a file that no record names. One component, the source's `EpisodeStore`,
  owns `episodes/` as it owns `episodes.json`; the candidate and the start-up sweep change files only through its API, and
  playout reads and deletes nothing there (constitution I). The file lives until the next preparation
  or start-up after it aired.
- **Alternatives**: deletion by playout after the `played` record (playout would change the
  source's files); deletion by age (loses the aired meaning).

## R17. Links and the running order build (FR-014, FR-017 to FR-019, SC-009)

- **Decision**: `RunningOrderExecutor.BuildAsync(news, pairs, podcast)`: all three omitted →
  no `RunningOrder`, skipped `content_omitted`, before any ident work. Links are rendered in the
  building call by the existing `ContinuityAsync` (`speak`, download, phrase index update; else
  phrase index lookup; else left out): the pairs link "Now, <n> sentences in Japanese." with
  <n> the count of `pair_japanese` entries as an English word from a table for 1–5 ("Now, one
  sentence in Japanese." for 1, see Notes), and the podcast link "And now, <show title>, from
  <publisher>." from the feed configuration. Order: ident, pairs link, podcast link, sign-off,
  one `speak` at a time, under `Programme:RunningOrderBudget` (start value raised to 5 min for
  four calls, R22).
- Units: 0 ident; 1..k news units (M1); k+1 the pairs unit (link, then pairs); k+2 the podcast
  unit (link, then the episode); last the sign-off. An omitted segment has no unit and no link; a
  link left out leaves its unit without it. Link entries: kind `link`, speech gain, entry gap,
  `ref_ids` empty, no credit. Episode entry: kind `episode`, `audio_key` = SHA-256, measured
  seconds, podcast gain, `display_text` "<show title>: <episode title>", the credit, the publisher
  link (R19), `ref_ids` [`episode_id`]. Ready podcast result: one `episode` `SegmentEntry` with the
  same fields; no fallback status.
- **Alternatives**: links in the branch results (a branch would call `speak` while the other runs;
  the podcast would depend on speech); links rendered at start-up (couples start-up to speech).

## R18. Playout (FR-020 to FR-022, SC-004, SC-010)

- **Decision** (`PlayoutService`, inner `ProgrammeAir`): `IsPodcast(unit)` = holds an `episode`
  entry; `IsNews` = content and not pairs and not podcast; a link never decides a unit's kind. The
  first-news-unit rule uses `IsNews` only, so a broken first news unit or a skipped pairs unit does
  not skip the podcast. `SomeUnitFits` counts the podcast unit (before the ident: ident plus the
  podcast unit; after it: like pairs), which gives K5 case 3 (ident plus an unfitting episode →
  programme-level `hard_out`). `UnitFit` already sums lead-in, seconds, margin and gaps per entry,
  so the link and the episode are covered; an unfitting unit is skipped `hard_out`; the sign-off
  plays after any played content unit when it fits. A failed `link` entry records `failed`,
  `player_failed` and the unit continues (no `unit_incomplete`); the restart reason ignores a
  failed link when another entry of the unit played. A failed episode keeps the M1 path. Gain:
  the entry's `gain_db` as linear volume (`10^(dB/20)`), as today; `IAudioPlayer`'s parameter
  becomes `audioPath` (WAV or MP3; the lead-in stays WAV).
- **Tests**: K5 M3 cases 3 of 3 plus the M1/M2 K5 theories; the 5 SC-010 cases, on
  `ScriptedAudioPlayer`, `PlayoutRig` and the fake clock; a restart case for a failed link.
- **Alternatives**: a link as its own unit (FR-018 makes it the first entry of its unit); a
  `UnitKind` enum (worth it only if the predicates grow).

## R19. Contracts and compatibility (FR-023 to FR-025, SC-013)

- **Decision**: enum members appended: `SegmentKind.Podcast`; `EntryKind.Link`, `Episode`;
  `SegmentReason.NoEpisode`, `EpisodeTooLong`, `SourceStopped`, `DownloadFailed`,
  `EpisodeUnreadable` (`budget_exhausted`, `executor_failed` exist). One optional field
  `PublisherLink` (`string? = null`, wire `publisher_link`) on `SegmentEntry` and
  `RunningOrderEntry`, set on the episode entry only (FR-014; FR-024 allows optional fields). New
  record `EpisodeRecord` (data-model.md). No new `AsRunReason`. XML docs that say news-only are
  corrected.
- Reading older files: nothing in an M1 or M2 record changes, so they read as before. SC-013: an
  M2 `RunningOrder`, an M2 as-run log, an M1 item store and an M1 fetch state, as literal JSON.
  A new optional field is a nullable constructor parameter with default null (`StateJson`
  requires only non-optional parameters).
- Rollback: an M2 build throws on the unknown enum names (M2 R7, Checked on STJ 11.0.1) and records
  `running_order_unreadable`; `JsonLines` skips `link` and `episode` as-run lines; the extra
  `backoff_until` field is ignored. A mirror test: a running order with an unknown kind ends
  `running_order_unreadable`.
- FR-025: `AsRunLog` already copies `kind` and `ref_ids`; only `AiredEpisodeIds()` is new.
- **Alternatives**: the publisher link only on the `EpisodeRecord`, joined by `ref_ids` (the spec
  puts it on the ready result).

## R20. Select and nippon.com (FR-026 to FR-028, SC-011, SC-016 flag case)

- **Decision**: `SelectExecutor` walks the news feeds in list order (Mainichi, then nippon.com):
  skip nippon.com when its `Enabled` is false in a scheduled programme (a development run may use
  it; Mainichi has no flag); skip a feed whose host has a `stop_reason`; build the usable list with that feed's own filters
  (repeats, its `MaxItemAge`, aired items, the wire drop and its own credit when `WireDrop`); the
  first feed with an item wins; none → empty list. A list never holds two feeds. One log line:
  the chosen feed id and the per-feed counts and skip causes. `SelectedItems` gains `FeedId`
  (null for an empty list), so the news executor takes the feed's attribution phrase; the writer
  form is T for every feed (R9). `RestatementGate` is built per feed (its name rule forbids the
  feed's source name and host). When every nippon.com brief drops, the news executor takes the
  last good bulletin (M1); `Select` is not run again.
- The source service fetches nippon.com on its 720-minute interval whatever `Enabled` says, so
  its items exist for the wording check (R25).
- **Alternatives**: a priority field per feed (configuration for no case); merging both feeds
  into one list (forbidden by FR-027).

## R21. GateResult, item retention and the as-run join (FR-029, FR-030, SC-003, SC-019 case 5)

- **Facts (Read)**: `GateResult` already has `programme_id` and `feed_id`; `NewsExecutor` passes
  `item.FeedId`; `GateResultLog` dedupes by (`programme_id`, `item_id`); `LastGoodBulletin` keeps
  its source and rendered entries; `ItemStore` never prunes and `GetItemAsync` reads the Mainichi
  store only.
- **Decision**: FR-029 needs no contract change: a test on runs of both feeds asserts every row
  carries both fields. `ItemStore.MergeAsync` keeps a stored item that the fetched feed still
  lists, with its stored `fetched_at`, and prunes every other stored item whose `fetched_at` is
  older than `Feed:JoinWindow` + that feed's `MaxItemAge` + the last good bulletin's maximum age
  (48 h, M1) + `Programme:PreparationLead` (a preparation chooses an item at most `MaxItemAge`
  after its fetch, builds the bulletin within the news budget, which is shorter than the
  preparation lead (FR-031), a later preparation takes the last good bulletin at most 48 h after
  its build, and the item then stays a full window after that preparation), inside the lock,
  before the atomic write. The 48 h is `LastGoodBulletinStore.MaxAge` of the news fallback, the
  one constant of that value, and the lead is read from the programme settings; `ItemStore`
  reads both. `GetItemAsync` takes
  the feed id. K6 (`tests/LabRadio.Tests/EndToEnd/AsRunJoinTests.cs`): 7 programme days on a fake
  clock with fakes for writer, speech, feeds and enclosure, at least one skipped day; per day one
  `ended` record per running-order entry, or one programme-level record; 10 sampled
  `news_item` records join by `ref_ids` to a stored `FeedItem`.
- **Alternatives**: never prune (the join window would have no effect); a per-programme snapshot
  of aired items (a second store).

## R22. Configuration and numbers (FR-031, SC-018)

Start values for the untracked environment files (AGENTS.md 9.1); the tracked sample holds
placeholders. Details and ranges: [contracts/configuration.md](contracts/configuration.md).

| Setting | Start | Basis |
|---|---|---|
| `Podcast:MaxEnclosureBytes` | 16 MiB | about 3 times the 5.3 MB NHK file (research §2.1); the body goes to disk; the fit check bounds length |
| `Podcast:EnclosureRedirectLimit` | 3 | project research §8.6; every hop is on a configured host and counts against the cap |
| podcast feed `MaxItemAge` (episode age) | 6 h | the item is replaced about hourly; a previous-day bulletin (about 24 h) is rejected; margin for a missed hour and an evening development run |
| podcast feed `FetchLead` | 30 min | room for robots.txt, `Crawl-delay` and one GET; the URL is at most about 43 min old at download |
| `Programme:PodcastBudget` | 3 min | robots.txt (at most `Feed:RequestTimeout`, 30 s), one download, hash and decode; it is the download's only time bound: 5.3 MB in about 2 min needs about 0.35 Mbit/s |
| `Programme:RunningOrderBudget` | 5 min (M2: 3 min) | four `speak` calls, 4 × 65 s uncached |
| `Podcast:FitAllowance` | 180 s | R13 |
| `Feed:JoinWindow` | 14 days | at least 7 (FR-030); the 7-day drop rate of M4 reads earlier days |
| `Playback:Gain:Podcast` | -9 dB (assumption) | speech WAVs sit at about -25 LUFS at 0 dB (Internal lab measurement); a -16 LUFS podcast master needs about -9 dB; measured once before the first board run (quickstart §7) |
| nippon.com `MaxItemAge` | 7 days | about 1.25 items a day (research §2.1); a shorter limit would often leave nothing |

- Budget sum (FR-031, `ProgrammeSettings.Populate`): lead > news + max(pairs, podcast) + running
  order: 20 min > 10 + max(2, 3) + 5 = 18 min. Also `PodcastBudget` > `Feed:RequestTimeout`
  (a robots.txt read fits with room for the download), beside `PairsBudget` >
  `Speech:CallBudget`.
- The 16 settings of FR-031 are named in the configuration contract; SC-018 is 19 of 19: the 16
  missing values, a positive podcast gain, a broken budget sum, and an `Interval` set on the podcast
  feed. The
  download has no timeout setting of its own: the podcast budget token bounds it (Decided
  2026-12-20), and `Feed:RequestTimeout` (30 s) would be too short for the episode.
- **Alternatives**: a fit allowance computed from M1/M2 caps in code (a lab value hidden in code,
  AGENTS.md 9.1); 0 dB podcast gain (about 9 LU louder than speech for a -16 LUFS file).

## R23. Telemetry and logs (FR-032, SC-019 cases 6–9)

- **Facts (Read)**: `WithOpenTelemetry()` starts `executor.process <id>` per handler call with
  tag `executor.id`, under `invoke_workflow labradio.programme` under `prepare_programme`; logs
  carry `programme_id` from the runner's scope; the fan-out and fan-in also emit
  `edge_group.process` spans.
- **Decision**: no new telemetry code. SC-019 case 6 extends `ProgrammeTraceTests`: exactly one
  span with `executor.id` `podcast` and one with `pairs` under the run, and branch log lines with
  the run's `programme_id`. The candidate logs the chosen `episode_id`; the fit numbers
  (`start_at`, allowance, seconds and their source `feed` or `measured`, `hard_out_at`, the
  verdict); the download outcome (status, bytes, reason, measured against `feed_seconds`); the
  enclosure host only, never the query string (AGENTS.md 7.1). Case 8 captures every line of a
  candidate run with failures and asserts none holds `Authorization`. Case 9 (a missing libsndfile
  logged at start-up, start-up goes on) is the start-up test of R15.

## R24. Test fixtures and fakes (FR-034, constitution III)

- **Decision**: `tests/LabRadio.Tests/Fakes/GeneratedMp3.cs` builds MP3 bytes in code: N copies of
  one silent MPEG-2 Layer III frame, 22.05 kHz, 64 kbps, mono (header `FF F3 80 C0`, 208 bytes,
  576 samples per frame), so `Seconds(frames)` is exact by construction; distinct SHA-256s by
  frame count or a short ID3v2 header. No committed binary (L.5). Unreadable cases: random bytes,
  a truncated body, a WAV served as `audio/mpeg`. Hand-written RSS 2.0 fixtures shaped like the
  NHK podcast feed and nippon.com, invented text on `example` hosts, beside
  `Fixtures/feeds/feed.rdf`, with the README extended (L.6, 10.5). `FakeFeedServer` gains a
  content type per answer and default bodies per feed path. No real item or episode is committed;
  the G3 development items stay in the state root.
- **Alternatives**: a committed tiny MP3 (L.5); FFmpeg in tests (constitution III).

## R25. nippon.com wording check (FR-033, SC-016)

- **Decision**: a gate procedure outside `dotnet test` and outside the product code, run as G3 was:
  20 nippon.com items fetched by the radio's fetch tool under the etiquette (at least 720 min
  between fetches), none whose `item_id` is in the G3 development set of 2026-12-13, collected
  across fetches when one has fewer; each through the frozen T prompt (hash checked) on the GPU
  board's writer and the gate; a review sheet in the state root with one row per item: gate
  verdict and rule, brief, and for a passing brief the three marks (wrong subject, invented actor,
  changed tense) against the title. Pass: ≥ 14 of 20 pass the gate and ≤ 1 passing brief has a
  mark. The result or the count so far goes into the M3 exit record; the flag changes only by a
  deploy value after a pass. Steps: quickstart §9.
- The runner is a spike (rule 8.10), pinned by SHA-256 in the gate record; no product option forces
  a feed for a one-off check.
- Timing: the feed keeps about its 20 newest items, about 16 days (research §2.1), so one fetch
  near 2026-12-29 can hold 20 new items; an earlier fetch guards against a lower rate.

## R26. Exit checks (SC-001, SC-014, SC-015)

- **Decision**: the board checks of plan.md "Exit checks of M3". SC-014 records the enclosure host,
  the content type, the hop count, the size, `feed_seconds` and measured seconds, the sample rate,
  the `frames` cross-check and the decode time. The gain step measures one real episode with FFmpeg
  `ebur128` on the workstation before the counted programmes (quickstart §7). SC-015 fills the
  process table of `docs/process-improvements.md` (sessions against the plan of 2, range 2–3; the
  late-task share; escaped defects).

## Notes for the specification

Wording points found by the plan. The clarify session of 2026-12-20 (after the plan) resolved
points 1 to 6 as the plan reads them; the spec now states each (edge cases, FR-006, FR-008,
FR-011, FR-012, FR-013, FR-017, SC-007 case 12, SC-008 cases 13 and 14, SC-018, SC-019 case 9).
No point is open:

1. Edge case "The barrier never releases because a branch did not emit": it joins two cases. A
   branch that hangs ends at the preparation backstop, `preparation_timeout`; a branch that
   returns without sending ends the run idle at once with no output, `workflow_failed` (FR-003).
   A branch result sent after the barrier released is never delivered (R2); "ignore and log a
   second result" (FR-003) covers only a duplicate inside one release and on the news edge.
2. FR-011 lists the podcast link and the sign-off beside the allowance; the plan reads the one
   allowance setting as covering both (R13), so FR-031 keeps 16 settings.
3. FR-006 gives every feed a fetch interval ("podcast, daily"); under FR-008 the podcast feed's
   schedule is the programme day, and its entry has no `Interval` (R9).
4. FR-006's "age limit" of the podcast feed and FR-031's "episode age limit" are one value, the
   podcast feed's `MaxItemAge` (R9).
5. FR-017 "Now, <n> sentences in Japanese.": for n = 1 the plan says "Now, one sentence in
   Japanese." (R17).
6. FR-012 and the spec edge cases do not say what a robots.txt disallow of the enclosure gives:
   the plan sends no request, does not mark the URL requested, and omits `download_failed` (R10).

## Coverage

| Requirement | Research | Contract |
|---|---|---|
| FR-001 | R2, R3 | — |
| FR-002 | R4, R6 | running-order.md |
| FR-003 | R5, R2 | — |
| FR-004 | R7 | — |
| FR-005 | R8 | — |
| FR-006 | R9 | configuration.md |
| FR-007 | R10 | state-root.md |
| FR-008 | R11 | configuration.md |
| FR-009 | R12 | state-root.md |
| FR-010 | R13 | — |
| FR-011 | R13 | configuration.md |
| FR-012 | R14, R10 | state-root.md |
| FR-013 | R15, R16 | state-root.md |
| FR-014 | R17, R19 | running-order.md |
| FR-015 | R4 | running-order.md |
| FR-016 | R13, R16 | state-root.md |
| FR-017 | R17 | running-order.md |
| FR-018 | R17 | running-order.md |
| FR-019 | R17 | running-order.md |
| FR-020 | R18 | configuration.md |
| FR-021 | R18 | — |
| FR-022 | R18 | — |
| FR-023 | R19 | running-order.md |
| FR-024 | R19, R10 | running-order.md, state-root.md |
| FR-025 | R19 | running-order.md |
| FR-026 | R20, R9 | configuration.md |
| FR-027 | R20 | — |
| FR-028 | R20, R9 | configuration.md |
| FR-029 | R21 | — |
| FR-030 | R21 | configuration.md |
| FR-031 | R22, R9 | configuration.md |
| FR-032 | R23 | — |
| FR-033 | R25 | — |
| FR-034 | R24 | — |
| SC-001 | R26 | — |
| SC-002 | R6 | — |
| SC-003 | R21 | — |
| SC-004 | R18 | — |
| SC-005 | R8 | — |
| SC-006 | R12 | state-root.md |
| SC-007 | R13, R15 | — |
| SC-008 | R14, R10 | — |
| SC-009 | R17 | running-order.md |
| SC-010 | R18 | — |
| SC-011 | R20 | — |
| SC-012 | R10, R11 | state-root.md |
| SC-013 | R19 | running-order.md, state-root.md |
| SC-014 | R26, R15 | — |
| SC-015 | R26 | — |
| SC-016 | R25, R20 | — |
| SC-017 | R11 | — |
| SC-018 | R22, R9 | configuration.md |
| SC-019 | R16, R21, R23, R15 | — |
