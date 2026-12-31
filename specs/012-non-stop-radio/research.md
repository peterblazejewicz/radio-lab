# Research: M11 Non-stop Radio

Phase 0 of [plan.md](plan.md). Facts about the code were read in the M10 code (tag `m10`). Facts about overlapping runs and MCP
come from a disposable test on the workstation with the pinned versions (**measured**: Internal lab measurement). **Read** marks a
fact from a package source or documentation that no run showed, **inferred** a conclusion. Director paths are relative to
`src/LabRadio.Director.Host/`. Types and file forms: [data-model.md](data-model.md).

## Open points of the specification

| Point | Result |
|---|---|
| The play margin, so that the shortest fill fits into the 60 s of FR-017 (start of a block) | 5 s, as today; the highest valid value falls from 30 s to 10 s (R9) |
| How the dry run is started | a command of the director program, `--dry-run`; it needs no running director (R14) |
| How two preparations learn of each other's choices, also after a restart | one in-memory register, with a choice file beside the checkpoints of each run (R4) |
| Where "dropped items" are kept | in the log of the check results, which has each of them already (R7) |
| Unit, place, state and token of the audio output agent | R17, R18 |
| What a development run does to the times of its blocks | fixed from the request; the first block starts when it is ready (R6) |

## R1. Several workflow runs at once (FR-009, FR-010, FR-012)

- **Decision**: one run for each block, started by the host on a new `Workflow` instance, with the block id as the session id and
  one shared `CheckpointManager` over `CheckpointStore`. No parent workflow. The host makes sure that a block has at most one run.
- **Rationale** (measured, `Microsoft.Agents.AI.Workflows` 1.29.0):

  | Case | Result |
|---|---|
  | 200 pairs of overlapping runs with one shared manager, 200 with one manager each | 0 wrong outputs, 0 checkpoint files with a foreign id |
  | 2,000 runs, 32 at once, one shared manager | 0 wrong outputs, 0 faults |
  | one of two runs is cancelled, disposed or throws, 6 kinds, 50 pairs each | the other run: 0 wrong outputs, the same checkpoints as alone |
  | both runs of a pair ended inside an executor by dispose or cancel and resumed at once with a new manager, 2 × 100 pairs, one process | 0 wrong, 0 foreign |
  | spans, log scopes and ambient values of 200 pairs, each run opened in its own activity | 0 in the wrong trace. When both runs were opened inside one activity, 28 were wrong |
  | the same session id used twice at once, 50 times | never refused, and 50 of 50 folders had the checkpoints of both |

  So a run keeps apart from another one, but nothing in MAF guards a session id: `PreparationRunner` keeps the set of running ids.
- **Session id**: `2026-12-30T0700` runs, stops and resumes; with a `:` no checkpoint was written on Windows.
- **In tests**: `CheckpointManager.CreateInMemory()` is not safe for runs that overlap (measured: faults and wrong outputs in 5,000
  runs, 32 at once). Tests of overlapping runs use the file store in a temporary folder.
- **Alternatives**: a parent workflow with a sub-workflow for each block (waits for all children before it checkpoints, research
  document §9.11); one workflow instance for all runs (a second run on it throws).

## R2. Block ids (FR-008)

- **Decision**: `yyyy-MM-ddTHHmm`: the local date of the broadcast day and the planned local start. Development blocks keep the form
  `yyyy-MM-dd.<n>`, one number for each block.
- **Rationale**: as text it sorts in the order of air; the letter `T` sets it apart from `yyyy-MM-dd` and `yyyy-MM-dd.<n>`; it is a
  valid folder name on both systems. `ProgrammeIds.IsDevelopment` (date, dot, number) stays true for development runs only.
- **Alternatives**: `yyyy-MM-dd.HHmm` (reads as a development id); a running number (changes when the timetable changes).
- **Clock change**: planned starts go through the rule of `ProgrammeClock` (a gap moves forward, an overlap takes its first
  occurrence). A block whose start is then not before that of the next one has no time on that day and is left out.

## R3. One timetable in the configuration (FR-001, FR-006, FR-007)

- **Decision**: a list, `LabRadio:Timetable:<n>`, with `Start`, `News`, `Pairs` and either `Shows:<m>` or `Repeats`, the start of the
  block that it repeats ([contracts/configuration.md](contracts/configuration.md)). `LabRadio:Timetable` set to an empty text is the
  empty timetable; no such key at all stops start-up.
- **Rationale**: the feed list has this form, so its index rules and messages are reused. A repeat that names a start, not an index,
  survives a new block before it.
- **Alternatives**: a JSON file in the state root (a second source of settings); one text line for each block (a parser of its own).
- The check of the planned requests stays in `FeedListSettings`, now with one fetch for each news block for a dated show. A
  broadcast day can span two UTC dates; the check counts all its fetches on one.

## R4. Reservation (FR-005, FR-011, FR-026)

- **Decision**: one singleton, `Reservations`, holds for each block that has not ended the item, pair and episode ids that it chose. A
  step chooses and claims inside one lock, which is held for the choice only, never for a request. The claims of a run are written to
  `checkpoints/<block-id>/choices.json` before the step goes on. When the running order is written, its entries take the place of the
  claims; when the block ends, both go.
- **After a restart** the register is filled from the running orders and choice files of all blocks that have not ended, before any
  preparation starts. This holds also for a run that waits for the end of a pause.
- **Rationale**: the claims must outlive a stop, and a waiting run has not restored its executors yet. Its checkpoints are package
  JSON whose form is not ours to read, so the ids stand beside them in a file of our own, in the same folder and removed with it. A
  step that runs again after a kill finds the claims of its own block and may take them again.
- **Counts**: for the turn of the shows and the rotation of the pairs a claim counts as an airing now. For the limit of two starts a day
  (FR-005) an episode has the starts of the as-run log, plus one for each block of that day that still holds it, plus one when the
  repeat of a block that names it is still to come. The same facts protect a file in the archive (FR-026), but for fill that
  playout has added and that has ended in its block, which does not play there again: `EpisodeArchive` removes under the same lock.
- **Alternatives**: claims in memory only (lost with a stop); claims read from the checkpoints (unstable form); a database (nothing else
  needs one).

## R5. Schedule of the preparations (FR-010, FR-012, FR-013)

- **Decision**: `ProgrammeGate` goes. `PreparationScheduler` walks the blocks in order, waits for planned start minus lead, then takes
  one of two places (`SemaphoreSlim(2, 2)`) and starts the run without waiting for its end. One loop takes the places, so a third
  block that is due waits and the order stays. Playout does not depend on it: each side reads the running order store.
- **Rules for a block**, as for a programme today: at most `PreparationCounter.MaxStarts` (5) starts; the preparation lead as time
  limit; `missed_slot` when now + lead is after end − `MinimumLength`. A start after a counted one gets `missed_slot` only from end −
  `MinimumLength` on, and that moment ends it when it comes before the lead: with two preparations at once less than a lead is left of the
  first block, so the rule for a first start would refuse every resume of it (decided 2026-12-31). So that a block of the least length can be prepared at all,
  `MinimumLength` must be at most half the lead; start-up checks it.
- **One call at a time to each host**: a lock in `SpeechClient`, and in `WriterClient` one for the writer host and one for the translator,
  held for one text with its retry. The budgets of a call start when it has the lock. The writer program serves one call at a time too, but
  there the wait counts against the limit of the call (read): two headlines at once, at the highest measured 3.7 s each, would pass the
  7 s of the translator (Internal lab measurement) and lose one (decided 2026-12-30).
- **Shared files**: `GateResultLog`, `PhraseIndex` and `LastGoodBulletinStore` have no lock today and `AudioDownloader` writes to a fixed
  `<id>.part`, which was safe with one run (read). With two writers at once `AtomicFile` failed in 500 of 500 tries and `JsonLines` in 252
  (measured, Windows). Each gets a lock of its own; the downloader one for each id.
- **Resume**: a restart lists the checkpoint folders. A folder of a block that has not passed is resumed in the order of air, two at a
  time, when no pause holds it back; any other folder is deleted, as is one of another build (`BuildStamp.Current`). A preparation that a
  deployment cut starts again.
- **Changed timetable** (it is read at start-up only): the choice file has the definition of its block, written when the preparation starts,
  because the checkpoint is package JSON (R4). When the timetable has another end, other parts or other shows for that start, the folder is
  deleted and the block is prepared again; its count of starts stays, because a crash that always comes in one step can come after the change
  too. A written running order stays and airs up to the end that the timetable gives now; one of a block
  that is gone gets the records of a block that passed (R10).
- **Alternatives**: a queue with worker tasks (two places in a loop do the same); a limit for each kind of step (nothing needs it).

## R6. Pause and development run (FR-016, FR-054)

- **Decision**: one component, `BroadcastControl`, holds what may air now: the timetable, a development run or nothing. Two files in
  `playout/`: `pause.json` and `development-run.json`. Playout, scheduler and stock ask it before each new entry, preparation or
  download.
- **States**: `on_air`, `pausing` (something of the broadcast still runs), `paused`. A development run is refused as `busy` in the first
  two while a timetable is set.
- **Development run**: its blocks have fixed times from the request, block i from now + i × length, so whether it ends inside the window
  is known at the request. The first block starts when it is ready and loses the time of its preparation (about 40 s, Internal lab
  measurement); no fill bridges that wait, and it gives no silence record of its own (R12). The first two blocks are prepared at once. Its
  time limit for a preparation is the end of the block, not the lead, and `missed_slot` does not apply.
- **Alternatives**: times that shift when the first block is ready (whether the run fits is then not known at the request); a
  setting that switches the timetable off (needs a restart, against the decision of 2026-12-30).

## R7. Reading the logs once (FR-024, FR-029)

- **Decision**: `JsonLinesTail<T>` in `LabRadio.Shared` keeps the byte offset after the last whole line and reads only what follows.
  `AsRunIndex` (in the place of `AsRunReader`) and `GateResultIndex` fold each new record into the facts that the radio asks for; whole
  records are kept for 8 days.
- **Rationale**: every accessor of `AsRunReader` reads the whole file today, twice for one status (read). About 14 blocks with 30
  entries each give about 840 records a day, 300,000 a year (inferred); the folded facts grow with the episodes and items, not
  with the records.
- **Line rules** (read in `JsonLines`): an append first ends a torn line with a line break, so the tail never consumes a line without
  its end; a line that cannot be read is skipped and counted once; a file shorter than the offset is read again from the start.
- **Dropped items**: a check result with the verdict `drop` has the item id already, so the memory of FR-029 is the set of ids whose last
  result in any block is `drop`. Development runs count, because the same check would drop the same text again. An item lost to
  the writer, a translator, the speech host or a time limit leaves no such row and may be chosen again.
- **Alternatives**: a file of its own for dropped items (a second truth); SQLite (a new package for two append-only logs); a log
  for each month (many files to read for "aired").

## R8. Shape of the workflow for a block (FR-001, FR-003, FR-004, FR-019, FR-030)

- **Decision**: the graph of M5 stays: select → news → switch → (last good bulletin) → pairs and episodes in parallel → running order.
  The start message carries the block. A step that the block does not have gives its one result at once, omitted as `not_planned`.
- **Episodes**: the episode step takes several, one after another, against the time left after `FitAllowance`, which stands for ident,
  news and pairs as today, plus the length of the bulletin that it chose. It runs beside the pairs, so it cannot know their exact length; the
  running-order step then lays the entries out exactly and closes the rest with planned fill.
- **NHK in the place of the news**: the switch passes the news result to the episode step. When it is omitted and the block has news, the
  step first takes the newest bulletin of a dated show that has not aired. The running-order step puts an episode of a dated show
  before the pairs. Both downloads of FR-003 are thus counted in one step.
- **Repeat**: the episode step reads the running order of the earlier block and takes its episodes in order, from stored files, without
  the fill, the dated shows and those that failed to play. When none is left it chooses by FR-003 from the shows of that block.
- **No ident at the preparation**: when it comes neither from the store nor from the speech host, the running order is written without that
  entry. Playout then has an ident that has not played (R10) and takes it from `StationPhrases` once its file is there.
- **No running order** in one case, as today: the block has no part and no piece of fill (`content_omitted`). Its time is then that of a
  failed block (R10).
- **Rationale**: branches that always emit (gate K4) and the switch keep their tests; no budget rule changes.
- **Alternatives**: pairs before episodes (exact, but no parallel branches, and longer); a graph for each kind of block (a graph that
  differs from the checkpoint throws at the resume); a further step for NHK (its own budget in the lead).

## R9. Fit, margin and early start (FR-002, FR-017, FR-018, FR-019)

- **Decision**: `UnitFit` stays the one rule: a unit starts only when now + its play limits and gaps end by the end of the block.
  Planning walks the block with a clock of its own: a unit fits by its play limit, then the clock moves on by its real length
  (seconds and gaps). `LabRadio:Playback:Margin` keeps its value of 5 s; its highest valid value becomes 10 s.
- **Rationale**, for one pair as fill (link about 3 s, Japanese and English about 2.5 s each, pause 3 s, two gaps of 0.5 s, one lead-in of
  0.7 s, inferred from the measured 41 s for 5 pairs):

  | Margin | Play limit of one pair with its link | With the sign-off (4.5 s) after it |
  |---|---|---|
  | 5 s | 28 s | 38 s |
  | 10 s | 43 s | 58 s |
  | 15 s | 58 s | 78 s, over the 60 s of FR-018 |

- **Early start**: when the piece on air has ended and no fill fits before the planned start, the next block starts at once if it is
  ready and at most 60 s are left. With more time left (nothing in the stores) there is silence until 60 s before.
- **Sign-off**: the last block keeps its play limit free, so planned and run-time fill stop before it. It airs when no fill fits any
  more, at the earliest 60 s before the end.
- **Alternatives**: a smaller margin for short entries (a second rule for the player's time limit).

## R10. Playout as one loop over the day (FR-012, FR-017, FR-018, FR-021 to FR-023)

- **Decision**: `PlayoutService` asks `BroadcastControl` for the block of now and hands it to `BlockPlayer`, which plays the running order
  and calls `GapFiller` for every gap. The queue of programme ids and the gate go.
- **Order inside a block**: the ident, then the units of the running order that still fit, then run-time fill, then the sign-off in the
  last block. While the block is not ready: ident, then one short piece after another; when it is ready: its ident again, then its units.
  The ident airs only when something follows it: a block with nothing to play is silent, and the last one has ident and sign-off at its end.
- **Ident not played**: only recordings of humans, one at a time, first those of the running order (episodes without their link, Japanese
  clips of the pairs), then fill; the ident is tried again after each. An ident that the running order lacks goes into the fill order when its
  file is there. Once it has played, the first unit that is still open is the news, so it comes next. What stayed off the air gets
  `ident_unavailable`.
- **Sink**: a failed entry forces a probe before the next one, as today. Without the sink the probe repeats every
  `Playback:ProbeInterval` until the end of the window or of the development run, whatever still fits. Only the first block of a day and
  the return of the sink have a probe and a lead-in.
- **Restart**: the present block goes on from its as-run records (rules of M5). Blocks that passed are closed with records: their open
  entries with `hard_out`, a block without a running order with `missed_slot`.
- **Block-level record beside fill**: a block without a running order gets one block-level record with the reason, and its fill has entry
  records. The rule "either entries or one programme-level record" now holds for planned entries only.
- **Alternatives**: a task for each block that waits for its start (two of them could own the sink).

## R11. Fill (FR-018 to FR-021)

- **Decision**: one choice, `FillChoice`, used by the preparation (planned fill, in the running-order step) and by `GapFiller` (run-time
  fill). Input: time left, day, block, whether the block is late, whether the ident has played. Output: one unit or nothing. The order is
  that of FR-020; a file is checked when it is chosen.
- **A piece of pairs** has as many pairs as fit, at most 5 (`PairSelection.MaxPairs`), down to one. Before the ident has played it is one
  Japanese clip.
- **Links without a wait**: run-time fill never calls the speech host for a link. `StationPhrases` renders all fixed phrases (ident,
  sign-off, links of shows, stories and pairs, attributions) in the background, at start-up and whenever one is missing, and gives
  a link only when its file is there. A call could take longer than the 10 s that FR-022 allows for a gap.
- **Where it is written**: run-time fill has a running order of its own for each block, `running-orders/<block-id>.fill.json`, with
  indexes from 100,000 on. The unit is added before it plays, so page, display, as-run join and restart use the code for planned
  entries. `RunningOrderEntry` and `AsRunEntry` get a mark `fill`.
- **Alternatives**: fill added to the planned running order (two writers of one file, and a late block has none yet); fill only
  in the as-run log (it has no text and no credit for page and display).

## R12. Silence (FR-022)

- **Decision**: at each `started` record, and at the end of the window, the time since the last sound is compared with 10 s. A longer
  gap inside the window gives one record: event `silence`, start, length and reason (`nothing_fits`, `sink_unavailable`, `paused`,
  `not_running`). One silence is one record, also over several blocks; over several broadcast days it gives one for each, inside its
  window, with any reason.
- **No broadcast, no record** (decided 2026-12-30): with an empty timetable there is no window to be silent in, so only a development run has
  records, from its first entry on. The wait before that entry has none of its own; in a pause it is part of the `paused` silence.
- **Director not running**: the last record gives the start. When a crash cut an entry, nothing says when; so while an entry plays the
  loop touches the file `playout/on-air` every 10 s, and the record starts at that time (at most 10 s wrong).
- **Alternatives**: a record when a silence begins and one when it ends (two records for one fact); no touch file (the record of a
  crash in a long episode would say up to an hour too much).

## R13. Stock and archive during the broadcast (FR-025, FR-026)

- **Decision**: `EpisodeStock` keeps its look once a minute and its rule of `2 × EnclosureDownload.TimeLimit` before the next
  preparation. New: it looks between all preparations, holds no gate, and takes the show whose new stored material lasts for the
  fewest coming blocks: new stored seconds of the show ÷ mean seconds that a block of the timetable has for it (length of the block
  ÷ number of its shows). Downloads count for each UTC day, those of the preparations included.
- `StockDownloadsPerDay`: highest valid value 60 instead of 10, start value 45. 7 hours at the shortest median length of a show that
  passed (about 10 minutes) are 42 episodes, at 43 minutes 10 (research document §4.4); the dry run shows whether the hosts
  allow it.
- With an empty timetable there is no stock: it serves the shows of the timetable.
- **Alternatives**: a download beside a preparation (against FR-025).

## R14. Dry run (FR-027, SC-001)

- **Decision**: `LabRadio.Director.Host --dry-run`: the program reads the same environment, builds the settings and the read side of the
  stores, prints the report as text and ends (0, or 78 for a wrong setting). No hosted service, no write check of the state root, no
  HTTP client.
- **How**: it walks 7 broadcast days through the same functions as the radio (`Timetable`, `EpisodeChoice`, `FillChoice`), with copies of
  the airings and stores in memory to which it adds what it chose. For a new episode it counts one request to the host of its address,
  on the UTC day of the preparation, plus the feeds and robots.txt.
- **Rationale**: it can run beside the M10 director, before the first broadcast day, which a route could not.
- **Limits**, printed in the report: an episode without a stated length counts with the median of its show; redirect hops are not known
  before a download, so a host that sends on to others is counted once; new episodes that appear later are not known.
- **Alternatives**: a loopback route (needs a running M11 director with the timetable); a tool of its own (a second composition).

## R15. News through the day (FR-028 to FR-032)

- **Decision**: `ItemFilter` (Copytaster) leaves out aired and reserved items, `StoryChoice` (Duty Editor) the dropped ones, as lab-radio §3.8
  gives them to the personas; the same three sets hold for headlines from Japanese. A news feed whose items were all dropped has no usable
  item, so the next feed is asked. The last good bulletin airs only when none of its items aired or is held by another block.
- **Fetches** (`FeedSourceService`): each podcast feed has a list of due times for the day: for a dated show the start of the preparation
  of each news block, for a lasting show that of the first block, each minus `FetchLead` with its jitter. `FeedFetchState` gets
  `last_fetch_for`, the id of the block that the last request was for; the state refuses a second one for it. A
  file with `last_programme_day` stays readable; the value has no effect.
- **Phrase index**: a line that was spoken airs when the index cannot be written; `NewsExecutor.RenderLineAsync` logs it and goes on, as
  `RunningOrderExecutor` does.
- **Requests to the NHK host**: robots.txt 1, four fetches, at most four bulletins: 9, under the cap of 20 (redirects count too).

## R16. Station surfaces (FR-033 to FR-037, FR-043)

- **Decision**: `CurrentProgrammeResolver` is replaced by `StationDay`: the block on air, the list of blocks with one state each and the
  idle facts (next start, nothing planned, paused), from `BroadcastControl`, playout and `AsRunIndex`. Page, display and status read it.
- **Status**: `GET /control/status` in the place of the MCP tool, same facts without the mute. `/mcp`, both mute routes, `Mcp/` and
  `HistoryMaxPageSize` go; a key that is still set has no effect.
- **Block of a persona**: a piece of work gets the block id as a value: `NewsroomStatus.For(blockId)` gives a small handle that the steps
  pass on. Ambient values would work too (R1), but a forgotten one shows no block instead of a compile error.
- **"refused" line**: the control-token handler writes it when it runs as the default scheme on a request that another scheme accepts. It
  moves from the check of the token to the challenge, which only a refused request reaches.
- **429**: `source.js` passes the status on; the page says that all places are taken and tries again after its 5 s.

## R17. Audio output agent (FR-038 to FR-042)

- **Decision**: a new project, `src/LabRadio.AudioOutput.Host`: ASP.NET Core with `ModelContextProtocol.AspNetCore`, stateless HTTP on
  `/mcp`, one bearer scheme, tools `mute`, `unmute`, `set_level` and `state`
  ([contracts/audio-output-agent.md](contracts/audio-output-agent.md)). User unit `labradio-audio-output.service` in the session that owns
  the sound output, with an environment file of its own.
- **Sink** (read, WirePlumber 0.4.17 and PipeWire 1.0): each action first reads the default sink (`wpctl inspect @DEFAULT_AUDIO_SINK@`) and
  compares its `node.name` with the setting; then `wpctl set-mute`, `set-volume <id> <n>%` or `get-volume`. `get-volume` ends with 0 also
  when it fails, so its text decides. After an unplug the board makes another output the default one (measured in M4), so the
  comparison is needed before every change (FR-039).
- **Time**: one limit for a whole call, because a change takes at least two commands; it is shorter than the time limit of the display.
- **Level**: the per cent of `wpctl` (0.40 is 40 %), a cubic scale.
- **Look at the sink every 2 s**: finds the device that comes back and feeds the state that `state` returns, so a poll of the display
  starts no process. The cost on the board is not measured: check in quickstart §6, before the display uses it.
- **State file of its own**, in its own folder: time of the last mute, last level. On return of the device, or at the start of the
  agent, it sets again what the file says and makes up a set time that has passed. WirePlumber restores both by itself (read); that is not
  tested on the board, and it cannot know the set time.
- **Alternatives**: mute in the director behind another route (the decision of lab-radio §3.8 is an agent of its own); events of
  `pw-dump --monitor` instead of a look every 2 s (a child process to supervise).

## R18. MCP between display and agent (FR-041, FR-042)

- **Decision**: the display uses `McpClient` of `ModelContextProtocol.Core` 2.4.0 (part of the pinned MCP packages, Apache-2.0) with one
  long-lived client and asks `state` every 500 ms, each call with a time limit of its own.
- **Rationale** (measured, on the workstation):

  | Question | Result |
|---|---|
  | Cost of a poll every 500 ms, both programs warm | in 60 s 172 ms of processor time in the client and 234 ms in the server; without calls 94 and 62 ms |
  | Time of one call | median 0.5 ms, highest 2.9 ms in 1,000 |
  | Restart of the server | calls fail with `HttpRequestException` while it is down; the same client works again at once. The first connection fails when the server is down, so the display tries it again |
  | A call that hangs | the token of the caller ends it; the client stays usable, also after 100 of them. `HttpClient.Timeout` does not end a reply whose body never comes, so each call has a token |
  | A level of -1 or 101 with `[Range(0, 100)]` on the parameter | accepted: the package only publishes the range. The tool checks it in code. A value of a wrong type gives a general error text of the package, but the text `"50"` counts as 50, so the tool takes the JSON value itself |
  | No token, a wrong one, the token in the URL | 401 for each |
  | New files in the display | `ModelContextProtocol.Core` and `Microsoft.Extensions.AI.Abstractions` 10.11.0 (MIT) |

- **Alternatives**: a plain HTTP client that builds the MCP messages (saves a package, copies a protocol); pushed changes through
  `subscriptions/listen` (measured: it works, but a listen request ends with the server and must be opened again, so the display would
  need the poll as well).

## R19. Clean-up (FR-013)

- **Decision**: one hosted service in the director, `StateCleanup`, at start-up and after the end of each broadcast day. It removes the
  running orders, fill orders, segment summaries and counters of blocks that ended more than 7 days ago, then the speech files that
  were not used for 30 days and that nothing needs. "Used" is the write time of the file, which each use sets.
- **Needed**: named by a kept running order or fill order, by the last good bulletin or a fixed phrase of `StationPhrases`; every pair clip
  in `pairs/pool.jsonl`. Pair clips and speech share one folder and one form of name (read), so without a readable pool no audio file is
  removed.
- **Speech host**: the same rule by age alone in `src/LabRadio.Speech.Host`, which knows nothing of the director. A text that is asked for
  again is spoken again.
- **Older programmes**: the rule holds for every id, so the running orders of M1 to M10 go too. The update keeps a copy of the state root
  ([quickstart.md](quickstart.md) §3).
- **Alternatives**: access times (often switched off); a table of uses (a second truth).

## R20. Stories (FR-044 to FR-046)

- **Decision**: a second command of the import tool, `LabRadio.Pairs.Import stories`, with a hand-written list in the import state root
  (untracked). It reuses `EtiquetteSender`, `RobotsPolicy`, `FfmpegLoudness`, the content-addressed WAV files and the copy step to the
  board. The director reads `stories/stories.jsonl` and `stories/audio/<sha256>.wav`.
- **What must change in the tool** (read): `FfmpegLoudness` stops at 60 s, so a story would be cut without a word: the limit becomes a
  parameter. A story is kept whole or left out: over 90 minutes it is `measure_failed` before the trim, which holds it in memory. The clip limit of 16 MiB is too small for 16 minutes at a higher bit rate: a limit of its own. The policy knows one host and
  one path form: hosts from the list, each with robots.txt and state of its own. A redirect is checked against robots.txt on every hop, for
  clips too.
- **Level**: −16 LUFS with a true peak of at most −1.5 dBTP, as the pair clips, and the same playback gain. A story that the peak keeps under
  the loudness floor is left out, like a clip.
- **Not known before the terms are read**: whether the audio comes from another host than the feed, and its bit rate. Nothing was
  fetched for this plan.
- **Size**: 84 minutes as WAV are about 450 MB at 44.1 kHz mono (calculated), outside the limit of the archive.
- **Alternatives**: MP3 as delivered (the loudness needs a second encoding); a new tool (the same fetch code twice).

## R21. Checks that need the board

| Fact | Status | Check |
  |---|---|---|
| Speech is made while an episode plays, with 0 failed entries | not verified | SC-020, quickstart §5 |
| Hours of new episodes in the archive | not counted | SC-001, quickstart §2 |
| Mute and level come back with the device; time until then (M1: 20 to 50 s, one run, Internal lab measurement) | read, not tested | SC-019, quickstart §6 |
| Processor cost of the look at the sink every 2 s | not measured | quickstart §6 |
| Start with the logs of a year within 60 s | not measured | SC-011, quickstart §5 |
| Memory of a director that runs whole windows in one process | flat for 6,000 small runs (research document §9.11) | SC-008 |
