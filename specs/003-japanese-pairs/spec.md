# Feature Specification: M2 Japanese pairs

**Feature Branch**: `feature/m2` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-17

**Status**: Accepted, 2026-12-17

**Milestone**: M2 (pairs): workflow state (`StatefulExecutor<Slots>` in `RunningOrderExecutor`,
kept across supersteps)

**Gates touched**: none of its own. Uses the results of G2 (Tatoeba join and playback: 1,253
pairs at Japanese length ≤ 20, the audio route, the loudness finding). The M1 cases of K5 (hard
out and as-run) keep passing with the pairs unit added.

**Input**: User description: "feature 003 for M2 row of lab-radio proposal"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio")
2.9.13, §3.2 ("Japanese segment", "Japanese on air", "Pair selection", "Fetch etiquette"), §3.3 ("Cadence",
"Programme order", "Air time", "Segment fallback", "Levels"), §3.5 ("Workflow shape", "As-run
log"), §4.2, §5.2 ("Pairs", "Running order"), §5.4 (`PairRecord`, `RunningOrder`), §8 (M2 row),
§11.2, §11.3 and §12. M2 builds on the M1 specification
([specs/002-first-bulletin/spec.md](../002-first-bulletin/spec.md), "M1"); an M1 requirement
cited here applies unchanged unless this specification says otherwise.

Not in M2: spoken links, the fan-in barrier, the podcast and nippon.com (M3); the LAN page and
the credit display (M4); checkpoints and `AddSwitch` (M5); readings and the touch display (M8);
topic matching of pairs to the news (after v1); more news feeds and a development item source
(task T299, decided 2026-12-17: not in M2).

## Clarifications

### Session 2026-12-17

- Q: In what order do the 5 daily pairs air? → A: A seeded mix: from the candidates with the
  fewest scheduled airings, 5 chosen by a shuffle seeded by the `programme_id`, regardless of
  length, aired shortest Japanese first; no progression over days (FR-009, FR-011; lab-radio
  2.9.9 §3.2).
- Q: Must the M2 build read a `RunningOrder` that the M1 build wrote? → A: Yes; M2 only adds
  entry kinds and optional fields (FR-022, SC-013 case 9).
- Q: Which fetch rules apply to the clip download? → A: The full M1 fetch etiquette, with the 403
  or 451 stop kept across restarts in the import's fetch state; one counted test per rule
  (FR-003, SC-010).
- Q: Do lab-radio §3.2 "Pair selection" and §3.3 "Segment fallback" follow these answers? → A:
  Yes, amended as lab-radio 2.9.9: the seeded mix, and no matching to the bulletin.
- Q: Does a programme air when the news is omitted but pairs are ready? → A: Yes: ident, pairs,
  sign-off; `content_omitted` replaces `news_omitted` and is used only when news and pairs are
  both omitted (FR-018, changing M1 FR-026 and FR-048).
- Q: How are SC-004 and SC-013 counted? → A: As explicit case lists with exact totals (SC-004
  15 of 15, SC-013 12 of 12).
- Q: When the English voice fails for one pair, what does the segment do? → A: The whole
  segment airs Japanese clips only, for the same chosen pairs; they count as aired (FR-013;
  settles lab-radio §12 "per-pair English failure").
- Q: When does the import read robots.txt? → A: At the start of each run and again every 24 h
  while a run lasts, as M1 FR-002 reads it daily (FR-003, SC-010 case 4).
- Q: Does FR-023 name the import's required settings? → A: Yes: the clip host, the redirect
  limit, the size cap and the loudness floor; a missing value stops the import (FR-023, SC-013).
  The plan (2026-12-17) adds the request timeout, the FFmpeg path and the import's state root.
- Q: When fewer than 5 pairs have the fewest airings, which pairs fill the 5? → A: Every pair with
  the fewest airings is chosen; the seeded shuffle fills only the remaining places from the next
  airing count (FR-009, SC-004 case 2, SC-005).
- Q: Do gzip and conditional GET apply to clip downloads? → A: No: clips follow lab-radio's
  enclosure rule (each URL fetched once), so neither applies (FR-003).
- Q: What happens to a source clip with more than one channel? → A: It is downmixed to mono, the
  one stated change besides trim and gain; the import log records the source channel count
  (FR-004, SC-010 case 24).

### Session 2026-12-19

- Q: When the pairs budget ends before the pairs are chosen, which reason does the omitted
  segment carry? → A: `budget_exhausted`; `executor_failed` stays for an exception (FR-014).
- Q: What does the import do when robots.txt is unreachable during a run? → A: If an earlier run
  read it (rules or 4xx "unavailable"), the run goes on under the last read rules, with a warning
  that the source needs review; with no earlier read it ends with exit 75; pairs not reached get
  no clip record, and the next run tries them (FR-003; refined by the robots.txt answers below).
- Q: Does Google's robots.txt policy become the rule for every source? → A: Yes: the news feeds
  and the clip import follow the Google crawler robots.txt specification (fetched 2026-12-19,
  research §8.6); the radio's stricter rules stay (Crawl-delay obeyed, redirects only on the
  configured host, the size cap); lab-radio §3.2 states it (FR-027).
- Q: How does the radio handle a robots.txt it cannot read (429, 5xx, timeout, network error)?
  → A: As Google: 429 or 5xx, no fetch for 12 h after the first failed read, then the last good
  read if at most 30 days old, with a review warning, else no fetch; a timeout or network error,
  no fetch and no stored copy; no "treat as absent" step after 30 days (FR-027, SC-016).
- Q: Does a 403 or 451 on the robots.txt request stop the source, and which wait wins on a 429
  with a long `Retry-After`? → A: A 403 or 451 on robots.txt stops the source, as on any request;
  a 429 waits until the later of its `Retry-After` and the end of the 12 h pause (FR-027, SC-016).
- Q: Do the news feeds also obey a host's robots.txt `Crawl-delay`? → A: Yes: feeds and import
  wait at least the `Crawl-delay` between any two requests to a host; the import's 8 s floor
  stays an import rule (FR-027, SC-016).
- Q: What does a robots.txt redirect over the limit or to another host mean? → A: robots.txt
  is unreachable, as on a timeout: no fetch, no stored rules, read again at the next attempt
  (FR-027, SC-016).
- Q: How is a robots.txt reply that FR-027 does not name treated (a 2xx other than 200, a body
  over the size cap, any other status)? → A: Any 2xx is a read (an empty body means no
  restrictions); a body over the size cap and any other status are unreachable (FR-027, SC-016).
- Q: Is a pairs budget that ends before the choice a counted fallback case? → A: Yes, SC-008
  case 10: omitted pairs, reason `budget_exhausted`, and the news airs; 10 of 10 (FR-014).
- Q: How does the session count treat the follow-up work after the exit record? → A: As M2
  work: work done on 2026-12-19 is inside session 3; a later session is added to the exit record
  as a dated addendum (SC-015).
- Q: After a 403 or 451 on a clip request stops the source, do the pairs not yet fetched get a
  clip record? → A: Yes: each is logged as `failed`, `source_stopped`, with no request; after a
  robots.txt stop or a run that may not fetch, the pairs not reached get no record; a later run
  tries them only after exit 75, as a stored 403 or 451 stop keeps later runs at exit 69 (FR-003).
- Q: Is the 60 s decode limit a change to the audio that FR-004 must name? → A: Yes: a source
  longer than 60 s is cut at 60 s, a safety bound against a crafted MP3 that decodes to a very
  long output (decided 2026-12-18); the measure steps decide on the cut clip (FR-004).
- Q: Which reasons drop a clip, and is a dropped clip normalised again? → A: `below_floor`
  (below the floor after the capped gain, or no measurable loudness), `true_peak_over` and
  `measure_failed`; a stored source with no WAV is normalised again on each run that is not
  stopped, with no new request; the answer adds no SC-010 case (FR-004).
- Q: When does a later import keep a stored pair? → A: Only when the join gives it the same
  audio id and its WAV exists; its text, licence and credit are refreshed from the exports; a
  changed audio id removes the record and fetches the new recording; SC-010 gains case 28
  (FR-005).
- Q: Has the `Crawl-delay` a floor or a cap? → A: The import waits at least 8 s; feeds and
  import obey a `Crawl-delay` over 24 h as 24 h, as `Retry-After`; the feeds have no floor;
  lab-radio §3.2 states both; SC-010 gains cases 29 and 30, 30 of 30 (FR-003, FR-027).

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker) and the **operator**
(builds, deploys and observes the radio, and runs the offline import).

### User Story 1 - Hear 5 pairs after the news (Priority: P1)

After the news, the listener persona hears 5 Japanese/English sentence pairs: for each, the human
Japanese recording, a pause, then the English sentence in the English synthetic voice. The pairs
executor chooses the pairs and voices the English; `RunningOrderExecutor` keeps the news result
and the pairs result in workflow state until both have arrived, then writes one `RunningOrder`;
playout airs the pairs as one unit.

**Why this priority**: it is the main MAF lesson of M2 (workflow state kept across supersteps)
and the audible result of the milestone (lab-radio §8).

**Independent Test**: on the workstation, with a hand-written pair pool and generated clips in
the state root, a replayed or fake writer and a fake A2A speech server; no board, no Tatoeba
data and no audio device. Check the `RunningOrder` file, the two `SegmentResult`s and the as-run
log of a fake player.

**Acceptance Scenarios**:

1. **Given** a pool with at least 5 candidate pairs and a ready speech agent, **When** the
   workflow runs, **Then** the `RunningOrder` holds the ident, the news units, one pairs unit
   with 5 pairs (Japanese clip, then English sentence, for each) and the sign-off, in that order.
2. **Given** the news result has reached `RunningOrderExecutor` and the pairs result has not,
   **When** the superstep ends, **Then** no `RunningOrder` exists yet; **When** the pairs result
   arrives in a later superstep, **Then** exactly one `RunningOrder` is written.
3. **Given** a written `RunningOrder` with a pairs unit, **When** playout airs it, **Then** each
   Japanese clip plays with the Tatoeba gain, each English sentence with the speech gain, the
   configured pair pause lies between the two, and each entry gets one `ended` record.
4. **Given** the pairs executor throws, times out or sees an internal cancellation, **When** it
   ends, **Then** it still emits exactly one pairs `SegmentResult` (omitted or fallback) and the
   programme is written or skipped as FR-018 says, with no workflow error.
5. **Given** a `RunningOrder` file that the M1 build wrote and that is not yet aired, **When** the
   M2 build airs it, **Then** it is read and aired as M1 would, unchanged (FR-022).

---

### User Story 2 - Import the Tatoeba pairs offline (Priority: P2)

The operator runs the import on the workstation. It joins the official Tatoeba exports, keeps
the licensed, English-linked recordings with a Japanese length of 20 characters or less,
downloads each clip once under robots.txt, normalises its loudness and writes the pair pool and
the clips into the workstation state root. A deploy step copies them to the director's state
root.

**Why this priority**: the radio has no pairs without the pool; the import is the only route by
which Tatoeba data reaches the radio, and it must follow the source's terms.

**Independent Test**: on the workstation, with hand-written export files in the Tatoeba format,
a local fake clip server with a fake robots.txt, a fake loudness tool and a fake `TimeProvider`.

**Acceptance Scenarios**:

1. **Given** export files with licensed, unlicensed, unlinked, long and multi-linked sentences,
   **When** the import joins them, **Then** the pool holds exactly the licensed (CC BY or CC
   BY-NC), English-linked sentences of length 20 or less, one pair each, with the lowest English
   sentence id.
2. **Given** robots.txt sets a crawl delay, **When** the import downloads clips, **Then** no two
   requests are closer than that delay, one request is in flight at a time, a disallowed path
   gets no request, and no request goes to a host other than the configured one.
3. **Given** a download answers 403 or 451, **When** the import stops that source and is
   restarted, **Then** the stop is still in force and no clip is requested.
4. **Given** a download answers with `Retry-After`, or with an error and no `Retry-After`,
   **When** the import continues, **Then** the next request waits the `Retry-After` (at most 24 h),
   or a doubled backoff (at most 24 h).
5. **Given** a second import run, **When** clips are already stored, **Then** none of them is
   requested again, and only new pairs are downloaded.
6. **Given** a downloaded clip, **When** the import normalises it, **Then** it trims the edge
   silence, applies one gain toward -16 LUFS capped at a true peak of -1.5 dBTP, stores a WAV,
   and logs the loudness and true peak before and after.
7. **Given** a recording whose licence is no longer CC BY or CC BY-NC in newer exports, **When**
   the import runs, **Then** its pair leaves the pool.

---

### User Story 3 - Rotate the pairs by a seeded mix (Priority: P3)

Each scheduled programme chooses its pairs by level filter and rotation only. The choice set is
the candidates (FR-009) with the fewest airings by scheduled programmes (the cooldown), filled
from the next airing count when fewer than 5 have the fewest. From it, 5 pairs are chosen by a
shuffle seeded by the `programme_id`, regardless of length, and the 5 air shortest Japanese first.
There is no progression over days, and nothing links the pairs to the news. Development runs may re-air pairs and never use them up.

**Why this priority**: rotation keeps the segment fresh day after day; without it the same pairs
air every day.

**Independent Test**: on the workstation, with a hand-written pool, a hand-written as-run log and
a fake `TimeProvider`, run the selection for a series of scheduled and development
`programme_id`s.

**Acceptance Scenarios**:

1. **Given** a pool and an as-run log, **When** the selection runs twice for the same
   `programme_id`, **Then** both runs choose the same 5 pairs and air them in the same order,
   shortest Japanese first.
2. **Given** pairs aired by a scheduled programme, **When** the next scheduled programme
   chooses, **Then** the choice of FR-009 applies and the aired pairs are held back by the
   cooldown until every candidate has aired as often.
3. **Given** pairs aired only by development runs, **When** a scheduled programme chooses,
   **Then** those airings do not count.
4. **Given** a series of development runs, **When** each chooses, **Then** the choice set is the
   candidates with the fewest airings of any run, so consecutive development runs air different
   pairs.
5. **Given** a pool whose pairs all have the same number of airings, **When** programmes with
   different `programme_id`s choose, **Then** the 5 pairs are not the 5 shortest, and pairs of
   every length within the filter are chosen over the series.

---

### User Story 4 - Pairs and news fallbacks (Priority: P4)

The programme still airs what it can: with the speech agent down, the pairs air with the
Japanese recordings only; with no pairs, the news airs alone; with no news, the pairs air
between the ident and the sign-off. When both are omitted, the day is silent and the as-run log
says why.

**Why this priority**: the radio runs unattended; each segment fails on its own (lab-radio §3.3
"Segment fallback").

**Independent Test**: on the workstation with fake speech and writer servers that fail on demand,
a missing or broken pool file, and a fake `TimeProvider`.

**Acceptance Scenarios**:

1. **Given** the speech agent is not ready at preparation, **When** the pairs executor runs,
   **Then** it emits fallback with the chosen pairs as Japanese clips only.
2. **Given** an English `speak` or its download fails after its retry, **When** the pairs
   executor continues, **Then** it emits fallback with the same chosen pairs, Japanese clips
   only.
3. **Given** the pool file is missing or unreadable, or no pair is a candidate, **When** the
   pairs executor runs, **Then** it emits omitted and the news airs without pairs.
4. **Given** news omitted and pairs ready (or in fallback), **When** `RunningOrderExecutor`
   builds, **Then** the programme holds the ident, the pairs unit and the sign-off, and no skip
   reason is recorded.
5. **Given** news omitted and pairs omitted, **When** `RunningOrderExecutor` builds, **Then** no
   `RunningOrder` is written and the programme is recorded as skipped, reason `content_omitted`
   (not `news_omitted`, which M2 no longer writes: FR-018).

---

### User Story 5 - M2 exit checks on the board (Priority: P5)

The operator copies the import output to the director board, airs programmes with pairs on the
room speaker, and records the board checks in the M2 exit record.

**Why this priority**: milestone exit needs the audible result on the board (constitution,
"Milestone exit").

**Independent Test**: on the director board, after the import, the copy and the deploy.

**Acceptance Scenarios**:

1. **Given** the pool and clips in the director's state root, **When** 3 programmes air, **Then**
   each plays the ident, the news, 5 pairs and the sign-off before the hard out.
2. **Given** those 3 programmes, **When** the Japanese clips play, **Then** each is complete and
   clearly audible beside the English voice (listening check, every clip counted).
3. **Given** 3 development runs in a row, **When** each chooses its pairs, **Then** the 15 pairs
   are distinct.

---

### Edge Cases

- A pool record lacks a required field: it is unreadable under M1 FR-041 (tolerant reading) and
  is no candidate.
- A pool record has a Japanese length over 20: it is not a candidate.
- A pair's clip file is missing or is not a WAV file whose RIFF size matches its file length in
  the director's state root: the pair is not a candidate; the count of such pairs is logged.
- Fewer than 5 candidates: the segment is ready with the 1–4 there are; with 0 it is omitted.
- The pairs budget ends before every English sentence is rendered: fallback, the chosen pairs as
  Japanese clips only.
- The pairs budget ends before the pairs are chosen: the segment is omitted, reason
  `budget_exhausted`.
- The pool file is replaced while a preparation reads it: the copy writes a temporary name and
  renames it, so the reader sees the whole old or the whole new pool.
- The pairs unit does not fit before `hard_out_at`: it is skipped whole, reason `hard_out`; the
  sign-off follows a news unit that played (M1 FR-029, whole units and the fit check).
- A clip fails to play: the entry is `failed`, `player_failed`; the rest of the pairs unit is
  `skipped`, `unit_incomplete`; the sign-off plays if a content unit played and it fits.
- A broken first news unit skips the later news units (M1 FR-029) but not the pairs unit.
- News falls back to the last good bulletin: the pairs are chosen and aired as usual.
- The host restarts during preparation: the restart run (M1 FR-035, one restart run) chooses the
  same pairs, because the `programme_id`, the pool and the scheduled airings are unchanged.
- A pair aired as Japanese only (fallback) has a `played` Japanese entry, so it counts as aired.
- robots.txt answers 403 or 451: the source stops. It answers 429 or 5xx: no request for 12 h
  (or until a later `Retry-After`), then the last good read of at most 30 days
  with a review warning, else no request; a timeout, a network error or a robots.txt redirect off the host or over the
  limit: no request (FR-027). An
  import run that may not fetch ends with exit 75, and the pairs not reached are tried by the next run; after a 403 or 451 stop
  it ends with exit 69, and the stored stop keeps later runs from any request (FR-003).
- A later import adds pairs: they have no airings, so they enter the choice set at once (FR-009).
- Fewer than 5 pairs have the fewest airings: all of them are chosen, and the seeded shuffle fills
  the remaining places from the next higher airing count (FR-009).
- The director build is rolled back to M1 after an M2 `RunningOrder` was written: the M1 build
  cannot read the pair entries; the programme ends `running_order_unreadable` (M1 FR-028).
- The M2 build starts with an M1 `RunningOrder` file that is prepared and not yet aired: it is
  read and aired as M1 would (FR-022).
- A record of an older programme carries the reason `news_omitted`: it stays readable; M2 never
  writes it (FR-018).

## Requirements *(mandatory)*

### Functional Requirements

Offline import (workstation):

- **FR-001**: The import MUST be an offline batch tool run on the workstation, never on a board
  and never by a radio host. It MUST read the official Tatoeba weekly exports (Japanese
  sentences, English sentences, Japanese-English links, sentences with audio) and MUST write only
  inside the workstation state root (AGENTS.md 5.8). The daily feed cap does not apply
  (lab-radio §4.2).
- **FR-002**: The join MUST keep a Japanese sentence when it has a recording whose licence is CC
  BY or CC BY-NC (an empty licence is excluded) and whose contributor field is not empty (the
  credit line of FR-006 needs it), at least one direct link to a sentence in the English export,
  and a Japanese length of 20 or less, counted in Unicode code points of the
  NFC-normalised text (the level filter; the G2 method). It MUST make one pair per Japanese
  sentence, with the lowest linked English sentence id.
- **FR-003**: Clip downloads MUST use the official audio route of the downloads page and follow
  the full fetch etiquette of lab-radio §3.2 "Fetch etiquette", as M1 FR-002 to FR-004 apply it
  to feeds, with the clip as the fetched item under its "Enclosures" rule (each URL fetched once,
  so gzip and conditional GET do not apply): the radio's User-Agent; robots.txt read at the start
  of each run and again every 24 h while a run lasts, its `*` group and the radio's own token
  obeyed; at least the robots.txt `Crawl-delay` (capped at 24 h) and at least 8 s between two requests; one request at a time; HTTPS only; redirects within the
  configured limit; an `audio/*` body within the size cap; requests only to the configured host;
  `Retry-After` honoured, capped at 24 h; a doubled backoff (up to 24 h) when there is no
  `Retry-After`; and a stop of the source on 403 or 451. The stop reason, the next request time
  and the backoff end MUST persist in the import's fetch state, so a restart keeps the stop and
  every other rule (as M1 FR-003). A robots.txt that cannot be read follows FR-027; when FR-027
  allows no fetch because robots.txt cannot be read, the import ends the run with exit 75 and
  requests nothing more; a stop on 403 or 451 ends it with exit 69. After a 403 or 451 on a clip
  request, each pair not yet fetched is logged as `failed`, `source_stopped`, with no request.
  After a robots.txt stop or a run that may not fetch, the pairs that the run does not reach get
  no clip record. In each case the run's end record carries the stop reason. After a run that
  may not fetch (exit 75), a later run tries the pairs that are not stored; after a stop on 403
  or 451, on a clip or on robots.txt, the stored stop keeps every later run from any request
  (exit 69).
  A clip already stored MUST NOT be requested again. A failed
  download leaves its pair out of the pool and is logged; a later run tries it again.
- **FR-004**: The import MUST normalise each downloaded clip, with FFmpeg as a separate process: downmix
  a clip with more than one channel to mono, trim the edge silence, measure the integrated loudness and the true peak (EBU R128), apply one gain
  toward -16 LUFS, capped so the true peak stays at or below -1.5 dBTP, write a mono WAV, measure
  again and log both measures and the source channel count for the clip (lab-radio §3.3
  "Levels"). A clip MUST be left out of the pool and logged as `dropped` when it is still below
  the loudness floor after the capped gain or has no measurable loudness (`below_floor`), when
  its true peak after the gain is above -1.5 dBTP (`true_peak_over`), or when FFmpeg fails or
  its output cannot be read (`measure_failed`). A stored source with no WAV is normalised again
  on each run that is not stopped, with no new request. No other change
  is made to the audio than the downmix, the trim, the gain and a decode limit of 60 s: a source
  longer than 60 s is cut there, so that a crafted MP3 cannot decode to a very long output; the
  measures and the drop rules apply to the cut clip.
- **FR-005**: The import MUST write the pool of `PairRecord`s and the normalised clips, each clip
  named by the SHA-256 of its WAV. A later run MUST keep the stored pairs and clips, add new
  pairs, and remove a pair whose sentence, English link or licence no longer passes FR-002. A
  stored pair is kept only when the join gives it the same audio id and its WAV exists; its text,
  licence and credit fields are then refreshed from the exports. A pair whose audio id changed
  is removed and its new recording is fetched, so a credit never names the contributor of a new
  recording for an old WAV.
- **FR-006**: Each `PairRecord` MUST carry a credit line built from the export data: "Tatoeba",
  the public sentence URL, the contributor, the audio licence, the sentence-text licence and the
  note that the audio was loudness-normalised (lab-radio §11.3). Credit data stays in the state
  roots; tracked files, fixtures and logs that leave the lab carry no contributor name (AGENTS.md
  6.1, 6.4).
- **FR-007**: The pool and its clips MUST reach the director's state root only by a documented
  copy step from the workstation that replaces the pool file whole (temporary name, then
  rename). The director MUST NOT fetch from Tatoeba and MUST NOT write the pool. No sentence
  text, audio, export file or join output is ever tracked (AGENTS.md L.5, L.6).

Pairs executor:

- **FR-008**: The pairs executor MUST be a stateless executor that runs once per workflow run on
  the news `SegmentResult` of any status; the news result orders the step and does not choose
  the pairs (lab-radio §5.2 "Pairs"). It MUST emit exactly one pairs `SegmentResult`, MUST catch
  every exception, including an `OperationCanceledException` that does not come from the run's
  token, and MUST stop on its own configured budget (as M1 FR-022 for news).
- **FR-009**: A pair MUST be a candidate when its record is readable, its Japanese length is 20 or
  less, and its clip exists in the director's state root as a WAV file whose RIFF size matches its
  file length. The pairs executor MUST choose 5 of them as a seeded mix, by airings by scheduled
  programmes (the cooldown: a pair airs again only when every candidate has aired as often). The
  choice set is the candidates with the fewest airings, filled from the next airing count when
  needed. When 5 or more candidates have the
  fewest airings, 5 of them are chosen by a shuffle seeded by the `programme_id`, regardless of
  length. When fewer than 5 have the fewest airings, all of them are chosen, and the same seeded
  shuffle fills the remaining places from the next higher airing count, and so on, until there
  are 5 or every candidate is chosen. The chosen pairs then air shortest Japanese first (equal lengths by `pair_id`). There is no progression over days. A pair counts as aired
  when its Japanese entry has an `ended` record with outcome `played` under a scheduled
  `programme_id` (lab-radio §3.5 "As-run log"). No step matches pairs to the news (lab-radio §3.2
  "Pair selection").
- **FR-010**: In a development run (M1 FR-037, development trigger) the same choice MUST count
  the `played` records of every run, scheduled and development, so the choice set is the
  candidates with the fewest airings of any run, and back-to-back development runs air different
  pairs. The records of a development run MUST NOT change the choice of a scheduled programme.
- **FR-011**: The shuffle seed MUST be derived from the `programme_id` alone, the same in every
  process and on every machine, so the same `programme_id`, pool and as-run log always give the
  same 5 pairs in the same order (a restart run included).
- **FR-012**: For each chosen pair the pairs executor MUST voice the English sentence, verbatim,
  with `speak` and download it under the rules of M1 FR-018 (one call at a time, one retry,
  download checks, the segment limit). The Japanese text MUST NOT be sent to the speech agent:
  only the human recording carries the Japanese (lab-radio §11.2).
- **FR-013**: When the speech agent is not ready at preparation (M1 FR-047, speech readiness), when an English
  `speak` or its download fails after its retry, or when the pairs budget ends before every
  English sentence is rendered, the pairs executor MUST emit fallback: the same chosen pairs,
  Japanese clips only. One failed English sentence makes the whole segment Japanese-only; a pair
  aired this way counts as aired (FR-009). An exception after the choice, or an
  `OperationCanceledException` that does not come from the run's token, also gives fallback with
  the chosen pairs (reason `executor_failed`).
- **FR-014**: The pairs `SegmentResult` MUST be ready (1–5 pairs, each a Japanese clip and its
  English), fallback (FR-013) or omitted (the pool is missing or unreadable, no pair is a
  candidate, the pairs budget ends before the choice (reason `budget_exhausted`), or an exception
  before the choice (reason `executor_failed`)), each with a reason when not ready.
- **FR-015**: Each pair MUST give a Japanese clip entry (display text the Japanese, the Tatoeba
  gain) and, unless in fallback, an English entry (display text the English, the speech gain);
  both carry the pair's credit line and its pair id as `ref_ids`. The Japanese entry's
  `gap_after` MUST be the configured pair pause when its English follows, else the entry gap of
  M1 FR-021; the English entry's `gap_after` is the entry gap.

Running order:

- **FR-016**: `RunningOrderExecutor` MUST keep each arriving `SegmentResult` in a slot of its
  workflow state, scoped to the run and kept across supersteps (lab-radio §3.5 "Workflow
  shape"). Its expected slots are news and pairs. It MUST build and write the `RunningOrder`
  exactly once, when every expected slot is filled; until then it writes nothing. A run that ends
  with a slot still empty writes no `RunningOrder` and is recorded as `workflow_failed` (M1
  FR-048, closed reasons).
- **FR-017**: The unit order MUST be: ident; the news units of M1 FR-025; one pairs unit with
  every pair entry in order (no spoken link until M3); sign-off. The pairs unit is a content unit.
- **FR-018**: The programme MUST air when news or pairs is not omitted (lab-radio §3.3 "Segment
  fallback"): when the news segment is omitted and the pairs are ready or in fallback, the
  programme airs the ident, the pairs unit and the sign-off. The new programme-level reason
  `content_omitted` replaces `news_omitted` and is used only when news and pairs are both
  omitted; then `RunningOrderExecutor` MUST write no `RunningOrder` and the host MUST record the
  programme as skipped, reason `content_omitted`. This changes M1 FR-026 (no news, no programme)
  and M1 FR-048 (the closed reason list: `news_omitted` is replaced by `content_omitted`):
  `news_omitted` is no longer written and stays readable in older records. When every content
  segment is omitted and the ident is missing, the reason is `content_omitted`; otherwise a
  missing ident gives `ident_unavailable` (M1 FR-025, ident and sign-off).
- **FR-019**: Each entry's `gain_db` MUST be the configured gain of its source kind: the speech
  gain for the ident, news, English and sign-off entries, the Tatoeba gain for Japanese clips. The
  Tatoeba gain is a required setting; a positive value stops start-up (M1 FR-030, gain).

Playout and as-run log:

- **FR-020**: Playout MUST apply M1 FR-028 to FR-032 (running-order reading, whole units, gaps
  and lead-in, idempotency, the single as-run writer) to the pairs unit unchanged, and MUST play a
  clip from the director's state root by its `audio_key`, like speech audio. Broken or skipped
  news units MUST NOT skip the pairs unit. The sign-off MUST play only after a content unit (news
  or pairs) played. Before the ident, when no content unit (news or pairs) can fit, the programme
  is skipped with one programme-level record, reason `hard_out`.
- **FR-021**: The as-run reader MUST give, per pair id, the number of `played` Japanese entries,
  once over scheduled programmes only and once over every run, for FR-009 and FR-010.
- **FR-022**: The M2 build MUST read a `RunningOrder` that the M1 build wrote, such as a
  programme prepared before a deploy and not yet aired, and air it as M1 would. M2 only adds
  entry kinds and optional fields; it MUST NOT remove, rename or change the meaning of an M1
  field.

Configuration, records and tests:

- **FR-023**: The new required settings of the director are the pairs budget, the pair pause and
  the Tatoeba gain (M1 FR-039, required settings). The import's required settings are the clip
  host, the redirect limit, the size cap, the loudness floor, the request timeout, the FFmpeg path
  and the import's state root; a missing or invalid value MUST
  stop the import before its first request and name the setting. The start-up budget-sum check of M1 FR-036 MUST become: the
  preparation lead exceeds the news budget plus the pairs budget plus the
  `RunningOrderExecutor` budget. The values that lab-radio fixes are policy constants in code: 5
  pairs, the level filter of 20, -16 LUFS and -1.5 dBTP.
- **FR-024**: `PairRecord` MUST be added to the shared contracts project: `pair_id` (the Japanese
  sentence id), `ja`, `en`, the English sentence id, the audio id, `audio_key`, `seconds`,
  `ja_length`, `source_url`, `credit`, `text_licence`, `audio_licence`, and the loudness and true
  peak after normalisation (lab-radio §5.4, completed). `SegmentResult` MUST gain the kind
  `pairs` and its reasons; the `RunningOrder` entry kinds MUST gain the Japanese clip and the
  English pair entry; the programme-level reasons MUST gain `content_omitted` (M1 FR-042, shared
  contracts; M1 FR-048, closed reasons).
- **FR-025**: The pairs executor and its `speak` calls MUST appear in the run's trace, and its
  logs MUST carry the `programme_id` (M1 FR-040, telemetry).
- **FR-026**: `dotnet test` MUST cover every rule above with hand-written pool and export
  fixtures, generated test clips, a fake clip server, a fake loudness tool and a fake
  `TimeProvider`; it MUST need no board, audio device, model server, FFmpeg or network. No
  Tatoeba sentence, recording or contributor name enters a fixture (constitution III; AGENTS.md
  L.6, 6.4).
- **FR-027**: Every robots.txt read of the radio (the M1 feeds and the clip import) MUST follow the
  Google crawler robots.txt specification as fetched on 2026-12-19 (research §8.6), and keep the
  radio's stricter rules where they go further: the robots.txt `Crawl-delay` between any two
  requests to the host (a `Crawl-delay` over 24 h is obeyed as 24 h, as `Retry-After` is; the
  import waits at least 8 s, the feeds have no floor), redirects followed only on the configured host and within the configured
  limit, the size cap. Any 2xx reply is a read: its body gives the rules, and an empty body means
  no crawl restrictions. A 4xx reply other than 403, 429 or 451 means no robots.txt: no crawl
  restrictions. A 403 or 451 reply stops the source, as on any request (FR-003; M1 FR-002). A 429
  or 5xx reply is a server error: for 12 h after the first failed read no request but robots.txt is
  sent (it is read again at each next attempt; a `Retry-After`, capped at 24 h, that ends later
  than the 12 h delays every request, the next read included, to its end); after the 12 h, or that
  later end, the rules of the last good read (a 2xx, or a 4xx that means no robots.txt) are used if
  that read is at most 30 days old, and each fetch under them logs a warning that names the time of
  the read and asks for a review of the source (its robots.txt, its licence, its terms); with no
  such read, no request but robots.txt. A timeout or network error, a robots.txt redirect over the
  limit or to another host, a body over the size cap, or any status not named here, gives no
  request but robots.txt, and no stored rules are used. A good read ends the failure period. The
  last good read, its time and the time of the first failed read MUST persist in the fetch state of
  the host, so a restart keeps them.

### Key Entities

- **PairRecord**: one Japanese/English pair of the pool: fields of FR-024. Pool order is
  irrelevant; the pairs executor chooses from it (FR-009).
- **Pair pool**: the import's output in a state root: the `PairRecord`s plus one normalised WAV
  per pair, named by its SHA-256.
- **Import log**: per clip, the request time, the result, the source channel count, and the
  loudness and true peak before and after; per run, the counts of FR-002 and the pairs added and removed. Stays in the
  workstation state root.
- **Slots** (workflow state of `RunningOrderExecutor`): one optional `SegmentResult` per expected
  segment (news, pairs), scoped to one run.
- **SegmentResult** (M1): kind news or pairs; status ready, fallback or omitted; reason; entries.
- **RunningOrder** (M1): gains the pairs unit, its Japanese clip and English entries, each with
  its `gain_db`, `gap_after`, display text, credit and pair id.
- **AsRunEntry** (M1): unchanged fields; pair entries carry the pair id in `ref_ids`; reason
  `content_omitted` added.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass: 3 of 3 programmes on the director board play the ident, the news, a pairs
  unit of 5 pairs (Japanese clip, then English) and the sign-off, and every entry ends before
  `hard_out_at` (M2 exit).
- **SC-002**: pass: over the 15 pairs of SC-001, 15 of 15 Japanese clips end `played`, and the
  listening check marks at least 14 of 15 complete and clearly audible beside the English voice,
  0 of 15 barely audible. Per clip: complete = the clip plays from start to end with no word cut
  off; clearly audible = at the listening position every word is heard with no change of the
  volume set for the English voice; barely audible = a word is heard only after a volume change.
  The score per clip is recorded in the M2 exit record.
- **SC-003**: pass: 3 development runs in a row on the director board air 15 distinct pairs.
- **SC-004**: pass: the selection cases pass, each with its own test, on a hand-written pool and
  as-run log: (1) the choice set holds only the candidates with the fewest scheduled airings
  (FR-009); (2) with fewer than 5 pairs at the fewest count, all of them are chosen and the
  rest come from the next count (FR-009); (3) the 5 chosen pairs air shortest Japanese first, equal lengths by `pair_id`
  (FR-009); (4) 2 runs of one `programme_id` choose the same pairs in the same order (FR-011);
  (5) a restart run of that `programme_id` does the same (FR-011); (6) over a series of
  `programme_id`s on a pool of equal airing counts, pairs of every length of the filter are
  chosen and the choice is not the 5 shortest (FR-009); (7) scheduled airings hold a pair back
  (FR-009); (8) development airings do not count for a scheduled programme (FR-010); (9) a
  development run counts the airings of every run (FR-010); (10) a pair over length 20 is no
  candidate (FR-009); (11) a pair without its clip is no candidate (FR-009); (12) an unreadable
  record is no candidate (FR-009); (13) 1–4 candidates give 1–4 pairs (FR-014); (14) 0 candidates
  give omitted (FR-014); (15) the choice is the same for any news result (FR-009): 15 of 15.
- **SC-005**: pass: with a hand-written pool, a series of 300 simulated scheduled programmes on a
  fake `TimeProvider` keeps the airing counts of the candidates within 1 of each other after
  every programme (no pair airs a second time before every candidate has aired once, FR-009):
  300 of 300 programmes.
- **SC-006**: pass: in 3 of 3 runs `RunningOrderExecutor` writes exactly one `RunningOrder`, only
  after both slots are filled; with the pairs result withheld, 0 `RunningOrder`s are written and
  the programme gets `workflow_failed`, 1 of 1 (FR-016).
- **SC-007**: pass: an exception, a timeout and an internal `OperationCanceledException` injected
  into the pairs executor each end with exactly one pairs `SegmentResult` and a `RunningOrder` or
  a skip record, with 0 workflow error events, in 3 of 3 runs per case: 9 of 9 (FR-008).
- **SC-008**: pass: every fallback case passes, each with its own test: (1) speech not ready,
  (2) an English `speak` failure, (3) a download failure after its retry and (4) an exhausted
  pairs budget each give the same chosen pairs as Japanese clips only (FR-013); (5) a missing pool
  and (6) an unreadable pool each give omitted pairs and a programme with news (FR-014); (7)
  omitted news with ready pairs gives ident, pairs and sign-off, with no skip reason (FR-018);
  (8) both omitted give no `RunningOrder` and the reason `content_omitted`, never `news_omitted`
  (FR-018); (9) both omitted with a missing ident give `content_omitted` (FR-018); (10) a pairs budget that
  ends before the choice gives omitted pairs, reason `budget_exhausted`, and a programme with news
  (FR-014): 10 of 10.
- **SC-009**: pass: the playout cases pass on a fake `TimeProvider`, each with its own test: a
  pairs unit that does not fit is skipped whole with `hard_out`; a failed clip gives
  `unit_incomplete` for the rest of the pairs unit; a broken first news unit leaves the pairs unit
  to play; the sign-off plays after a pairs unit alone; the Japanese clip gets the Tatoeba gain
  and the pair pause, the English the speech gain (FR-015, FR-019, FR-020): 5 of 5, with 0
  entries ending after `hard_out_at`.
- **SC-010**: pass: the import cases pass, each with its own test, one per fetch rule of FR-003:
  (1) the join keeps exactly the pairs of FR-002 on a hand-written export set (licence, link,
  length 20 and 21, lowest English id); (2) each request carries the radio's User-Agent; (3)
  robots.txt is read at the start of every run; (4) a run that lasts past 24 h reads robots.txt
  again before its next request; (5) a path that the `*` group disallows gets 0
  requests; (6) a path that the radio's own token group disallows gets 0 requests; (7) 0
  requests closer than the crawl delay on a fake clock; (8) 1 request in flight at a time; (9) a
  redirect to a non-HTTPS URL gets 0 requests; (10) a redirect chain over the limit is rejected; (11) a
  body over the size cap is rejected; (12) a body whose content type is not `audio/*` is rejected;
  (13) a URL on a host other than the configured one gets 0 requests; (14) `Retry-After` delays
  the next request by its value; (15) a `Retry-After` above 24 h delays it by 24 h; (16) an error
  with no `Retry-After` doubles the backoff, up to 24 h; (17) a 403 stops the source; (18) a 451
  stops the source; (19) after a restart the stop of (17), the next request time and the backoff
  end are still in force, from the persisted fetch state; (20) a second run requests 0 stored
  clips; (21) a failed clip is left out and requested by the next run; (22) a pair whose licence
  changes leaves the pool; (23) a clip below the loudness floor is left out (FR-004); (24) a
  stereo source clip is stored as a mono WAV and its channel count is logged (FR-004); (25) each
  clip's name equals the SHA-256 of its WAV (FR-005); (26) every record carries the credit fields
  of FR-006; (27) the import writes 0 files outside its state root; (28) a pair whose audio id
  changes loses its old record and its new recording is fetched (FR-005); (29) a `Crawl-delay`
  under 8 s spaces the clip requests by 8 s; (30) a `Crawl-delay` over 24 h spaces them by 24 h:
  30 of 30.
- **SC-011**: pass: the first real import on the workstation stores at least 200 pairs (the G2
  threshold); its log shows 0 clip requests closer than the robots.txt `Crawl-delay`; every
  stored clip has a before and an after measure in the import log, a true peak at or below -1.5 dBTP after normalisation, and every clip whose gain
  was not capped measures -16 LUFS within the tolerance set in the plan; a second run requests 0
  stored clips.
- **SC-012**: pass: in the test runs, 0 `speak` calls carry Japanese text (FR-012), and `git
  ls-files` lists 0 files from the import output, the exports or the clips (FR-007).
- **SC-013**: pass: the configuration and record cases pass, each with its own test: (1) a
  missing pairs budget, (2) a missing pair pause, (3) a missing Tatoeba gain, (4) a positive
  Tatoeba gain and (5) a broken budget-sum check each stop start-up and name the setting
  (FR-023); (6) `PairRecord`, (7) the pairs `SegmentResult` and (8) a `RunningOrder` with pair
  entries round-trip through JSON (FR-024); (9) a `RunningOrder` file written by the M1 build is
  read and aired as M1 would (FR-022); (10) the run's trace holds the pairs executor and its
  `speak` calls; (11) the run's logs carry the `programme_id` (FR-025); (12) a missing import
  setting stops the import before its first request and names it (FR-023): 12 of 12.
- **SC-014**: pass: the Release build has 0 warnings, and the test run passes on a machine with no
  board, audio device, model server, FFmpeg or network.
- **SC-015**: pass: the M2 exit record holds the board checks of SC-001 to SC-003, the import
  counts of SC-011, the copy of the pool to the director board by the documented step of FR-007,
  and the session count against the plan of 2 (range 2–3), with the follow-up after the record
  counted as M2 work (a session after 2026-12-19 is a dated addendum to the record), 1 of 1.
- **SC-016**: pass: the robots.txt cases of FR-027 pass on a fake clock, each with its own test,
  once for the feeds and once for the import: (1) a 404 gives no restrictions; (2) a 429 within
  12 h of the first failed read gives 0 requests but robots.txt; (3) a 5xx within the 12 h gives
  the same; (4) a 5xx after the 12 h with a good read 30 days old or less fetches under the stored
  rules and logs the review warning; (5) a 5xx with a good read older than 30 days, or none, gives
  0 requests but robots.txt; (6) a timeout and a network error each give 0 requests but robots.txt, with a stored
  good read; (7) after a restart the first-failure time and the good read are still in force; (8) the import ends with exit 75 when robots.txt cannot be read and no fetch is
  allowed, and with exit 69 after a 403 or 451 stop; (9) a 403 on robots.txt stops the source;
  (10) a 451 on robots.txt stops the source; (11) a 429 whose `Retry-After` ends after the 12 h
  sends no request before its end; (12) for the feeds, 0 requests to a host closer than its
  `Crawl-delay` (the import has this as SC-010 case 7); (13) a robots.txt redirect to another host and one over the limit each give 0 requests but robots.txt, with a stored good read; (14) a 204 with an empty body
  gives no restrictions; (15) a robots.txt body over the size cap gives 0 requests but robots.txt, with a stored good
  read; (16) a robots.txt reply with a status not named in FR-027 (a 1xx) gives 0 requests but
  robots.txt, with a stored good read: 15 of 15 for the feeds, 15 of 15 for the import.

## Assumptions

- The import reads the four export files that the operator downloads from the official downloads
  page into the workstation state root; official downloads only, at most once a week (research
  §8.6, inferred, not measured).
- The audio route and the robots.txt of G2 (2026-12-13: no Disallow on audio paths,
  `Crawl-delay: 8`) still hold; the import reads robots.txt on every run, and SC-011 checks it.
  G2 did not record the content type of the audio route or the host of its redirect: that the
  body is `audio/*` and the redirect stays on the configured host (FR-003) is not verified;
  SC-011 (the first real import) checks it.
- RFC 9309 §2.4 lets a crawler use a cached robots.txt past 24 h while the file is unreachable;
  FR-027 uses this within Google's 30-day window. Within the first 12 h, and with no good read,
  it follows §2.3.1.4 (complete disallow). The Google specification is a third-party page that
  can change; research §8.6 records the reading of 2026-12-19, and a later change is a new
  decision.
- `StatefulExecutor<Slots>` keeps its state across the supersteps of one run and starts empty in
  a new run (FR-016); research §9.10 records only that the type ships in MAF 1.29.0. The plan
  checks it against the pinned package source (AGENTS.md A.3), and SC-006 tests it.
- The sentence-text licence is CC BY 2.0 FR unless the official exports mark the sentence CC0
  1.0; the plan checks how the exports mark CC0 sentences.
- FFmpeg measures the integrated loudness and the true peak of the shortest pool clips (G2
  sample: 1.38 s) as well as of longer ones; the measured gain, not FFmpeg's `loudnorm` filter,
  sets the level, because `loudnorm` behaves differently on clips under 3 s (lab-radio §3.3
  "Levels"). SC-011 checks that every stored clip has a before and an after measure.
- The normalised WAV clips play with `pw-play` on the director board at their own sample rate;
  G2 played the MP3 sources at 32 and 44.1 kHz. SC-001 verifies the WAVs.
- The pool and its clips fit on the director board's data drive (an estimate from the G2 clip
  lengths, not measured); the first copy checks it.
- The room speaker is private listening; the credit lines live in the pool and the running order
  and are shown on the LAN page from M4 (lab-radio §4.3).
- 5 pairs is a policy constant; lab-radio's "may drop to 3 after the listening check" needs a
  decision and a change of the constant.
- A pairs unit plays whole or not at all; it is not shortened to fit before the hard out.
- The numbers for the pairs budget, the pair pause, the Tatoeba gain, the loudness floor, the
  loudness tolerance of SC-011, the import's redirect limit and its clip size cap are set in the
  plan.
- The Japanese length stands in for level (G2 method); a word-list level is after v1 (lab-radio
  §12 "Level word list").
