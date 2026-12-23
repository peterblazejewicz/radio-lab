# Feature Specification: M4 MCP and station controls

**Feature Branch**: `feature/m4` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-22

**Status**: Draft

**Milestone**: M4 (MCP and station controls): MCP server tools (`ModelContextProtocol.AspNetCore`)
on the director host; playout stays a hosted service, not an agent

**Gates touched**: none (lab-radio §9.2 names no gate at M4). The K5 (hard out and as-run) cases of
M1 and M3 keep passing with mute added.

**Input**: User description: "M4 (MCP and station controls), feature 005: the MCP tools status,
history, mute and unmute on the director host, the LAN page with sign-in for the current
programme, the refactors carried from M3 and its open design questions"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio")
2.9.18, §2 ("Human role"), §3.1 ("Listener", "Learner"), §3.2 ("Podcasts"), §3.3 ("Station",
"Cadence", "Segment fallback"), §3.4 ("Minimum items"), §3.5 ("Shape", "Playout", "Mute", "LAN
trust rule", "LAN page sign-in", "As-run log"), §4.2, §4.3, §5.1, §5.2 ("Playout", "LAN page"),
§5.4 (`RunningOrder`, `AsRunEntry`, `PairRecord`, `EpisodeRecord`, `GateResult`), §7.1
(`ModelContextProtocol`), §8 (M4 row, "Budget"), §10, §11.3 ("Credits") and §12 ("Status content",
"Specification topics"). M4 builds on the M1 specification
([specs/002-first-bulletin/spec.md](../002-first-bulletin/spec.md), "M1"), the M2 specification
([specs/003-japanese-pairs/spec.md](../003-japanese-pairs/spec.md), "M2") and the M3 specification
([specs/004-podcast-full-programme/spec.md](../004-podcast-full-programme/spec.md), "M3"); an
earlier requirement cited here applies unchanged unless this specification says otherwise.

Not in M4: the mute button on the display (M8); replay of past programmes on the page or the room
speaker (after v1); `started` as-run records, checkpoints and `AddSwitch` (M5); the writer behind
A2A (M6); `pending_questions` and `answer` (M7); TLS and mTLS (after v1); client-side MCP
(`Microsoft.Agents.AI.Mcp`, not used in v1); suspected defects of earlier milestones, which go
through the bug extension.

## Clarifications

### Session 2026-12-22

- Q: How long does mute last? → A: to the end of the programme it belongs to (in progress at the
  call), or until `unmute` if earlier (FR-011).
- Q: Does mute survive a restart of the director host? → A: yes: kept in the state root with its
  `programme_id`, still ending with that programme or at `unmute` (FR-014).
- Q: What does `mute` do with no programme in progress? → A: nothing: mute stays off
  and the reply says there is nothing to mute (FR-011).
- Q: A mute file that does not parse at start-up? → A: mute off, one error log line (FR-014).
- Q: How does mute record a programme muted before its first entry? → A: per entry, as without
  mute, never a programme-level record, so the page keeps the programme (FR-012).
- Q: Does `status` report the writer's model server? → A: yes, ready or unreachable (FR-006).
- Q: When the newest podcast episode is too long, does an older stored episode that fits air
  instead? → A: no: the M3 rule stays (newest only; the podcast is omitted, `episode_too_long`).
- Q: Does a link that fails to play make playout probe the sink before the next entry? → A: no:
  the M3 rule stays (a failed link does not skip the rest of its unit; no probe inside a unit).
- Q: Does a 200 answer whose episode body is shorter than its `Content-Length` double the
  enclosure host's backoff? → A: no: the M3 rule stays (the download fails; any 200 resets the
  backoff).
- Q: How is the fetch state kept apart between the workstation and the director board? → A: only
  the director board fetches the radio's feeds and enclosures for real; the workstation uses
  replays and hand-written fixtures; the Tatoeba import stays a workstation tool.
- Q: Does the LAN page show a development run as the current programme? → A: yes, marked as a
  development run, while it is the newest running order of the on-air day (FR-021).
- Q: After a failed link, does playout probe the sink before the next unit? → A: yes, M1 FR-029
  stays for every failed entry; the M3 code that skips it after a link is fixed through the bug
  extension; no probe inside a unit.
- Q: Does `mute` apply to a programme that waits to air? → A: yes: a programme is in progress from the
  start of its preparation to its end, the span in which it holds the programme gate (FR-011).
- Q: How is a news item or a podcast episode aged and ordered when its publication time is later
  than its fetch time? → A: from its fetch time: the earlier of the two counts (FR-029, changing
  M1 FR-006 and M3 FR-010).
- Q: Between one day's programme and the next running order, what does the LAN page show? → A:
  the day boundary stays 00:00 UTC; the state is "next programme" (slot time in UTC) until the
  preparation starts, then "in preparation"; a programme in progress stays current past 00:00 UTC
  (FR-021, FR-023).

### Session 2026-12-23

- Q: How is the sign-in limit keyed for IPv6 clients? → A: by the /64 prefix; the IPv6 clients of
  one /64 share one window, and only failed attempts count, so normal sign-ins from several
  devices never lock the page (FR-019).

- Q: Which phase does `status` give a running order that no one holds and that still has entries
  with no record (after a restart, before playout adopts it, also past its hard out)? → A:
  waiting to air; ended needs every entry recorded and skipped a programme-level record, which
  playout writes when it adopts the order (FR-005). "In progress" for turning mute on means
  holding the gate (FR-011); a mute already on lasts until its programme has ended, also across a
  restart (FR-014). The unheld order is a variant of SC-005's waiting-to-air case.

- Q: Where do `status` and the page read each segment's status and reason? → A: from a new segment
  summary file of the programme, written before the `RunningOrder`, which stays unchanged (Key
  Entities, FR-030; a missing file gives segments unknown, FR-005, FR-021).
- Q: Is a segment summary written when no `RunningOrder` is written (every segment omitted,
  `content_omitted`)? → A: yes, so `status` gives each segment's reason; the page's skipped-day
  state is unchanged (FR-030, SC-005 case 25).
- Q: How does mute behave? → A: as a speaker-output control (decided 2026-12-23), which replaces
  the timeline model of lab-radio 2.9.16: `mute` and `unmute` act at once on the default audio
  sink through the PipeWire session manager's sink-mute control; playout is not changed, so
  `unmute` brings the sound back mid-entry; the as-run log records each entry as without mute
  (FR-010 to FR-016, FR-031).
- Q: The file write of `unmute` fails: what keeps a restart from turning mute on again? → A:
  `unmute` removes the mute file; a failed removal replies `state_not_saved` and is tried again at
  each entry boundary and at the release of the programme gate (FR-014, SC-003 case 22).
- Q: A sink-control command fails: what happens? → A: a failed unmute at start-up or at the
  programme's end is tried again at each entry boundary until it succeeds; a failed re-apply of
  mute before an entry logs one error line, the entry plays and is recorded by its M1 outcome
  (FR-013, FR-014, SC-003 cases 25, 26).
- Q: Which sink does mute act on, and is its command timeout a required setting? → A: the default
  audio sink; the configured playback sink must be the default sink (deploy rule and board
  check); the sink-control timeout is the sixth required setting of FR-027 (SC-010 case 9).
- Q: The segment summary cannot be built or written: does the programme still air? → A: yes: one
  error log line, any older summary of that programme is removed, and the build goes on; `status`
  shows segments unknown (FR-030).
- Q: How does the as-run log record an entry played while mute was on? → A: by its M1 outcome,
  as without mute; mute never writes `muted`, so the content counts as aired (mute controls the
  room speaker only, like a later volume control) (FR-012, FR-031).

## User Scenarios & Testing *(mandatory)*

Roles: the **operator** (builds, deploys and observes the radio, through an MCP client such as a
coding agent or a desktop client) and the **listener persona** (JLPT N5–N4 learner, at the desk on
the LAN and at the room speaker).

### User Story 1 - Mute and unmute the room speaker over MCP (Priority: P1)

The operator calls the MCP tool `mute`: the room speaker is silent at once, and the programme
plays on as usual. The tool `unmute` brings the sound back at once, also in the middle of an
entry. Mute leaves the as-run log alone: each entry is recorded as without mute. No code path
mutes on its own.

**Why this priority**: mute is the station control of M4 and its exit check (lab-radio §8: "Mute
works").

**Independent Test**: on the workstation, an MCP test client with the control token against the
director host, with a fake sink-control command, a fake player, a fake `TimeProvider` and a
hand-written `RunningOrder`; check the sink-control calls, the player calls, the as-run log and
the tool replies. No board and no audio device.

**Acceptance Scenarios**:

1. **Given** an entry is playing, **When** the operator calls `mute`, **Then** the sink-mute
   command has ended when the tool replies, the entry's player keeps running, and the entry is
   recorded `played`.
2. **Given** mute is on, **When** the next entry is due, **Then** the sink mute is applied again,
   the entry plays as without mute, and it is recorded `played`.
3. **Given** mute is on during the podcast episode, **When** the operator calls `unmute`, **Then**
   the sink-unmute command has ended when the tool replies, the episode plays on with sound to its
   end, and it is recorded `played`.
4. **Given** the sink-control command fails, **When** the operator calls `mute`, **Then** mute
   stays off and the reply carries a fixed error code.

---

### User Story 2 - Watch the station over MCP (Priority: P2)

The operator calls `status` and sees, in one reply, the current or next programme, the playout
state, the mute state, the health of the speech host, the writer's model server and the feeds,
and the 7-day drop rate per gate rule. The operator calls `history` and pages through the as-run
log of one programme or of a UTC date range.

**Why this priority**: it is the MAF lesson of M4 (MCP server tools) and the observability surface
of lab-radio §2 ("Human role").

**Independent Test**: an MCP test client against the director host with a hand-written state root
(running order, as-run log, fetch state, `GateResult` JSONL) and a fake speech server; check the
replies against the status schema and the stored records.

**Acceptance Scenarios**:

1. **Given** a programme that is airing, **When** the operator calls `status`, **Then** the reply
   names its `programme_id`, the entry on air, the mute state and the segment results, and holds
   no address, host name, path, token or exception text.
2. **Given** `GateResult` rows over the last 9 days, **When** `status` runs, **Then** each rule's
   drop rate per feed counts only the rows of the last 7 days.
3. **Given** an as-run log with more records for a date range than one page holds, **When** the
   operator calls `history` for that range, **Then** the reply holds at most the page size and a
   continuation value that returns the next records.

---

### User Story 3 - Sign in and follow the programme text on the LAN page (Priority: P3)

The listener persona opens the LAN page on a LAN machine, signs in once with the LAN page token,
and reads the current programme by unit: the news text, the Japanese and English of each pair, the
podcast show title, credit and publisher's link, and the credit lines (Tatoeba with both licences,
the feeds, Kokoro).

**Why this priority**: it gives the listener the reading side of "listening first, reading
second" (lab-radio §3.1 "Learner"); it is the second exit check of M4.

**Independent Test**: an HTTP test client against the director host with a hand-written state
root; check the sign-in replies, the cookie attributes, the page markup and its headers.

**Acceptance Scenarios**:

1. **Given** no cookie, **When** the page is requested, **Then** the reply sends the browser to the
   sign-in page and holds no programme text.
2. **Given** the sign-in page, **When** the correct LAN page token is posted, **Then** the reply
   sets the sign-in cookie, and the page then shows the current programme.
3. **Given** a pair whose English text holds markup and a publisher link with the `http` scheme,
   **When** the page is rendered, **Then** the markup shows as text and the link is not a link.

---

### User Story 4 - Listen to the current programme in the browser (Priority: P4)

On the LAN page the listener persona plays the current programme's generated speech and Tatoeba
clips, unit by unit, from a same-origin `<audio>` playlist. The podcast episode plays on the room
speaker only.

**Why this priority**: it completes the station of lab-radio §3.3 ("Station", "Cadence"), and it
is the part that the contingency cut removes (Assumptions).

**Independent Test**: an HTTP test client with the sign-in cookie against the director host with
a hand-written running order and WAV files; check the playlist and the audio replies.

**Acceptance Scenarios**:

1. **Given** the current programme, **When** the page is rendered, **Then** its playlist lists the
   speech and Tatoeba entries by unit in running-order order, and no podcast entry.
2. **Given** the audio key of the podcast episode, or of an entry of an earlier programme, **When**
   it is requested with the cookie, **Then** no audio is served.

---

### Edge Cases

- `mute` during preparation or while the programme waits to air: the sink is muted at once; air
  starts as usual, readiness probe and lead-in included, and each entry is recorded as without
  mute.
- `mute` with no programme in progress (between programmes, before the slot's preparation): mute
  stays off, no control command runs, and the reply says there is nothing to mute.
- A programme ends while mute is on: mute ends with it, the sink is unmuted, and the following
  programme plays unmuted with no call.
- The director host restarts while mute is on: mute is still on after the restart for the same
  programme, and start-up mutes the sink before playout goes on; if that programme had ended
  (every entry recorded or a programme-level record), mute is off and start-up unmutes the sink.
  The M1 restart rules apply unchanged.
- `mute` or `unmute` during the lead-in, the readiness probe or an entry: the player goes on; the
  sound goes off or comes back at once. The entry is recorded as without mute.
- `unmute` during the podcast episode: the episode plays on with sound to its end.
- `mute` twice, or `unmute` while not muted: the state does not change, no control command runs
  and no record is written; the reply gives the state.
- The sink-control command fails: the mute state does not change, and the reply carries a fixed
  error code.
- The sink returns after a replug while mute is on: playout mutes it again before the next entry.
- Mute lasts to the programme's end: mute writes no programme-level record (M1 FR-032, per-entry
  form), so the page still shows the programme.
- A mute during the ident: the ident plays on and is recorded `played`, so nothing of the
  programme is lost (FR-012, FR-031).
- A unit that does not fit before `hard_out_at`, or an entry that fails, mute on or off: the M1 and
  M3 rules apply unchanged.
- Content played while mute is on counts as aired: `Select`, the pairs cooldown and podcast
  freshness read the item, pair and episode it carries as aired (lab-radio §3.5 "As-run log").
- The development trigger (M1 FR-037) while mute is on: a programme holds the programme gate, so
  the trigger is refused as busy, as in M1. A development run in progress is the
  programme that a `mute` call belongs to.
- The speech host does not answer within its timeout during `status`: the reply gives the speech
  host as unreachable, with no exception text.
- The `GateResult` JSONL holds a line that does not parse, or a repeat row after a restart run:
  the line is skipped and counted; rows are counted once per (`programme_id`, `item_id`).
- `history` with both a `programme_id` and a date range, a range whose end is before its start, a
  page size over the maximum, or a continuation value that does not parse: a tool error with a
  fixed code, no records.
- A sign-in POST with the token in the query string and not in the body: no cookie.
- Sign-in attempts over the rate limit from one remote address: refused until the limit window
  ends, the correct token included.
- The LAN page token changes in configuration: every cookie issued before is refused.
- The page during a development run: the run shows as the current programme, marked as a
  development run, while it is the newest running order of the on-air day.
- A day whose running order is written while the page is open: the page shows the new state on
  the next load (no live update in M4).
- News from the last good bulletin (fallback): the page shows its text with its own date line,
  marked as an earlier bulletin.
- Speech down, pairs with Japanese audio only: the page still shows both texts of each pair; the
  playlist holds the Japanese clips.
- A WAV of the current programme that is missing from the state root: that audio request fails
  and the rest of the playlist still plays.

## Requirements *(mandatory)*

### Functional Requirements

MCP server and trust:

- **FR-001**: The director host MUST serve an MCP server over HTTP with exactly four tools:
  `status`, `history`, `mute` and `unmute`. `status` and `history` MUST be marked read-only.
- **FR-002**: Every MCP request MUST carry the control token as a bearer token; a missing or wrong
  token, or the sign-in cookie alone, MUST be refused with 401 before any tool runs. The token
  check MUST compare in constant time (lab-radio §3.5 "LAN trust rule").
- **FR-003**: The director host MUST bind loopback and each address that its environment gives
  for it; unset means loopback only. M0's loopback-only rule for the director ends in M4; the speech
  host stays loopback only, and the development trigger and display routes keep refusing a
  non-loopback remote address.
- **FR-004**: A tool reply and a tool error MUST hold no address, host name, port, absolute path,
  URL of a lab host, token, cookie, exception message or stack trace (AGENTS.md rules 7 and 10); a
  failure MUST be given as a fixed code. Each tool call MUST be logged with the tool name and its
  outcome, with `programme_id` when one applies, and never with a token or a full `Authorization`
  header (AGENTS.md 7.4).

`status`:

- **FR-005**: `status` MUST return one reply in one versioned schema with: the current or next
  programme (`programme_id`, scheduled or development, `start_at`, `hard_out_at`, its phase: not
  prepared, preparing, waiting to air, airing, ended or skipped with its reason, and the status and
  reason of each segment, from the segment summary, FR-030, or "unknown" when the programme has
  none; a running order that no one holds, with an entry that has no record and no
  programme-level record, is waiting to air, also past its hard out, until playout records it);
  the playout state (idle, probing the sink, or airing with the entry index, kind and
  unit); the mute state (on or off, the `programme_id` it belongs to, and the UTC time it last
  changed, null when it has not changed since the start of the director host and no mute file
  exists); dependency health (FR-006); and the gate drop rates (FR-007).
- **FR-006**: Dependency health MUST give the speech host as ready, not ready or unreachable, from
  the same readiness check as preparation (M1 FR-047) with its configured timeout; the writer's
  model server as ready or unreachable, from the same health check as the news executor (M1 FR-012)
  with its configured timeout; and per feed (`feed_id`) and per enclosure host the fetch state:
  enabled, stopped with its reason, the UTC time and outcome code of the last request, backoff
  until, and the day's request count against the cap.
- **FR-007**: The drop rate MUST be computed from the `GateResult` JSONL over the 7 days before
  the call, per feed and per rule (`number`, `name`, `overlap`, `empty`), as drops over items
  checked, with both counts given; rows MUST be counted once per (`programme_id`, `item_id`), and a
  line that does not parse MUST be skipped and counted (lab-radio §3.4 "Minimum items", M3 FR-029).

`history`:

- **FR-008**: `history` MUST read the as-run log through the same reader that the in-process
  readers use (lab-radio §3.5 "As-run log"), filtered by one `programme_id` or by a UTC date range
  on the record time (start included, end excluded), or unfiltered; the records MUST be returned in
  log order, as stored, each marked scheduled or development by its `programme_id`. The meaning of
  "aired" does not change.
- **FR-009**: `history` MUST return at most the requested page size, which MUST be at most the
  configured maximum, and a continuation value when more records match; both filters at once, an
  empty or inverted range, a page size over the maximum or below 1, and a continuation value that
  does not parse MUST give a tool error with a fixed code.

`mute` and `unmute`:

- **FR-010**: `mute` MUST mute the room-speaker output: the default audio sink of the director
  board, through the PipeWire session manager's standard sink-mute control (expected:
  `wpctl set-mute` on the default sink; the plan verifies it). `unmute` MUST unmute it. Both MUST
  act at once and reply only after the control command has ended. A control command that fails
  (a non-zero exit, or no exit within its configured timeout) MUST change nothing, the mute state
  and the mute file included, and the tool MUST reply with a fixed error code.
- **FR-011**: Mute MUST belong to one programme: the programme (scheduled or development) in
  progress when `mute` is called, that is from the start of its preparation to its end, the span
  in which it holds the programme gate (preparing, waiting to air and airing in FR-005, while it
  holds the gate). A running order that no one holds, which `status` shows as waiting to air after
  a restart until playout takes it, is not in progress: `mute` then replies that there is nothing
  to mute. A mute already on stays on until its programme has ended. With no programme in
  progress, `mute` MUST leave mute off, run no control command, write no record and reply that
  there is nothing to mute. Mute MUST end at `unmute` or when its programme ends (every entry has
  a record, or the programme has a programme-level record), whichever comes first; the end of the
  programme MUST unmute the sink, so the following programme plays unmuted.
- **FR-012**: Mute MUST NOT change playout: every entry plays as without mute (player, readiness
  probe, lead-in, unit fit, hard out, and the M1 rules with their M2 and M3 forms). Every entry
  MUST be recorded by its M1 outcome, mute on or off: `played` when its player returned true,
  failed and skipped as in M1. Mute MUST NOT write the `muted` outcome, so content played while
  mute was on counts as aired. Mute MUST NOT write a programme-level record (M1 FR-032, per-entry
  form), so a muted programme stays the current programme of the page (FR-016, FR-021).
- **FR-013**: `unmute` MUST bring the sound back at once, also in the middle of an entry such as
  the podcast episode, which plays on to its end. While mute is on, playout MUST apply the sink
  mute again before each entry, so a sink that returned after a replug is muted too; a failed
  re-apply MUST give one error log line, and the entry plays.
- **FR-014**: The mute state MUST be kept in the state root (atomic write) with the `programme_id`
  it belongs to, written when mute turns on. A restart of the director host MUST keep it: after a
  restart mute stays on until `unmute` or until its programme ends (FR-011). At start-up, before
  playout goes on, the director MUST apply the saved state to the sink: mute it when mute is on
  for a programme that has not ended (FR-011), otherwise unmute it, so a crash or an earlier run
  cannot leave the speaker muted. A sink unmute that fails at start-up or at the programme's end
  MUST be tried again at each entry boundary, before the next programme's readiness probe
  included, until it succeeds, with one error log line per failure. `unmute`, and the end of
  mute's programme, MUST remove the mute file (a missing file counts as off); when the removal
  fails, the reply carries `state_not_saved` and playout MUST try the removal again at each entry
  boundary and at the release of the programme gate, with one error log line per failure, so a
  restart does not turn mute on again. A mute file that does not parse MUST count as mute off,
  with one error log line (lab-radio §3.5 "Mute": no automatic muting; FR-015).
- **FR-015**: `mute` while mute is on and `unmute` while mute is off MUST change nothing, run no
  control command and write no record; both tools MUST reply with the mute state. No code path
  other than `mute` MUST turn mute on.
- **FR-016**: Mute MUST act on the room-speaker output only; the LAN page and its audio are not
  changed by it.

LAN page sign-in:

- **FR-017**: The director host MUST serve the LAN page and its audio from one origin. Only the
  sign-in page and its POST MUST be reachable without the sign-in cookie; the page MUST send a
  request without a valid cookie to the sign-in page, and an audio request without one MUST be
  refused with 401. The page and audio routes MUST NOT accept the control token, and the cookie
  MUST NOT open an MCP or control route.
- **FR-018**: The sign-in page MUST hold no secret. Its POST MUST take the LAN page token in the
  request body only, compare it in constant time, and on a match set the sign-in cookie: HttpOnly,
  SameSite=Strict, no `Secure` flag (plain HTTP in v1), with the configured long lifetime. The
  cookie MUST NOT hold the token in readable form. There is no sign-out, no signed URL and no
  token in any URL (lab-radio §3.5 "LAN page sign-in", §10).
- **FR-019**: Sign-in MUST be rate limited per remote address, IPv6 addresses grouped by their /64
  prefix (a client can change its IPv6 address within its /64 on every attempt; the cost: the IPv6
  clients of one /64 share one window, so one of them can lock the others out until it ends):
  only failed attempts count, so sign-ins with the correct token never fill the window; past the
  configured number of failed attempts in the configured window, every attempt MUST be refused
  until the window ends, the correct token included. A failed attempt MUST get no cookie and a
  reply that does not say why.
- **FR-020**: A cookie MUST stay valid across a restart of the director host for its lifetime, and
  a change of the configured LAN page token MUST make every cookie issued before invalid (the one
  way to revoke cookies in v1).

LAN page content:

- **FR-021**: The current on-air day is the UTC date that `programme_id` uses (M1 FR-034). The
  current programme MUST be the programme of the current on-air day with the
  newest written `RunningOrder` and no programme-level as-run record, a development run included
  and marked as one; a programme in progress (FR-011) MUST stay the current programme until it
  ends, also past 00:00 UTC. The page MUST show its `programme_id` and its running order by unit: the
  display text of each entry, the Japanese and the English of each pair with its Tatoeba credit
  line, and for the podcast the show title, the episode title, the credit and the publisher's
  link, marked as on the room speaker only. A news fallback MUST be marked as an earlier
  bulletin; each omitted segment MUST be named (both from the segment summary, FR-030; a programme
  without one shows no fallback mark and names no omitted segment).
- **FR-022**: The page MUST show the credit lines: for each pair the Tatoeba line of lab-radio
  §11.3 ("Tatoeba", the public sentence URL, the contributor, the audio licence, the sentence-text
  licence, and that the audio was loudness-normalised); the source name of the feed of the news
  segment; the podcast credit; and the Kokoro credit of the synthetic voice.
- **FR-023**: The page MUST show one state when there is no current programme: **before the first
  programme** (no `RunningOrder` and no as-run record exists); **skipped day** (the day's scheduled
  programme has a programme-level skip record, with its reason, also when a `RunningOrder` was
  written for it); **next programme** (the day's scheduled programme has no `RunningOrder` and no
  programme-level record, and its preparation has not started, with the slot time in UTC); **in
  preparation** (its preparation is running, the phase that `status` reports as preparing,
  FR-005, with the slot time in UTC).
- **FR-024**: All text from feeds, the writer, Tatoeba, the podcast feed and its configuration
  MUST be HTML-encoded. Only `https` links MUST become links; any other link MUST show as plain
  text. Every page reply MUST carry a strict Content Security Policy: resources from its own origin
  only, no inline script, no framing, and form posts to its own origin only.

LAN page audio:

- **FR-025**: The page MUST offer a same-origin `<audio>` playlist of the current programme by
  unit, in running-order order, with its generated speech and Tatoeba clips only; the podcast unit,
  its link included, MUST be left out. The podcast enclosure MUST never be served.
- **FR-026**: The audio route MUST validate the audio key strictly and serve a WAV from the
  director's state root only when the key belongs to a speech or Tatoeba entry of the current
  programme; any other key MUST get no audio. There is no replay of an earlier programme (after
  v1).

Configuration:

- **FR-027**: Start-up MUST fail, with exit 78 and a log line that names the key and never the
  value (M0 contract), on a missing or invalid value of the new required settings: the LAN page
  token, the cookie lifetime, the sign-in rate limit (attempts and window), the `history`
  maximum page size and the sink-control timeout (6 settings); and on an invalid director bind
  address (optional, FR-003). A LAN page token equal to the control token MUST stop start-up.
  Tokens come from user-secrets or the environment only (AGENTS.md 7.2, 9.1).

Carried refactors from M3 (no behaviour change):

- **FR-028**: These refactors MUST change no behaviour: (1) the multi-host enclosure download loop
  moves into the fetch-etiquette registry, the per-host steps stay internal to each host's
  provider, and the provider no longer takes the registry as a parameter; (2) a transport
  cancellation of a request is raised once, in the fetch etiquette, and the second check in the
  enclosure download goes, done with (1); (3) the feed source service passes the next podcast-day
  fetch time into the fetch, so the fetch etiquette and its registry no longer depend on the
  programme clock or the programme settings; (4) the etiquette sender takes fewer parameters,
  reviewed with (1); (5) a code comment at the number-words table states that its length follows
  the maximum pair count. The counted tests of M0–M3 MUST pass unchanged, except the M3 SC-012
  enclosure-host backoff case for a cancellation that the transport reports, whose expectation
  changes in the same commit as (2).

Changes to earlier requirements:

- **FR-029**: The age and the order of a news item (M1 FR-006, `Select`) and of a podcast episode
  (M3 FR-010, the podcast candidate) MUST be taken from the earlier of `published_at` and
  `fetched_at`; `fetched_at` when `published_at` is missing. A publication time later than the
  fetch counts as the fetch time. Stored records keep the publisher's `published_at`.
- **FR-030**: The running-order build (M1 FR-025) MUST write the programme's segment summary (Key
  Entities) to the state root (atomic write) before it writes the `RunningOrder`, and also when it
  writes none because every segment was omitted (`content_omitted`), so `status` gives each
  segment's reason; the `RunningOrder` itself stays unchanged. The page's skipped-day state keeps
  the skip reason only (FR-023). A summary that cannot be built or written MUST NOT stop the
  build: one error log line, the summary file of that `programme_id` is removed (so no summary of
  an earlier build stays), and the build goes on.
- **FR-031**: Mute MUST NOT change any as-run record or any playout rule: the rules of M1
  FR-028 to FR-030 and FR-032, with their M2 and M3 forms, and the meaning of "aired" (lab-radio
  §3.5 "As-run log") see an entry played with mute on as played, so an ident played with mute on
  meets the ident rule, and its item, pair and episode count as aired for `Select`, the pairs
  cooldown and podcast freshness. The M1 outcome `muted` stays in the contract, written by no
  path.

### Key Entities

- **Mute state** (new): on or off, the `programme_id` it belongs to, and the UTC time it last
  changed; kept in the state root while on, a missing file being off (FR-011, FR-014).
- **Status reply** (new): the one versioned schema of FR-005 to FR-007.
- **Segment summary** (new): the status and reason of each segment of one programme (for a news
  fallback the build time of its bulletin), a state-root file written by the running-order build
  before the `RunningOrder`; read by `status` (FR-005) and the page (FR-021); a missing file reads
  as segments unknown.
- **History page** (new): the matching `AsRunEntry` records, each marked scheduled or development,
  and an optional continuation value.
- **Sign-in cookie** (new): proof of one sign-in with the LAN page token; lifetime, attributes and
  revocation by FR-018 and FR-020.
- **Playlist** (new): the speech and Tatoeba entries of the current programme by unit, each with
  its audio key and display text.
- **AsRunEntry** (M1): unchanged fields and outcomes; mute writes no record of its own: no
  `muted` outcome (the M1 value stays unwritten) and no programme-level record.
- **RunningOrder** (M1), **PairRecord** (M2), **EpisodeRecord** (M3), **GateResult** (M1, with
  `feed_id` and `programme_id` from M3): read, not changed.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (M4 exit, director board): 3 of 3 `mute` calls during an entry silence the room
  speaker at once (listening check per call); 3 of 3 `unmute` calls during an entry bring the
  sound back at once, mid-entry, one of them during the podcast episode (listening check per
  call); and the as-run records of those entries follow FR-012 (each entry `played`, as without
  mute).
- **SC-002**: pass (M4 exit, director board): from a second LAN machine, after sign-in, the page
  shows the current programme's `programme_id`, every unit of its running order, and the Japanese
  and English text of every pair equal to the running order: 1 of 1 programme; and its playlist
  plays 1 speech entry and 1 Tatoeba clip (dropped under the contingency cut).
- **SC-003**: pass: the mute cases pass on a fake `TimeProvider` with a fake sink-control command
  and a fake player, each with its own test: (1) `mute` during an entry runs the sink-mute command
  before the reply and leaves the player running; (2) `unmute` during an entry runs the
  sink-unmute command before the reply, and the entry plays on to its end; (3) with mute on, the
  player, lead-in and probe calls and their times on the clock equal those with mute off, the
  hard-out skips included; (4) an entry played whole with mute on is recorded `played`; (5) an
  entry during which mute turned on is recorded `played`; (6) an entry during which `unmute` came
  is recorded `played`; (7) a failed entry with mute on keeps its M1 outcome; (8) an ident played
  with mute on is recorded `played` and gives no `ident_unavailable`; (9) content units played
  with mute on let the sign-off play; (10) a first news unit played with mute on lets the later
  news units play; (11) an item, pair and episode played with mute on count as aired for
  `Select`, the pairs cooldown and podcast freshness; (12) a programme muted from its preparation
  gets the records it gets without mute and no programme-level record; (13) a second `mute` runs no command and writes no record;
  (14) `unmute` while off changes nothing; (15) `mute` with no programme in progress leaves mute
  off and runs no command; (16) a failed sink-mute command leaves mute off, writes no file and
  replies its error code; (17) a failed sink-unmute command leaves mute on and replies its error
  code; (18) while mute is on, the sink mute is applied again before each entry; (19) the
  programme's end unmutes the sink and removes the file, and the next programme's entries are
  recorded `played`; (20) mute set before a restart is still on after it for the same programme,
  start-up mutes the sink, and an entry with a record does not play again; (21) start-up with no
  mute file, or with the file of an ended programme, unmutes the sink and leaves mute off; (22) an
  `unmute` whose file removal fails replies `state_not_saved`, and the removal succeeds at a later
  entry boundary; (23) a mute file that does not parse counts as mute off with one error log line,
  and start-up unmutes the sink; (24) the page and audio replies are the same with mute on and
  off; (25) a sink unmute that fails at the programme's end is tried again at the next entry
  boundary and succeeds there, with one error log line for the failure; (26) a re-apply of mute
  that fails before an entry gives one error log line, the entry plays, and it is recorded
  `played`: 26 of 26.
- **SC-004**: pass: the trust cases pass, each with its own test: an MCP request with (1) no token,
  (2) a wrong token, (3) the cookie only gets 401 and runs no tool; the page and the audio route
  each with (4, 5) no cookie, (6, 7) a forged cookie, (8, 9) the control token only are refused;
  (10) the sign-in page and its POST answer with no credential; (11) the correct token sets a
  cookie that is HttpOnly, SameSite=Strict, without `Secure`, with the configured lifetime, and does
  not hold the token; (12) a wrong token gets no cookie; (13) a token in the query string gets no
  cookie; (14) attempts past the rate limit are refused, the correct token included; (15) a cookie
  works after a restart; (16) a cookie issued before a token change is refused; (17) the
  development trigger refuses a non-loopback remote address; (18) each tool call is logged with its
  name and outcome; (19) 0 log lines hold a token, a cookie value or a full `Authorization` header:
  19 of 19.
- **SC-005**: pass: the MCP surface cases pass, each with its own test: (1) the tool list is
  exactly `status`, `history`, `mute`, `unmute`; (2) `status` and `history` are marked read-only;
  (3) the `status` reply matches the schema, field names pinned by a contract test; (4–9) the six
  programme phases of FR-005, waiting to air both held and as an unheld order past its hard out;
  (10–12) the three playout states of FR-005; (13) the mute state with its `programme_id` and UTC
  change time; (14) the speech host ready, (15) not ready and (16) unreachable; (17) the writer's
  model server ready and (18) unreachable; (19) a stopped feed with its reason; (20) the drop rate
  counts only the last 7 days, per feed and rule; (21) a repeat `GateResult` row counts once; (22)
  an unparsable line is skipped and counted; (23) the running-order build writes the segment
  summary before the `RunningOrder`, and `status` shows each segment's status and reason from it;
  (24) a programme without a segment summary shows its segments as unknown; (25) a programme
  skipped `content_omitted` has a segment summary, and `status` shows each segment omitted with
  its reason; (26) 0 replies and 0 tool errors hold an address, host name, path, token or
  exception text, over every case of this criterion and SC-006: 26 of 26.
- **SC-006**: pass: the `history` cases pass, each with its own test: (1) a `programme_id` filter;
  (2) a UTC date range, start included and end excluded; (3) no filter; (4) records in log order as
  stored; (5) development records marked; (6) a page capped at the page size with a continuation
  value that returns the next records; (7) both filters, (8) an inverted range, (9) a page size
  over the maximum and (10) a bad continuation value each give a fixed error code; (11) the reply
  equals what the in-process reader returns for the same filter: 11 of 11.
- **SC-007**: pass: the page content cases pass, each with its own test, on a hand-written state
  root: (1) the units in running-order order; (2) the Japanese and English of each pair; (3) the
  podcast show title, episode title, credit and publisher link, marked room speaker only; (4) the
  Tatoeba credit line with both licences; (5) the feed source name; (6) the Kokoro credit; (7) a
  news fallback marked as an earlier bulletin; (8) an omitted segment named; (9) a development run
  marked; (10) markup in each external text field shows as text; (11) an `http` link shows as text;
  (12) every page reply carries the Content Security Policy of FR-024; (13) a programme without a
  segment summary shows no fallback mark and names no omitted segment: 13 of 13.
- **SC-008**: pass: the page state cases pass, each with its own test: before the first programme,
  a skipped day with its reason, a skipped programme that has a written running order, a day
  whose preparation has not started (next programme, with its UTC slot time), a day in
  preparation with its UTC slot time, a programme with omitted segments, and a programme still on
  air after 00:00 UTC shown as the current programme: 7 of 7.
- **SC-009**: pass: the audio cases pass, each with its own test: (1) the playlist holds the speech
  and Tatoeba entries by unit in order; (2) it holds no podcast link and no episode; (3) the episode
  key, (4) a key of an earlier programme, (5) an unknown key and (6) a key that is not a valid key
  form get no audio; (7) a key of the current programme gets its WAV: 7 of 7 (dropped under the
  contingency cut).
- **SC-010**: pass: the start-up cases pass, each with its own test: each new setting of FR-027
  missing (5 cases), an invalid bind address, and a LAN page token equal to the control token stop
  start-up with exit 78 and a log line that names the key; and with no bind address set the
  director listens on loopback only; (9) the sink-control timeout missing stops start-up in the
  same way: 9 of 9.
- **SC-011**: pass: after the refactors of FR-028, the counted tests of M0–M3 pass with 0 changed
  expectations except the one M3 SC-012 enclosure-host case for a transport cancellation, and
  `scripts/verify.sh` passes: 5 of 5 refactors done, 1 of 1 gate run.
- **SC-012**: pass: the process table of the M4 exit record (`docs/process-improvements.md`) holds
  the sessions used against the plan of 3 (range 3–4), the late-task share and the escaped
  defects: 3 of 3 fields. The session count sets no pass limit.
- **SC-013**: pass: the effective-time cases pass, each with its own test, on a fake
  `TimeProvider`: an item and an episode published after their fetch time are (1, 2) kept exactly
  at the age limit counted from the fetch and dropped one tick past it, and (3, 4) ordered as of
  their fetch time: 4 of 4.

## Assumptions

- The MCP server uses `ModelContextProtocol.AspNetCore` 2.4.0, the version MAF pins (lab-radio
  §7.1), over its HTTP transport; the plan checks its transport and tool APIs against the pinned
  package (AGENTS.md A.3). Each MCP client (a coding agent, a desktop client) sends the control
  token as a bearer header; not yet verified for a real client, checked at the M4 exit by the MCP
  calls of SC-001.
- The sink-mute control is `wpctl set-mute` with `@DEFAULT_AUDIO_SINK@` and `1` or `0`, as the
  WirePlumber `wpctl` manual gives it; its exit status on a failure is not yet verified, checked
  by the plan (FR-010). The control silences an already running player at once and
  restores its sound at once; not yet verified on the director board, checked at the M4 exit by
  the listening checks of SC-001. The configured playback sink is the default audio sink (deploy
  rule, Clarifications 2026-12-23); not yet verified on the director board, checked by the board
  check of the M4 redeploy (plan).
- MCP is reachable from the LAN because the director binds its LAN address (lab-radio §3.5 "LAN
  trust rule"); the control token is the only guard, as for every other control endpoint.
- The page shows the state at load time; no live update and no per-entry cue in M4 (the cue is
  M8). The page needs no script for its content; a playlist script, if any, comes from the same
  origin.
- The podcast link is left out of the playlist with its episode, because the playlist would
  announce a show that the page never plays (lab-radio §3.3 "Cadence").
- The page names the Tatoeba contributor at run time, as lab-radio §11.3 requires; tests and
  fixtures use hand-written pair data with no real contributor (AGENTS.md 6.4, L.6).
- Numbers set in the plan: the cookie lifetime, the sign-in rate limit, the `history` maximum
  page size and the sink-control timeout.
- Contingency cut (lab-radio §8 "Budget"): if the budget re-estimate needs it after the earlier
  cuts (`AddSwitch`, M7), the page scope shrinks to sign-in and text only. Then User Story 4,
  FR-025, FR-026, SC-009, the audio-route cases of SC-004 (5, 7, 9) and the audio part of FR-017
  and of SC-003 (24) fall away, and SC-002 keeps its text part; the M4 exit record states the
  decision.
- Design questions carried from M3, decided (Clarifications, session 2026-12-22): the M3 rules stay
  for a 200 answer with a short episode body (the download fails; any 200 resets the enclosure
  host's backoff), for a newest episode that does not fit (the podcast is omitted,
  `episode_too_long`; M3 FR-010, FR-011). A link that fails to play does not skip the rest of its
  unit and starts no probe inside it (M3 FR-022); M1 FR-029 stays: after any failed entry, links
  included, playout probes the sink before the next unit. The M3 code skipped that probe after a
  failed link; it was fixed through the bug extension before M4, as was the rule of FR-029, whose
  SC-013 cases already pass.
- Real fetches of the radio's feeds and enclosures run on the director board only, so its per-host
  fetch state is the one record of the fetch etiquette; workstation runs of the director use
  replays and hand-written fixtures, and the Tatoeba import stays a workstation tool. The M4
  quickstart and `deploy/README.md` state the rule.
- Lab times are UTC (AGENTS.md 2.3).
