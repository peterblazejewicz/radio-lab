# Feature Specification: M1 first bulletin

**Feature Branch**: `feature/m1` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-14

**Status**: Draft

**Milestone**: M1 (first bulletin): `Workflow` of typed executors; `ChatClientAgent`

**Gates touched**: K5 (hard out and as-run), M1 unit-test cases. K3 (pronunciation front end),
re-run on the 20 counted G3 items before M1 closes. Uses the results of G1 (terms and licence
layout), G3 (20-lead writer measurement; provisional until its counted run) and G4 (typed calls
over A2A).

**Input**: User description: "we are continuing delivering features we described in the proposals
for radio-lab. We deliver M0 feature. Let's look into the M1 feature (check the docs) and lets'
try to break it down, describe, work on the overiew, capture the functionality and so on."

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio"),
§3.2 (feeds, wire copy, fetch etiquette), §3.3 (programme, air time, news items, ident and
continuity, segment fallback, levels), §3.4 (writer and restatement gate), §3.5 (playout, clocks,
workflow shape, item routing, service lifecycle, source, as-run log), §4.1 and §4.3 (bulletin
rules), §5 (shape, components, contract rules, handoff records), §7.2, §8 (M1 row), §9.1 (G3),
§9.2 (K3, K5) and §12 (specification topics).

## Overview

M1 makes the radio's first programme: the static ident, a short Japan news bulletin in English,
and the sign-off, on the room speaker, once a day. The bulletin restates up to 5 own items of the
Mainichi English feed. The writer model words each item; a code gate checks each wording against
the source; the speech agent of M0 voices it.

The main MAF lessons are a code `Workflow` of typed executors (`Select` → news executor →
`RunningOrderExecutor`) and a `ChatClientAgent` called with a new session per item. Playout is a
hosted service that reads the finished `RunningOrder`; it is not part of the workflow.

The M1 pipeline, end to end:

1. **Source** (hosted service). Fetches the Mainichi feed under the fetch etiquette and stores its
   items.
2. **Preparation clock** (director host). Starts the workflow at the slot time minus a lead.
3. **`Select`** (executor). Filters and orders the stored items; sends at most 8.
4. **News executor**. For each item in order: writer call, `RestatementGate`, `speak` and
   download, until 5 items or the 60 s cap. Renders the date line and the attribution phrase.
   Emits exactly one news `SegmentResult`: ready, fallback (the last good bulletin) or omitted.
5. **`RunningOrderExecutor`**. Renders the ident and the sign-off, orders the units and writes
   the `RunningOrder` to the state root.
6. **Playout** (hosted service). Plays each unit whole or skips it, never past the hard out, with
   the configured gain, and writes one `ended` as-run record per entry.

Not in M1: pairs (M2), podcast, links, nippon.com and the RSS 2.0 reader (M3), MCP tools, mute and
the LAN page (M4), checkpoints, `started` records and `AddSwitch` (M5), the writer behind A2A
(M6).

## Clarifications

### Session 2026-12-14

- Q: Which `programme_id` does an on-demand preparation run use, and do its records count for
  the day? → A: a development id (the day's id plus a sequence number); the day's scheduled
  programme still airs; its `played` records mark items as aired (FR-037). Superseded by
  Session 2026-12-17 (development airing): only scheduled programmes mark items as aired.

### Session 2026-12-15 (fact-check items)

- Q: May the programme air without the ident? → A: no; the day is skipped, reason
  `ident_unavailable`; a missing sign-off is a silent gap (FR-025; lab-radio §3.3 "Segment
  fallback", 2.9.6).
- Q: Does M1 render links? → A: no; links start in M3 (lab-radio §8 M1 row, 2.9.6).
- Q: Which success criteria cover the FRs without their own? → A: SC-016 to SC-018, and SC-015
  for the idle-gap board check.
- Q: Does the K3 speaking rate change the writer word cap? → A: no; 30 words stays, as a planning
  check outside the frozen prompt (lab-radio §12, 2.9.6).
- Q: Where are the redirect limit and the size cap set? → A: in the plan (lab-radio §3.2, 2.9.6).

### Session 2026-12-15 (coherence review)

- Q: How does a development run fit around the day's scheduled programme? → A: `start_at` = now,
  the day's `hard_out_at`; refused outside the on-air hours; it never writes the last good
  bulletin; a scheduled preparation due during it waits until it ends, then runs under the
  `missed_slot` check (FR-037).
- Q: When part of a programme aired and the rest cannot, which as-run records exist? → A: a
  programme-level record only when no entry played (decided before the ident); after that, one
  `ended` record per remaining entry, and the sign-off plays only after a content unit played (FR-029, FR-032,
  SC-002).
- Q: When one entry of a unit fails, or a restart finds a unit partly played, do its other
  entries play? → A: no; they are `skipped`, reason `unit_incomplete`; a broken first news unit
  skips every later news unit; a lost sink is probed before the next unit (FR-029).
- Q: Where is the silence between entries stored? → A: each `RunningOrder` entry carries
  `gap_after`, set from the one gap setting that the news cap also uses; playout waits it and
  counts it in the fit check; the idle gap of the lead-in rule includes planned gaps (FR-021,
  FR-030).
- Q: Is the replay corpus recorded always or in a mode, and what is its key? → A: writer mode
  `live` (always records) or `replay` (corpus only, a miss is a writer error); key = SHA-256 of
  prompt hash, writer input text and model file name; the model file name is a required setting
  checked on the board (FR-038).
- Q: Is a bare "first" exempt from the numbers rule? → A: no; it counts as 1 and passes only
  when the source set holds the value 1, as in the G3 gate (FR-015, SC-003).
- Q: After the ident aired and no content unit can play, does the sign-off play? → A: no; it is
  `skipped` with the reason of the content skip, so the ident and the sign-off never air alone
  (lab-radio §5.4; FR-029, US2 scenario 4, SC-002).

### Session 2026-12-15 (plan review)

- Q: What does the writer see, given the frozen T prompt has no lead slot? → A: the title alone;
  the writer input text is the rendered user message `Title: <title>` of the frozen prompt; the
  dateline strip and lead cut wait for form F (FR-008, SC-016).
- Q: Which reason closes a run with a workflow error or no output? → A: `workflow_failed`
  (FR-048).
- Q: Does news air when the ident entry fails to play? → A: no; every remaining entry is
  `skipped`, `ident_unavailable` (FR-029).
- Q: How is the output-token cap made hard? → A: the request field plus a server-side cap,
  verified on the board (FR-009).
- Q: What does the fit check count? → A: each entry's play limit (lead-in when due, seconds, play
  margin) and its `gap_after`, so no entry ends after `hard_out_at` (FR-029).
- Q: Are lab-radio's fixed values configuration? → A: no; policy constants in code (FR-039).
- Q: When is a trigger busy? → A: while a programme is being prepared, waits to air or is airing
  (FR-037).
- Q: Does a short `Retry-After` beat the fetch floors? → A: no; the next fetch waits the largest
  of `Retry-After`, 30 min, the feed's `ttl` and its `syn` period (FR-002, US3 scenario 3).
- Q: When is the lead-in due after an idle gap? → A: when the gap is at least the configured
  limit; a limit of 0 plays it before every entry (FR-030).

### Session 2026-12-16 (implement drift)

- Q: When a `RunningOrder` is found after its `hard_out_at` with some as-run records, what do
  the entries without a record get? → A: each gets a `skipped` record; the existing records
  stay and no programme-level record is added (FR-028, FR-029, FR-032).
- Q: Which reason does each such entry get? → A: the FR-029 reasons first
  (`ident_unavailable` when the ident did not play, `unit_incomplete` for the rest of a partly
  recorded unit); every other entry gets `hard_out` (FR-028).
- Q: What does the director do with a `speak` reply whose `seconds` is 0 or less, or above the
  limit? → A: it counts as a failed `speak`: an item drops, and a date line, attribution, ident
  or sign-off counts as not rendered; the limit is a required setting, range 1–600 s; the deploy
  sample holds a placeholder and the deploy guide recommends 60 s (FR-018, FR-039).
- Q: What happens to an item store file that does not parse? → A: on any read, it is renamed
  aside with a `.bad-<UTC time>` suffix, an error is logged with its state-root-relative path,
  and the store starts empty; a record with a missing required field counts as unreadable: a
  JSONL line is skipped, a JSON file is unreadable as a whole (FR-041).
- Q: Is the cap on a child process's captured standard output a setting? → A: no; a policy
  constant of 4096 characters (FR-039).

### Session 2026-12-16 (fetch cap)

- Q: When the daily limit of 20 requests to the feed's host runs out during a fetch attempt
  (after the robots.txt request or a redirect hop), when is the next fetch? → A: the later of the
  next UTC midnight and the normal next fetch (the attempt's time + the jittered interval, raised
  to 30 min, the feed's `ttl` and its `syn` period), stored in the fetch state (FR-002, FR-003).

### Session 2026-12-17 (development airing)

- Q: When the scheduled programme picks its news, which earlier airings count as aired and keep
  an item out? → A: only `played` records of scheduled programmes; the records of development
  runs do not count (FR-006, FR-037).
- Q: In a development run, which items may `Select` pick? → A: it drops no item as aired; it puts
  the items that no run (scheduled or development) has aired first, then the aired ones, each
  group in its usual order, and sends at most 8 (FR-006, FR-007, FR-037).

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker) and the **operator**
(builds, deploys and observes the radio).

### User Story 1 - Prepare a restated bulletin through the workflow (Priority: P1)

The director host runs the workflow on stored feed items. The writer words each selected item;
the gate keeps only wordings that match their source; the speech agent voices the survivors. The
workflow writes one `RunningOrder` with the ident, the news units and the sign-off.

**Why this priority**: it is the main MAF lesson of M1 (a `Workflow` of typed executors and a
`ChatClientAgent`), and it makes the bulletin.

**Independent Test**: on the workstation, with a hand-written item store, a replayed or fake
writer and a fake A2A speech server; no board, no model server and no audio device. Check the
`RunningOrder` file, the `GateResult` rows and the news `SegmentResult`.

**Acceptance Scenarios**:

1. **Given** 8 selected items whose wordings all pass the gate, **When** the workflow runs,
   **Then** the bulletin holds 5 items or fewer, its summed seconds (date line, attribution,
   items and gaps) are under 60, and the `RunningOrder` holds the ident, the first news unit
   (date line, attribution, first item), one unit per further item, and the sign-off, in that
   order.
2. **Given** an item whose wording breaks the numbers, names or overlap rule, or is blank,
   **When** the gate checks it, **Then** the item is dropped, never rewritten or retried, and a
   `GateResult` row with its rule and token is appended.
3. **Given** a wording that the writer returns with reasoning content or thinking markers,
   **When** the news executor reads it, **Then** the item is dropped as a writer error.
4. **Given** the next item would take the bulletin past 60 s, **When** the news executor adds
   items, **Then** it stops before that item.
5. **Given** the first item passes the gate, **When** the news executor continues, **Then** it
   renders the date line and the attribution phrase with `speak` and counts them in the cap.
6. **Given** a fresh bulletin with at least 1 item, **When** the news executor of a scheduled run
   ends, **Then** it emits one news `SegmentResult` with status ready and stores the bulletin as
   the last good bulletin, with its build time.

---

### User Story 2 - Air the programme on the room speaker (Priority: P2)

The listener persona hears the programme at the slot time: the ident, the date line, "From The
Mainichi.", the restated items and the sign-off. Playout never plays past the hard out and writes
the as-run log.

**Why this priority**: it is the audible result of M1 (lab-radio §8) and closes the loop that
every later milestone extends.

**Independent Test**: on the workstation, give playout a hand-written `RunningOrder`, a fake
player and a fake `TimeProvider`; check the as-run log (K5 cases). On the director board, air one
programme and listen.

**Acceptance Scenarios**:

1. **Given** a `RunningOrder` in the state root and a ready sink, **When** air time comes,
   **Then** playout plays the lead-in, then each unit whole with the speech gain applied, and
   writes one `ended` record with outcome `played` per entry.
2. **Given** a unit that cannot end by `hard_out_at`, **When** playout reaches it, **Then** it
   skips the unit and records each of its entries as `skipped`, reason `hard_out`.
3. **Given** the first news unit is skipped, **When** playout continues, **Then** every later news
   unit is skipped too, so news never airs without its date line and attribution.
4. **Given** no content unit can still fit, **When** playout checks the programme before the
   ident, **Then** it writes one programme-level record, reason `hard_out`, and plays neither
   ident nor sign-off. **Given** the ident has played, **When** no content unit fits, **Then**
   each remaining entry gets its own `skipped` record, the sign-off included; the ident and the sign-off never air alone (lab-radio §5.4).
5. **Given** the sink is absent, **When** playout probes it with the lead-in, **Then** it retries
   at the configured interval until no content unit fits, then records the programme as skipped,
   reason `sink_unavailable`.
6. **Given** playout restarts in the middle of a programme, **When** it reads the `RunningOrder`
   again, **Then** it plays no entry that already has an as-run record.

---

### User Story 3 - Read the feed under the fetch etiquette (Priority: P3)

The source service fetches the Mainichi English feed as the provider offers it, parses its items
and stores them. `Select` keeps only the feed's own, fresh items that no scheduled programme has aired; a development run may re-air them.

**Why this priority**: the radio exists only within the terms of its sources (constitution VI);
every etiquette rule needs a test before the radio fetches on its own.

**Independent Test**: on the workstation, against a local fake feed server with a hand-written
RSS 1.0 (RDF) feed served as text/html, a fake robots.txt and a fake `TimeProvider`.

**Acceptance Scenarios**:

1. **Given** the feed interval is due, **When** the source fetches, **Then** the request carries
   the radio's User-Agent, asks for gzip, sends the stored validators, and the next fetch is set
   at the interval (never under 30 min, the feed's `ttl` or its `syn` period) with ±10 % jitter.
2. **Given** a 304 reply, **When** the source handles it, **Then** the store does not change.
3. **Given** a reply with `Retry-After`, or an error without it, **When** the source handles it,
   **Then** it waits at least `Retry-After` (cap 24 h), or doubles the interval up to 24 h; the
   wait is never under 30 min, the feed's `ttl` or its `syn` period.
4. **Given** a 403 or 451 reply, **When** the source handles it, **Then** it stops the source,
   logs the reason, and keeps the stop across a restart.
5. **Given** 20 requests to the host today (UTC), **When** another fetch is due, **Then** no
   request is sent, and the next fetch is the later of the next UTC midnight and the attempt's
   time + the interval of scenario 1.
6. **Given** robots.txt disallows the feed path for the `*` group or the radio's own token,
   **When** a fetch is due, **Then** no feed request is sent.
7. **Given** stored items, **When** `Select` runs for a scheduled programme, **Then** it drops wire copy (a dateline or
   title credit from the wire list, or a bracketed credit that is not the feed's own), repeats,
   items over the configured age and items aired by a scheduled programme, and sends at most 8 items
   in order, also when the list is empty.

---

### User Story 4 - Daily schedule, fallbacks and skipped programmes (Priority: P4)

The director host prepares the programme once a day by itself. When fresh news fails, the
programme airs the last good bulletin if it is at most 48 hours old; when nothing can air, the day
is silent and the as-run log says why.

**Why this priority**: the radio runs unattended; every failure must end in a programme or a
logged skip, never a hung run or a repeat of an old running order.

**Independent Test**: on the workstation with a fake `TimeProvider`, fake writer and speech
servers that fail on demand, and a stored last good bulletin of a chosen age.

**Acceptance Scenarios**:

1. **Given** the slot time minus the preparation lead, **When** the clock reaches it, **Then** the
   host starts one workflow run for the day's `programme_id` with its `start_at` and
   `hard_out_at`.
2. **Given** the writer's model server, the speech host, the date-line `speak` or every item
   fails, **When** the news executor ends, **Then** it emits fallback with the last good bulletin
   when that bulletin is at most 48 hours old (counted from its build), else omitted; a fallback
   or omitted run never overwrites the last good bulletin.
3. **Given** the news segment is omitted, **When** `RunningOrderExecutor` runs, **Then** no
   content unit exists and the programme is recorded as skipped, reason `news_omitted`; nothing airs.
4. **Given** the run passes its backstop, **When** the host cancels it, **Then** no
   `RunningOrder` is written and the programme is recorded as skipped, reason `preparation_timeout`.
5. **Given** now plus the preparation lead is later than `hard_out_at` minus the configured
   minimum programme length (the ident and one content unit), **When** the host starts or
   restarts the run, **Then** the run does not start and the programme is recorded as skipped,
   reason `missed_slot`; this also covers a host that starts after `hard_out_at`.
6. **Given** a programme-level as-run record for the `programme_id`, **When** the host starts again, **Then**
   it starts no run, re-runs nothing and writes no second skip record.

---

### User Story 5 - Record and replay the writer (Priority: P5)

The operator develops and tests the news path without the GPU board. In `live` mode every writer
prompt and response is kept in a replay corpus in the state root; `replay` mode answers writer
calls from it.

**Why this priority**: local debugging first (lab-radio §7.2); the corpus also keeps the join from
an aired item to its source for a judge after v1.

**Independent Test**: prepare a programme against a fake writer in `live` mode, then again in
`replay` mode with the writer unreachable; compare the results.

**Acceptance Scenarios**:

1. **Given** `live` mode, **When** the writer answers, **Then** the prompt hash, the input, the
   response and the model file name are stored under the replay key (FR-038).
2. **Given** replay mode and a recorded key, **When** the news executor calls the writer,
   **Then** it gets the recorded response and no request leaves the host.
3. **Given** replay mode and a key with no record, **When** the news executor calls the writer,
   **Then** the call fails as a writer error; it never falls back to a live call.

---

### User Story 6 - M1 exit checks on the boards (Priority: P6)

The operator runs the board checks of M1 and the K3 re-run, and records them in the M1
experiment record.

**Why this priority**: milestone exit needs every board check and gate that lab-radio names for
M1 (constitution, "Milestone exit").

**Independent Test**: on the director board and the GPU board, after deploy.

**Acceptance Scenarios**:

1. **Given** the GPU board's model server started with thinking off, **When** the writer is
   called 10 times, **Then** 0 replies carry reasoning content.
2. **Given** a programme on the room speaker, **When** entries after the first play, **Then** the
   first word of each is audible; if not, the idle-gap limit becomes 0 (lead-in before every
   entry).
3. **Given** the 20 counted G3 items in the state root, **When** K3 runs on them, **Then** 0 items
   have a word without phonemes and 20 of 20 two-sentence briefs are synthesised whole.
4. **Given** both hosts deployed, **When** 3 programmes air on the director board, **Then** each
   plays the ident, the first news unit, the further items and the sign-off before the hard out.
5. **Given** the GPU board's model server, **When** the board check reads the model it loaded,
   **Then** its file name equals the configured model file name of FR-038.
6. **Given** M1 is done, **When** its sessions are counted, **Then** the session budget is
   re-estimated once from actuals and recorded (lab-radio §3.1 "Effort", §8).

---

### Edge Cases

- The model server's `/health` does not return 200 within the news budget: news takes its
  fallback.
- A writer or `speak` call times out: one retry with the same idempotency key, inside the branch
  budget; a gate drop is never retried.
- A `speak` call or the audio download fails for an item: the item drops like a gate drop.
- The date-line or attribution `speak` fails: the fresh bulletin is omitted and news takes its
  fallback.
- All 8 items drop at the gate: news takes its fallback.
- The feed has 0 usable own items, or the source is stopped (403 or 451): `Select` sends an empty
  list; news takes its fallback.
- The item store is empty or stale at the first preparation after a cold boot: the source fetches
  once at start-up when the etiquette allows (FR-046); `Select` reads what the store holds when
  it runs; with no usable item, news takes its fallback.
- A Mainichi item has an empty lead: no change; the writer sees the title only (form T).
- An item has no `published_at`: its age counts from `fetched_at`.
- The speech host is down at preparation: news takes its fallback (stored WAVs of the last good
  bulletin are in the director's state root); the ident and the sign-off come from the phrase
  index. A sign-off that was never stored is left out (a silent gap). Without the ident the
  programme does not air: the ident discloses the synthetic voice (constitution VI), so the programme
  is recorded as skipped, reason `ident_unavailable`.
- The slot time falls in a daylight-saving gap or overlap of the configured time zone: see
  FR-034.
- The host restarts during preparation: the run starts again for the same `programme_id` only
  once, only when no `RunningOrder` and no programme-level record exist, and only when the
  `missed_slot` check passes. When the restart run is used up, the next start records the
  programme as skipped, reason `preparation_failed` (FR-035).
- `pw-play` fails or the sink disappears in the middle of a programme: the entry is recorded as
  `failed`, reason `player_failed`, the rest of its unit is `skipped` (`unit_incomplete`), and
  playout probes the sink before the next unit, as at the start (FR-029). A play that has not
  ended by lead-in + the entry's seconds + the configured play margin is ended and counts as
  failed (the M0 player rule), so a `pw-play` that hangs when the sink disappears cannot stall the
  programme.
- The host receives SIGTERM during air: playout ends the `pw-play` child and records the entry as
  `failed`, reason `shutdown`; during preparation the run is cancelled and writes no
  `RunningOrder` (FR-045).
- A positive `gain_db` is configured: the host does not start.
- A crash in the middle of an entry: in M1 the entry has no record. When it was the first entry
  of its unit, the unit is treated as not started: it plays again from its start after the
  restart under the fit check of FR-029. When it was a later entry, the rest of the unit is
  `skipped` (`unit_incomplete`). `started` records and no double play arrive
  in M5.

## Requirements *(mandatory)*

### Functional Requirements

Source and fetch etiquette:

- **FR-001**: The source MUST be a hosted service in the director host that fetches the Mainichi
  English feed URL of lab-radio §4.1, parses its RSS 1.0 (RDF) items whatever content type the
  server gives, removes repeats by `item_id`, and stores `FeedItem`s in the state root, read by
  the workflow through `latest_items` and `get_item` (lab-radio §3.5 "Source", §5.2). The RSS 2.0
  reader is not in M1. The `item_id` MUST be the item's canonical link (`rdf:about`, else
  `link`) with the scheme and host in lower case and the fragment removed (lab-radio §12).
- **FR-002**: Every fetch MUST follow lab-radio §3.2 "Fetch etiquette", through one provider per
  source: User-Agent `LabRadio/<version> (+<info-url>)` with the info URL omitted when unset;
  interval 180 min with ±10 % jitter, never under 30 min, the feed's `ttl` or its `syn` period;
  one request at a time per host; gzip; conditional GET with stored validators; `Retry-After`
  (cap 24 h), else a doubled interval up to 24 h; every wait (jittered interval, backoff or
  `Retry-After`) is raised to the largest of 30 min, the feed's `ttl` and its `syn` period; stop and log on 403 or 451; at most 20 requests
  a day per host (UTC day), and when the cap stops an attempt the next fetch is the later of the
  next UTC midnight and the attempt's time + the raised jittered interval; robots.txt read daily, its `*` group and the radio's own token obeyed;
  no URL that is not a feed.
- **FR-003**: Per-host fetch state (stop reason, next fetch time, backoff end, the day's request count, the
  robots.txt cache, `ETag`, `Last-Modified`) MUST persist in the state root, so a restart keeps
  every etiquette rule.
- **FR-004**: The source MUST follow redirects only within a configured limit and MUST reject a
  feed body over a configured size cap.

Selection:

- **FR-005**: `Select` MUST drop an item whose lead dateline or title credits a wire service from
  a tracked data file, or whose bracketed credit is not the feed's own (lab-radio §3.2 "Wire
  copy").
- **FR-006**: `Select` MUST drop repeats (an `item_id` already in its list), items older than the configured age for the feed
  (counted from `published_at`, else `fetched_at`), and items that the as-run log shows as aired
  by a scheduled programme (an `ended` record with outcome `played` under a scheduled
  `programme_id`); the records of development runs do not count as aired. In a development run
  `Select` drops no item as aired: it puts the items that no run has aired (no `played` record
  under any `programme_id`) first, then the aired ones, each group in its usual order.
- **FR-007**: `Select` MUST send at most 8 items, in order, to the news executor, and MUST send
  the list also when it is empty. It never chooses a path.

Writer:

- **FR-008**: The writer input MUST be the item's title alone (form T), and the gate's source set
  the title (lab-radio §3.3 "News items": the Mainichi leads leave no complete sentence). The
  writer input text is the rendered user message `Title: <title>` of the frozen prompt. The
  dateline strip and the lead cut are built only if the G3 counted run picks form F; this
  specification is then amended.
- **FR-009**: The writer MUST be a `ChatClientAgent` over Gemma 4 E4B (the model file of lab-radio
  §3.4) on the GPU board's model server, called in process from the news executor with a new
  session per item, with a hard output-token cap on every request (the request's output-token
  field plus a server-side cap set at deploy, verified by a board check) and an explicit timeout
  shorter than the per-item budget.
- **FR-010**: The writer prompt MUST be byte-identical to the G3 frozen prompt of the chosen
  form. Its SHA-256, copied from the G3 record into a product constant, MUST be checked at
  start-up; a mismatch stops start-up.
- **FR-011**: A reply that carries reasoning content, or thinking markers in its text, MUST be a
  writer error; the item drops.
- **FR-012**: The news executor MUST wait for the model server's health check inside its own
  budget; without a healthy server, news takes its fallback.
- **FR-013**: A writer call MUST be retried once, on a transport error or timeout only, with the
  same idempotency key and inside the branch budget.

Restatement gate:

- **FR-014**: `RestatementGate` MUST check the writer's text against the source set (the title
  alone, the text the writer saw, FR-008) with the numbers, names, overlap and empty rules of
  lab-radio §3.4, and MUST drop a failing item; it never rewrites one.
- **FR-015**: The names rule MUST normalise with NFKC, the ’ fold, lower case, possessive and
  abbreviation-dot strip, hyphen split and macron fold; MUST use the stop list and an alias table
  of at most 20 rows; and MUST reject the feed's `source_name` and domain even when they are in
  the source set. A name token is an output token that the names rule takes as a candidate. A
  bare "first" is an ordinal and counts as 1 (lab-radio §3.4, "ordinals as cardinals"); only a
  bare "one" is exempt, so a "first" passes only when the source set holds the value 1.
- **FR-016**: The overlap rule MUST fail on a shared run of 8 or more words, with name tokens
  skipped.
- **FR-017**: Every `GateResult` MUST be appended to a JSONL file in the state root with
  `programme_id`, `feed_id` and the time; after a restart run, readers dedupe by
  (`programme_id`, `item_id`) (lab-radio §12).

Speech and audio:

- **FR-018**: The news executor MUST voice each passing item with `speak`, one call at a time,
  and MUST download the audio into the director's state root under the rules of lab-radio §5.2
  (temporary file, checks, rename; one retry of the download on a transport error or timeout,
  never a second `speak`); an item whose `speak` or download fails drops. A `speak` reply whose
  `seconds` is 0 or less, or above the configured segment limit (a required setting, range
  1–600 s), MUST count as a failed `speak`; for the date line,
  attribution, ident and sign-off it counts as not rendered.
- **FR-019**: When the first item passes the gate, the news executor MUST render the date line
  "Here is the news from Japan of <weekday>, <date>." and the attribution "From <source>." with
  `speak`; the date is the month name and the ordinal day in words, in the configured time zone.
  A failed date-line or attribution `speak` MUST omit the fresh bulletin.
- **FR-020**: The director MUST keep a phrase index (text → `id`, `seconds`) for continuity
  phrases, so the ident and the sign-off are found when the speech host is down.

News executor:

- **FR-021**: The news executor MUST stop adding items at 5 items or when the next item would
  take the summed seconds of the date line, attribution, items and gaps to 60 or more. A gap is
  the configured silence between entries; the cap and `RunningOrderExecutor` read the same
  setting.
- **FR-022**: The news executor MUST emit exactly one news `SegmentResult` (ready, fallback or
  omitted, with a reason) per run. It MUST catch every exception, including an
  `OperationCanceledException` that does not come from the run's token, and MUST stop on its own
  budget.
- **FR-023**: When the news executor of a scheduled run ends ready, it MUST store the bulletin as the last good
  bulletin with its build time, date line, source, English text, `ref_ids` and rendered entries
  (`audio_key`, `seconds`). Those WAVs MUST be kept from pruning.
- **FR-024**: When fresh news fails, the news executor MUST take the last good bulletin if it is
  at most 48 hours old, with its own date line, else omit news. A fallback or omitted run MUST NOT
  overwrite the last good bulletin. The last-good-bulletin step MUST be one function.

Running order:

- **FR-025**: `RunningOrderExecutor` MUST render the ident "This is Lab Radio calling, read by
  Kokoro, a synthetic voice." and the sign-off "This is Lab Radio. That is the end of today's
  programme." with `speak` (or from the phrase index), order the units (ident; date line +
  attribution + first item; each further item; sign-off) and write the `RunningOrder`
  atomically to the state root. When the ident is neither rendered nor in the phrase index, it
  MUST write no `RunningOrder`, and the host MUST record the programme as skipped, reason
  `ident_unavailable`. A missing sign-off is left out.
- **FR-026**: When the news segment is omitted, `RunningOrderExecutor` MUST write no
  `RunningOrder`, and the host MUST record the programme as skipped, reason `news_omitted`, through the as-run log service.
- **FR-027**: `RunningOrderExecutor` MUST have its own budget and catch every exception; on a
  failure the programme is recorded as skipped, reason `running_order_failed`.

Playout and as-run log:

- **FR-028**: Playout MUST read the `RunningOrder` of a `programme_id` from one file per
  `programme_id` in the state root. Air starts at the later of `start_at` and ready; ready means
  the file exists and the lead-in, played as the readiness probe, succeeded. A failed probe is
  retried at the configured interval until no content unit fits; then the programme is recorded
  as skipped, reason `sink_unavailable`. A programme-level record wins over a `RunningOrder` for
  the same `programme_id`. A `RunningOrder` that playout cannot read (no file, not JSON, or a
  required field missing, FR-041) gets a programme-level record, reason
  `running_order_unreadable`, with the time of the read as `scheduled_at`, unless the programme
  already has a record; nothing airs. A `RunningOrder` found after its `hard_out_at` with no as-run record
  gets a programme-level record, reason `hard_out`; one with records keeps them, and each
  entry without a record gets a `skipped` record: reason `ident_unavailable` when the ident did
  not play, `unit_incomplete` for the rest of a partly recorded unit, else `hard_out`.
- **FR-029**: Playout MUST play a unit whole or skip it: before a unit, now + the sum over its
  entries of the play limit (lead-in when due + seconds + the play margin) and `gap_after` MUST
  be ≤ `hard_out_at`, else the unit is skipped, reason `hard_out`; so no entry ends after
  `hard_out_at`, player start-up included. A skipped first news unit MUST skip every later news unit. When, before the ident,
  no content unit can fit, the programme MUST be skipped with one programme-level record, reason
  `hard_out`, and nothing plays. Once an entry has played, every remaining entry MUST get its own
  `ended` record; the sign-off MUST play only after a content unit played and when it fits,
  else it is `skipped` with the reason of the content skip (`hard_out`, `sink_unavailable` or
  `unit_incomplete`), so the ident and the sign-off never air alone (lab-radio §5.4). When the
  ident entry does not play, every remaining entry MUST be `skipped`, reason
  `ident_unavailable`: nothing airs without the ident (constitution VI). A unit stays whole:
  when one of its
  entries fails, or a restart finds part of the unit recorded, its remaining entries MUST be
  `skipped`, reason `unit_incomplete`; when that unit is the first news unit, every later news
  unit MUST be skipped too. After a failed entry, playout MUST probe the sink before the next
  unit as at the start; when no unit fits any more, the remaining entries are `skipped`, reason
  `sink_unavailable`.
- **FR-030**: Each `RunningOrder` entry MUST carry `gap_after` (seconds of silence after it),
  set by `RunningOrderExecutor` from the gap setting of FR-021; playout MUST wait `gap_after`
  after the entry and count it in the fit check of FR-029. Playout MUST play the lead-in before
  the first entry and before an entry that follows an idle gap of at least the configured limit
  (a limit of 0: before every entry);
  the idle gap is the time since the previous entry ended, planned gaps included. Playout MUST
  apply the configured `gain_db`
  of the entry's source kind as linear volume 10^(gain_db/20). A positive `gain_db` MUST stop
  start-up.
- **FR-031**: Playout MUST be the only component that opens the sink, MUST run `pw-play` with a
  cleared environment that keeps only `XDG_RUNTIME_DIR` (and `PIPEWIRE_RUNTIME_DIR` when set),
  and MUST be idempotent by (`programme_id`, `entry_index`): an entry with any as-run record is
  not played again.
- **FR-032**: One in-process as-run log service, owned by playout, MUST be the only writer of the
  as-run JSONL: one `ended` record per entry (outcome `played`, `skipped`, `failed`, or `muted`
  once mute exists), and one programme-level record (entry_index null, kind `programme`) only for
  a programme in which no entry played. A programme has either one record per entry or one
  programme-level record, never both. A programme-level record MUST make its `programme_id`
  terminal.

Clocks and the host:

- **FR-033**: The host MUST start the run at the configured slot time minus the preparation lead,
  with `start_at` and `hard_out_at` (the end of the on-air hours) in workflow state, set its
  backstop to now plus the preparation lead on every start, and apply the `missed_slot` and
  `preparation_timeout` rules of lab-radio §3.5 "Clocks". All time MUST come from `TimeProvider`.
- **FR-034**: The slot, the on-air window and the date line MUST use a configured IANA time zone;
  `programme_id` MUST be the UTC date of the programme's `start_at`, and the daily fetch caps MUST
  use the UTC date. A slot in a daylight-saving gap
  MUST move forward by the gap; a slot in an overlap MUST use its first occurrence.
- **FR-035**: A restart during preparation MUST start the run again at most once per
  `programme_id` (counted in a file in the state root before the restart run), never when a
  `RunningOrder` or a programme-level record exists for it. A start that finds the restart run
  used up, with no `RunningOrder` and no programme-level record, MUST record the programme as
  skipped, reason `preparation_failed`.
- **FR-036**: At start-up the host MUST wait, within a bound, for the system clock to be
  synchronised before it schedules anything, and MUST check the budget-sum invariant (the
  preparation lead exceeds the news budget plus the `RunningOrderExecutor` budget); a failed
  check stops start-up.
- **FR-037**: The host MUST offer an on-demand preparation trigger for development (loopback,
  control token) that runs the same workflow and playout path now. A triggered run MUST use a
  development `programme_id`: the day's id plus a sequence number. Its records do not make the
  day's `programme_id` terminal, so the day's scheduled programme still airs; its `played` records do
  not mark items as aired for a scheduled programme, and it may re-air aired items, the items
  that no run has aired first (FR-006). A triggered run MUST use `start_at` = now and the day's
  `hard_out_at`, MUST NOT write the last good bulletin, and MUST be refused outside the on-air
  hours and as busy while another programme is being prepared, waits to air (written, before
  its `start_at` or before the probe passes) or is airing. A scheduled preparation
  that falls due during a development run MUST wait until that run ends, then start under the
  normal `missed_slot` check.

Replay, configuration and telemetry:

- **FR-038**: A required writer-mode setting MUST choose `live` or `replay`. In `live` the
  director calls the model server and records every prompt and response in a replay corpus in
  the state root; in `replay` it answers writer calls only from the corpus, and a missing record
  is a writer error. The replay key MUST be the SHA-256 of the prompt hash, the writer input text
  and the model file name, with no `programme_id` and no time. The model file name comes from a
  required setting.
- **FR-039**: Every new machine value, endpoint, credential, time, budget, timeout, gain and
  limit MUST come from the environment or untracked configuration, and MUST stop start-up when
  missing or invalid (constitution IV). The one optional new value is the User-Agent info URL:
  unset means omitted (constitution IV; lab-radio §3.2). The model server's API key is a
  separate secret. Values that lab-radio fixes (the fetch-etiquette intervals, floors, jitter
  and caps, the 48 h fallback age, 5 items, 60 s, 8 items, the 8-word overlap, 20 alias rows) are
  policy constants in code, one constant each, not configuration; so is the 4096-character cap
  on a child process's captured standard output.
- **FR-040**: Logs and traces MUST carry `programme_id`; the workflow run MUST appear as one
  trace with the writer and `speak` calls inside it.
- **FR-041**: JSON state files MUST be written atomically (temporary file, flush, rename), and
  readers MUST tolerate unknown fields. A record with a missing required field MUST count as
  unreadable: a JSONL line is skipped, and a JSON file is unreadable as a whole. An item store
  file that does not parse, on any read, MUST be renamed aside with a
  `.bad-<UTC time>` suffix and an error logged with its path relative to the state root; the
  store then starts empty.
- **FR-042**: The handoff records `FeedItem`, `Brief`, `GateResult`, `SegmentResult`,
  `RunningOrder` and `AsRunEntry` MUST live in the shared contracts project, each a concrete type
  with a status field where it has one (lab-radio §3.5 "Handoff records", §5.4).
- **FR-043**: `dotnet test` MUST cover every rule above with fakes, a fake `TimeProvider` and
  recorded replays, with no board, model server or audio device; feed fixtures are hand-written
  and no real feed item is committed (constitution III; AGENTS.md L.6, 10.5).
- **FR-044**: A fixture test with a reply that carries reasoning content MUST prove that FR-011
  fires through the pinned `IChatClient` adapter (lab-radio §7.1).

Shutdown, start-up and outcomes:

- **FR-045**: On SIGTERM, playout MUST end the running `pw-play` child and record its entry as
  `failed`, reason `shutdown`, and the host MUST cancel a running preparation, which writes no
  `RunningOrder`.
- **FR-046**: At host start, when the item store is empty or older than the feed interval, the
  source MUST fetch once as soon as the etiquette allows; `Select` reads what the store holds when
  it runs.
- **FR-047**: At the start of preparation the director MUST check the speech host; not ready
  means the speech-down fallbacks (lab-radio §3.5 "Service lifecycle").
- **FR-048**: The workflow MUST end with one typed outcome: the `RunningOrder` written, or a skip
  reason; the host records a skip through the as-run log service. Skip reasons form one closed
  list. Programme level: `missed_slot`, `preparation_timeout`, `preparation_failed`,
  `workflow_failed` (the run ended with a workflow error or no output), `news_omitted`,
  `ident_unavailable`, `running_order_failed`, `running_order_unreadable`, `sink_unavailable`,
  `hard_out`. Entry level: `hard_out`, `ident_unavailable`, `unit_incomplete`, `sink_unavailable`,
  `shutdown`, `player_failed` (a `pw-play` failure). When news is omitted and the ident is
  missing, the reason is `news_omitted`.

### Key Entities

- **FeedItem**: one stored feed item: `item_id`, `feed_id`, `source_name`, title, lead,
  `published_at`, `fetched_at`, url.
- **Fetch state**: per host: stop reason, next fetch time, backoff end, the day's request count,
  robots.txt cache, validators.
- **Brief**: `item_id` (stamped by the host) and the writer's text.
- **GateResult**: `item_id`, verdict, rule (number | name | overlap | empty), token,
  overlap score, `programme_id`, `feed_id`, time.
- **SegmentResult**: kind (news in M1), status (ready | fallback | omitted), reason, entries.
- **Last good bulletin**: build time, date line, source, English text, `ref_ids`, rendered
  entries; its WAVs are kept from pruning.
- **RunningOrder**: `programme_id`, `start_at`, `hard_out_at`, entries (index, unit, kind,
  `audio_key`, seconds, `gap_after`, `gain_db`, display text, credit, `ref_ids`).
- **AsRunEntry**: `programme_id`, `entry_index` (null for a programme-level record), event
  (`ended`), kind, `ref_ids`, `scheduled_at`, at, outcome, reason.
- **Phrase index**: continuity text → audio `id`, seconds.
- **Replay record**: replay key, prompt hash, input, response, model file name, time.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass: 3 of 3 programmes on the director board play the ident, the first news unit,
  every further item and the sign-off, and every entry ends before `hard_out_at` (M1 exit).
- **SC-002**: pass: K5 at M1, with a fake `TimeProvider`: on time, 5 minutes late and 30 minutes
  late, 3 of 3 cases with 0 entries ending after `hard_out_at`, and either one as-run record per
  entry or, when no entry played, one programme-level record, never both; a fourth case with the
  ident played and every content unit skipped gives one record per entry, the sign-off `skipped`
  too: 4 of 4.
- **SC-003**: pass: every hand-written gate case gives the expected verdict and rule, with 0
  exceptions. The cases hold at least one pass and one drop for each of: numbers (digits, number
  words, magnitudes, ordinals, clock times, bare "one", a bare "first" that drops when the source has no value 1, a unit word with a
  value);
  names (a sentence-initial token, the stop list, an alias, a possessive, abbreviation dots, a
  hyphen split, the macron fold, NFKC, the ’ fold, the source name, the domain); overlap (a run
  of 7 passes, a run of 8 drops, name tokens inside a run); empty. An alias table over 20 rows
  stops start-up, and the fold test runs with ICU (lab-radio §3.6).
- **SC-004**: pass: 0 of all test bulletins hold more than 5 items or 60 s or more of summed
  seconds.
- **SC-005**: pass: each failure case (model server unhealthy, writer timeout, reasoning reply,
  speech host down, date-line `speak` failure, all items dropped, empty item list, feed stopped)
  ends with exactly one news `SegmentResult` and either a `RunningOrder` or a programme-level
  skip record, in 3 of 3 runs per case, with 0 workflow error events.
- **SC-006**: pass: each fetch-etiquette case has a test that passes: User-Agent (with and
  without the info URL), gzip, jitter, then the clamp to the feed's `ttl` and `syn` period, `ttl`
  and `syn` floor, conditional GET and 304, `Retry-After` cap and the 30 min floor, backoff, stop on 403, stop on 451, daily cap, robots.txt, one
  request at a time, state kept across a restart, no URL that is not a feed: 14 of 14.
- **SC-007**: pass: the last-good-bulletin cases (47 h old airs as fallback, 49 h old is omitted,
  a fallback run leaves the stored bulletin unchanged) pass 3 of 3.
- **SC-008**: pass: the clock cases (`missed_slot`, `preparation_timeout`, one restart run per
  `programme_id`, no run after a programme-level record, a daylight-saving gap and overlap) pass
  6 of 6.
- **SC-009**: pass: 2 of 2 preparations from the same items and replay corpus give the same
  briefs, `GateResult`s and `RunningOrder` entries; a replay miss gives a writer error 1 of 1.
- **SC-010**: pass: after a playout restart following k ended entries, 0 of those k entries play
  again; a failed entry and a restart inside a unit each give `unit_incomplete` for the rest of
  the unit, and a broken first news unit skips every later news unit: 4 of 4 cases.
- **SC-011**: pass: 0 of 10 writer replies on the GPU board carry reasoning content; the fixture
  reply with reasoning content is rejected 1 of 1; the model file that the server loaded has the
  configured name, 1 of 1; the session re-estimate after M1 is recorded, 1 of 1.
- **SC-012**: pass: K3 on the 20 counted G3 items: 0 items with a word without phonemes, 20 of 20
  two-sentence briefs synthesised whole.
- **SC-013**: pass: every writer call of the 3 board programmes ends within the 20 s per-item
  budget.
- **SC-014**: pass: the Release build has 0 warnings, and the test run passes on a machine with
  no board, no audio device and no model server.
- **SC-015**: pass: over the 3 board programmes of SC-001, the first word of every entry after
  the first is audible (listening check, every entry counted); on a miss, the idle-gap limit is
  set to 0 and the 3 programmes run again.
- **SC-016**: pass: the source and writer-input cases pass, each with its own test: a redirect
  chain over the limit is refused, a feed body over the size cap is rejected (FR-004); an item
  with a lead gives the title alone as writer input (FR-008); a prompt changed by one byte stops
  start-up (FR-010): 4 of 4.
- **SC-017**: pass: the running-order and start-up cases pass, each with its own test: with the
  speech host down, the ident and the sign-off come from the phrase index (FR-020); a missing
  ident skips the programme with `ident_unavailable`, a missing sign-off is left out (FR-025); an
  exception and a budget overrun in `RunningOrderExecutor` each give a skip record (FR-027); an
  unsynchronised clock past its bound and a broken budget-sum invariant each stop start-up
  (FR-036); a missing or invalid required setting stops start-up and names the setting, and an
  unset info URL gives a User-Agent without it (FR-039): 9 of 9.
- **SC-018**: pass: the trigger, telemetry and storage cases pass, each with its own test: a
  triggered run gets the development `programme_id`, leaves the day's scheduled programme to air,
  and its `played` items stay selectable for the scheduled programme, a development run picks
  the items that no run has aired first and then re-airs aired items, and a second trigger during it is refused as busy (FR-037);
  the logs and the one trace of a run carry its `programme_id`, and the trace holds the writer
  and `speak` calls (FR-040); a write cut before the rename leaves the old file whole, and a
  record with an unknown field is read, a record with a missing required field is unreadable,
  and an item store that does not parse is renamed aside and the store starts empty (FR-041);
  each handoff record round-trips through JSON from the shared contracts project (FR-042). One
  test per clause: 12 of 12.
- **SC-019**: pass: the outcome cases pass, each with its own test: air starts only when the
  file exists and the probe passed, a programme-level record wins over a `RunningOrder`, and a
  `RunningOrder` found after its `hard_out_at` gets a `hard_out` record, and one with some
  records gets a `skipped` record for each entry without one, with the FR-029 reasons first
  and `hard_out` for the rest (FR-028); a run that
  starts before UTC midnight keeps the `programme_id` of its `start_at` (FR-034); a used-up
  restart run gives `preparation_failed` (FR-035); a trigger outside the on-air hours is
  refused, a development run writes no last good bulletin, and a scheduled preparation due
  during it waits (FR-037); SIGTERM during air gives `shutdown` and during preparation writes no
  `RunningOrder` (FR-045); an empty store at start-up gives one fetch (FR-046); a speech host
  that is not ready at preparation gives the speech-down fallbacks (FR-047); omitted news with a
  missing ident gives `news_omitted` (FR-048); two links that differ only in host case or
  fragment give one `item_id` (FR-001); `GateResult` rows carry `programme_id` (FR-017); a failed
  download is retried once with no second `speak`, and a `speak` reply with `seconds` of 0 or
  less, or above the configured segment limit, counts as a failed `speak` (FR-018); a failed
  ident entry skips every remaining entry with `ident_unavailable` (FR-029); a run that ends
  with a workflow error gives `workflow_failed` (FR-048). One test per clause, SIGTERM during air and during preparation
  counted apart: 20 of 20.

## Assumptions

- Placement (lab-radio §3.5): the director host and the speech host run on the director board;
  the writer runs in the director host; its model is the GPU board's model server over the LAN,
  with its API key. The model server runs as an always-on unit with thinking off by a start flag;
  the M1 board check confirms the flag on the board's server build.
- The pinned `IChatClient` adapter surfaces the model server's `reasoning_content` as reasoning
  content (lab-radio §3.4, §7.1); G3 used a plain HTTP client, so the FR-044 fixture test
  verifies it.
- The GPU board's model server reports the file name of the model that it loaded (FR-038); the
  M1 board check of US6 scenario 5 (SC-011) verifies it.
- The writer form is T (title only) with the G3 frozen T prompt: the Mainichi leads leave no
  complete sentence (lab-radio §3.3). The writer and gate decisions stay provisional until the G3
  counted run; if it picks F or reopens a rule, this specification is amended. The counted run
  must end before M1 closes, because K3 re-runs on its 20 items (SC-012).
- The G3 frozen prompt lives in an untracked spike; M1 writes it again into the product source,
  byte for byte, and pins its SHA-256 from the G3 record (AGENTS.md 8.10).
- The per-brief word cap stays 30 words (lab-radio §12, "Writer word cap"). It is a planning
  check, not a prompt rule: the frozen T prompt asks for one or two short sentences, so the
  prompt and its hash do not change. K3 measured 166.5 words a minute (internal lab
  measurement), about 33 words in 12 s per item, so 30 words fit. The 60 s cap on rendered
  seconds is the binding rule.
- Only news is a content unit in M1, so a programme with omitted news is a skipped programme. No links
  are rendered in M1; the spoken links come in M3 (lab-radio §3.3 "Programme order", §8).
- The outcome `muted` exists in the as-run record but no M1 path produces it (mute arrives in
  M4).
- Without `started` records (M5), an entry cut by a crash can play again after a restart.
- `pw-play` exits with a failure, or hangs, when the sink disappears during an entry; M0 checked
  only a sink absent at the start. Checked on the board (2026-12-17, T241): `pw-play` exits with
  a failure within seconds, so the entry ends as failed without the play margin; the margin stays
  the bound for a play that hangs.
- No state-root pruning runs in M1; retention comes with a later milestone. The last good
  bulletin's WAVs are marked as kept now.
- Numbers for the preparation lead, the news and `RunningOrderExecutor` budgets, the per-item
  writer budget (20 s, from G4 and G3), timeouts, retry delay, the probe interval, the idle-gap
  limit, the gap between entries, the play margin, the redirect limit, the size caps and the age limit are
  set in the plan (lab-radio §3.2, "Fetch etiquette").
- `status`, `history` and the GateResult drop-rate view are M4 (MCP); M1 only writes the files
  that they will read.
