# Feature Specification: M3 Podcast and the full programme

**Feature Branch**: `feature/m3` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-20

**Status**: Draft

**Milestone**: M3 (podcast): fan-out, fan-in barrier, always-emit branches

**Gates touched**: K4 (fan-in barrier, always-emit) at M3 entry; K6 (as-run join) at M3, on
simulated days; the M3 case of K5 (hard out and as-run): an episode too long; the nippon.com
wording check at M3, which does not block M3 exit (lab-radio §9.2). Uses the results
of G1 (terms and licence layout: nippon.com and the NHK WORLD English podcast allowed for private,
non-commercial use under the fetch etiquette) and of G3 (20-lead writer measurement: form T). The
M1 and M2 cases of K5 keep passing with the podcast unit and the links added.

**Input**: User description: "we delivered M2, so let's continue the development by reviewing
and working on the proposal for M3"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio")
2.9.15, §3.2 ("Bulletin feeds", "Podcasts", "Fetch etiquette", "Content gates"), §3.3
("Programme order", "Air time", "News items", "Ident and continuity", "Segment fallback",
"Levels"), §3.5 ("Playout", "Clocks", "Workflow shape", "Item routing", "Source", "As-run log"),
§4.1, §5.1, §5.2 ("Podcast candidate", "Running order", contract rules), §5.4 (`EpisodeRecord`,
`RunningOrder`, `SegmentResult`, `AsRunEntry`), §8 (M3 row), §9.2 (K4, K5, K6), §11 and §12.
M3 builds on the M1 specification ([specs/002-first-bulletin/spec.md](../002-first-bulletin/spec.md),
"M1") and the M2 specification ([specs/003-japanese-pairs/spec.md](../003-japanese-pairs/spec.md),
"M2"); an M1 or M2 requirement cited here applies unchanged unless this specification says
otherwise. Research facts: research §2.1 (feeds), §8.1–§8.3 and §8.6 (terms, robots.txt, fetch
measurements) and §9.10 (fan-out, fan-in, failures and deadlines).

Not in M3: the LAN page, the credit display and the MCP tools `status`, `history` and `mute`
(M4); checkpoints, `started` as-run records and `AddSwitch` (M5); the writer behind A2A (M6);
cross-feed dedupe, pointer feeds and podcasts other than NHK WORLD RADIO JAPAN English (after
v1); a development item source (M1 task T299: the feed list is settled here, the item source is
not in M3).

## Clarifications

### Session 2026-12-20

- Q: When does the podcast feed's daily fetch run? → A: Once per programme day at a configured
  fetch lead before the preparation start, with jitter of at most ±10 % of that lead; a failed or
  delayed fetch is not repeated before the next programme day (FR-008; lab-radio 2.9.14 §3.2
  "Fetch etiquette").
- Q: How do nippon.com briefs go on air, given the G3 wording finding? → A: Only after a counted
  wording check on 20 new nippon.com items passes (at least 14 of 20 pass the gate, at most 1
  passing brief with a wrong subject, an invented actor or a changed tense); until then the feed's
  enabled flag stays off and the news fallback is the M1–M2 chain (FR-028, FR-033, SC-016;
  lab-radio 2.9.14 §3.2, §9.2).
- Q: Which fetch rules apply to the host that serves the episode file? → A: The per-host rules
  (User-Agent, one request at a time per host, the shared daily cap, robots.txt with its
  `Crawl-delay`, `Retry-After` and backoff, the stop on 403 or 451) and the "Enclosures" rule;
  not the feed-schedule rules (interval, 30-minute floor, jitter, conditional GET, gzip)
  (FR-007, FR-012, SC-012).
- Q: Which file types may the episode download be? → A: `audio/mpeg` only, in the feed's enclosure
  type and in the download's content type; any other type is skipped at the feed read or
  rejected at the download; the file is stored as MP3 by its SHA-256 (FR-009, FR-012, FR-023).
- Q: Do the requirements without a test get counted cases? → A: Yes: a start-up criterion (each
  new setting missing, a positive podcast gain, a broken budget-sum invariant: 18 of 18, SC-018)
  and a records-and-logs criterion (episode file retention, `GateResult` fields, spans and log
  fields: 8 of 8, SC-019; both counts were raised later, to 19 of 19 and 10 of 10) (FR-006, FR-016, FR-020, FR-029, FR-031, FR-032).
- Q: How are SC-012 and SC-015 counted? → A: SC-012 lists 14 feed rules for each of the 3 feeds,
  8 per-host rules for the enclosure host and 1 no-floor case: 51 of 51; SC-015 counts the 3
  process fields of the exit record, with no session limit: 3 of 3.

### Session 2026-12-20 (after the plan)

- Q: What does the pairs link say when the pairs unit holds one pair? → A: "Now, one sentence
  in Japanese."; for 2 or more pairs, "Now, <n> sentences in Japanese." (FR-017, SC-009;
  lab-radio 2.9.15 §3.3).
- Q: What does the fit allowance of the pre-download check cover? → A: One configured allowance
  covers the units before the podcast, the podcast link and the sign-off; the check is
  `start_at` + allowance + the episode seconds ≤ `hard_out_at` (FR-011, FR-031).
- Q: Does the podcast feed name a fetch interval and its own age limit? → A: No interval: its
  schedule is the programme day of FR-008, and an interval set on it stops start-up; its age
  limit is the episode age limit of FR-031 (FR-006, FR-008, FR-010).
- Q: How do a branch that does not emit, a robots.txt disallow of the enclosure URL and a
  missing libsndfile end? → A: A hanging branch ends at the preparation backstop,
  `preparation_timeout`; a branch that returns without a result ends the run at once,
  `workflow_failed`. A disallowed enclosure URL gets no request, is not marked requested, and the
  podcast is omitted, `download_failed`. A missing libsndfile is logged at start-up and does not
  stop it; the candidate omits the podcast, `episode_unreadable`, before any request (edge cases,
  FR-003, FR-012, FR-013).
- Q: How are the fact-check gaps of this session closed? → A: SC-018 counts an interval set on
  the podcast feed (19 of 19) and SC-019 the start-up log of a missing libsndfile (9 of 9); the
  podcast feed's interval for the floors and the doubled backoff is the programme day, 24 h
  (SC-012 stays 51 of 51); an enclosure host at its daily cap gets no request, the URL is not
  marked requested, and the podcast is omitted, `download_failed` (FR-012, SC-008 case 14)
  (FR-006, FR-008, FR-012, FR-013, SC-008, SC-012, SC-018, SC-019).
- Q: Does the RSS 2.0 reader also read the channel's `syn` period for the interval floor? → A:
  Yes: the channel `sy:updatePeriod` (default daily) divided by `sy:updateFrequency` (default
  1), as the M1 RSS 1.0 reader; 0 when both are absent or the period is unknown (FR-005, FR-007,
  SC-012 case 4).
- Q: Does a stored episode file that does not fit, checked on its measured seconds, count as its
  own SC-007 case? → A: Yes: case 13, a stored file that does not fit on its measured `seconds`
  omits the podcast, `episode_too_long`, with 0 requests; SC-007 is 13 of 13 (FR-011, FR-013,
  SC-007).

### Session 2026-12-21 (catch-up)

- Q: Which episode files does retention keep? → A: Only the file of the newest episode, in the
  order of the episode choice, whose file is stored and that has not aired in a scheduled
  programme; a development run's plays do not count as aired. Every other episode file that a
  record names is deleted, at each preparation's podcast candidate start and at start-up; the
  start-up sweep also deletes an episode file that no record names (FR-016, SC-019 cases 1–4 and
  10).
- Q: Which stored items does an item-store merge keep? → A: Every stored item that the fetched
  feed still lists, with its stored `fetched_at`; it drops the other stored items whose
  `fetched_at` is older than the join window plus the feed's item age limit plus the oldest age
  at which the last good bulletin may air plus the preparation lead (FR-030; amended in Session
  2026-12-22).

### Session 2026-12-22

- Q: How long does the item store keep an item that the news fallback re-airs in the last good
  bulletin, after its fresh airing? → A: For the full join window after the preparation of that
  re-air: the merge drops a stored item that the fetched feed no longer lists only when its
  `fetched_at` is older than the join window plus the feed's item age limit plus the oldest age at
  which the last good bulletin may air (48 h, M1) plus the preparation lead (FR-030).
- Q: From which instant does the join window of an aired item count? → A: From the preparation
  of the programme that airs it, where the item age and the last good bulletin age are checked;
  the item airs later in that programme (FR-030).
- Q: Which margin covers the news run between the age check and the last good bulletin's build
  time? → A: The preparation lead, which is longer than the news budget (FR-031), is added to the
  drop sum (FR-030).

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker) and the **operator**
(builds, deploys and observes the radio).

### User Story 1 - Hear the full programme with spoken links (Priority: P1)

The listener persona hears the whole daily programme: the ident, the news, a spoken link, the 5
pairs, a second spoken link, one whole NHK WORLD RADIO JAPAN English episode as published, and the
sign-off. The news executor fans out to the pairs executor and the podcast candidate; a fan-in
barrier holds the two branch results and delivers them to `RunningOrderExecutor`, which also
receives the news result and writes one `RunningOrder` once all three slots are filled; playout
airs it.

**Why this priority**: it is the main MAF lesson of M3 (fan-out, fan-in barrier) and the audible
result of the milestone, "the full programme with spoken links" (lab-radio §8).

**Independent Test**: on the workstation, with a hand-written item store, a hand-written pair
pool, a hand-written episode store and a generated MP3 fixture served by a fake enclosure server,
a replayed or fake writer and a fake A2A speech server; no board, no real feed and no audio
device. Check the `RunningOrder` file, the three `SegmentResult`s and the as-run log of a fake
player.

**Acceptance Scenarios**:

1. **Given** fresh news, a pair pool and a fresh episode that fits, **When** the programme is
   prepared, **Then** the `RunningOrder` holds, in this order, the ident, the news units, a unit
   of the pairs link and the 5 pairs, a unit of the podcast link and the episode, and the
   sign-off.
2. **Given** that `RunningOrder`, **When** playout airs it, **Then** every entry ends `played`
   before `hard_out_at`, the episode plays with the podcast `gain_db`, and the as-run log names
   the episode by its `episode_id`.
3. **Given** the pairs result arrives before the podcast result, **When** the barrier releases,
   **Then** `RunningOrderExecutor` writes exactly one `RunningOrder`, after its third slot is
   filled.

---

### User Story 2 - Read the podcast feed into an episode store (Priority: P2)

The source service reads the NHK WORLD RADIO JAPAN English podcast feed (RSS 2.0) as a daily
source feed under the fetch etiquette and stores one `EpisodeRecord` per item that carries a valid
audio enclosure. The same reader now handles RSS 1.0 (the Mainichi feed) and RSS 2.0.

**Why this priority**: the podcast candidate reads only this store (lab-radio §5.2); without it
there is no episode to air.

**Independent Test**: hand-written RSS 2.0 and RSS 1.0 feeds served by a fake feed server, with
a fake `TimeProvider`; check the stored `EpisodeRecord`s and `FeedItem`s, the fetch state and the
request log of the fake server.

**Acceptance Scenarios**:

1. **Given** an RSS 2.0 feed served as `application/xml` with one item and an `audio/mpeg`
   enclosure, **When** the source fetches it, **Then** one `EpisodeRecord` is stored with the
   configured show, credit and publisher link and the `feed_seconds` from `itunes:duration`.
2. **Given** an item without an enclosure, or with an enclosure that is not `audio/mpeg` or not
   HTTPS, **When** the feed is read, **Then** no `EpisodeRecord` is stored for it, and the skip is
   logged.
3. **Given** the Mainichi RSS 1.0 feed served as `text/html`, **When** the new reader reads it,
   **Then** it gives the same `FeedItem`s as the M1 reader.

---

### User Story 3 - Choose and fetch one episode (Priority: P3)

The podcast candidate picks one fresh episode that fits before the hard out, downloads its
enclosure once under the enclosure guards, measures it, and emits a ready podcast
`SegmentResult`; else an omitted one with a reason.

**Why this priority**: it turns the store into an airable unit within the access and licence
rules (whole episodes, unmodified, the feed's own enclosure, once per URL, never re-hosted).

**Independent Test**: a hand-written episode store, a fake enclosure server and a fake
`TimeProvider`; check the `SegmentResult`, the stored file, its SHA-256 and measured seconds, and
the request log.

**Acceptance Scenarios**:

1. **Given** two stored episodes, one aired in a scheduled programme, **When** the candidate runs
   for a scheduled programme, **Then** it chooses the episode that has not aired.
2. **Given** an episode whose seconds do not fit before `hard_out_at`, **When** the candidate
   runs, **Then** it emits an omitted result with the reason `episode_too_long` and requests no
   enclosure.
3. **Given** an enclosure that redirects to a host that is not configured, or answers with a body
   over the size cap or a type that is not `audio/mpeg`, **When** the candidate downloads it,
   **Then** no file is kept, the URL is not requested again, and the podcast is omitted.

---

### User Story 4 - Every branch emits; segment fallback (Priority: P4)

Every branch (news, pairs, podcast candidate) catches its own errors, stops on its own budget and
emits exactly one `SegmentResult`, so the barrier always releases and the programme airs with the
segments that are left. K4 proves it by fault injection.

**Why this priority**: the barrier has no timeout; a branch that does not emit, or an unhandled
exception, ends the whole run (research §9.10). K4 is the M3 entry gate.

**Independent Test**: the K4 runs on the workstation with fault-injecting fakes; the segment
fallback matrix with fake branches.

**Acceptance Scenarios**:

1. **Given** an exception, a timeout or an internal `OperationCanceledException` injected into the
   pairs executor or the podcast candidate, **When** the programme is prepared, **Then**
   `RunningOrderExecutor` receives the news result and one result per branch, and no workflow
   error event is raised.
2. **Given** an omitted podcast, **When** the running order is built, **Then** it has no podcast
   link and no podcast unit, and the sign-off follows the pairs.
3. **Given** news, pairs and podcast all omitted, **When** the running order is built, **Then** no
   `RunningOrder` is written and the programme is logged skipped, reason `content_omitted`.

---

### User Story 5 - nippon.com as the runtime news fallback (Priority: P5)

When the Mainichi feed gives no usable own item or is stopped, `Select` chooses the nippon.com
feed (for a scheduled programme, once the nippon.com wording check has passed, FR-028), which is
fetched on its own interval; its items are written in the title-only form (T) and air with
the attribution "From nippon.com."; the two feeds never air in one bulletin.

**Why this priority**: it gives a fresh bulletin on days without Mainichi news, before the last
good bulletin is used; it needs the RSS 2.0 reader of User Story 2.

**Independent Test**: hand-written item stores for both feeds and fetch states with and without a
stop; check the selected list, the writer input form and the attribution phrase.

**Acceptance Scenarios**:

1. **Given** Mainichi has usable own items, **When** `Select` runs, **Then** it sends only
   Mainichi items.
2. **Given** Mainichi has 0 usable own items, or its source is stopped (403 or 451), and nippon.com
   has usable items and its enabled flag is on, **When** `Select` runs, **Then** it sends only
   nippon.com items, and the news executor gives the writer their titles only.
3. **Given** neither feed has a usable item, **When** `Select` runs, **Then** it sends an empty
   list and the news executor takes its fallback (the last good bulletin, M1).
4. **Given** the nippon.com enabled flag is off (the wording check has not passed), **When**
   Mainichi has no usable item in a scheduled programme, **Then** `Select` sends an empty list.

---

### User Story 6 - As-run join and M3 exit checks (Priority: P6)

The operator verifies with K6 that over 7 simulated programme days every running-order entry has
one `ended` as-run record and every sampled bulletin item joins to its source item, and checks the
full programme on the director board.

**Why this priority**: it closes M3 (lab-radio §9.2: K6 at M3; the real-day soak runs afterwards
and does not block M3).

**Independent Test**: a 7-day simulation on a fake `TimeProvider` with fakes for the writer,
speech, feeds and enclosure; then the board runs of SC-001.

**Acceptance Scenarios**:

1. **Given** 7 simulated days, among them at least one skipped day, **When** K6 runs, **Then**
   each day has one `ended` record per running-order entry, or one programme-level record on the
   skipped day.
2. **Given** the bulletin items of those days, **When** 10 are sampled, **Then** each joins by its
   `ref_ids` to a stored `FeedItem`.

---

### Edge Cases

- A branch hangs, so the barrier never releases: the run ends at the preparation backstop, no
  `RunningOrder` is written, and the programme is skipped, `preparation_timeout` (M1).
- A branch returns without emitting a result: the run goes idle at once with a slot unfilled, no
  `RunningOrder` is written, and the programme is logged `workflow_failed` (FR-003). K4 tests that
  no branch reaches either state through an exception or a timeout.
- robots.txt disallows the enclosure URL: no request is sent, the URL is not marked requested,
  and the podcast is omitted, `download_failed` (FR-012).
- libsndfile is missing on the director: start-up logs it and goes on; the candidate omits the
  podcast, `episode_unreadable`, before any request, so no URL is spent (FR-013).
- The run's own token is cancelled (shutdown, backstop): the run stops with no `RunningOrder`;
  branches do not turn that cancellation into a result (FR-002).
- The podcast feed has not been fetched yet (cold boot, empty store) or the store is stale: the
  candidate finds no fresh episode; the podcast is omitted, `no_episode`; the programme airs
  without it.
- `itunes:duration` is missing or cannot be read: the candidate downloads the episode within the
  size cap, measures it and checks the fit with the measured seconds (FR-013).
- `itunes:duration` is wrong: the measured seconds govern the fit check and the `RunningOrder`
  (FR-013).
- The enclosure answers 404 or 410 (the one-item feed has moved on): the URL is marked requested,
  the podcast is omitted, `download_failed`; it is never requested again.
- The enclosure host stops (403 or 451): the podcast source stops as any source does (M1 FR-002, FR-003);
  the candidate omits the podcast, `source_stopped`, with no request.
- The restart run of a programme (M1 FR-035) chooses the same episode and reuses the stored
  file, with no second request (FR-016).
- The episode fitted at preparation but the air start is late: playout's unit fit check skips the
  podcast unit, `hard_out` (K5 M3 case); the sign-off plays if a content unit played and it fits.
- The pairs unit is skipped by the hard out: the podcast unit is checked on its own and may still
  not fit; units never play out of order.
- The pairs link phrase or the podcast link phrase cannot be rendered and is not in the phrase
  index: its unit airs without it (a silent gap, lab-radio §3.3).
- The pairs are Japanese only (speech down): the pairs link comes from the phrase index; if
  missing, a silent gap.
- The episode file fails to play (`pw-play` error): the entry is `failed`, `player_failed`; the
  sign-off plays if it fits (M1 playout rules).
- Mainichi stopped and nippon.com stopped: `Select` sends an empty list (FR-027).
- The podcast feed fetch fails or waits on `Retry-After` past the preparation start: it is not
  repeated that day; the candidate uses the store, and an old or missing episode gives
  `no_episode` (FR-008, FR-010).
- The wording check has fewer than 20 new nippon.com items by M3 exit (about 1.25 items a day):
  the check stays open, the flag stays off, and the exit record states the count so far (FR-033).
- nippon.com items exist but every brief drops at the gate: the news executor takes the last good
  bulletin (M1); nippon.com is not chosen again for that run.
- A development run (on-demand trigger) after a scheduled programme aired the episode: the sweep
  at its own podcast step deletes the aired file before the choice, the URL is not requested again,
  and the podcast is omitted, `no_episode`.
- A scheduled programme follows a development run that aired the newest episode: the episode
  still counts as not aired (lab-radio §3.5 "As-run log") and is chosen.
- The M3 build starts with an M2 `RunningOrder` file that is prepared and not yet aired: it is read
  and aired as M2 would (FR-024).
- The director build is rolled back to M2 after an M3 `RunningOrder` was written: the M2 build
  cannot read the link and episode entries; the programme ends `running_order_unreadable` (M1).

## Requirements *(mandatory)*

### Functional Requirements

Workflow shape:

- **FR-001**: The programme workflow MUST be: `Select` → news executor; a fan-out edge from the
  news executor to the pairs executor and the podcast candidate; an edge from the news executor to
  `RunningOrderExecutor`; and a fan-in barrier edge from [pairs executor, podcast candidate] to
  `RunningOrderExecutor`. The M2 edges news → pairs and pairs → `RunningOrderExecutor` are
  replaced. The podcast never passes `Select`, the writer or the gate (lab-radio §3.5 "Item
  routing").
- **FR-002**: Every branch executor (news, pairs, podcast candidate) MUST emit exactly one
  `SegmentResult` per run. It MUST catch every exception, including an `OperationCanceledException`
  when the run's own token is not cancelled (an HTTP client timeout is one), and turn it into its
  result; it MUST stop on its own configured budget, counted on `TimeProvider` from the moment the
  branch starts; when the run's own token is cancelled it MUST NOT emit a result and the run ends
  with no `RunningOrder` (M1 rule). The news and pairs executors keep their M1 and M2 behaviour.
- **FR-003**: `RunningOrderExecutor` MUST hold one slot per expected segment (news, pairs,
  podcast) in workflow state across supersteps, route each `SegmentResult` to the slot of its own
  kind, ignore and log a second result of a kind, and build and write the `RunningOrder` exactly
  once, when all three slots are filled. A run that ends with a slot unfilled MUST write no
  `RunningOrder` and log the programme `workflow_failed` (M2 FR-016).
- **FR-004**: If K4 fails at M3 entry, the workflow MUST become a sequential chain (news → pairs →
  podcast candidate → `RunningOrderExecutor`) with the same records and results, and the decision
  MUST be recorded in the M3 exit record (lab-radio §3.5 "Workflow shape").

Feeds and the source service:

- **FR-005**: One feed reader MUST read RSS 1.0 (RDF) and RSS 2.0, MUST ignore the served content
  type, and MUST give for the Mainichi feed the same `FeedItem`s as the M1 reader. For RSS 2.0 it
  MUST read the item title, description (as the lead), link, `guid`, `pubDate`, `enclosure` (URL,
  type, length) and `itunes:duration` (seconds, `mm:ss` or `hh:mm:ss`), and the channel `ttl` and
  `syn` period (`sy:updatePeriod`, default daily, divided by `sy:updateFrequency`, default 1; 0
  when both are absent or the period is unknown, as the M1 RSS 1.0 reader). An
  item without a title or without both `guid` and link MUST be skipped and logged; an unreadable
  `pubDate` or `itunes:duration` MUST leave that field empty, not drop the item. The RSS 2.0
  `item_id` MUST be the trimmed `guid`, else the link, with the URL scheme and host in lower case
  and the fragment removed.
- **FR-006**: Feeds MUST come from a configured list. Each feed MUST name its id, URL, source name,
  role (restated news or podcast), fetch interval, age limit and per-feed filters (wire drop and
  own credit for news feeds). A podcast feed names no fetch interval (its schedule is FR-008; an
  interval set on it MUST stop start-up; for the floors and the doubled backoff of FR-007 its
  interval is the programme day, 24 h), and its age limit is the episode age limit (FR-010,
  FR-031). Enclosure hosts MUST be configured per podcast feed, separately from
  feed hosts. The v1 list is The Mainichi (restated news, 180 min), nippon.com (restated news, 720
  min) and the NHK WORLD RADIO JAPAN English podcast (podcast, once per programme day, FR-008). A missing or invalid value
  MUST stop start-up (AGENTS.md 9.4). The Mainichi item store and fetch
  state written by M1 and M2 MUST stay readable.
- **FR-007**: Each source host MUST have one provider that applies the full fetch etiquette of
  lab-radio §3.2 (M1 FR-002 to FR-004, M2 FR-027): the User-Agent, the interval and its floor (30
  min, `ttl`, `syn` period), jitter ±10 %, one request at a time per host, gzip, conditional GET
  when the server offers validators, `Retry-After` (cap 24 h), doubled backoff, the stop on 403 or
  451, 20 requests a day per host (by UTC date), robots.txt read daily with its `*` group and the
  radio's own token obeyed and its `Crawl-delay` waited (cap 24 h). Per-host state MUST persist in
  the state root. An enclosure host MUST follow the per-host rules only: the User-Agent, one
  request at a time per host, the daily cap shared with any feed on the same host, robots.txt
  with its `Crawl-delay`, `Retry-After` and doubled backoff, and the stop on 403 or 451; plus the
  "Enclosures" rule (FR-012). The feed-schedule rules (interval, 30-minute floor, jitter,
  conditional GET, gzip) MUST NOT apply to an enclosure download.
- **FR-008**: The podcast feed's daily fetch MUST run once per programme day at a configured
  fetch lead before the preparation start, so the stored episode and its enclosure URL are recent
  (the NHK feed carries one item, replaced about every hour, research §2.1). Its jitter MUST be at
  most ±10 % of the fetch lead (the feed has no fetch interval, FR-006), and the fetch MUST end
  before the preparation starts; the 30-minute floor, the daily cap and every other etiquette rule (FR-007)
  stay. A fetch that fails or is delayed by `Retry-After` or backoff is not repeated before the
  next programme day; the candidate then works from the store as it is. lab-radio 2.9.14
  §3.2 "Fetch etiquette" states this rule for this one feed (decided 2026-12-20).
- **FR-009**: On each podcast feed read, every item with an HTTPS enclosure of type `audio/mpeg` on a
  configured enclosure host MUST be stored as an `EpisodeRecord` (Key Entities), keyed by
  `episode_id` (the item's `item_id`). Show title, credit, publisher link and `terms_checked_on`
  MUST come from the feed configuration, never from feed text. An item that fails a check MUST be
  skipped and logged with the failed check. A stored record MUST NOT be overwritten by a later read
  except to refresh `feed_seconds` and `title`.

Podcast candidate:

- **FR-010**: The podcast candidate MUST take the news `SegmentResult` as a trigger only and read
  the `EpisodeRecord`s from the source's store. For a scheduled programme it MUST choose the
  newest episode (by `published_at`, else `fetched_at`) that has not aired (lab-radio §3.5
  "As-run log": an `ended`, `played` record under a scheduled `programme_id`), that was published
  within the configured episode age limit, and whose file is stored or whose enclosure URL has not
  been requested before (FR-012, FR-016). A development run MUST ignore the aired check and MUST NOT request a URL that was
  requested before.
- **FR-011**: Before any download the candidate MUST check the fit: `start_at` plus the configured
  fit allowance (one setting that covers the units before the podcast, the podcast link and the
  sign-off) plus the episode's `feed_seconds` MUST be at most `hard_out_at`; else the podcast is omitted,
  `episode_too_long`, with no request. When `feed_seconds` is empty the check MUST run after the
  download, on the measured seconds (FR-013). For a file already stored, the check MUST use its
  measured `seconds` in place of `feed_seconds`, with no request.
- **FR-012**: The enclosure download MUST follow the "Enclosures" rule of lab-radio §3.2: HTTPS
  only; the URL and every redirect hop on a configured enclosure host, within the configured
  redirect limit; the radio's User-Agent; a response status 200 with the content type `audio/mpeg` (a stricter form of the
  lab-radio `audio/*` rule); a
  body at most the configured size cap, checked against `Content-Length` before the body and on
  the bytes read; the body written to a `.part` file and renamed only after the whole body is read
  and its size equals `Content-Length` when one was sent; no retry. The URL MUST be recorded as
  requested before the request is sent, so it is never requested again, whatever the outcome; a
  URL that robots.txt disallows, or whose host has reached its daily cap, gets no request and is
  not recorded as requested.
  Any failure MUST omit the podcast, `download_failed`, and delete the `.part` file. A stopped
  enclosure host MUST omit the podcast, `source_stopped`, with no request.
- **FR-013**: After the download the candidate MUST compute the file's SHA-256 and measure its
  duration from the decoded audio, and add both to the `EpisodeRecord`. A file whose duration
  cannot be measured MUST be deleted and the podcast omitted, `episode_unreadable`. When the
  duration meter (libsndfile) is not available, start-up MUST log it and go on, and the candidate
  MUST omit the podcast, `episode_unreadable`, before any request. The measured
  seconds MUST replace `feed_seconds` for the fit check (FR-011) and in the `RunningOrder`; a file
  that then does not fit is kept for a later programme and the podcast is omitted,
  `episode_too_long`. The file MUST be stored in the director's state root by its SHA-256 and MUST
  never be changed.
- **FR-014**: A ready podcast `SegmentResult` MUST carry one episode entry: the audio key (the
  SHA-256), the measured seconds, the display text (show title and episode title), the credit and
  the publisher link, and `ref_ids` holding the `episode_id`. The podcast has no fallback status:
  it is ready or omitted.
- **FR-015**: An omitted podcast `SegmentResult` MUST carry one reason: `no_episode`,
  `episode_too_long`, `source_stopped`, `download_failed`, `episode_unreadable`,
  `budget_exhausted` or `executor_failed`.
- **FR-016**: The candidate MUST be idempotent per `programme_id`: a restart run (M1 FR-035) or a
  second run of the same `programme_id` MUST choose the same episode and reuse its stored file with
  no request. An episode file MUST be kept only for the newest episode, in the order of the choice
  (FR-010), whose file is stored and that has not ended `played` in a scheduled programme; a
  development run's plays MUST NOT count as aired. Every other episode file that a record names
  MUST be deleted, at each preparation's podcast candidate start and at start-up; the start-up
  sweep MUST also delete an episode file that no record names, which a candidate start keeps
  because a download may not have written its record yet.

Continuity and the running order:

- **FR-017**: `RunningOrderExecutor` MUST render two link phrases with ordinary `speak` calls,
  stored by content hash and in the phrase index (M1) for use with speech down: the pairs link
  "Now, <n> sentences in Japanese.", with <n> the number of pairs in the pairs unit as an English
  number word, or "Now, one sentence in Japanese." when the unit holds one pair, and the
  podcast link "And now, <show title>, from <publisher>.", from the feed
  configuration. A link that cannot be rendered and is not in the phrase index MUST be left out:
  its unit airs without it (a silent gap).
- **FR-018**: The running order MUST be: the ident; the news units (M1); one unit of the pairs link
  and all pairs; one unit of the podcast link and the episode; the sign-off. An omitted segment
  MUST have no unit and no link. Each link MUST be the first entry of its unit.
- **FR-019**: The programme MUST air when any of news, pairs or podcast is not omitted (lab-radio
  §3.3 "Segment fallback"). When all three are omitted, no `RunningOrder` MUST be written and the
  programme MUST be logged skipped, `content_omitted` (M2 FR-018, extended to three segments).
  Without the ident the programme does not air, `ident_unavailable` (M1).

Playout:

- **FR-020**: Playout MUST play the episode file as published, with no change to the file, through
  the same player as every entry, on the room speaker only, with the configured podcast `gain_db`
  (0 or negative; a positive value stops start-up) for its whole length (lab-radio §3.3 "Levels").
- **FR-021**: The podcast unit MUST be a content unit of its own kind: a broken first news unit
  MUST NOT skip it (M1 FR-029 applies to news units only); a skipped or failed pairs unit MUST NOT
  skip it; the unit fit check of M1 (lead-in, seconds, gaps) MUST cover the link and the episode
  and skip the whole unit, `hard_out`, when it does not fit; the sign-off MUST play after any played
  content unit when it fits; the "some content unit fits" check MUST count the podcast unit.
- **FR-022**: A link entry MUST get the speech `gain_db`; a link entry that fails to play MUST
  NOT skip the rest of its unit.

Records and compatibility:

- **FR-023**: The shared contracts MUST gain: the segment kind `podcast`; the entry kinds `link`
  and `episode`; the omitted reasons of FR-015; and the `EpisodeRecord` (lab-radio §5.4). An
  episode entry's audio key names an MP3 file (`audio/mpeg` only, FR-012); every other entry's
  audio key names a WAV file.
- **FR-024**: The M3 build MUST read a `RunningOrder`, an as-run log, an item store and a fetch
  state written by the M1 or M2 build; M3 only adds kinds, reasons and optional fields.
- **FR-025**: As-run records of link and episode entries MUST carry the entry kind and, for the
  episode, the `episode_id` in `ref_ids`, so the podcast freshness check (FR-010) reads them.

nippon.com:

- **FR-026**: The nippon.com feed MUST be a restated news feed read by the RSS 2.0 path, fetched on
  its own 720-minute interval, with the source name "nippon.com" in its attribution phrase "From
  nippon.com." and the news filters of its configuration.
- **FR-027**: `Select` MUST choose the feed per run: Mainichi when, after its filters, it has at
  least one usable own item and its source is not stopped; else nippon.com when, after its filters,
  it has at least one usable item, its source is not stopped and, for a scheduled programme, its
  enabled flag is on (FR-028); else neither, with an empty list.
  It MUST never mix the two feeds in one list and MUST log the chosen feed and why.
- **FR-028**: nippon.com items MUST always take the title-only form (T) with the frozen T prompt,
  whatever form Mainichi uses; no article page is fetched. nippon.com MUST NOT be chosen by
  `Select` for a scheduled programme until the nippon.com wording check passes (FR-033): its feed
  entry carries an enabled flag that is off until then, and with it off the news fallback is the
  M1–M2 chain (the last good bulletin, else omitted). A development run MAY use nippon.com with
  the flag off.
- **FR-033**: The nippon.com wording check MUST run on 20 nippon.com items fetched by the radio's
  fetch tool, none of them in the G3 development set of 2026-12-13 (collected across several
  fetches when one fetch has fewer new items), through the frozen T prompt on the GPU board's
  writer and the gate, with the result per item counted on a review sheet stored in the state
  root. Pass: at least 14 of 20 pass the gate, and at most 1 of the passing briefs has a wrong
  subject, an invented actor or a changed tense against the title. The result and the counts MUST
  be recorded in the M3 exit record; a fail keeps the flag off (lab-radio §12 "Writer evidence").
  The items stay in the state root and are never committed (AGENTS.md L.6).
- **FR-034**: Tests and development runs of the nippon.com and podcast paths MUST use hand-written
  fixtures (feeds shaped like nippon.com and the NHK podcast feed, and a generated audio file) or
  development data saved in the state root (such as the nippon.com items of the G3 development
  fetch of 2026-12-13); no real feed item or episode is committed (AGENTS.md L.6, 10.5). Neither
  kind of data MUST count toward the nippon.com wording check (FR-033), which takes only real items
  fetched by the radio's fetch tool.
- **FR-029**: Every `GateResult` row MUST carry `feed_id` and `programme_id`, so the 7-day drop
  rate per rule can be read per feed (the `status` tool shows it from M4). The last good bulletin
  MAY come from nippon.com; it keeps its own date line and attribution (M1).

As-run join (K6):

- **FR-030**: Each bulletin item entry MUST carry the `item_id` in `ref_ids`, and the item store
  MUST keep each `FeedItem` that aired for at least the configured join window (at least 7 days)
  after the preparation of its last airing, a re-air in the last good bulletin included, so an
  aired item joins to its source item. A merge MUST keep each stored item that the fetched feed
  still lists, with its stored `fetched_at`, and MUST drop every other stored item whose
  `fetched_at` is older than the join window plus the feed's item age limit plus the oldest age
  at which the last good bulletin may air (48 h, M1) plus the preparation lead.

Configuration and budgets:

- **FR-031**: Start-up MUST fail on a missing or invalid value of the new settings: the feed list
  (FR-006), the enclosure hosts, the enclosure size cap and redirect limit, the podcast budget, the
  podcast `gain_db`, the episode age limit, the fit allowance (FR-011), the podcast fetch lead
  (FR-008), the nippon.com enabled flag (FR-028), the show title, publisher, credit, publisher
  link and `terms_checked_on`, and the join window (16 settings). The budget-sum invariant
  (lab-radio §12) MUST hold and be checked at start-up: the preparation lead exceeds the news
  budget plus the larger of the pairs and podcast budgets plus the `RunningOrderExecutor` budget.
- **FR-032**: Each branch MUST be one trace span under the programme run, with `programme_id` on
  its logs; the podcast candidate MUST log the chosen `episode_id`, the fit numbers and the
  download outcome, and never a full `Authorization` header (AGENTS.md 7.4).

### Key Entities

- **EpisodeRecord** (new): show, `episode_id`, title, `enclosure_url`, `feed_seconds` (may be
  empty), `published_at`, `fetched_at`, credit, publisher link, `terms_checked_on`; after the one
  chosen download, `sha256` and measured `seconds`; whether its URL was requested.
- **Feed configuration** (new): the configured list of FR-006, with the enclosure hosts and the
  show fields of FR-009.
- **Slots** (M2): one optional `SegmentResult` per expected segment: news, pairs, podcast.
- **SegmentResult** (M1): kind news, pairs or podcast; status ready, fallback or omitted; reason;
  entries.
- **RunningOrder** (M1): gains the link and episode entries; the episode entry has the podcast
  `gain_db`, display text, credit and `episode_id`.
- **AsRunEntry** (M1): unchanged fields; episode entries carry the `episode_id` in `ref_ids`.
- **FeedItem** (M1): unchanged fields; RSS 2.0 items fill them as FR-005 says.
- **GateResult** (M1): carries `feed_id` and `programme_id`.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass: 3 of 3 programmes on the director board play the ident, the news, the pairs
  link and 5 pairs, the podcast link and one whole NHK episode, and the sign-off, and every entry
  ends before `hard_out_at` (M3 exit).
- **SC-002**: pass (K4): an exception, a timeout and an internal `OperationCanceledException`,
  each injected into the pairs executor and into the podcast candidate, reach
  `RunningOrderExecutor` with the news result plus one result per branch and 0 workflow error
  events: 6 of 6 runs; and 1 of 1 run whose own token is cancelled stops with no `RunningOrder`
  and no branch result.
- **SC-003**: pass (K6): over 7 simulated programme days on a fake `TimeProvider`, with at least 1
  skipped day, each day has one `ended` record per running-order entry, or one programme-level
  record on a skipped day: 7 of 7 days; and 10 of 10 sampled bulletin items join by `ref_ids` to a
  stored `FeedItem`.
- **SC-004**: pass (K5, M3 case): on a fake `TimeProvider`, an episode that does not fit skips the
  podcast unit with `hard_out`; the sign-off then plays when it fits; with only the ident and an
  unfitting episode left, the programme is skipped `hard_out`: 3 of 3 cases, with 0 entries ending
  after `hard_out_at`; and the M1 and M2 K5 cases keep passing.
- **SC-005**: pass: the feed reader cases pass, each with its own test, on hand-written feeds: (1)
  RSS 2.0 as `application/xml`; (2) RSS 2.0 as `text/xml`; (3) the Mainichi-shaped RSS 1.0 as
  `text/html` gives the M1 items; (4) `guid` gives the `item_id`; (5) no `guid` gives the link; (6)
  no title skips the item; (7) the three `itunes:duration` forms; (8) an unreadable duration leaves
  it empty; (9) an unreadable `pubDate` leaves it empty; (10) channel `ttl` raises the interval
  floor: 10 of 10.
- **SC-006**: pass: the episode store cases pass, each with its own test: (1) a valid enclosure is
  stored; (2) a non-HTTPS, (3) a non-`audio/mpeg` and (4) an unconfigured-host enclosure is skipped;
  (5) the show fields come from configuration; (6) a later read refreshes only `feed_seconds` and
  title: 6 of 6.
- **SC-007**: pass: the candidate cases pass, each with its own test: (1) an aired episode is not
  chosen for a scheduled programme; (2) a development airing does not count; (3) the newest fresh
  episode is chosen; (4) an episode past the age limit is not chosen; (5) a requested URL with no stored
  file is not chosen; (6) an unfitting `feed_seconds` omits with no request; (7) an empty `feed_seconds` is
  checked on the measured seconds; (8) measured seconds replace a wrong `feed_seconds`; (9) a
  restart run reuses the file with 0 requests; (10) no fresh episode gives `no_episode`; (11) an
  exhausted budget gives `budget_exhausted`; (12) a missing duration meter gives
  `episode_unreadable` with 0 requests; (13) a stored file that does not fit on its measured
  `seconds` gives `episode_too_long` with 0 requests: 13 of 13.
- **SC-008**: pass: the enclosure guard cases pass, each with its own test, with the request log of
  the fake server: (1) an `http` URL gets 0 requests; (2) a redirect to an unconfigured host is not
  followed; (3) a redirect chain over the limit is rejected; (4) a `Content-Length` over the cap is
  rejected before the body; (5) a body that grows past the cap is cut and rejected; (6) a type that
  is not `audio/mpeg` is rejected; (7) a short body against `Content-Length` is rejected; (8) a failed
  URL gets 0 requests on the next run; (9) a stopped enclosure host gets 0 requests; (10) every
  request carries the radio's User-Agent; (11) no `.part` file survives a failure or a restart; (12)
  an unmeasurable file gives `episode_unreadable`; (13) a URL that robots.txt disallows gets 0
  requests, is not marked requested, and gives `download_failed`; (14) an enclosure host at its
  daily cap gets 0 requests, the URL is not marked requested, and the podcast gives
  `download_failed`: 14 of 14.
- **SC-009**: pass: the running-order cases pass, each with its own test: the 7 combinations of
  news, pairs and podcast with at least one not omitted give the units of FR-018 in order with the
  right links, and the 8th (all omitted) gives `content_omitted` with no `RunningOrder`; a missing
  pairs link and a missing podcast link each give their unit without the link; the pairs link names
  the number of pairs in the unit, with the singular phrase for one pair: 11 of 11.
- **SC-010**: pass: the playout cases pass on a fake `TimeProvider`, each with its own test: the
  podcast unit plays after a broken first news unit; it plays after a skipped pairs unit; the
  episode gets the podcast gain and the link the speech gain; a failed episode gives `failed`,
  `player_failed`, and the sign-off plays; a failed link does not skip its episode: 5 of 5.
- **SC-011**: pass: the feed choice cases pass, each with its own test: (1) Mainichi with items is
  chosen; (2) Mainichi with only wire copy gives nippon.com; (3) Mainichi stopped gives nippon.com;
  (4) both empty or stopped give an empty list; (5) no list holds items of both feeds; (6)
  nippon.com items reach the writer as titles only; (7) a nippon.com bulletin carries "From
  nippon.com.": 7 of 7.
- **SC-012**: pass: the fetch etiquette cases of FR-007 pass, each with its own test, on a fake
  `TimeProvider` and a fake server. For each feed provider (Mainichi, nippon.com, the podcast
  feed): (1) the radio's User-Agent; (2) the 30-minute floor; (3) a `ttl` floor; (4) a `syn`
  period floor; (5) jitter within ±10 % (of the fetch lead for the podcast feed, FR-008); (6) one
  request at a time per host; (7) gzip; (8) a conditional GET when validators were offered; (9)
  `Retry-After` honoured, capped at 24 h; (10) doubled backoff without `Retry-After`, up to 24 h;
  (11) the stop on 403 or 451; (12) at most 20 requests a day per host; (13) robots.txt `*` group
  and own-token rules obeyed; (14) `Crawl-delay` waited, capped at 24 h: 42 cases; for the podcast
  feed, cases (2) to (4) and (10) use its interval of one programme day, 24 h (FR-006). For the
  enclosure host: (1) the User-Agent; (2) one request at a time; (3) the daily cap shared with a feed on the same host; (4) robots.txt
  rules obeyed; (5) `Crawl-delay` waited; (6) `Retry-After` honoured; (7) doubled backoff; (8)
  the stop on 403 or 451: 8 cases. And (51) an enclosure download sent within 30 minutes of a feed
  fetch on the same host, with no `Crawl-delay`, is not delayed: 51 of 51.
- **SC-013**: pass: the compatibility cases pass, each with its own test: an M2 `RunningOrder`, an
  M2 as-run log, an M1 item store and an M1 fetch state are read by the M3 build: 4 of 4.
- **SC-014**: pass: on the director board, the first real podcast feed read stores at least 1
  `EpisodeRecord`; its enclosure host is a configured enclosure host; its download is `audio/mpeg`,
  under the size cap and measurable; its measured seconds and `feed_seconds` are recorded in the
  M3 exit record: 4 of 4 checks.
- **SC-015**: pass: the process table of the M3 exit record (`docs/process-improvements.md`)
  holds the sessions used against the plan of 2 (range 2–3), the late-task share and the escaped
  defects: 3 of 3 fields. The session count sets no pass limit.
- **SC-016**: pass (nippon.com wording check, FR-033): at least 14 of 20 new nippon.com items pass
  the gate, and at most 1 of the passing briefs has a wrong subject, an invented actor or a changed
  tense, counted per item on the review sheet; its input holds 0 items of the G3 development set
  and 0 hand-written or synthetic items (FR-034); until it passes, 0 scheduled programmes choose
  nippon.com (a test with the flag off). The check does not block M3 exit; the exit record states
  the result or the count so far (lab-radio §9.2).
- **SC-017**: pass: the podcast fetch timing cases pass on a fake `TimeProvider`, each with its own
  test: (1) the fetch runs inside the configured lead before the preparation start; (2) its jitter
  stays within ±10 % of the lead; (3) a fetch delayed by `Retry-After` past the preparation start
  is not sent that day; (4) one fetch per programme day: 4 of 4.
- **SC-018**: pass: the start-up cases pass, each with its own test: each of the 16 settings of
  FR-031 missing (16 cases), a positive podcast `gain_db` (FR-020), a preparation lead that
  breaks the budget-sum invariant (FR-031) and an interval set on the podcast feed (FR-006) each
  stop start-up with an error that names the setting: 19 of 19.
- **SC-019**: pass: the records and logs cases pass, each with its own test: (1) an episode file is
  deleted after it ends `played` in a scheduled programme; (2) it is kept after a development run
  plays it; (3) it is kept when it has not aired and no newer episode has a stored file that has
  not aired; (4) it is deleted when it has not aired and a newer episode has a stored file that
  has not aired (FR-016); (5) every `GateResult`
  row carries `feed_id` and `programme_id` (FR-029); (6) each branch is one span under the
  programme run, with `programme_id` on its logs; (7) the candidate logs the chosen `episode_id`,
  the fit numbers and the download outcome; (8) 0 log lines hold a full `Authorization` header
  (FR-032); (9) a missing libsndfile is logged at start-up and start-up goes on (FR-013); (10) an
  episode file that no record names is deleted at start-up and kept at a candidate start
  (FR-016): 10 of 10.

## Assumptions

- The NHK WORLD RADIO JAPAN English podcast feed is RSS 2.0 with one item (the latest bulletin,
  about 11 minutes, about 5.3 MB as MP3), replaced about every hour, served as `application/xml`
  with `ETag` and `Last-Modified` and no `ttl` (research §2.1 and §8.6, read 2026-12-13, inferred
  from one reading). Whether an enclosure URL stays live after the item moves on is not known
  (research §13, Q3); SC-014 records it. Research records an MP3 file but not its enclosure
  type or served content type; both are taken to be `audio/mpeg` (FR-009, FR-012), and SC-014
  checks them.
- The enclosure host of the NHK episode is not recorded in research; it is configured at deploy
  after the first read, and SC-014 checks it.
- The NHK robots.txt disallows named AI crawlers and not the `*` group on the feed path (research
  §8.2); the radio's own token is not named; the enclosure host's robots.txt is read by the same
  rules (FR-007).
- nippon.com is RSS 2.0, served as `text/xml`, with no validators and no `ttl`, about 1.25 items a
  day, own items only (research §2.1, §8.6; G3 development, 2026-12-13).
- The nippon.com feed keeps a window of its 20 newest items, about 16 days (research §2.1: 20 items
  in 16 days, inferred from one reading). So one fetch about 16 days after 2026-12-13 (about
  2026-12-29) can hold 20 items that are not in the G3 development set, and the wording check
  (FR-033) needs no daily collection; a second, earlier fetch guards against a lower item rate.
  The fetch for the check verifies the window and records the count of new items.
- `pw-play` plays the NHK MP3 through libsndfile on the director board (G2 played MP3 at 32 and
  44.1 kHz), and libsndfile gives the measured duration (lab-radio §7.1); the plan checks the NHK
  file's sample rate and how the director reads the duration, and SC-001 and SC-014 verify both.
- `AddFanOutEdge` and `AddFanInBarrierEdge` behave as research §9.10 records at tag
  `dotnet-1.29.0` (the barrier holds until every source has sent, then one handler call per held
  message in one superstep; an unhandled exception or a handler `OperationCanceledException` ends
  the run). The plan checks this against the pinned package source (AGENTS.md A.3); K4 tests it.
- The fit allowance (FR-011) is a coarse pre-check that avoids a download that cannot air; the
  playout unit fit check stays the final rule (lab-radio §5.4 `RunningOrder`).
- The numbers for the podcast budget, the enclosure size cap and redirect limit, the episode age
  limit, the fit allowance, the podcast fetch lead (FR-008), the podcast `gain_db` and the join
  window are set in the plan.
- No real feed item or episode is ever committed: tests use hand-written feeds and a generated MP3
  fixture (AGENTS.md L.6, 10.5).
- The podcast is never served by the LAN page (lab-radio §3.3 "Cadence"); its credit and publisher
  link appear on the LAN page from M4.
- Lab times are UTC; the NHK bulletin times are source facts in JST (AGENTS.md 2.3).
- A development item source (M1 task T299) is not needed in M3: development runs already re-air
  items, pairs and episodes (lab-radio §3.5 "As-run log").
