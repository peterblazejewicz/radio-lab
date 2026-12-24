# Research: M5 resume and routing

Plan research for [spec.md](spec.md). Sources, in the order AGENTS.md 5.7, A.3, A.5 and A.6 require:
the local knowledge base (no note used); the vendored `agent-framework-builder-dotnet` skill
(`references/workflow-builder.md`); the source of the pinned packages; Microsoft Learn ("Microsoft
Agent Framework Workflows - Checkpoints"); the M1 to M4 design and code. Evidence marks: **Read**
(source or code read), **Stated** (official documentation), **Inferred**, **Internal lab
measurement** (stub executors on the pinned packages, Windows, partly Linux x64), **Board check**
(verified at the M5 exit, plan.md "Exit checks of M5"). `MAF:` stands for
`microsoft/agent-framework` at tag `dotnet-1.29.0`, `dotnet/src/Microsoft.Agents.AI.Workflows/`.
Shapes: [data-model.md](data-model.md); file forms: [contracts/](contracts/). Carried refactors and
FR-022 (one rule per check): [refactor-map.md](refactor-map.md).

## R1. Layout and packages

- **Decision**: no new project, no new package. New types go into the folders of
  `LabRadio.Director.Host` that own the behaviour: the ended rule and the `started` writer in
  `Playout/`, the checkpoint store and the build stamp in `Programme/`, the loader in `Workflow/`.
- **MAF pattern (A.6)**: checkpointed `Workflow`, then `AddSwitch`. The skill and Microsoft Learn
  (**Stated**) ask for stable executor ids, serialisable state and messages, and the same topology
  on a resume; the executor ids of M1 to M3 are constants, and every message is a record.
- **Alternatives**: durable workflows of the hosting packages (rejected: lab-radio §10, no Durable
  Task Scheduler).

## R2. One rule for the end of a programme (FR-001, SC-002 cases 1–6)

- **Decision**: one pure static function next to `AsRunReader`: the records of one programme and its
  running order (null = missing or unreadable) give ended or not. True for a programme-level record;
  else true when an order is given and each of its entries has an `ended` record. It replaces
  `MuteControl.HasEndedAsync`'s own test, the one of `CurrentProgrammeResolver.CurrentAsync` (page
  and `status`) and the programme-level test at the top of `PlayoutService.AirAsync`. Mute keeps its
  catch of the `JsonException`: an unreadable order becomes null.
- **Rationale**: the copies of M4 count any record of an index, so a `started` record of the last
  entry would end the programme. The rule is therefore built before that record exists.
- **Alternatives**: a stored "ended" flag (rejected: a second state that can disagree with the log).

## R3. `started` records (FR-002, FR-005, SC-002 cases 7, 10)

- **Decision**: `AsRunLog.RecordStartedAsync(order, entry)` beside `RecordEntryAsync`: same lock,
  same append. Playout calls it in `ProgrammeAir.PlayUnitAsync` after the mute re-apply and the
  lead-in decision and before `Publish(PlayoutState.Airing)` and the player call, not cancellable.
  The sink probe is no entry and gets no record.
- **Flushed** (**Read**): `JsonLines.AppendAsync` flushes to disk before it returns and starts a new
  line after a torn one, so a kill in the write costs at most that line.
- **A failed write** propagates, as a failed `ended` write does today: the entry does not play, the
  state stays idle, `AirContainedAsync` logs it, and the programme ends in this process. The next
  start goes on: with no record on storage the entry has not started; with one it counts as cut (R4).
- **Programme-level record**: `RecordProgrammeSkipAsync` refuses when any record exists, so a
  `started` record excludes it with no change.
- **Alternatives**: the write in the player (rejected: it knows no entry, and the probe uses it
  too).

## R4. `interrupted` records (FR-003, FR-004, SC-001)

- **Decision**: `AirAsync` reads the records; a programme that has ended by them, or that has a record
  and no readable running order, airs nothing and does not hold the programme gate. Else it writes
  `ended` with outcome `interrupted`, no reason and the time of the write for each content entry with
  `started` and no `ended` record, reads the records again, and only then applies the ended rule (R2),
  the hard-out branch, the wait and the air. The write is not cancellable. A continuity phrase stays
  open: it is ended later, as `played`, or as `interrupted` in the one place that would write `skipped`
  for it.
- **A stop of the host** (SIGTERM) writes no `ended` record for a continuity phrase; the next start
  plays it again. A content entry gets `failed`, `shutdown`, as in M1.
- **Why there**: the hard-out branch and `ProgrammeAir` then see ordinary records. Mute's start-up
  runs before playout's: it keeps mute on for that programme, and the gate release after `AirAsync`
  ends it.
- **Alternatives**: derived by each reader (rejected: every reader needs the rule); written at
  start-up for all programmes (rejected: only `AirAsync` holds the entries).

## R5. Restart rules in playout (FR-004, SC-001)

An entry is **open** when it has no `ended` record; only `ended` records count as earlier records. A
content entry is **cut** when its record is `interrupted`, or `failed` with `shutdown`. A unit is
**broken** when an earlier session recorded one of its entries, a link left out, with another outcome
than `played` and not as cut. All pairs are one unit, so a cut entry must not break it: only the
English sentence of a cut Japanese one is left out. The places that change in
`Playout/PlayoutService.cs`:

| Place | In M4 | From M5 |
|---|---|---|
| `_earlier` (constructor) | every record of an entry | `ended` records only |
| `_anyRecord` (constructor) | set by a record of an entry | also by a `started` record alone, else the programme would get a programme-level record that the log refuses |
| `SkipReason` | a unit with a recorded entry is `unit_incomplete` | only a broken unit is |
| `RunAsync`: fit check and `PlayUnitAsync` | take the whole unit | take the open entries without an English sentence whose Japanese one was cut; that one is `skipped`, `unit_incomplete` |
| `SomeUnitFits` | skips a unit with any record; fits the whole unit | skips a broken unit; fits the open entries |
| `EarlierReason` | a failed link is harmless when another entry of the unit played | the same for every link that did not play |
| `Resolve`, first news unit | any reason skips the later news units | a cut item does not |
| `Resolve`, content | content has played when a unit played whole | also when a content entry was cut; the sign-off follows it |
| `PlayUnitAsync`, stop of the host | the entry on air is `failed`, `shutdown` | content only; a continuity phrase gets no record |
| Every write of `skipped` | an entry without a record | an open entry with a `started` record gets `interrupted`, no reason |
| `SkipUnrecordedAsync` (order found after the hard out) | rest of a recorded unit is `unit_incomplete` | the rest of a broken unit and the English sentence of a cut Japanese one, else `hard_out` |

- **The ident**: cut, it is open and plays again first; ended with another outcome than `played`, it
  leaves `_identPlayed` false, which gives `ident_unavailable` to every later entry, as in M1.
- `SomeUnitFits` matters: without it a programme whose last open content is behind a recorded entry
  ends as `hard_out` or `sink_unavailable` at the first probe after the restart.
- **Repeat bound**: a phrase that crashes the host at each start plays again at each start; the hard
  out ends it, and the service unit waits 5 s between two starts (R25).
- **Alternatives**: a cut ident silences the day, or counts as played (rejected 2026-12-24: the
  programme must go on, and nothing airs before the synthetic voice is disclosed); an episode again
  from its start (rejected: content plays once); a new short phrase after a restart (rejected: one
  more stored text for no gain); a cut link left out (rejected: one rule for all phrases).

## R6. Readers of the as-run log (FR-006, SC-002 cases 8, 9, 11, 12)

| Reader | Change |
|---|---|
| Ended rule (mute, `status`, page, playout) | R2 |
| `PlayoutService`: earlier records, order found after the hard out | `ended` only (R5); interrupted records are written first (R4) |
| `AsRunReader.Played`, `PairAirings` (aired items, pairs, episodes) | none: they test `ended` and `played` |
| `AsRunReader.TerminalProgrammes`, `ProgrammeIds`; `AsRunLog`'s one-or-the-other test | none: programme-level records, ids and "any record" |
| `HistoryPage`, `StationTools` | every record as stored; `outcome` nullable; schema version 2 ([contracts/mcp-tools.md](contracts/mcp-tools.md)) |
| Page: entry on air | none: it reads `PlayoutState` |

- **Decision**: `AsRunEntry.Outcome` becomes nullable; null on `started` only. `StationTools`'
  schema version is the one constant for tool and error replies and becomes 2.
- **Consequence**: the strict reader no longer refuses an `ended` line with a null outcome. No path
  writes one.
- **M4 logs** read unchanged: every line has an event and an outcome that M5 knows.

## R7. Graph without the barrier (FR-008)

- **Decision**: `AddFanInBarrierEdge([pairs, podcast], runningOrder)` becomes `AddEdge(pairs,
  runningOrder)` and `AddEdge(podcast, runningOrder)`. `RunningOrderExecutor` does not change: its
  `Slots` state builds once, when the news, the pairs and the podcast result are there. A branch
  that sends nothing leaves the run idle and without output, which is `workflow_failed` today and
  stays so.
- **Rationale** (**Read**, and Internal lab measurement): a released barrier message is wrapped a
  second time when it is exported to a checkpoint (`MAF: Execution/FanInEdgeState.cs`,
  `Execution/StepContext.cs`, `Checkpointing/PortableMessageEnvelope.cs`); after a resume the
  running-order step gets records with default values, with no error.
- **Supersteps**: `Select`; news; pairs, podcast and the news slot; running order. Four checkpoints
  per run of 2.7–4.2 kB (Internal lab measurement).
- **Alternatives**: keep the barrier and resume only before it (rejected: a kill in the
  running-order build must resume too, SC-003); a sequential chain (rejected: the fallback of gate
  K4, join of the branches, only).

## R8. One workflow object per run

- **Decision**: the container holds a factory instead of the singleton `Workflow`: a delegate from
  `resumed` to `ProgrammeWorkflow.Build(services, resumed)`, called by `PreparationRunner` per run.
  `resumed` reaches the news executor as an extra factory argument (R15). The delegate is there
  because runner and counter tests put a workflow of their own into the container; tests that take
  the `Workflow` from it call `Build`. No expectation changes for that.
- **Rationale** (**Read**): a `Workflow` is owned by its runner from construction (`MAF:
  InProc/InProcessRunnerContext.cs`), and `ResumeStreamingAsync` does not release it when the
  restore throws (`InProc/InProcessExecutionEnvironment.cs`; `RunStreamingAsync` does), so the start
  from the beginning after a refused checkpoint needs a new object.
- **Trace** (**Read**): `Build` with `WithOpenTelemetry` starts one `workflow.build` activity (`MAF:
  WorkflowBuilder.cs`, `Observability/ActivityNames.cs`). Built inside the run's activity it is a
  child of `prepare_programme`, so the present trace tests (one root, every span under it) keep
  their expectations (**Inferred**; the first test run of the task verifies it).

## R9. Checkpoint store (FR-007, SC-004 case 15)

- **Decision**: `CheckpointStore : JsonCheckpointStore`, passed to
  `CheckpointManager.CreateJson(store)`; `RunStreamingAsync(workflow, start, manager, sessionId:
  programmeId, …)` and `ResumeStreamingAsync(workflow, checkpointInfo, manager, …)` (`MAF:
  Checkpointing/JsonCheckpointStore.cs`, `InProcessExecution.cs`). Folder and file form:
  [contracts/state-root.md](contracts/state-root.md). Writes go through `AtomicFile` (temp file,
  flush, rename), whose `*.tmp` leftovers `TempFileCleanup` already deletes at start-up.
- **Index**: `RetrieveIndexAsync` lists the folder by sequence, oldest first, the order that the
  interface states. MAF calls it in every restore (`InProc/InProcessRunner.cs`), so it is
  implemented; no caller passes `withParent` (`CheckpointManager.cs`, `InProcessRunner.cs`), so the
  store ignores it.
- **A write that fails** is contained in the store: one log line, and the `CheckpointInfo` is
  returned. A store that throws ends the run with a `WorkflowErrorEvent` (Internal lab measurement),
  and an error event wins over a written running order in the runner. The checkpoint before the
  failed one stays usable; the resume then runs one more step again, which R16 makes safe.
- **Rationale**: the package's `FileSystemJsonCheckpointStore` creates the file in place and keeps
  an index file, so a kill in the write can leave a damaged checkpoint (**Read**).
- **Trust** (**Stated**): checkpoint storage is a trust boundary. The files stay in the director's
  own state root.
- **Alternative**: an index file (rejected: a second file that must agree with the folder).

## R10. Build stamp (FR-011, SC-004 case 11)

- **Decision**: a string of the module version ids of four assemblies, joined: the director host,
  the contracts, the shared project and the MAF Workflows package. It is in every checkpoint file. A
  test reads the assembly names in the checkpoints of one run and checks that each assembly of this
  repository among them is in the stamp.
- **Rationale**: MAF compares executors, edges and outputs (`MAF: Checkpointing/WorkflowInfo.cs`)
  and matches a type without its assembly version (`Checkpointing/TypeId.cs`), so it accepts the
  state of another build. Release builds are deterministic and hold no commit hash, so the same
  source gives the same stamp and a changed one does not.
- **Not covered**: configuration. A resume after a changed setting keeps the stored `start_at` and
  `hard_out_at` (plan.md "Risks").
- **Alternatives**: the informational version (rejected: equal for two builds of one version).

## R11. A finished run (FR-008, SC-004 case 14)

- **Decision**: before a resume the host reads the newest checkpoint. The run is finished when
  `runnerData.queuedMessages` holds no message; the host then records `workflow_failed` and starts
  nothing. A test on a finished run pins the member names against the package.
- **Shape** (**Read**; `MAF: WorkflowsJsonUtilities.cs`, `Execution/RunnerStateData.cs`,
  `Execution/StepContext.cs`): camelCase JSON with `stepNumber`, `workflow`, `runnerData`
  (`instantiatedExecutors`, `queuedMessages`, `outstandingRequests`), `stateData`, `edgeStateData`,
  `parent`. `queuedMessages` is an object from receiver id to a list. After the last superstep it is
  `{}`; an empty list under a key is no message either. A missing member is a damaged checkpoint.
- **Rationale**: MAF writes a checkpoint after the last superstep too, and a resume of it waits for
  input that never comes (`MAF: Execution/AsyncRunHandle.cs`,
  `Execution/StreamingRunEventStream.cs`), so the run would end only at the backstop.
- **Alternative**: a marker file at the end (rejected: a crash before it leaves the same case).

## R12. Decision order of the runner (FR-008 to FR-011, SC-004)

`PreparationRunner.PrepareScheduledAsync` decides in this order; the first match wins:

| # | Check | Result |
|---|---|---|
| 1 | running order or programme-level record exists | nothing starts, no record |
| 2 | now + lead > hard out − minimum length | `missed_slot` |
| 3 | start count is 5 | `preparation_failed` |
| 4 | start count is 0 | count 1; folder of the id deleted; run from the beginning |
| 5 | count is 1 to 4; newest checkpoint is usable and finished | `workflow_failed` (R11); not counted |
| 6 | count is 1 to 4; newest checkpoint is usable | count + 1; resume from it |
| 7 | count is 1 to 4; none, damaged or of another build | count + 1; folder deleted; run from the beginning with `resumed` set |

- "Usable" = the file parses, holds the present build and is not refused by `ResumeStreamingAsync`.
  A refusal is any exception that is not the cancellation (`InvalidDataException`, `JsonException`,
  `KeyNotFoundException`, `InvalidOperationException`; **Read**): one log line with the exception
  type, then row 7 with a new workflow object.
- Only the newest checkpoint is tried: an atomic write leaves no damaged one, so a damaged file
  means a fault that the older ones can share.
- `RunAsync` stays the one run path: activity, gate, backstop of now + lead, event loop, outcome.
  Only how the run is opened differs. The speech readiness check runs only for a start from the
  beginning; a resume keeps the value of its start message (`Window` state).
- The backstop and `start_at` need no code: the backstop is set per `RunAsync`, and the
  running-order step reads the stored window. Each branch opens its budget when it runs.
- An error event of a resumed run is `workflow_failed`, as in every run; there is no further start.
- **Five starts** (`PreparationCounter.MaxStarts`, a policy value): they cover a deploy, a reboot and
  two unrelated crashes in one preparation. A count that cannot be read or parsed gives 4: the true
  count is not known, and the limit still holds after one fault. When the storage fault lasts, the
  write of the new count fails and the day ends `workflow_failed` (R13).
- **Alternatives**: one resume, as in M1 (rejected: a deploy and one crash cost the day, ident
  included); no count (rejected: a crash that always comes in one step restarts the host until the time
  rule ends the day, for hours, with the page and the tools down); a count of starts from the same
  checkpoint (the better rule, but a new form of the count file; left for later).

## R13. Exception in a live host (FR-023, SC-010 cases 8, 9)

- **Decision**: one private method wraps the scheduled and the development preparation. An exception
  that is neither the host stop nor the caller's cancellation → one log line and a programme-level
  `workflow_failed` record; written before the gate is released, so mute finds the programme ended.
  When that record cannot be written, the exception propagates as today (the scheduler and the
  development run log it).
- **Rationale**: the counter, the as-run read or the folder can throw; today the scheduler logs that
  and leaves the day open and mute on.
- **Alternative**: a catch in the scheduler (rejected: a second copy for the development run).

## R14. Deletion and start-up order (FR-014, FR-015, SC-004 cases 16, 18)

- **Decision**: the runner deletes `checkpoints/<programme_id>/` after the programme-level record or
  the running order is written, before the first start of an id (scheduled or development), and in
  `PreparationRunner.StartAsync` for every folder except one that can still resume: the scheduled
  programme of the present or the next local day with no running order, no programme-level record
  and a start left. A failed deletion is logged and tried again at the next start; a graceful
  stop deletes nothing.
- **Why the next local day**: with a slot shortly after local midnight the preparation starts on the
  day before, and the scheduler starts from the present local day.
- **Order** (**Read**): `DirectorApp` registers start-up checks, temp-file clean-up, feed source,
  playout, `PreparationRunner`, `PreparationScheduler`; the .NET host starts them one after another
  in that order (`dotnet/runtime` at `v10.0.0`, `Microsoft.Extensions.Hosting/src/Internal/Host.cs`,
  `ServicesStartConcurrently` off), and the web server is registered last (`dotnet/aspnetcore` at
  `v10.0.0`, `src/DefaultBuilder/src/WebApplicationBuilder.cs`). So the deletion ends before the
  scheduler runs and before the development trigger is reachable. Playout's air may run at the same
  time; it touches no checkpoint.
- **What a checkpoint refers to stays**: nothing sweeps the WAV files of `audio/`, and the episode
  sweep keeps the newest stored episode that has not aired, which is the chosen one (**Read**,
  `Podcast/EpisodeRetention.cs`, `EpisodeChoice.cs`). The K4 run in the running-order build pins it.

## R15. Writer on the resume (FR-012 rule 1, SC-005 case 1)

- **Decision**: `ReplayChatClient` gets an optional inner client that answers a request with no
  record. In `live` mode `WriterAgent` holds a second chain, corpus first and then the recording
  client; `NewsExecutor` passes `resumed` to `WriteAsync`, for a resume from a checkpoint and for
  the start from the beginning that replaces it. Time limits, the reasoning check and the gate are
  the same path. A reply from the corpus is not recorded again. `replay` mode does not change.
- **Health wait**: unchanged. The news step waits for the model server before the first item, also
  when the corpus holds every reply; with the server down the last good bulletin airs.
- **Consequence**: the corpus key holds the prompt, the message and the model file, not the
  programme, so on a resume a reply recorded on an earlier day also answers.
- **Alternatives**: corpus first in every run (rejected: M1 FR-038, `live` calls the server).

## R16. Every step may run more than once (FR-012, FR-013, SC-005)

| Step | What makes the second run safe | Exists | Test |
|---|---|---|---|
| `Select` | reads only | yes | SC-004 case 9 |
| News: writer calls | corpus first on a resume (R15) | new | SC-005 case 1 |
| News: `GateResult` lines | the last line per (`programme_id`, `item_id`) counts for every reader | yes | SC-003 news kill |
| News: last good bulletin | whole file replaced, scheduled run that ends ready only | yes | SC-003 news kill |
| `speak` and download, every step | the speech host reuses audio by content id; the director reuses its valid stored file | yes | SC-005 case 2 |
| Pairs | choice seeded by `programme_id`, on as-run records that the preparation does not change | yes | SC-005 case 3 |
| Podcast | the URL is marked as requested before the request; a stored file is reused | yes | SC-005 case 4, SC-003 podcast kill |
| Loader (US3, news routing) | reads only | new | SC-006 case 5 |
| Running order | segment summary and `RunningOrder` replaced as whole files | yes | SC-005 case 5, SC-003 last kill |

A repeated `speak` still sends one A2A call: its request key is new per call, the audio is not
rendered again. SC-005 counts renders and downloads, not calls.

## R17. Logs, trace, secrets (FR-014, FR-015, SC-004 cases 17, 19, 20)

- One line per resume: `programme_id` and step number. One line per refusal with its reason:
  `running_order_exists`, `programme_ended`, `missed_slot`, `preparation_failed`, `workflow_failed`,
  `no_checkpoint`, `checkpoint_damaged` (with the exception type), `other_build`. Never the content
  of a checkpoint.
- The resumed run is its own `prepare_programme` activity with the same `programme_id` tag; a
  checkpoint holds no trace context (**Read**, `MAF: Checkpointing/PortableMessageEnvelope.cs`).
- Secrets: messages and state hold handoff records only. A test puts a recognisable value into every
  configured secret, runs a preparation and scans every checkpoint file.

## R18. News switch and loader (US3, FR-016, FR-017, SC-006; contingency cut)

- **Decision**: `LastGoodBulletinExecutor`, id `last-good-bulletin`, `Executor<SegmentResult,
  SegmentResult>`, over `LastGoodBulletinStore.ResolveAsync` with the reason of the omitted result
  it gets. The edges of the news executor become:

```csharp
.AddSwitch(news, s => s
    .AddCase<SegmentResult>(r => r is { Status: SegmentStatus.Ready }, [pairs, podcast, runningOrder])
    .WithDefault([loader]))
.AddFanOutEdge(loader, [pairs, podcast, runningOrder])
```

- **API** (**Read**): `WorkflowBuilderExtensions.AddSwitch`, `SwitchBuilder.AddCase<T>` and
  `WithDefault`; the predicate gets the default value for another type, so the pattern has no null
  case of its own. A switch is one fan-out edge with a selector. A day through the loader has one
  superstep, so one checkpoint, more.
- The news executor loses its two calls of the fallback function and emits ready or omitted; the log
  line "fresh news failed" moves to the loader.
- **Budget**: `LabRadio:Programme:LastGoodBudget`, required, `00:00:01` to `00:01:00`, start value
  `00:00:10` ([contracts/configuration.md](contracts/configuration.md)): the loader reads one small
  JSON file and the headers of at most seven WAV files. The budget is a `CancellationTokenSource` on
  `TimeProvider`, opened first and checked after the read. On its end or any error: omitted with the
  reason of the news failure and one log line; the run's own cancellation propagates.
- **Lead**: lead > news + loader + max(pairs, podcast) + running order.
- **Alternatives**: a literal limit (rejected: constitution IV, every timeout is configured); the
  running-order budget (rejected: the lead rule would not count it).

## R19. Equality with M4 (FR-018, SC-006 cases 1–3)

- **Decision**: three characterisation tests (a ready, a fallback and an omitted day on fixed fakes,
  with the whole `RunningOrder` and segment summary as expected values) are written and green before
  the switch, and do not change with it. "One news result per consumer" is counted from the executor
  events and the messages of the run.
- The as-run records follow from the running order; playout does not change in US3.

## R20. K5 cases (hard out and as-run; SC-001)

- One class `Playout/CrashRestartTests`, one test per case, on `PlayoutRig` and `FakeTimeProvider`.
  A first session plays for real until the kill point, with a held play of `ScriptedAudioPlayer`;
  the second session starts on a copy of the state root, so the first one cannot write into it.
  Cases 7 and 8 (between the record and the player) write their records through `AsRunLog` with no
  player call: case 7 leaves the log of a cut phrase, case 8 the same log as case 2.
- One assert helper checks the counts of SC-001 in every case. `PlayoutRig.Records()` returns the
  `ended` records, and a new member returns all, so the count expectations of M1 to M4 stay.
- Case 1 (a resume that is ready after `start_at`) runs the runner and playout of one host. Cases 15
  and 16 stop the first session through the host's stop in a held play.

## R21. K4 runs and the process kill (SC-003, SC-006 case 5)

- **Two hosts**: a second `ProgrammeRig` host starts on a copy of the state root as it is on disk at
  the kill, with a clock of its own at the same time and the same fake servers. The first host stays
  blocked on its own root until the asserts are done. The copy leaves out `*.part` and `*.tmp`:
  start-up deletes them, and an open part file cannot be copied on every system.
- **Hold point with no production seam**: `TrackingTimeProvider` gets a hold on the next timer of a
  given due time: it signals that the timer was made and blocks the caller until it is released.
  Each budget is the first statement of its step, so its timer marks the step's start; the test
  gives the held budget a value that no other timer has.

| Kill | How the step is held | On disk at the copy |
|---|---|---|
| in the news step | the fake model server hangs on the second item | checkpoint of `Select`; one recorded reply |
| just after the news checkpoint | hold on the first branch budget (the branches start one after another, after the checkpoint is written) | checkpoint of the news step; no branch has done work |
| in the pairs executor | the fake speech server hangs on the first English line | the same, with the episode stored |
| in the podcast download | the fake enclosure server holds the body | the same, with the URL marked as requested |
| in the running-order build | hold on the running-order budget | checkpoint of the branches |
| in the loader (SC-006) | hold on the loader budget | checkpoint of the news step |

- **Asserts** per run: an outcome arrives; one `RunningOrder` with the entries of an uninterrupted
  run on its own root; the counts of FR-013; the log line of a resume, not of a start from the
  beginning; and, from the executor activities of the resumed run, no executor whose superstep has a
  checkpoint (never `select`; not `news` after its checkpoint). Request counts alone cannot show a
  repeat, because the corpus answers the writer on a resume (R15).
- **One real process kill**: an explicit test writes checkpoints through the store in a loop to a
  folder from the environment, the way the explicit replay-seed test takes its state root. A normal
  test starts the test program again with only that test, waits on the condition "several files are
  there", kills the process, waits for its exit and reads the newest checkpoint through a new store.
  No real-time limit decides the result. The command line of the test program is an assumption that
  the task verifies.
- **It proves** that the folder of a killed process is readable by a new one on the system that runs
  the gate. One kill rarely hits a write, so it does not prove that a write is atomic (Internal lab
  measurement: a store that writes in place leaves a damaged file in 0 to 40 of 100 kills, by system
  and file size). `CheckpointStoreTests` pins that with no process: a cut write (a `*.tmp` file
  beside the older files) is not listed, and the newest whole file is the one read. **Not proven**:
  linux-arm64 (Board check, SC-011) and a power loss (the rename is not flushed with its folder).

## R22. Resume and record cases (SC-004, SC-002)

| Cases of SC-004 | How the state is made |
|---|---|
| 1, 2, 3, 4, 5 | hand-written order, record, clock or count 5 (cases 4, 5), count 4 (case 4) beside a real checkpoint; the runner is called |
| 6, 7, 8 | resume with a branch that hangs; the clock moves past the backstop, `start_at`, a branch budget |
| 9, 10, 11 | the checkpoint folder removed, the newest file cut, its `build` changed |
| 12 | checkpoint of a run with speech down, resumed with speech up |
| 13 | the first host is stopped, not abandoned |
| 14 | the workflow run to its end without the runner, so nothing is recorded; start count 1 |
| 15 | a file at the path of the programme's checkpoint folder |
| 16, 18 | leftover folders before the host starts; folders after an outcome |
| 17, 19, 20 | file scan, the log list, the activity listener of the present trace tests |
| 21 | two holds, each on a second host over a copy of the state root (R21) |
| 22 | the count file cut, one without `starts`, one held open without sharing, one with its read access denied |

SC-002 case 10 (unwritable `started`) puts a folder at the path of the as-run log. Case 11 reads a
hand-written M4 log. Cases 1 to 3 and 12 extend the mute, `status`, page and MCP contract tests.

## R23. Podcast wording: cases and their tests (FR-019, FR-020; verify only)

Every case has a test; no new test is needed.

| SC-007 (episode store) | Test in `Source/EpisodeStoreTests` |
|---|---|
| 1 stored | `MergeAsync_ValidEnclosure_StoresTheEpisodeAsync` |
| 2–6 not HTTPS, other host, user info, port, type | rows of `MergeAsync_FailedCheck_SkipsAndLogsTheCheckAndHostAsync` |
| 7 show fields | `MergeAsync_ConfiguredFields_ComeFromTheFeedDefinitionAsync` |
| 8 later read | `MergeAsync_KnownEpisode_RefreshesOnlyTitleAndFeedSecondsAsync` |
| 9 corrected URL | `MergeAsync_UrlCorrectedByALaterRead_StoresTheEpisodeAsync` |

| SC-008 (podcast candidate) | Test in `Podcast/EpisodeChoiceTests` (C) or `Workflow/PodcastCandidateExecutorTests` (P) |
|---|---|
| 1 aired | C `Choose_AiredInScheduledProgramme_PassesItOver` |
| 2 development airing | C `Choose_DevelopmentAiring_DoesNotCountAsync` |
| 3 newest | C `Choose_FreshEpisodes_ChoosesTheNewest` |
| 4 age | C `Choose_OlderThanMaxItemAge_PassesItOver` |
| 5 requested, not stored | C `Choose_RequestedNotStored_PassesItOver` |
| 6 too long by feed | C `HandleAsync_FeedSecondsAgainstHardOut_FitUpToAnEqualSumAsync` |
| 7 no feed length | C `HandleAsync_NoFeedSeconds_ChecksTheFitOnTheMeasuredSecondsAsync` |
| 8 measured length | C `HandleAsync_MeasuredSecondsUnlikeFeedSeconds_ReplaceThemAsync` |
| 9 restart | C `HandleAsync_RestartRunOfSameProgramme_ReusesTheStoredFileAsync` |
| 10 none fresh | C `HandleAsync_NoFreshEpisode_IsOmittedNoEpisodeAsync` |
| 11 budget | P `HandleAsync_BodyStallsPastPodcastBudget_IsOmittedBudgetExhaustedAndPartIsGoneAsync` |
| 12 no meter | C `HandleAsync_MeterUnavailable_IsOmittedEpisodeUnreadableWithNoRequestAsync` |
| 13 stored, too long | C `HandleAsync_StoredFileTooLongOnMeasuredSeconds_IsOmittedWithNoRequestAsync` |
| 14 URL not sendable | C `Choose_UrlMayNotBeRequested_PassesItOver`; C `HandleAsync_NewestOnAHostNoLongerConfigured_AirsTheOlderAsync` |
| 15 the same, stored | C `Choose_StoredFromAHostNoLongerConfigured_ChoosesIt` |

## R24. Board checks (SC-011)

- The director is a systemd user unit with `Restart=on-failure` and no `KillMode`, so the default
  ends every process of the unit before the restart, the player included (**Stated**, systemd.kill,
  systemd.service; Board check). `SIGKILL` on the main process is a failure and restarts the unit.
- The preparation kill needs a scheduled programme: a development run never resumes. The kill on air
  can use a development run, whose order playout adopts after a restart as any other.
- Steps, measures and passes: [quickstart.md](quickstart.md).

## R25. Restart delay of the service units (FR-025, SC-011)

- **Decision**: `RestartSec=5` in both units of `deploy/systemd/`; `Restart=on-failure` and
  `RestartPreventExitStatus=78` stay.
- **Why**: systemd starts a unit at most 5 times in 10 s by default and does not restart it any more
  after that; the default delay is 100 ms, so five quick crashes would end the day (**Stated**:
  [systemd-system.conf(5)](https://www.freedesktop.org/software/systemd/man/latest/systemd-system.conf.html),
  [systemd.unit(5)](https://www.freedesktop.org/software/systemd/man/latest/systemd.unit.html)).
  With 5 s between two starts at most 3 fall into 10 s. The limit in force on the director board is
  read in the check of SC-011.
- **Alternatives**: no start limit (`StartLimitIntervalSec=0`) with the short delay (rejected: a
  crash loop would start the host many times a second); a crash counter in the host (rejected: the
  service manager has one).
