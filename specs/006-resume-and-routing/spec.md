# Feature Specification: M5 Resume and routing

**Feature Branch**: `feature/m5` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-24

**Status**: Draft

**Milestone**: M5 (resume and routing): checkpoint and resume; `AddSwitch`

**Gates touched**: K5 (hard out and as-run), its M5 cases: resume after `start_at` and a crash in
the middle of an entry; K4 (fan-in barrier, always-emit), its 5 kill-and-resume runs, during M5
before `AddSwitch` (lab-radio §9.2). The M1 and M3 cases of K5 and the 6 runs of K4 keep passing.

**Input**: User description: "M5 (resume and routing), feature 006: after a crash or a restart the
station continues the day's programme without playing anything twice (`started` as-run records,
checkpoint and resume of the preparation), and a day with no fresh news airs the last good bulletin
through a workflow switch; the restated podcast episode wording and the refactors carried from M4"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio")
2.9.21, §3.3 ("Ident and continuity", "Segment fallback"), §3.5 ("Playout", "Clocks", "Workflow
shape", "Item routing", "Handoff records", "As-run log"), §5.2 (contract rules), §5.4
(`SegmentResult`, `RunningOrder`, `AsRunEntry`, `EpisodeRecord`), §7.1 (`AddSwitch`, checkpoints),
§8 (M5 row, "Budget"), §9.2 (K4, K5) and §12 ("Specification topics"). M5 builds on the M1
specification ([specs/002-first-bulletin/spec.md](../002-first-bulletin/spec.md), "M1"), the M2
specification ([specs/003-japanese-pairs/spec.md](../003-japanese-pairs/spec.md), "M2"), the M3
specification ([specs/004-podcast-full-programme/spec.md](../004-podcast-full-programme/spec.md),
"M3") and the M4 specification
([specs/005-mcp-station-controls/spec.md](../005-mcp-station-controls/spec.md), "M4"); an earlier
requirement cited here applies unchanged unless this specification says otherwise.

Not in M5: resume inside an entry (an interrupted episode does not continue from its position); the
writer behind A2A (M6); `pending_questions` and `answer` (M7); the display (M8); volume control;
suspected defects, which go through the bug extension.

## Clarifications

### Session 2026-12-24

- Q: What airs after a crash or a planned stop of the host during the air? → A: the programme goes
  on. A continuity phrase that was cut (ident, date line, attribution, link, sign-off) plays again
  from its start; content that was cut (news item, pair sentence, episode) never does (FR-004).
- Q: What happens to the rest of a unit? → A: after a cut Japanese sentence its English one is
  skipped, `unit_incomplete`; everything else goes on, also after a restart in a gap, and a cut first
  news item does not skip the later ones (FR-004).
- Q: What follows a cut episode? → A: the sign-off; it also plays when the only content was cut
  (FR-004).
- Q: How is a repeated phrase recorded? → A: a second `started` record and one `ended` record;
  `interrupted` when it can no longer play (FR-004, FR-005).
- Q: What if the host crashes again and again? → A: the service manager starts it again after 5 s
  each time and never gives up (FR-025).
- Q: Is `interrupted` written or derived? → A: written by playout at the next start, as the entry's
  `ended` record (FR-003).
- Q: What does a `started` record carry as its outcome? → A: none; the outcome is empty (FR-005).
- Q: Which MCP replies change their schema version? → A: all; every tool and error reply goes to
  version 2, one version for the server (FR-006).
- Q: What if a `started` record cannot be written? → A: the entry does not play (FR-002).
- Q: Does an entry whose player ended before the crash, but with no `ended` record, count as aired?
  → A: no; "aired" does not change (FR-006).
- Q: Does an unreadable running order that already has entry records get a programme-level record? →
  A: no; mute then ends at `unmute` or at the next programme (Edge Cases).
- Q: Is speech readiness checked again on a resume? → A: no; the resumed run keeps the answer of its
  checkpoint (FR-010).
- Q: What does the host do with a damaged checkpoint or one of another build? → A: it starts the run
  from the beginning, which counts as a start; the build is stored with the checkpoints (FR-011).
- Q: What if a checkpoint cannot be written? → A: one log line; the preparation goes on (FR-007).
- Q: When are checkpoints deleted? → A: when the programme has a `RunningOrder` or a programme-level
  record, and leftovers at start-up (FR-014).
- Q: Does a development run resume? → A: no; it writes checkpoints, and its leftovers are deleted
  before its id can be used again (FR-015).
- Q: Who answers the writer calls of a step that runs again? → A: the replay corpus, when it holds
  the request (FR-012).
- Q: Does a resume wait for the model server's health when the corpus holds the replies? → A: yes,
  as every run does; with the server down the last good bulletin airs (FR-012).
- Q: May a crash in the podcast download request the URL again? → A: no; the URL is spent (FR-012).
- Q: What is recorded after a crash between the end of a run with nothing to air and its record? →
  A: `workflow_failed` (FR-008).
- Q: Which check comes first at a restart, the one for such a finished run or those of FR-009? → A:
  those of FR-009; the finished run is found only when a resume would start (FR-009).
- Q: What is a duplicate record? → A: one that a reader sees twice; a repeated `GateResult` line
  with the same key is not one (FR-013).
- Q: How often may an interrupted preparation start again? → A: four times: at most five starts per
  `programme_id`, then `preparation_failed`. This replaces one resume (M1 FR-035) (FR-008, FR-009).
- Q: Does a stop for a deploy during the preparation use a start? → A: yes (FR-008).
- Q: What does a start count that cannot be read or parsed give? → A: four, so one more start
  (FR-009).
- Q: Is a speech host base URL with a path kept in every request or refused? → A: refused at
  start-up; the speech host is loopback only in v1 (FR-022).
- Q: Which rule replaces the checks whose copies differ? → A: the rules of FR-022, and the settings
  parsers go to the shared project, so the import loses the telemetry packages (FR-021).
- Q: The pinned MAF package delivers empty results when a run resumes behind the fan-in barrier
  (seen in an experiment). How does the running-order step resume? → A: the barrier goes; the pairs
  executor and the podcast candidate each have an edge to `RunningOrderExecutor`, whose slots are
  the join (FR-008).
- Q: Which checkpoint store? → A: one of the project on MAF's store base class, with the project's
  atomic, flushed write, because the file store of the package can leave a damaged file (FR-007).
- Q: What bounds the last-good-bulletin loader? → A: a budget of its own, a new required setting
  that counts in the preparation lead (FR-017).
- Q: What are the reason and the time of an `interrupted` record? → A: no reason; the time of the
  write (FR-003).
- Q: Which review topics of M4 are in M5? → A: only mute after a preparation that ends by an
  exception: the programme gets a programme-level record, which ends mute (FR-023). The others are
  carried.

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker) and the **operator**
(builds, deploys and observes the radio, through an MCP client or the LAN page).

### User Story 1 - A crash on air does not end the programme (Priority: P1)

The director host dies or is restarted while a programme airs. After the restart the listener
persona hears the programme go on: a continuity phrase that was cut is said again, and no news item,
sentence or episode that had started to play is heard again. The operator sees in the as-run log
which entry was cut.

**Why this priority**: today content cut by a crash has no record and can play again, or the rest of
its unit is lost (M1 Edge Cases). Resume of the preparation is safe only when playout never
repeats content.

**Independent Test**: kill playout during an entry of a hand-written running order, start it again
on the same state root with a fake `TimeProvider` and a fake player, and count the player starts and
the as-run records of each entry.

**Acceptance Scenarios**:

1. **Given** a programme on air, **When** an entry starts, **Then** its `started` record is on
   storage before the player starts, and its `ended` record follows when the entry ends.
2. **Given** the host was killed during a content entry, **When** it starts again before the hard
   out, **Then** that entry gets the outcome `interrupted`, is not played again, and the programme
   goes on under the fit check to its sign-off.
3. **Given** the last entry of a programme has a `started` and no `ended` record, **When** `status`,
   the page or mute ask whether the programme has ended, **Then** the answer is no.
4. **Given** the host was killed during an entry and starts again after the hard out, **When**
   playout reads the running order, **Then** nothing plays, the cut entry is `interrupted` and every
   entry without a record is `skipped`.
5. **Given** a skipped entry, **When** its record is written, **Then** it has no `started` record.
6. **Given** the host was killed or stopped during the ident or another continuity phrase, **When**
   it starts again before the hard out, **Then** that phrase plays again from its start and the
   programme goes on to its sign-off.

---

### User Story 2 - An interrupted preparation continues (Priority: P2)

The director host dies or is restarted while it prepares the day's programme. After the restart the
preparation goes on from its last checkpoint, and the listener persona hears the programme of the
day, later than planned if needed, never past the hard out.

**Why this priority**: today a restart prepares everything again, once. Resume keeps finished work
and is the main MAF content of the milestone; it needs the as-run rules of User Story 1.

**Independent Test**: kill the process of a preparation that runs on fakes and recorded replays,
start it again on the same state root, and compare the running order, the requests and the renders
with those of an uninterrupted run.

**Acceptance Scenarios**:

1. **Given** the news step is complete and checkpointed, **When** the host is killed and starts
   again, **Then** the news step does not run again and the running order holds its result.
2. **Given** the host is killed inside a step, **When** the run resumes, **Then** that step runs
   again and no text is rendered twice, no episode is requested twice and the pairs are the same.
3. **Given** the five starts of the programme are used, **When** the host starts again without a
   running order, **Then** no run starts and the programme is skipped, reason `preparation_failed`.
4. **Given** the restart comes too late for the lead and the shortest programme, **When** the host
   starts, **Then** no run starts and the programme is skipped, reason `missed_slot`.
5. **Given** a running order or a programme-level record exists, **When** the host starts, **Then**
   nothing resumes; playout takes the running order unless a programme-level record exists.
6. **Given** a resume that ends after `start_at`, **When** the running order is written, **Then**
   air starts at once and no entry ends after the unchanged `hard_out_at`.

---

### User Story 3 - No fresh news, routed by the workflow (Priority: P3)

On a day with no fresh news the workflow itself takes the other path: a switch sends the omitted
news result to a loader, which brings the last good bulletin. The listener persona hears the same
programme as before M5.

**Why this priority**: the programme does not change; the value is the MAF `AddSwitch` concept on a
real status. It is built last and is the first contingency cut (lab-radio §8 "Budget").

**Independent Test**: run the workflow on fakes for a day with fresh news, a day with no fresh news
and a last good bulletin, and a day with neither; count the news results that each consumer gets and
compare the running orders with those of M4.

**Acceptance Scenarios**:

1. **Given** fresh news, **When** the news executor ends ready, **Then** the pairs executor, the
   podcast candidate and `RunningOrderExecutor` each get that one result and the loader does not
   run.
2. **Given** no fresh news and a last good bulletin within its age limit, **When** the news executor
   ends omitted, **Then** the loader sends a fallback result to the same three, and the bulletin
   airs with its own date line.
3. **Given** no fresh news and no usable last good bulletin, **When** the loader ends, **Then** the
   same three each get one omitted result with the reason of the news failure.

### Edge Cases

As-run log and playout:

- Crash after the `started` record and before the player starts, or during the lead-in: the entry
  counts as cut, although little or nothing of it was heard.
- Crash after the player has ended and before the `ended` record: a content entry is `interrupted`
  and does not count as aired, so its item, pair or episode can air on another day; a continuity
  phrase is heard twice in full.
- Crash in the gap between two entries of a unit: no entry is cut and the unit goes on; an English
  sentence can then air some time after its Japanese one. When the rest of the unit no longer fits,
  it is skipped with `hard_out`; if it is the only content unit of the day, no unit played whole and
  no content was cut, so the sign-off does not air either (M1 FR-029).
- Crash in the ident, the date line or the attribution: the phrase plays again and the news follows.
- Crash in the first news item: the later items air, with no second date line.
- Crash in the only episode of a day without news and pairs: the sign-off follows.
- A continuity phrase was cut and no longer fits, or the hard out has passed: `interrupted`; without
  a whole ident nothing else airs.
- A second crash in the same programme: the same rules apply again; playout has no resume limit, and
  a phrase that is cut at each start plays again at each start until the hard out.
- SIGTERM during a content entry: `failed`, reason `shutdown`, as today (M1 FR-045); at the next
  start it counts as cut. SIGTERM during a continuity phrase: no `ended` record; it plays again.
- The player of a killed director is still running at the next start: the service manager ends it
  with the unit; the board check counts the player processes (SC-011).
- The running order cannot be read and the programme already has an entry record: the programme gets
  no programme-level record (M1 FR-028) and has not ended (FR-001); a mute that belongs to it stays
  on until `unmute` or until the next programme starts its preparation.
- An as-run log written by M4 holds no `started` record: an entry with an `ended` record has ended;
  an entry without a record has not started.

Preparation:

- Crash before the first checkpoint: the run starts from the beginning; this counts as a start.
- Crash during a resumed run: the next start resumes again. A crash that always comes in the same step
  ends the day after the fifth start, `preparation_failed`.
- Crash after the running order is written: it exists, so nothing resumes and playout takes it.
- Crash after the run has ended with nothing to air and before the programme-level record: the next
  start records `workflow_failed` (FR-008).
- An exception that no step catches ends the preparation while the host runs on: the programme is
  skipped, `workflow_failed`, and a mute that belongs to it ends (FR-023).
- The host is stopped for a deploy of a changed build during the preparation: the next start finds a
  checkpoint of another build and starts from the beginning; this counts as a start.
- Crash during the episode download: the enclosure URL counts as requested (M3 FR-010), so the
  resumed run takes the next eligible episode or omits the podcast.
- Crash after the news step stored today's last good bulletin and before its checkpoint: the step
  runs again; if it then fails, the fallback can be the bulletin that this programme stored.
- SIGTERM during the preparation: no record and no `RunningOrder` (M1 FR-045); the next start
  resumes under the same rules as after a crash.
- The speech host was ready before the crash and is not after it: each `speak` call fails by its own
  timeout inside the branch budget, and the fallbacks of M1 to M3 apply. The reverse: the resumed
  run keeps the speech-down fallbacks (FR-010).
- An unfinished run of an earlier day at start-up: it is never resumed.

News routing:

- The loader fails, uses up its budget or finds a damaged last good bulletin: it sends one omitted
  result (FR-017).
- The host is killed in the loader step: the resume runs the loader again; each consumer still gets
  exactly one news result.

## Requirements *(mandatory)*

### Functional Requirements

End of a programme and as-run records:

- **FR-001**: A programme has ended when the as-run log holds a programme-level record for it or an
  `ended` record for every entry of its `RunningOrder`; without a programme-level record, a running
  order that cannot be read counts as not ended. This MUST be one rule, declared once and used by
  mute, `status`, the page and playout. It is built before `started` records are written.
- **FR-002**: Playout MUST write a `started` record, flushed to storage, each time before the player
  starts for an entry, its lead-in included. A content entry (news item, pair sentence, episode) MUST
  have at most one `started` record, and a skipped entry none. An entry whose `started` record cannot
  be written MUST NOT play.
- **FR-003**: A content entry with a `started` and no `ended` record was cut and MUST NOT play again.
  When playout next takes the programme, also after its hard out, it MUST first write the entry's
  `ended` record with the outcome `interrupted`, no reason and the time of the write. A content entry
  that a stop of the host ended (`failed`, `shutdown`, M1 FR-045) counts as cut as well.
- **FR-004**: A crash or a stop of the host MUST NOT end the programme: at the next start before the
  hard out, playout MUST go on with the entries that have no `ended` record, under the fit check.
  - A continuity phrase (ident, date line, attribution, link, sign-off) that a crash or a stop cut has
    no `ended` record and MUST play again from its start. When it can no longer play, its `ended`
    record MUST have the outcome `interrupted`, not `skipped`.
  - After a cut Japanese sentence its English sentence is skipped, `unit_incomplete`. Every other
    entry behind a cut content entry MUST play: the later pairs, the later news items, the later
    units.
  - A restart between two entries of a unit MUST NOT break the unit.
  - The sign-off MUST also play when a content entry was cut.
  - An entry that the player failed keeps M1 FR-029 and M3 FR-022, and nothing airs before a whole
    ident.
- **FR-005**: A `started` record MUST carry the fields of its entry and the time of the start, with
  no outcome and no reason. A continuity phrase has one `started` record per start of its play. When
  its programme has ended without a programme-level record, an entry has exactly one `ended` record;
  a programme with any entry record, `started` included, MUST NOT get a programme-level record. This
  replaces the record count of M1 FR-032.
- **FR-006**: "Aired" MUST NOT change: an `ended` record with outcome `played` of a scheduled
  programme (lab-radio §3.5 "As-run log"); no reader counts a `started` or `interrupted` record as
  aired. `history` MUST return `started` and `interrupted` records as stored (M4 FR-008), and every
  MCP tool and error reply MUST carry schema version 2. A state root written by M4 MUST stay
  readable.
- **FR-025**: The service units of both hosts MUST wait 5 s before each restart, so that a host that
  crashes again and again never reaches the start limit of the service manager and is started again
  every time. Exit code 78 (a failed start-up check) stays final.

Checkpoint and resume of the preparation:

- **FR-007**: A preparation MUST store a checkpoint in the state root at the end of each workflow
  step (superstep), so that a killed process loses at most the step it was in. A checkpoint MUST be
  written atomically (M1 FR-041), so that a kill during the write leaves the one before it usable. A
  checkpoint that cannot be written MUST be logged and MUST NOT stop or fail the preparation.
- **FR-008**: When the host starts and finds the preparation of the day's programme unfinished, it
  MUST resume the run from its last checkpoint: completed steps MUST NOT run again. There MUST be at
  most five starts per `programme_id`, the first one and four resumes, counted in the state root
  before each start; a restart after a graceful stop counts too. When the last step was complete and
  no `RunningOrder` and no programme-level record exist, the host MUST record the programme as
  skipped, `workflow_failed`, without waiting for the backstop. This replaces the restart run of M1
  FR-035. So that the running-order step can resume, one edge from each of the two branches to
  `RunningOrderExecutor` MUST replace the fan-in barrier of M3 FR-001; the step still builds once,
  when it holds the news, the pairs and the podcast result.
- **FR-009**: Before a resume the host MUST check, in this order: a `RunningOrder` or a
  programme-level record exists → no resume and no new record; the backstop would fall later than M1
  FR-033 allows → skipped, `missed_slot`; the five starts are used → skipped, `preparation_failed`. A
  start count that cannot be read or parsed MUST count as four, so one start is left. The
  check for a finished run (FR-008) comes after these.
- **FR-010**: A resume MUST set the backstop again to now plus the preparation lead and MUST NOT
  move `start_at` or `hard_out_at`; a branch that runs again starts its budget again (lab-radio §3.5
  "Clocks"). The resumed run MUST use the speech readiness that its checkpoint holds (M1 FR-047).
- **FR-011**: A start that finds no usable checkpoint of an unfinished run MUST run the preparation
  from the beginning, which counts as a start. A checkpoint is not usable when it is damaged (it cannot be
  read, or the run cannot be restored from it) or when another build wrote it; the build MUST be
  stored with the checkpoints.
- **FR-012**: Every step MUST be safe to run more than once for one `programme_id` (lab-radio §5.2):
  (1) on a resume, a writer request that the replay corpus answers MUST be answered from it, with no
  writer call to the model server (the wait for the server's health before the first item does not
  change); (2) `speak` and its download MUST reuse stored audio of the same text; (3) the pair
  choice MUST give the same pairs in the same order (M2 FR-011); (4) an enclosure URL MUST be
  requested at most once (M3 FR-010, FR-012); (5) the segment summary and the `RunningOrder` MUST be
  replaced as whole files.
- **FR-013**: A resumed run MUST give no duplicate record: one result per segment slot, one
  `RunningOrder`, at most one programme-level record, and one `GateResult` per (`programme_id`,
  `item_id`) for every reader (M1 FR-017).
- **FR-014**: A checkpoint MUST hold no secret: no token, key, header or credential (AGENTS.md rule
  7). The checkpoints of a programme MUST be deleted when it has a `RunningOrder` or a
  programme-level record, and at start-up those of every programme that can no longer resume.
- **FR-015**: A development run MUST write checkpoints as a scheduled run does (M1 FR-037) and MUST
  NOT resume; the leftovers of one that was killed MUST be deleted before its id is used again. Each
  resume, and each refusal to resume with its reason, MUST be logged with the `programme_id`. A
  resumed run is a trace of its own with the same `programme_id` (M1 FR-040).

News routing (built only after SC-001 and SC-003 pass):

- **FR-016**: The news executor MUST emit only ready or omitted. A switch on that status
  (`AddSwitch`) MUST replace its fan-out and its edge to `RunningOrderExecutor`: ready goes to the
  pairs executor, the podcast candidate and `RunningOrderExecutor`; the default case goes to the
  last-good-bulletin loader, which sends to the same three. Each of the three MUST get exactly one
  news result per run. The edges of the two branches to `RunningOrderExecutor` (FR-008) do not
  change.
- **FR-017**: The loader MUST wrap the one last-good-bulletin function of M1 FR-024 and MUST emit
  exactly one result, fallback or omitted, with the reason of the news failure; on any error of its
  own, or when its own configured budget ends, it MUST emit omitted (M3 FR-002). The preparation
  lead MUST exceed the sum of the budgets with the loader's included, checked at start-up.
- **FR-018**: For the same inputs the `RunningOrder`, the segment summary and the as-run records
  MUST be the same as in M4 on a ready, a fallback and an omitted day.

Podcast episode wording (restated; already built, verified only):

- **FR-019**: An enclosure URL is sendable when it is HTTPS, has no user info, uses the default port
  and names a configured enclosure host. On each podcast feed read, every item with a sendable
  enclosure URL of type `audio/mpeg` MUST be stored as an `EpisodeRecord` as M3 FR-009 states. An
  item that fails a check MUST be skipped and logged with the failed check and the host, never the
  user info. A stored record MUST NOT be overwritten by a later read except to refresh
  `feed_seconds` and `title`; an item skipped for its URL is stored when a later read brings a
  sendable one. This replaces the checks of M3 FR-009.
- **FR-020**: The podcast candidate MUST choose an episode only when its file is stored, or when its
  enclosure URL is sendable under the present configuration and has not been requested before; an
  episode that fails this is passed over for the next one. This restates that condition of M3
  FR-010; its other conditions do not change.

Carried refactors from M4 (no behaviour change):

- **FR-021**: These refactors MUST change no behaviour: (1) the news feed and the podcast feed are
  fetched by two methods named for their use, not two overloads; (2) the builder of MCP tool replies
  is named for all replies, because it also builds successful ones; (3) a failed sink command is a
  named outcome of a mute change, not a missing one; (4) each contract value, text format and
  validation check is declared once (constitution "Literals and constants"), in seven groups:
  settings parsers, fetch rules (with (1)), stored audio, records and names, secrets and addresses,
  test support with an existing declaration, test support without one. Each group is one commit. The
  settings parsers move to the shared project, and the import no longer references the telemetry
  packages. The M4 plan text (research R11, task T088) MUST name the range-limited HTML encoder that
  the page uses.
- **FR-022**: These checks exist in copies that differ; each MUST become one rule: (1) a
  whole-number setting is digits only, with no sign; (2) the index of a configuration list has its
  canonical form only (`00` is refused); (3) a speech host base URL with a path is refused at
  start-up, by the director and by the speech host for its own public base URL; (4) a WAV that the
  speech host or the director stores is valid only with the RIFF and WAVE marks, its stated size and
  a non-empty data part (the import keeps its own reader for its source files); (5) a unit has one
  kind, decided in one place for playout and the page, and a unit of only a link makes the running
  order unreadable; (6) every state root must be an existing, writable, absolute folder, and every
  other configured folder an existing, absolute one; (7) a fetch failure has one kind, set where the
  request is sent.
- **FR-023**: One topic of the M4 review is taken: when the preparation of a programme ends by an
  exception while the host runs on, the host MUST record the programme as skipped,
  `workflow_failed`; this ends the day and a mute that belongs to it (FR-001, M4 FR-011). A stop of
  the host MUST NOT write this record (M4 FR-014).

Changes to earlier requirements:

- **FR-024**: M5 changes these: M1 FR-031 and FR-032 (content with a `started` record is not played
  again, a cut continuity phrase is; record count, FR-005), M1 FR-045 (a continuity phrase that a
  stop cuts gets no `ended` record, FR-004), M1 FR-035 (resume, FR-008), M1 FR-040 (a resumed run is
  its own trace, FR-015), M1 FR-038 (in `live` mode a resumed run answers recorded requests from the
  corpus, FR-012), M1 FR-028 (a unit of only a link is unreadable, FR-022; after the hard out the
  rest of a unit that is not broken is `hard_out`, FR-004), M1 FR-029 (a restart inside a unit, the
  later news units and the sign-off after cut content, FR-004), M2 FR-009 (the check of a stored
  clip, FR-022), M2 FR-020 (the sign-off after cut content, FR-004), the M1 edge case "a crash in
  the middle of an entry" (FR-003, FR-004); M1 FR-022 and FR-024 (loader, FR-016, FR-017); M3 FR-001
  (no barrier, FR-008; the switch, FR-016); M3 FR-009 and FR-010 (FR-019, FR-020), M3 FR-016 (the
  same episode only when its download was complete or not yet begun), M3 FR-031 (the loader's budget
  in the start-up check, FR-017); M4 FR-005, FR-011 and FR-014 (the end of a programme, FR-001; the
  schema version, FR-006).

### Key Entities

- **AsRunEntry** (changed): event `started` or `ended`; outcome (`played`, `skipped`, `failed`,
  `muted`, `interrupted`) on an `ended` record only; the other fields as in M1.
- **Checkpoint** (new): the state of one preparation at the end of a workflow step: `programme_id`,
  the handoff records under way, the run's `start_at`, `hard_out_at` and speech readiness, and the
  build that wrote it. In the state root, no secret, deleted under FR-014.
- **Start count** (changed): the start count per `programme_id` of M1 FR-035; at most five, and each
  start after the first one is a resume.
- **Last-good-bulletin loader** (new): the workflow step on the default case of the news switch,
  with a budget of its own.
- **SegmentResult** (unchanged fields): from the news executor ready or omitted; from the loader
  fallback or omitted.
- **EpisodeRecord** (unchanged fields): stored only with a sendable enclosure URL.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (K5): on a fake `TimeProvider`, each case with its own test: (1) a resume that is
  ready after `start_at`; a crash (2) in the first news item, (3) in the date line, (4) in the
  ident, (5) in a link, (6) in the sign-off, (7) between the `started` record and the player start,
  (8) between the end of the player and the `ended` record; (9) two crashes in one programme; (10) a
  crash in an entry with the next start after the hard out; a crash (11) in the gap after a link that
  played, (12) in the gap between the two sentences of a pair, (13) in a Japanese sentence, (14) in
  the only episode of a programme with no other content; a stop of the host (15) in the ident and
  (16) in a news item. In every case at most one `started` record per content entry, none for a
  skipped entry, 0 content entries played twice, one `ended` record per entry, 0 entries that end
  after `hard_out_at` (the time of an `interrupted` record is the time of its write and does not
  count), and, when the next start is before the hard out, the sign-off `played`: 16 of 16.
- **SC-002**: pass: the record cases pass, each with its own test: (1) a `started` record of the
  last entry does not end the programme for mute, (2) for `status` and (3) for the page; (4) an
  `ended` record per entry ends it; (5) a programme-level record ends it; (6) an unreadable running
  order counts as not ended; (7) a programme with only a `started` record gets no programme-level
  record; (8) an interrupted news item, pair and episode do not count as aired; (9) `history`
  returns a `started` and an `interrupted` record; (10) an entry whose `started` record cannot be
  written does not play; (11) an M4 as-run log gives the same answers as in M4; (12) every tool and
  error reply carries schema version 2: 12 of 12.
- **SC-003**: pass (K4): 5 kill-and-resume runs, one kill each: in the news step, just after the
  checkpoint of the news step, in the pairs executor, in the podcast download and in the
  running-order build. Each resumed run ends with one `RunningOrder` that holds the entries of an
  uninterrupted run (after the kill in the podcast download, except the podcast unit: the next
  eligible episode or none, FR-012) and 0 duplicate records (FR-013), and no step with a checkpoint
  runs again: 5 of 5.
- **SC-004**: pass: the resume cases pass, each with its own test: no resume with (1) a
  `RunningOrder`, (2) a programme-level record; (3) `missed_slot`; (4) the fifth start runs, the
  sixth gives `preparation_failed`; (5) a kill right after the count and before the run uses a
  start; (6) the backstop is set again and gives `preparation_timeout`; (7) `start_at` and
  `hard_out_at` do not move; (8) a branch that runs again starts its budget again; a start from the
  beginning with (9) no checkpoint, (10) a damaged one, (11) one of another build; (12) the speech
  readiness of the checkpoint is used; (13) a SIGTERM during the preparation resumes; (14) a
  finished run with nothing to air and no record gives `workflow_failed` with no wait; (15) a
  checkpoint that cannot be written is logged and the preparation gives the same `RunningOrder`;
  (16) a killed development run is not resumed and its leftovers are deleted; (17) the checkpoints
  hold none of the configured secrets; (18) checkpoints are deleted under FR-014; (19) a resume and
  a refusal each give one log line with the `programme_id`, the refusal with its reason; (20) the
  resumed run is one trace of its own with the same `programme_id`; (21) two kills in one
  preparation, in the same step and in two different ones, give the result of an uninterrupted run
  (after a kill in the podcast download with the exception of SC-003) and no duplicate record; (22)
  a start count that cannot be read or parsed leaves one start: 22 of 22.
- **SC-005**: pass: each step of FR-012 run twice for one `programme_id` gives the result of one
  run: (1) 0 more model calls for recorded requests; (2) 0 more renders and downloads of stored
  audio; (3) the same pairs in the same order; (4) at most one request per enclosure URL, a kill
  during the download included; (5) the same `RunningOrder` entries: 5 of 5.
- **SC-006**: pass: the routing cases pass, each with its own test: (1) a ready, (2) a fallback and
  (3) an omitted day, each with exactly one news result per consumer (3 of 3 consumers) and the
  `RunningOrder` and segment summary of M4 for the same inputs; (4) an error in the loader gives one
  omitted result per consumer; (5) a kill in the loader step, then a resume, gives one result per
  consumer; (6) the loader's budget ends: one omitted result per consumer; (7) a lead that does not
  cover the loader's budget stops start-up: 7 of 7.
- **SC-007**: pass (replaces M3 SC-006): the episode store cases pass, each with its own test: (1) a
  valid enclosure is stored; an enclosure URL (2) not HTTPS, (3) on an unconfigured host, (4) with
  user info, (5) on a port that is not the default, and (6) an enclosure not of type `audio/mpeg` is
  skipped, with a log line that holds the check and no user info; (7) the show fields come from
  configuration; (8) a later read refreshes only `feed_seconds` and title; (9) a URL corrected by a
  later read is stored: 9 of 9.
- **SC-008**: pass (extends M3 SC-007): the 13 candidate cases of M3 SC-007, and: (14) an episode
  whose URL is not sendable and whose file is not stored is passed over for an older one; (15) with
  its file stored it is chosen: 15 of 15.
- **SC-009**: pass: after the refactors of FR-021 the counted tests of M0–M4 pass with 0 changed
  expectations except those that FR-001 to FR-020, FR-022 and FR-023 change, and `scripts/verify.sh`
  passes: 1 of 1 gate run; 3 of 3 named refactors and 7 of 7 groups are done or listed as carried in
  the exit record; the encoder is named in 2 of 2 M4 texts.
- **SC-010**: pass: each rule of FR-022 has a test for the input on which the copies differed, and
  FR-023 has one test for the exception and one for the stop of the host: 9 of 9.
- **SC-011**: pass (M5 exit, director board): the director process is killed (1) once during a
  preparation, (2) once during a content entry and (3) once during the ident. In each, by the as-run
  log and the player processes, the programme continues to its sign-off, each content entry has at
  most one `started` record and at most one player start, and no two players run at once; in (3) the
  ident plays again, whole: 3 of 3. Both service units report the restart delay of FR-025.
- **SC-012**: pass: the process table of the M5 exit record (`docs/process-improvements.md`) holds
  the sessions used against the plan of 2 (range 2–3), the late-task share and the escaped defects:
  3 of 3 fields. The session count sets no pass limit.

## Assumptions

- The other topics of the M4 review go to the M5 exit record: a `RunningOrder` or segment summary
  that cannot be read fails the page and `status`; mute acts on the default sink and not on the
  configured one; an unplugged speaker ends the episode; the podcast link opens the show page and
  not the episode page.
- The plan checks the checkpoint, resume and switch APIs against the pinned MAF packages (AGENTS.md
  A.3): that a killed process leaves a usable last checkpoint is not yet verified; a test that kills
  a process while it writes checkpoints verifies it, and SC-011 on the director board. The runs of
  SC-003 start again on the state root as it is on storage at the kill.
- The service manager starts the director again after a kill and ends its player with it; its start
  limit is the documented default of 5 starts in 10 s. Not yet verified on the director board,
  checked by SC-011.
- The podcast wording (FR-019, FR-020) is built and tested; M5 adds one task that maps the cases of
  SC-007 and SC-008 to their tests.
- Build order: FR-001, then `started` records, resume, podcast wording, refactors, news routing.
- Contingency cut (lab-radio §8 "Budget"): the news routing. Then User Story 3, FR-016 to FR-018 and
  SC-006 fall away, and the news executor keeps its own fallback (M1 FR-022, FR-024). Refactor
  groups that do not fit go to the exit record for the next milestone.
- Lab times are UTC (AGENTS.md 2.3).
