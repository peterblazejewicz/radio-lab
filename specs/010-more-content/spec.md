# Feature Specification: M9 More Content

**Feature Branch**: `feature/m9` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-27

**Status**: Draft

**Milestone**: M9 (more content): evaluation, in User Story 4; Stories 1 to 3 are a listener feature. Structured output,
planned for the same story, has no place in it: the measured prompts give plain text

**Gates touched**: Show check, M9 entry (passed 2026-12-28) and before each later show; Japanese headlines, M9 part 4 entry
(missed; error rate accepted, decided 2026-12-28, [gate record](../../docs/experiments/2026-12-28-m9-japanese-headlines.md));
Content, M9 exit (missed in part, accepted 2026-12-29, SC-011); all lab-radio §9.2. The cases of K2, K4, K5 and K6 keep passing.

**Input**: User description: "M9 (more content), feature 010: the daily programme plays episodes from many podcast
shows, new and archived, and as an optional last part restates Japanese headlines in English. Source:
docs/ideas/lab-radio.md 3.0.0, sections 3.2, 3.7, 8 (M9 row and parts), 9.2 (M9 gates) and 12 (M9 specification
topics). One user story per M9 part, in that order. M10 is out of scope: one programme a day stays."

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio") 3.5.0, §3.2
("Podcasts", "Fetch etiquette"), §3.5 ("As-run log"), §3.7, §8 (M9 row and parts), §9.2, §11 and §12. Research:
[docs/research/lab-radio-research.md](../../docs/research/lab-radio-research.md) §3.3, §4.4, §8.3, §8.6 and §9.11. M9
builds on the specifications of M0 ([001](../001-skeleton-speech-agent/spec.md)) to M8
([009](../009-touch-display/spec.md)); an earlier requirement applies unchanged unless this specification says otherwise.

Not in M9: blocks, a timetable, overlapping preparation, filler and news through the day (M10); a second programme a
day; the podcast on the LAN page; a change to the audio of an episode; transcripts, or a model that reads the audio;
choice of a show by the listener; shows on Podbean, RedCircle and anchor.fm; audio over HTTP; article pages; Japanese
written by a model; a MAF version change; suspected defects other than the two that FR-030 and FR-015 name.

## Clarifications

### Session 2026-12-27

- Q: Does the radio download more episodes than the one that plays, so that a stock builds up in M9? → A: yes; after
  the programme of the day, up to a configured number a day and a configured total of hours; lab-radio §3.2 "Fetch
  etiquette" is amended to allow it.
- Q: Does NHK take turns with the other shows? → A: no; it is the reserve: it plays when no other show has an episode
  that has not aired and can play, and before any replay. The same holds for every dated show.
- Q: Which names may the name table hold? → A: places and organisations only, no persons; an item that names a person is
  dropped, except as the entry on surnames below says (the second half is replaced on 2026-12-28).
- Q: What comes first when The Mainichi has no usable English item: its Japanese headlines alone, or nippon.com? → A:
  nippon.com, then the last good bulletin, as before; items from Japanese never form a bulletin alone.
- Q: How far back does the same-story rule look? → A: the present bulletin and the English items that aired in the
  last 48 hours.
- Q: Does a place name that is also a common surname get a row in the name table? → A: yes; without these rows too few
  items would be left to air. An item about a person with that name can then pass (this replaces an earlier answer of
  the same day).
- Q: A hold of a feed host from an earlier day blocks the fetch of the day: is the day lost? → A: no; the feed is fetched
  once after the hold, when that is before the preparation start.
- Q: When does the work on the Japanese headlines stop before the counted run? → A: when fewer than 16 of at least 20
  development headlines pass; then a decision comes before the freeze.
- Q: What happens with an episode that fails to play? → A: the failed play uses the turn of its show; after failed plays in
  two scheduled programmes the episode is not chosen again.
- Q: What keeps a new show off the air until one of its episodes has played on the board? → A: code, from the as-run log;
  a development run counts.
- Q: What does the gate do with a number word that it cannot read, for example "half" or "dozens"? → A: it drops the item
  (from 2026-12-28: it fails that translation, FR-038).

### Session 2026-12-28

- Q: The Japanese headlines missed their gate: does M9 keep the story? → A: yes, in the form that was measured: two
  translation models, code checks on both texts, and a name airs when the table has it or both models write it the same way,
  so a person's name can air too. The gate stays missed; the error rate is accepted: 10 of 36 aired texts wrong (28 %).
- Q: What follows from the error rate? → A: research on a better local translation model stays open, outside the exit of M9
  (lab-radio §12). The 60 headlines with their marks are the benchmark, and 28 % is the number to beat. Frontier models are
  compared on the same headlines as a measurement only; the product calls no cloud model.
- Q: Where does each translation model run? → A: CAT-Translate 3.3B on the NPU of the director board, Gemma 4 E4B on the GPU board as before.
  The writer host runs on both boards, each instance with its own model; the director asks both.
- Q: May the name table hold a form that usually, but not always, means one thing? → A: yes; the row gives the usual
  meaning in news, and a known exception gets a longer row. A rare meaning without such a row can air wrongly (accepted).
- Q: What are two local models and code checks measured against a reader? → A: a limited replacement. The best frontier
  model had 1 to 2 of the same 60 headlines wrong; a person who reads the whole Japanese article also has its context, and the
  radio reads titles only.
- Q: Do the terms of the Japanese feed allow the use? → A: yes, for private use (digital terms read by hand, research §8.1). The radio stays
  private listening only.
- Q: What proves that the daily programme works with the new shows, in place of three untouched days in a row? → A: the automated tests
  on a fake clock prove the turns (SC-002); on the board 3 programmes, each with another show, play their episode to its end. Development
  runs count, on any day and with any build, and the boards may be updated in between. No other exit check waits for days either:
  the state that it needs is prepared (SC-011, SC-015).

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker, the LAN page and the touch display) and the
**operator** (checks and configures shows, deploys, starts development runs, reads `status` over MCP).

Terms: a **show** is one podcast entry of the feed list. A **dated** show loses its value in days (the NHK bulletin); a
**lasting** show does not. **Aired** has the meaning of M5: played in a scheduled programme. A **replay** is an episode
that has aired before. In every scenario and criterion a lasting show has already played once in a development run, unless the
text says otherwise (FR-002).

### User Story 1 - A different show from day to day (Priority: P1)

The operator configures several shows that passed their show check. Each day the programme plays one new episode, and the
shows take turns. The spoken link, the page, the display and the credit name the show that plays, at a level that suits
it.

**Why this priority**: it ends the days without an episode and the days with always the same show; the later stories
extend its choice rule.

**Independent Test**: with hand-written feeds of three shows, fake hosts and a fake clock, run seven programme days and
read the shows, links, credits and gains from the running orders.

**Acceptance Scenarios**:

1. **Given** three shows that each have a new episode every day, **When** six programmes are prepared, **Then** each
   show plays twice and no show plays on two days in a row.
2. **Given** the show whose turn it is has no episode that can play, **When** the programme is prepared, **Then** the
   next show in turn plays.
3. **Given** the download of an episode fails, **When** time and the download limit allow it, **Then** another episode
   is tried and the programme has a podcast.
4. **Given** two shows whose feeds use the same episode id, **When** one of the two episodes airs, **Then** the other
   one still counts as not aired.
5. **Given** a lasting show with no episode from the last week, **When** its turn comes, **Then** its newest episode
   that has not aired plays, whatever its age.
6. **Given** no lasting show has an episode that can play, **When** the programme is prepared, **Then** the newest NHK
   bulletin plays; on every other day it does not.
7. **Given** the as-run log and the stores of the M8 build, **When** the new build starts, **Then** they are read, and
   an NHK episode that has aired is not chosen as new.

---

### User Story 2 - Archived episodes (Priority: P2)

Episodes stay on the lab's machines after they aired, up to a storage limit. The radio builds a stock of episodes that
have not aired, and it can play a stored episode again with no request.

**Why this priority**: with a stock, a failed download costs no podcast, and M10 needs it.

**Independent Test**: with a small storage limit, a fake host and a fake clock, let the radio air and store episodes past
the limit; read which files were removed, which episodes played, and the request log.

**Acceptance Scenarios**:

1. **Given** a stock below its configured hours, **When** the programme of the day has ended, **Then** episodes of
   lasting shows are downloaded, at most the configured number a day.
2. **Given** no show has an episode that can play and has not aired, **When** the programme is prepared, **Then** the
   stored episode that aired longest ago plays again, with 0 requests, and page and display mark it as a repeat.
3. **Given** the archive has no room for another episode, **When** a download is due, **Then** the episode that aired
   longest ago is removed first, and none that the running order of an unfinished programme names or that the present
   preparation falls back to.
4. **Given** every stored episode is still to air and there is no room, **When** a download is due, **Then** no
   request is sent and a stored episode plays.
5. **Given** a dated show, **When** its episode has aired or is over its age limit, **Then** it never plays again and
   its file is removed.

---

### User Story 3 - Shows that share hosts or change them (Priority: P3)

The operator adds shows whose feeds are on one host, whose audio comes from a host that changes with each episode, or
whose audio host answers 403 for its robots.txt. Every host still gets the full fetch etiquette.

**Why this priority**: without it only one show per feed host works, and most of the scarce learner Japanese stays out.

**Independent Test**: with fake hosts and a fake clock, run two feeds on one host, an audio host family and the
robots.txt answers; read the request log and the fetch state.

**Acceptance Scenarios**:

1. **Given** two shows on one feed host, **When** a programme day passes, **Then** each feed is fetched once on its own
   schedule, one request at a time, and both count toward the one cap of the host.
2. **Given** one of the two feeds is gone (404), **When** the other one is due, **Then** the other one is fetched.
3. **Given** the host answers 403 for one of the feeds, **When** the other one is due, **Then** no request is sent to
   the host.
4. **Given** a show with a configured host family, **When** an episode comes from a new host of that family, **Then**
   it is downloaded under that host's own robots.txt, cap and stop; a host outside the family gets no request.
5. **Given** a host that serves only audio and answers 403 for robots.txt, **When** an episode is due, **Then** it is
   requested; with 451, or on a feed host, the host is stopped.

---

### User Story 4 - Japanese headlines in English (Priority: P4, optional)

The bulletin gains items that so far exist only in Japanese: two models translate a Japanese headline, code checks both
texts for names, numbers and institutions, and one text airs or none. The gate was missed; error rate accepted, decided
2026-12-28 ([gate record](../../docs/experiments/2026-12-28-m9-japanese-headlines.md)): about 3 of 10 aired texts say
something wrong. The story needs User Story 3, because both feeds of The Mainichi are on one host.

**Why this priority**: it is the only story with a MAF concept (evaluation), but also the only one with a known error rate, and
the first contingency cut (lab-radio §8, "Budget of the expansion").

**Independent Test**: run the evaluation set of hand-written headlines through recorded answers and the code checks; then
prepare a bulletin from hand-written English and Japanese feeds with a fake writer.

**Acceptance Scenarios**:

1. **Given** fewer English items than the bulletin takes, **When** it is built, **Then** headlines from Japanese follow
   the English items, after a phrase that says where they come from and that a model translated them.
2. **Given** two translations that write a name differently and a name table without it, **When** code checks them,
   **Then** neither text with its name airs; a name that both write the same way passes.
3. **Given** a headline with 1億2000万円, **When** a translation says "120 million yen", **Then** the number passes; "12
   million yen" fails that text.
4. **Given** a headline that shares a mapped name or a number with an English item of the bulletin or of the last 48
   hours, **When** the items are selected, **Then** it is left out as possibly the same story.
5. **Given** a first translation that fails a check, **When** the second one passes, **Then** the second one airs; when
   both fail, the item is dropped.

### Edge Cases

- All shows are without a playable episode: the podcast is omitted, `no_episode`; news and pairs air.
- The newest episode is too long for the rest of the on-air window: it is passed over with no request and the next one
  is taken. This replaces the M4 answer "newest only".
- A feed gives no length: the episode is downloaded, measured, and kept for a later day if it does not fit.
- A wrong length in the feed: the measured one wins.
- A feed states a size over the limit: no request. It states none or a wrong one: the limit holds during the download,
  and the episode counts as requested.
- An episode moves to another URL before it was requested: the newer URL is used. After a request it stays requested.
- A crash in the middle of a download: the part file is removed at start-up; the episode counts as requested and is
  lost.
- Two records name the same file (equal content in two feeds): the file stays while one of them still needs it.
  Exception: the record of a show whose store cannot be read does not count (accepted, 2026-12-29).
- A show is taken out of the configuration: it no longer plays and no longer gets a request; its files count toward the
  limit and are the first to be removed. Its as-run records stay readable. When it returns, its marks still hold.
- The storage limit is lowered: after the next start, as soon as no programme is prepared or on air, files are removed
  until the limit holds or only protected files are left; the latter is logged.
- A file of the archive is missing or damaged: the episode is passed over. An episode that fails to play
  gives the as-run records of M3, and FR-005 and FR-006 keep it from blocking the days after.
- The store of one show cannot be read: this show is passed over, the others play.
- A redirect of a feed to another host is not followed; the log names the new host, and the operator changes the entry.
- A redirect of a feed on its own host to a path that robots.txt disallows is not followed: no request for that path, and the
  feed waits until its normal next fetch.
- A stop of the director while the stock is filled: the present download ends; the next start sends no second request.
- Development run: its plays do not count as aired and do not change whose turn it is. The first one of a lasting show lets
  the show join the turn (FR-002).
- A new show whose episode has not played yet: its feed is fetched, but it is passed over and gets no stock; the log says
  so each day.
- A written form with a second, rare meaning: its row gives the usual meaning in news, and a known exception has a longer row
  (FR-039). Another rare meaning passes when one model writes the usual one (accepted).
- A headline names a person: the name passes when both models write it the same way. A reading that both get wrong passes
  too (accepted, SC-013).
- One of the two models gives no text: the item is dropped, whatever the other one says. No retry.
- The writer host of the first translation model (role `translator`) or its model server is down: the items from Japanese drop, the English bulletin airs, and `status` shows it.
  A writer host older than Story 4 has the same effect on air, but only the log shows it. With the writer host of the English items or its
  model server down, the last good bulletin takes over (M6).
- Every English item is dropped by the gate: the items from Japanese do not air, and the news takes its fallback.
- The host of The Mainichi is stopped: both feeds are out, and nippon.com or the last good bulletin takes over (M3).

## Requirements *(mandatory)*

### Functional Requirements

Shows (User Story 1):

- **FR-001**: The feed list MUST take any number of shows. A show is one entry: feed id, URL, show title, publisher,
  credit, publisher link, audio hosts, date of the terms check, fetch lead, gain, and whether it is dated or lasting
  (FR-016). A new show MUST need no code. Title and publisher are spoken, so an entry with Japanese characters in one
  of them MUST stop start-up.
- **FR-002**: A show MUST be configured for scheduled programmes only after its show check passed (lab-radio §9.2) and
  one of its episodes has played on the board (lab-radio §3.7 "Shows"; a development run counts). Code MUST enforce the
  second condition: a lasting show without a played episode in the as-run log takes no turn and gets no stock; only a
  development run that names it plays it. For a dated show the operator MUST see to the second condition. M9 starts with at
  least 4 shows that passed: Japanese with Teppei and Noriko, Kanami Sensei (JLPT N5), Japan Eats! and Sumo Kaboom, or
  the next ones of research §4.4. NHK WORLD RADIO JAPAN English stays, as a dated show.
- **FR-003**: The feed of each show MUST be fetched once per programme day by the rule of M3 FR-008. A feed that fails
  or is late MUST NOT delay the preparation or another feed.
- **FR-004**: An episode MUST be identified by its feed id and its episode id together, in the store, the segment
  result, the running order and the as-run log. A record of an earlier build that has no feed id MUST count for the
  NHK show.
- **FR-005**: The lasting shows MUST take turns: the show that aired longest ago comes first; shows that never aired
  come before all others; a tie goes by the order of the feed list. A failed play in a scheduled programme counts as an
  airing for the turn only. A dated show takes no turn: it is a reserve. Code decides; no model takes part.
- **FR-006**: The candidate MUST go through the lasting shows in turn, then the dated shows in list order, and take
  the first one with an episode that may play. Within a show it MUST take the newest episode that has not aired, is
  within its age rule, fits before the hard out, and is stored or was never requested. An episode that does not fit
  MUST be passed over. An episode whose play failed in two scheduled programmes MUST NOT be chosen again, also not as a
  replay.
- **FR-007**: When a download fails, the candidate MUST go on in the same order, the same show first, inside the
  podcast budget. One preparation MUST start at most 2 downloads; after that only stored episodes count, so a replay can
  then air before a dated episode that is not stored. Exception: when a preparation runs again after a restart, its earlier
  downloads of a show whose store cannot be read do not count. Their number is not known, and to count them as 2 would stop
  the downloads of the other shows.
- **FR-008**: When no episode is left, the podcast MUST be omitted with the reason of the last episode that was tried,
  or `no_episode` when none was.
- **FR-009**: The spoken link, the LAN page, the display, the credit and the publisher link MUST be those of the show
  that plays (texts as in M3).
- **FR-010**: The gain of an episode MUST be the podcast gain plus the gain of its show, in dB, one value for its whole
  length. A positive show gain MUST stop start-up.
- **FR-011**: The feed size limit MUST allow 16 MiB and the episode size limit 256 MiB; the values are settings. An
  episode whose feed states a size over the limit MUST get no request.
- **FR-012**: The store of a show MUST keep every episode that was requested, and of the others the newest up to a
  configured number. A later read MUST refresh title, length and stated size, and the URL only while it was never
  requested. Items that a read skips MUST give one log line per failed check with their number, not one per item.
- **FR-013**: An episode MUST be requested at most once, as before, also when the request failed. The loss MUST be
  logged and counted per show in `status`.
- **FR-014**: The operator MUST be able to name a show for a development run; without a name the turn decides. A
  development run ignores whether an episode aired, as before, but not the rule of FR-006 on failed plays.
- **FR-015**: The LAN page MUST show the next start in the local time of the programme, as the display does (carried
  item `lan-page-local-time`; changes M4 FR-023).

Archive and replay (User Story 2):

- **FR-016**: From User Story 1 on, each show MUST be configured as dated or lasting. A dated show needs an age limit
  (1 hour to 7 days). A lasting show takes none: its episodes may be of any age.
- **FR-017**: The episode files of a lasting show MUST stay in the archive in the state root after air. This replaces
  the deletion rule of M3 FR-016 for lasting shows; its rule for a second run of the same programme stays. For a dated
  show M3 FR-016 holds per show, and a file over the age limit is removed too.
- **FR-018**: All episode files together, part files included, MUST stay within a configured storage limit at every
  moment, except after the limit was lowered: then files are removed as soon as no programme is prepared or on air, those
  that FR-019 protects stay, and no download starts until the limit holds. Before a download the
  radio MUST make room for an episode of the permitted size, and MUST send no request when it cannot. Downloads MUST run
  one at a time.
- **FR-019**: Room MUST be made in this order: files of shows that are not configured, then episodes that FR-006 does not
  choose again after failed plays, then aired episodes, the one that aired longest ago first. An episode that the running
  order of an unfinished programme names MUST NOT be removed; nor the stored one that the present preparation falls back
  to; nor one of a configured show that has not aired, unless it failed twice (FR-006) or is a dated one over its age
  limit (FR-017). Each removal MUST be logged with its reason.
- **FR-020**: When no show, lasting or dated, has an episode for FR-006, the podcast MUST be a replay: of the stored
  episodes of lasting shows that fit, the one that aired longest ago. A replay has no age limit.
- **FR-021**: A replay MUST play the stored file with no request, and MUST count as an airing of its show and its
  episode.
- **FR-022**: The running order MUST say that an episode is a replay; the LAN page and the display MUST show the word
  "Repeat" with it. Nothing more is spoken.
- **FR-023**: After the programme of the day the radio MUST fill its stock of episodes that have not aired and did not
  fail twice (FR-006), up to a configured number of hours and at most a configured number of downloads a day; 0 turns it off. It takes the show
  with the fewest such episodes in the archive, a tie by turn, and the newest one that was never requested. Dated
  shows are left out. No filling runs, and nothing is removed by it, between the start of a preparation and the end of
  its programme.
- **FR-024**: `status` MUST show the archive: used size, limit, number of episodes and hours not aired; and for each
  show the last airing, whether it has played at all (FR-002) and the result of the last fetch.
- **FR-025**: The archive MUST NOT be served, copied off the lab's machines or read by a model.

Hosts (User Story 3):

- **FR-026**: Several feeds MAY be on one host. Schedule, validators and the wait after a feed that is gone (404 or 410)
  MUST be kept per feed; the stop, `Retry-After`, the backoff after every other failure, the cap, robots.txt, its
  `Crawl-delay` and the one request at a time MUST be kept per host. Two entries with the same URL MUST stop start-up.
- **FR-027**: Start-up MUST stop when the scheduled requests of the feeds of one host, robots.txt included, pass 20 a
  day.
- **FR-028**: An audio host MUST be an exact name or a family `*.<domain>` with at least two labels in the domain. A
  family covers every host below the domain and not the domain itself; an IP address matches nothing. Every host that
  is met, redirects included, MUST get its own fetch state and the full rules. The show check MUST refuse a family
  whose domain gives hosts to unrelated customers.
- **FR-029**: A 403 for the robots.txt of a host that serves only audio MUST count as no restrictions. A host that
  serves a configured feed never counts as such. A 451 for robots.txt, and a 403 or 451 for the audio itself, MUST
  stop that host (lab-radio §3.2). A stopped audio host MUST NOT stop the feed or the other hosts of the show.
- **FR-030**: When the programme time moves, the feed of a show MUST still be fetched on that day when no request for
  the day was made and the etiquette allows it (carried item `slot-change-skips-podcast`). When a hold of its host, also one
  that another feed of the host got on the same day, blocks the fetch of the day, the feed MUST be fetched once after the
  hold, if that is before the preparation start (lab-radio 3.1.0 §3.2). A hold that the feed's own read of robots.txt got
  delays the fetch in the same way, once a day; a restart before the preparation start begins that count again.
- **FR-031**: The fetch state of the M8 build MUST be read with its stops, waits, counts and validators.

Japanese headlines (User Story 4):

- **FR-032**: The story MUST start only after the terms of the feed were read and recorded and the frozen setup ran once on
  headlines that were not used before (SC-013). The gate was missed; error rate accepted, decided 2026-12-28. The gate record
  and the exit record MUST state the rate, and no headline may be in a tracked file. A change of a model, a prompt, a rule or a
  word list MUST run on the 60 headlines of the gate record again, with the wrong texts counted, before it airs.
- **FR-033**: The source MUST be the Japanese feed of The Mainichi, titles only, on its own interval under the shared
  cap. The feed marks no wire copy, so only items of allowed sections MUST be used: politics, society, accidents and other,
  and sport, read from the item's link, as a data file. An item with no section in its link is left out. A section MUST be
  allowed only after a check by hand of its articles found no agency credit.
- **FR-034**: The items from Japanese MUST follow the English items of The Mainichi, inside the present limits of
  number and time. They MUST NOT air without at least one English item of The Mainichi that passed the gate, so they
  never form a bulletin alone and never join a nippon.com bulletin. The choice of the feed and the news fallback stay
  as in M3.
- **FR-035**: A headline MUST be left out as possibly the same story when it shares a mapped name or a number, by the
  forms and values of FR-038, with an English item that is selected for the present bulletin or that aired in the last
  48 hours. A name also counts without the kind of place at its end ("Ishikawa" for "Ishikawa Prefecture").
- **FR-036**: Before the first item from Japanese the fixed phrase "From Japanese headlines of The Mainichi,
  translated by a language model." MUST air. It counts in the time limit. Without it these items MUST NOT air.
- **FR-037**: Two local models MUST translate each headline apart from each other: CAT-Translate 3.3B (first) and the writer
  model, Gemma 4 E4B (second). Each has its own plain-text prompt, frozen by hash, and runs at temperature 0 with the prompt
  cache off; the first one gets the token ids of its original tokenizer. The first runs on the NPU of the director board, the second on the
  GPU board, each behind its own instance of the writer host, which owns prompt and call and returns one text with its model file and
  prompt hash. The director asks the first, then the second, which it does not ask when the first gave no text; it keeps the
  checks and the choice; `status` MUST show the state of the added instance and
  of its model server. No model judges a text, and no cloud model is called.
- **FR-038**: Both texts MUST be there, else the item is dropped; an answer that ends at the token cap counts as no text. The first text MUST air when it passes the checks, else
  the second when it passes, else none. A text passes when:
  - it has no Japanese character; Japanese punctuation and full-width forms count as such;
  - each number of it is in the headline by value (Arabic and full-width digits, kanji numerals, 万, 億 and 兆, clock times, a
    two-digit year such as 27年 as 27 and as 2027, 初 as 1), and it has no number word that the number rule cannot read: "half", "twice", "dozens",
    "hundreds", "thousands", "millions", "billions", "trillions", "noon" or "midnight";
  - each name candidate of the present names rule is an English name of the table whose Japanese form is in the headline, or is
    in the other text, there also split or joined, or is on the list of common English words;
  - both texts name the same kinds of institution (for example school, hospital, court, shrine).

  A number of the headline that the text leaves out does not fail it. The rule for shared words does not apply. No check
  compares the meaning of the two texts. A dropped item is never rewritten or retried.
- **FR-039**: The name table MUST be a data file that grows by commit only. It holds places and organisations; no row is
  added for a person. It has one English form for each Japanese form, for its usual meaning in news. A form may
  stand for two places or organisations when the English form is the same for both. A known exception, a longer form with
  another meaning, gets its own row, and the longest form wins. A place name that is also a common surname (for example 石川 or 福島) gets a row, with
  the name alone as its English form ("Ishikawa"). The lists of common words, institution words, counters and exceptions are
  data files too.
- **FR-040**: An evaluation set of at least 30 hand-written headlines, each with its expected verdict and rule, MUST
  run in the tests on recorded answers, with no live model.

For all stories:

- **FR-041**: The running orders, as-run log, episode store and episode files of M3 to M8 MUST stay readable.
- **FR-042**: A missing or invalid new setting MUST stop start-up and name the key, never the value.
- **FR-043**: Each choice MUST be logged: the shows in turn with the reason why one was passed over, the episode,
  whether it is new or a replay, and whether it was stored. Logs follow M0 and AGENTS.md rule 10.
- **FR-044**: Tests MUST use hand-written feeds and generated audio; no real feed item, headline or episode is
  committed.
- **FR-045**: The documents MUST follow in the same milestone: lab-radio (§3.2, with the stock of FR-023 in "Fetch
  etiquette", §3.3 "Levels" and "Segment fallback", §3.5 "As-run log", §3.7 with its Proposed rows of M9 settled, §5.2,
  §5.4, §8, §9.2, §12), the research document (each show check), `deploy/README.md`, `deploy/labradio.env.example`, `THIRD-PARTY-NOTICES.md`
  (a row for each new source) and the README status.

### Key Entities

- **Show** (extends the podcast entry of the feed list): the fields of FR-001; dated or lasting, with an age limit when
  dated; exact audio hosts and host families.
- **EpisodeRecord** (M3, extended): stated size; the rest as before. Its feed id is that of the store that holds it.
- **Archive**: the episode files in the state root, their total size, and the storage limit.
- **Turn**: the order of the shows, derived from the as-run log; not stored.
- **Fetch state** (M1, split): per feed the schedule and validators; per host the stop, waits, count and robots.txt.
- **SegmentResult, RunningOrder, AsRunEntry** (M1, extended): the feed id of an episode; the replay mark in the first
  two.
- **Name table** (new, Story 4): Japanese form and English form of a place or an organisation.
- **Translation pair** (new, Story 4): two English texts of one headline, each with its model file and prompt hash.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (show check, entry): at least 4 shows pass: terms of show and host read and recorded with the date, 0
  terms that forbid private listening with a feed reader or a private copy, and the host passes lab-radio §3.7 "Terms of
  a podcast host"; for each show 3 of 3 episodes human-voiced and in the stated language; the file arrives as
  `audio/mpeg` over HTTPS under the fetch etiquette; 0 host families whose domain gives hosts to unrelated customers.
- **SC-002**: pass (turns), on a fake clock: (1) three shows over 6 days: each twice, never two days in a row; (2) a
  show that never aired comes first; (3) a tie goes by list order; (4) a show without an episode is passed over and
  keeps its turn; (5) a development run changes no turn; (6) a second run of the same programme takes the same episode
  with 0 requests; (7) a dated show plays when no lasting show can, and (8) not when one can; (9) a failed play uses the turn of its
  show; (10) an episode that failed in two scheduled programmes is passed over; (11) a lasting show with no played episode is
  passed over, and takes its turn after a development run has played one: 11 of 11.
- **SC-003**: pass (choice): (1) newest not aired; (2) too long by the feed: next one, 0 requests; (3) no length:
  measured after the download; (4) a failed download: next one; (5) two failed downloads: stored episodes only; (6)
  nothing left: `no_episode`; (7) equal episode ids in two feeds; (8) an unreadable store of one show; (9) a stated
  size over the limit: 0 requests; (10) a new URL before the request is used, and after it is not; (11) a named show
  in a development run: 11 of 11.
- **SC-004**: pass (surfaces), for two shows with different values: link, page, display, credit, publisher link and gain
  are those of the show: 12 of 12; the page shows the next start in local time in winter and in summer time: 2 of 2.
- **SC-005**: pass (archive), with the total size read after every step: (1) removal starts with the longest-ago
  airing that may go; (2) an episode of a configured show that has not aired stays; (3) one that an unfinished running order names
  stays; (4) a show that is not configured goes first; (5) no room: 0 requests; (6) a lowered limit; (7) a file with
  two records; (8) a dated episode goes after air and (9) over its age: 9 of 9, with 0 moments over the limit except
  in (6).
- **SC-006**: pass (replay): (1) the longest-ago airing of all lasting shows plays, 0 requests; (2) one that does not
  fit is passed over; (3) a dated episode that has not aired comes before a replay; (4) a replay counts as an airing;
  (5) the mark is on the page and (6) on the display; (7) a dated episode is never replayed: 7 of 7.
- **SC-007**: pass (stock): (1) stops at the hours; (2) stops at the number a day; (3) 0 turns it off; (4) the show
  with the fewest comes first; (5) no download between the start of a preparation and the end of the programme; (6) a
  restart in the middle sends no second request; (7) no dated show: 7 of 7.
- **SC-008**: pass (hosts), from the request log: (1) two feeds on one host, each once a day; (2) never two requests
  at once; (3) one shared cap; (4) a 404 holds one feed; (5) a 403 stops both; (6) `Retry-After` holds both; (7) a
  host in the family; (8) the domain itself, (9) a look-alike name and (10) an IP address get 0 requests; (11) a
  redirect inside and (12) outside the allowed hosts; (13) robots.txt 403 on an audio host: requested; (14) on a feed
  host: stopped; (15) 451: stopped; (16) a 403 for the audio stops that host only; (17) a moved programme time still
  gets its fetch, and (18) no second one after a request that day; (19) a feed redirect to another host: not followed
  and logged: 19 of 19.
- **SC-009**: pass (settings), each stops start-up and names the key, not the value: show gain, kind of show, age
  limit of a dated show, storage limit, stock hours, stock downloads a day and records per show, each missing and each
  invalid: 14 cases; Japanese characters in a title and in a publisher, an age limit on a lasting show, two entries
  with one URL, more than 20 scheduled requests to one host, and a family with one label: 6 cases; 20 of 20.
- **SC-010**: pass (records): a running order, an as-run log, an episode store with its file, and a fetch state of the
  M8 build are read; an NHK episode that aired is not taken as new: 5 of 5.
- **SC-011**: pass (Content gate, exit, on the board): at least 8 shows, NHK not counted, have each played an episode
  (development runs count); 1 archived episode replayed with 0 requests; the shows that passed their check state at
  least 1,000 hours together; the archive stays within its limit in 3 of 3 runs that would pass it.
  **Shows and hours missed, accepted, decided 2026-12-29:** 7 shows played, 840.3 hours stated. The audio host of the eighth,
  Japan Eats!, does not allow the episode path in its robots.txt. Replay and limit pass.
- **SC-012**: pass (board): 3 programmes, each with another show, play their episode to its end, and every entry ends before the
  hard out: 3 of 3; at most 20 requests to any host on each day of these programmes. Development runs count; the programmes need not
  follow each other, and updates of the boards in between are allowed. SC-002 proves the turns.
- **SC-013** (Japanese headlines gate, Story 4 entry): at least 8 of 20 pass the checks (first form: 14 of 20), 0 of them
  wrong. **Missed; error rate accepted, decided 2026-12-28.** The first form, one model, stopped before the freeze. The second
  form, two models: 12 of 20 pass, 2 of them wrong; of 40 more, recorded only, 24 pass, 8 wrong. Together 10 of 36 aired texts
  wrong (28 %).
- **SC-014**: pass (Story 4 rules): the evaluation set gives its expected verdict and rule for every headline, with at
  least 2 for each check of FR-038 and for each number form; the 60 recorded answers of the gate give 60 of 60 equal verdicts in
  the product; 7 of 7 cases of the bulletin: English and Japanese
  items; no English item left (0 items from Japanese, the present fallback); the same story in the bulletin; the same
  story aired 47 hours ago (left out) and 49 hours ago (not left out); the phrase missing; an item of a section that is not allowed;
  0 rows of the name table that break FR-039, by a review of every row.
- **SC-015**: pass (Story 4 on the board): 1 bulletin with at least 1 item from Japanese and its phrase; a development run
  counts.
- **SC-016**: pass: the tests of M0 to M8 pass with no changed expectation except those that the plan lists, and
  `scripts/verify.sh` passes with no board, audio device or live model: 1 of 1; 0 real feed items, headlines or
  episodes in tracked files.
- **SC-017**: pass: the six documents of FR-045 describe M9: 6 of 6; the exit record holds the results, the carried
  topics and the process table (sessions against the plan of 6, range 4–9; late-task share; escaped defects): 3 of 3
  parts. The session count sets no pass limit.
- **SC-018**: pass (operation): (1) `status` shows the archive and (2) each show; (3) a lost episode is logged and
  counted; (4) the log says why a show was passed over and which kind of episode plays; (5) 1,000 skipped items give
  one line per failed check; (6) the store keeps its number of records and every requested one; (7) a feed that is
  late does not delay the preparation; (8) no route serves an episode file: 8 of 8.

## Assumptions

Defaults that this draft chose where lab-radio leaves the question open (§12, "M9 specification topics"); the session of
2026-12-27 did not change them:

- A failed request is not repeated, because lab-radio §3.2 says once per URL. A back catalogue makes the loss small; a
  show with few episodes feels it most (FR-013).
- An episode that has not aired is never removed for room; the stock setting keeps the archive from filling up with
  them.
- A shared name or number counts as the same story, although that also drops some different ones (FR-035).
- The show gain adds to the podcast gain (FR-010).
- A show is dated or lasting (FR-016); a lasting show has no age limit at all.
- At most 2 downloads for one preparation (FR-007); limits up to 16 MiB for a feed and 256 MiB for an episode (FR-011).
- A host family is `*.<domain>` (FR-028); a repeat is marked in text only (FR-022); the phrase before the items from
  Japanese names the model translation (FR-036).

Facts and limits:

- The stock of FR-023 serves the entry gate of M10 (21 hours that have not aired); one download per programme never
  builds one.
- A removed episode does not come back, because it was requested once.
- With lasting back catalogues of hundreds of hours, NHK and replays are rare in M9; SC-011 therefore checks the replay
  with a development run.
- 1,000 hours need the three large English shows of research §4.4 (Japan Eats!, Sumo Kaboom, New Books in Japanese
  Studies: 1,071 hours together); if one fails its check, others must make up for it (Japan Eats! failed 2026-12-29: SC-011).
  Shows that wait for FR-029 need their own show check and terms reading.
- Not verified: whether the audio hosts of the first shows stay the same from episode to episode (show check).
- About 3 of 10 aired items from Japanese say something wrong (SC-013). The checks compare the two texts, so an error that both
  models make, or one that is no name, number or institution, airs. The phrase of FR-036 tells the listener that a model translated
  them. The marks are those of one reader, a language model.
- A better local translation model is an open topic (lab-radio §12), not part of the exit of M9.
- The terms of the Japanese feed, those of the digital service included, allow private use (read by hand 2026-12-28, research §8.1).
- Wire copy in an allowed section of the Japanese feed is not noticed: the check of 2026-12-28 read 8 articles, 0 with an agency
  credit, 5 with a named staff writer (FR-033).
- A long episode makes a long programme; only the hard out limits it.
- The show check is work of the operator with a check tool that applies the fetch etiquette; the tool is not part of the
  product.
- The numbers for the new settings are set in the plan. The storage limit is chosen for the free space of the machine.
- Contingency: a useful stop is after each story. The first cut is User Story 4 (lab-radio §8).
