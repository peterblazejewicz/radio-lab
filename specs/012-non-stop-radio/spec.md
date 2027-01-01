# Feature Specification: M11 Non-stop Radio

**Feature Branch**: `feat/m11` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-30

**Status**: Draft

**Milestone**: M11 (non-stop radio): several workflow runs at once, each with its own session, checkpoints and recovery, in
User Story 1

**Gates touched**: Stock (M11 entry; its dry run before the first broadcast day), Overlap (M11 part 1) and Full day (M11 exit,
Proposed; the success criteria below settle it), all in lab-radio §9.2. The cases of K4 (branches that always emit), K5 (hard
out and as-run) and K6 (as-run join) keep passing.

**Input**: User description: "M11 non-stop radio: docs/ideas/lab-radio.md section 3.7, section 3.8 (rows from M11), section 8
"M11 parts", section 9.2 (M11 checks), section 12 "M11 specification topics"; carried topics: section 6 of
docs/experiments/2026-12-30-m10-exit.md branch: feat/m11"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio") 4.2.0, §3.2 ("Podcasts", "Fetch
etiquette"), §3.5 ("Clocks", "As-run log", "Mute", "LAN trust rule"), §3.7, §3.8, §8 (M11 row and parts), §9.2 and §12 ("M11
specification topics"). Personas: the [grounding](../../docs/grounding/1940s-radio-newsroom.md) 2.0.2 and the
[role map](../../docs/grounding/radio-lab-role-mapping.md) 3.1.0. Carried topics: the
[M10 exit record](../../docs/experiments/2026-12-30-m10-exit.md), section 6. M11 builds on the specifications of M0
([001](../001-skeleton-speech-agent/spec.md)) to M10 ([011](../011-newsroom-agents/spec.md)); an earlier requirement applies
unchanged unless this specification says otherwise.

Not in M11: music, jingles and an LLM for a persona that has none today (M12, M13); a time signal (FR-048); the English text of
the stories and more texts from Japanese (M13); the text stream and the MCP App (after M13); a timetable that differs from day
to day; a broadcast outside the on-air window; a change of the checks of a text; a new podcast show, which needs its show check and
an entry but no code; the update of the public site; a version change of a present package; suspected defects, which go through
the bug extension.

## Clarifications

### Session 2026-12-30

- Q: How does a development run get the speaker while the radio is on air all day? → A: The operator pauses the broadcast, so that
  the board is free and not `busy`, makes the development runs and tests, and then resumes the broadcast. No setting changes and
  no restart is needed.
- Q: Does a block whose ident cannot be played stay silent or air human recordings only? → A: Human recordings air, and the ident
  is tried again after each one; once it has played, the rest of the block airs as normal, news included.
- Q: When are the two parts of the Stock gate checked, the stored hours and the dry run of the timetable? → A: Split: the stored
  hours are counted before the build starts, and fewer than 21 do not stop the build; the dry run, which counts the hours again,
  comes before the first broadcast day on the board.
- Q: What plays after a restart or a crash cuts an episode in the middle? → A: Its rest is lost; the block goes on with what still
  fits, and the repeat block airs the episode whole.
- Q: What fills the time that is left after the planned content of a block? → A: First a stored episode that has aired, the one
  heard longest ago first; if none fits, a new episode, then a story, then sentence pairs.

### Session 2026-12-30 (analysis)

- Q: Which persona leaves out the news items that a check dropped? → A: The Duty Editor, as decided on 2026-12-29. What
  another block holds is left out by the Copytaster, beside what has aired.
- Q: What does a call to the writer or the translator do while the other preparation has one open? → A: It waits for its turn
  in the director, as a call to the speech host does, and its time limits start then.
- Q: What follows when the first count of the stock is below 21 hours? → A: The M10 build on the board gets its highest number
  of downloads a day, 10, and a target of at least 21 hours. The build of Story 1 does not wait for it.
- Q: Who sets the mute in the builds before the audio output agent? → A: The director. "From M11" in the constitution means
  from the build that brings the agent; its text is corrected with the other documents (FR-052).
- Q: Which silences have no broadcast to belong to? → A: With an empty timetable there are no records outside a development
  run, and the wait before the first entry of a development run gives none. A director that was off for several days gives one
  for each broadcast day.
- Q: What do page and display say when the broadcast is paused and the timetable is empty? → A: That it is paused, because a
  new timetable would not start by itself.
- Q: What counts when the terms forbid the stories? → A: The cases without a story: 11 of the 14 of SC-010.
- Q: Does the ident air in a block that has no content and no fill? → A: No, the block stays silent. The last block of the day
  airs ident and sign-off.
- Q: What does a change of the timetable do to blocks that are prepared already? → A: The new timetable holds from the
  restart. A running order that is written airs up to the new end of its block; an unfinished preparation of a block that
  changed starts again.

### Session 2026-12-31

- Q: Is a preparation that a restart cut too late when less than a lead is left of its block? → A: No. It goes on until the end
  of the block minus the minimum programme length. With two preparations at once the first one could never be resumed otherwise.

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker, the LAN page and the touch display), the **operator**
(writes the timetable, deploys the radio, pauses the broadcast for development runs, watches the newsroom) and an **outside
agent** (a program on the LAN that is not part of the radio).

Terms:

- The **window** is the configured on-air time of a day, 14 hours. A **broadcast day** is one window; its date is the local date.
- A **block** is a part of the window with a **planned start**. It ends at the planned start of the next block, the last one at
  the end of the window. The **timetable** is the list of the blocks. A block with a planned start before the middle of the
  window belongs to the **first half**. A **repeat block** airs the episodes of a block of the first half again.
- **Fill** is content that closes a gap: a stored episode, a story or sentence pairs. **Planned fill** is chosen in the
  preparation, **run-time fill** during the broadcast.
- **Aired** has the meaning of M5, now for blocks: played in a scheduled programme or a scheduled block.
- The **sink** is the sound output that the radio plays to.

The priorities are the build order of lab-radio §8. Story 1 holds the main MAF concept. Stories 1 and 2 together give a
non-stop broadcast; Stories 3 to 5 each stand on them and not on each other.

### User Story 1 - Blocks by a timetable, prepared while the radio plays (Priority: P1)

The operator writes one timetable for every day. The radio follows it from the start of the window to its end: while a block
plays, the next ones are prepared, two at a time when the blocks are short, and nothing that a prepared block holds is taken by
another one.

**Why this priority**: every other story needs blocks, and several workflow runs at once, each with its own session, checkpoints
and recovery, are the MAF concept of the milestone.

**Independent Test**: with a timetable, hand-written feeds and a fake clock, run a broadcast day; stop the director while one
block is on air and the next one is in preparation; read the running orders and the as-run log of every block.

**Acceptance Scenarios**:

1. **Given** a timetable of several blocks, **When** a broadcast day passes, **Then** each block has its own running order and
   as-run records, and starts at its planned time.
2. **Given** a block on air, **When** the next one is prepared, **Then** it takes no story, pair or episode that the block on air
   still has to play.
3. **Given** a repeat block, **When** it is prepared, **Then** it has the episodes of the earlier block in the same order, and
   fresh news and other pairs.
4. **Given** a director that stops with one block on air and the next in preparation, **When** it starts again, **Then** both go
   on, no content plays twice and each block has one running order.
5. **Given** blocks shorter than the preparation lead, **When** two preparations run at once, **Then** each ends with its own
   running order, and they share no story, pair or episode.
6. **Given** a timetable that breaks a rule, **When** the director starts, **Then** it stops and names the setting.
7. **Given** a broadcast day, **When** the operator pauses the broadcast, makes a development run and resumes the broadcast,
   **Then** the run plays alone, and the broadcast goes on with the block of that time.

---

### User Story 2 - No silence between the blocks (Priority: P2)

The listener persona turns the speaker on at any time of the window and hears the radio. A block that ends early, comes late or
fails is filled with a stored episode, a story or sentence pairs, and after a restart or a lost speaker the radio goes on.

**Why this priority**: with Story 1 it makes the broadcast non-stop, the aim of lab-radio §3.7.

**Independent Test**: simulate a whole window on a fake clock, inject faults one at a time, and read every gap between the end of
one entry and the start of the next.

**Acceptance Scenarios**:

1. **Given** a block whose content ends before its end, **When** it is prepared, **Then** fill follows until no piece of fill
   fits, and the next block starts without a pause.
2. **Given** a block that is not ready at its planned start, **When** the block before ends, **Then** short fill plays, and the
   late block starts after the piece that plays when it gets ready.
3. **Given** a block whose preparation fails, **When** its time comes, **Then** its whole time is filled from the archive.
4. **Given** the speaker is gone in the middle of a block, **When** it comes back, **Then** the radio goes on with what still fits
   and the next block is on time.
5. **Given** nothing that fits, **When** a gap comes, **Then** there is silence, and one record says when, how long and why.

---

### User Story 3 - News through the day (Priority: P3)

The listener persona hears news in up to four blocks a day and never the same story twice. When the newspapers' feeds have
nothing new, the newest NHK bulletin takes the place of the news.

**Why this priority**: without it, four bulletins would try the same rejected stories again and run out of news.

**Independent Test**: with hand-written feeds and a fake clock, prepare four news blocks on one day and compare their stories;
read the request log of the NHK host.

**Acceptance Scenarios**:

1. **Given** stories that a morning block aired, **When** a later news block is prepared, **Then** none of them is chosen.
2. **Given** a story that a check dropped, **When** a later news block is prepared, **Then** it is not sent to the writer again.
3. **Given** no new story, **When** a news block is prepared, **Then** the newest NHK bulletin that has not aired plays.
4. **Given** no new story and no new NHK bulletin, **When** a news block is prepared, **Then** it airs without news.

---

### User Story 4 - The station surfaces follow the blocks (Priority: P4)

The LAN page, the touch display and the newsroom page show the block on air and the day around it. The speaker gets a control of
its own: an audio output agent beside the radio, which mutes, sets the level and says whether the speaker is connected.

**Why this priority**: the radio plays without these changes, but until then the page knows only one programme, and mute has a
provisional end.

**Independent Test**: during a simulated day compare the three surfaces with the as-run log; on the board mute and unmute from
the display, then stop the audio output agent and read the as-run log.

**Acceptance Scenarios**:

1. **Given** a block on air, **When** the LAN page is opened, **Then** it shows this block and the list of the day's blocks with
   the state of each.
2. **Given** the speaker is muted from the display, **When** a new block starts, **Then** it stays muted until `unmute` or the set
   time.
3. **Given** the audio output agent does not run, **When** blocks play, **Then** nothing on air changes and the display has no mute
   button.
4. **Given** the control token, **When** a client asks for the MCP tools of the director, **Then** there is no such endpoint; the
   operator reads the status from a loopback route.
5. **Given** a block on air and the next one in preparation, **When** the newsroom page is open, **Then** each of the 16 personas
   shows the block that it works for.

---

### User Story 5 - Stories for children (Priority: P5)

The listener persona hears stories by Niimi Nankichi, read by a human in Japanese, between the longer parts of the day.

**Why this priority**: it adds human Japanese, the scarce kind, but the fill works without it, and the terms of its audio host are
not read yet.

**Independent Test**: import recordings from a fake host, then let a simulated block have a gap that no episode fits.

**Acceptance Scenarios**:

1. **Given** the terms of the audio host were read and allow the use, **When** the import runs, **Then** each story is stored with
   its titles, source and credit.
2. **Given** a gap that no episode fits and a story does, **When** it is filled, **Then** a line in English announces the story and
   the whole recording plays.
3. **Given** the terms forbid the use, **When** the milestone ends, **Then** there are no stories, and fill uses episodes and pairs.

### Edge Cases

- The timetable is empty: there is no scheduled broadcast; page and display say that none is planned (FR-007).
- The clock changes on the day: planned starts are local times under the DST rule of M1 (FR-002).
- An episode is longer than the rest of its block: it is passed over, with no request (FR-003).
- No episode of the block's shows fits: the block has news, pairs and fill (FR-003, FR-019).
- An episode is cut by a restart: its rest is lost, the gap is filled, and it can air whole in the repeat block (FR-004, FR-012).
- The earlier block failed, so there is nothing to repeat: the repeat block chooses from the shows of that block (FR-004).
- The director was off during several blocks: each of them gets a record with a reason, and none plays late (FR-012).
- A preparation is still running when the next one is due: both run. When two run already, a third one waits; a block that is late
  for it is filled (FR-010).
- The last block of the day fails: fill and the sign-off still air (FR-018), the sign-off only when the ident of that block has
  played.
- The ident cannot be played, or its recording is not there: human recordings air without links, and the ident is tried again
  after each one; once it has played, the news and the links air too (FR-021).
- The timetable is changed while a block is prepared or has its running order: the new one holds after the restart (FR-012).
- The speech host is down: links are left out, pairs air in Japanese only, and the stored ident opens the block (FR-018, FR-021).
- A download of the stock hangs: no entry and no preparation waits for it (FR-025).
- Every story of the feeds has aired or was dropped: NHK takes the place, else there is no news (FR-030).
- A development run is asked for while the broadcast is on, or while its last entry still plays after a pause: it is refused as
  `busy` (FR-016, FR-054).
- The director restarts while the broadcast is paused: it stays paused, and an entry that still played is cut (FR-054).
- Nobody resumes the broadcast: it stays paused, also on the next day; page and display say so (FR-033, FR-034).
- Mute is on when the set time passes and the speaker is unplugged: the mute ends as soon as the speaker is back (FR-040).
- Somebody else changes the default sink: the audio output agent changes nothing and says so (FR-039).
- A story whose recording is damaged: it is left out of the import, and a damaged stored file is passed over (FR-045, FR-020).

## Requirements *(mandatory)*

### Functional Requirements

Timetable (User Story 1):

- **FR-001**: The configuration MUST hold one timetable, the same for every day. A block MUST state: its planned start, whether it
  has news, whether it has sentence pairs, and either the shows that it takes episodes from, at least one, or the block that it
  repeats. The order inside a block MUST stay: ident, news, pairs, episodes, then fill.
- **FR-002**: Planned starts MUST be fixed points in the local time of the programme, under the DST rule of M1. The end of a block
  MUST be its hard out. The rule of whole units stays: nothing starts that cannot end by the end of its block, so no episode is
  cut to make room for the next block.
- **FR-003**: A block that is not a repeat MUST take episodes of its shows one after another while one fits. Among several shows the
  turn of M9 decides. Of the show in turn it MUST take the newest episode that has not aired and that is stored or was never
  requested; if there is none, the stored one that aired longest ago. The other rules of M9 on episodes stay (a failed play in two
  scheduled runs, at most 2 downloads in one preparation, no turn for a show that never played). No other rule balances the shows:
  the timetable sets their shares.
- **FR-004**: A repeat block MUST take the episodes that the earlier block named, in the same order, from stored files only, with
  fresh news and other pairs. This MUST include an episode that was cut or left out there, and exclude one that failed to play and
  the fill. If none of them can play, the repeat block MUST choose by FR-003 from the shows of the earlier block.
- **FR-005**: An episode MUST NOT start more than twice on one broadcast day. Planned episodes, repeats and fill count, and a
  repeat that is still to come counts already. A block that is not a repeat MUST NOT take an episode that started on the same day.
- **FR-006**: The timetable MUST be checked at start-up. Each of these MUST stop start-up, with a message that names the key: the
  first block does not start at the start of the window; a start is not later than the one before, is outside the window or is no
  time; a block is shorter than half the preparation lead; there are more than four news blocks; a show is not configured, or is a
  dated one; a block has neither shows nor a block to repeat, or both; a repeat block starts in the first half of the window, or a
  block of the second half is no repeat; a repeat names no block of the first half, or one that another block repeats; the planned
  requests to one host, with every fetch of FR-031, are more than 20 on a UTC day.
- **FR-007**: A timetable that is set to empty MUST be valid: nothing is scheduled then. A missing timetable setting MUST stop
  start-up. The setting of the one daily slot ends; if it is still set, start-up MUST stop and name it, because the time of the
  daily programme would be lost without notice.
- **FR-008**: The id of a block MUST name the broadcast day and the planned start, MUST sort in the order of air, and MUST differ in
  form from the ids of the programmes of M1 to M10 and of development runs. Daily fetch caps stay by UTC date.

Runs, records and recovery (User Story 1):

- **FR-009**: Each block MUST have one workflow run with its own session and checkpoints, one running order and its own as-run
  records. The host MUST start the runs, each on a new instance of the workflow; no run contains the run of another block.
- **FR-010**: The preparation of a block MUST start at its planned start minus the preparation lead, also while another block
  plays and while another preparation runs. Two preparations MUST be able to run at once, each with its own state; a third one
  that is due MUST wait. Their calls to the speech host stay one at a time (lab-radio §3.5 "Service lifecycle"), and so do
  those to the writer host and to the translator, for each host by itself; the time limits of a call start with its turn. The
  start limit, the time limit and the rule on a start that comes too late (`missed_slot`) of lab-radio §3.5 "Clocks" MUST hold
  for each block. After a start that was counted, a later one is too late only when no more than the minimum programme length is left
  of its block. A preparation that fails MUST NOT touch the block on air or the other preparation.
- **FR-011**: News items, pairs and episodes that a running preparation has chosen, or that the running order of a block that
  has not ended names, MUST be reserved: no other block chooses them, and for the turn of the shows and the rotation of the
  pairs they count as aired. Two preparations that run at once MUST NOT get the same one. The planned repeat of FR-004 is the
  one exception. What a block did not air MUST be free again when it ends, an episode whose repeat is still to come as far as
  FR-005 allows.
- **FR-012**: After a restart the director MUST go on with the block of the present time by the rules of M5 (a cut phrase
  plays again; cut content does not, and the rest of a cut episode is lost), MUST resume each unfinished preparation whose
  block has not passed (while the broadcast is paused, only after it is resumed, FR-054), and MUST close every block that
  passed meanwhile with records that give the reason; of an earlier broadcast day only those that have a running order. When
  the timetable was changed, the new one MUST hold: a written running order airs up to the new end of its block, one of a
  block that is gone is closed like that of a block that passed, and an unfinished preparation of a block that is gone or
  changed is dropped; a changed one is prepared again.
- **FR-013**: The checkpoints of a block MUST be removed when its running order is written or the block ends. Its running order
  and its other files MUST be kept for 7 days, and longer while it is unfinished. Generated speech MUST be removed when it was not
  used for 30 days and no kept running order, last good bulletin or fixed phrase needs it; the director and the speech host each
  clean their own store. Pair clips, stories and the as-run log MUST NOT be removed or shortened.
- **FR-014**: The as-run log MUST record each block as it recorded a programme. "Aired" MUST count the scheduled blocks and the
  scheduled programmes of the earlier builds.
- **FR-015**: From Story 1 until Story 4, mute MUST NOT belong to a programme any more: it ends at `unmute`, at the end of the
  broadcast day, or at the end of a development run. The present tools and the button of the display keep working until FR-038
  replaces them, so no build is without a mute.
- **FR-016**: `POST /control/prepare` MUST start a development run: 1 to 6 blocks of 5 to 60 minutes, together at most 2 hours,
  one after another from now, each with news, pairs and episodes, of the named show if one is named. Without numbers it is one
  block of 60 minutes, or up to the end of the window. Its first block starts when it is ready. It has development ids, counts
  nothing as aired, makes no extra fetch of a feed and goes on after a restart as a broadcast day does. It MUST be refused as
  `busy` while a timetable is set and the broadcast is not paused (FR-054) or another development run is on, as `off_air` when it
  cannot end inside the window, and with status 400 for other numbers.
- **FR-054**: The operator MUST be able to pause and to resume the broadcast with two loopback routes, `POST /control/pause` and
  `POST /control/resume`, which need the control token. After a pause the entry on air, a running preparation and a running
  download end as usual; then the broadcast is paused, and the board is free. From the call on, no other entry, fill or sign-off
  of the broadcast airs, and no preparation of its blocks and no download of the stock starts; the feeds are still fetched. The
  reply MUST say whether something still runs, and a repeated call MUST change nothing. The pause MUST last over a restart and a
  change of day until it is resumed. Resume MUST be refused as `busy` while a development run is on. Then a block that has a
  running order goes on with the units that still fit, other time is filled, and preparations start by FR-010. What the pause kept
  off the air MUST get a record with the reason `paused` when its block ends.

Continuous playout and fill (User Story 2):

- **FR-017**: Blocks MUST follow each other with no lead-in and, unless an entry failed just before, no probe. A block that is
  ready MUST start when the piece on air has ended and no fill fits before its planned start, at most 60 seconds before that time.
  A late block MUST start after the piece that is on air when it gets ready, with the units that still fit.
- **FR-018**: The ident MUST open each block, because it says that the voice is synthetic: also one that holds only fill, and
  a late one again after the fill that bridged it. A block with no content and no fill MUST stay silent, without the ident;
  only the last one then airs ident and sign-off. The sign-off MUST be the last entry of the broadcast day or of a development
  run and air nowhere else; it MUST end at most 60 seconds before the end of the window, also when the last block failed.
  While the ident of its block has not played, it is left out, with a reason (FR-021).
- **FR-019**: The preparation MUST add planned fill to the running order until no piece of fill fits before the end of the block.
  During the broadcast one component, that of the Programme announcer, MUST fill every other gap: after a skipped or failed entry,
  in the time of a late or failed block, after a restart and when the sink is back.
- **FR-020**: Fill MUST be the first of these that fits: (1) a stored episode of any lasting show, the one that aired longest ago
  first, and one that has not aired only when no aired one fits; (2) a story, the one that aired longest ago first; (3) sentence
  pairs, those with the fewest airings first, down to a single pair. While a block is late but still in preparation, pairs and
  stories of at most 5 minutes MUST come first, so that it can start soon. A file that is missing or damaged is passed over.
- **FR-021**: Fill MUST send no request to a host outside the lab. It MUST count as aired, and its records MUST say that it is
  fill. It MUST have the links and credits of planned content; a link that cannot be spoken is left out. While the ident of a
  block has not played, also because its recording is not there, no synthetic voice MUST air in it: only episodes, stories and
  the Japanese recordings of pairs, without links. The ident MUST be tried again after each of them. Once it has played, the
  news of the block comes next, then the rest, as far as the units still fit; what the missing ident kept off the air gets the
  reason `ident_unavailable`.
- **FR-022**: Silence MUST be the outcome only when no fill fits, the sink is gone, the broadcast is paused or the director
  does not run. Every silence of more than 10 seconds inside the window MUST give one record with its start, its length and
  its reason. No other gap between two entries MUST be longer than 10 seconds. A silence over several broadcast days MUST give
  one record for each, inside its window. With an empty timetable only a development run has such records. The wait before the
  first entry of a development run MUST give none of its own; during a pause it is part of that silence.
- **FR-023**: When the sink is gone, playout MUST probe it at the configured interval until the end of the window, not only while
  the present block has units that fit. When it is back, playout MUST go on with the units that still fit, then fill, and the next
  block MUST start on time.
- **FR-024**: The director MUST read the as-run log and the log of the check results whole at most once after each start.
  Every later read MUST cover only what was added since, whatever the age of the logs. The tool `history` still reads the file
  for each call, until FR-037 ends it.
- **FR-025**: The stock MUST be filled during the broadcast too, one download at a time, between the preparations: none while a
  preparation runs, and none that could still run when the next one starts. It MUST NOT delay an entry or a preparation. It MUST
  serve the lasting shows of the timetable, first the one whose stored new episodes last for the fewest of its coming blocks. The
  limit of downloads a day MUST allow the 7 hours of new material that a day needs.
- **FR-026**: An episode MUST stay in the archive until the repeat block of its broadcast day has ended, besides the cases of M9.
- **FR-027**: The operator MUST be able to run the timetable dry for the next 7 days from the present stores, with no request and no
  change of a file. The result MUST show for each block its episodes, the hours of new, replayed and missing material, and the
  requests to each host on each UTC day.

News through the day (User Story 3):

- **FR-028**: A news block MUST choose only items that no block has aired and none has reserved. The choice of the source, the
  filters, the order and the limits of M1, M3 and M9 stay.
- **FR-029**: An item that a check of its text dropped, also a headline from Japanese, MUST NOT be chosen again while the store
  keeps it. An item that was lost to a time limit or to a failure of the writer, a translator or the speech host MAY be chosen
  again.
- **FR-030**: When no new item airs, the news part MUST be the first of these: the last good bulletin, only when none of its items
  has aired; the newest NHK bulletin that has not aired, with its link, in the place of the news; nothing. A bulletin that has
  aired MUST NOT air again. A dated show MUST air in news blocks only.
- **FR-031**: The feed of a dated show MUST be fetched once before the preparation of each news block, by the lead and jitter rule
  of M3, and the feed of a lasting show once before the first preparation of the broadcast day. A failed fetch MUST NOT be
  repeated before the next news block. The full fetch etiquette holds, with the one fetch after a hold of the host (M9 FR-030);
  any other fetch that it does not allow is left out.
- **FR-032**: When the index of the station phrases cannot be written, a line of the news that was spoken MUST still air, and the
  log MUST name the failure (carried topic `fresh-news-lost-with-phrase-index`).

Station surfaces (User Story 4):

- **FR-033**: The LAN page MUST show the block on air as it shows a programme today, fill included, and the list of the day's
  blocks: planned start in local time, parts and show titles, and one state each (planned, in preparation, ready, on air,
  ended, filled). Episodes and stories stay on the room speaker only. Before the first block and after the last one the page
  MUST show the next start; with an empty timetable, that no broadcast is planned. While the broadcast is paused, it MUST say
  so, also with an empty timetable.
- **FR-034**: The display MUST show the entry on air through every block, fill included, and when idle the planned start of the
  next block, or that the broadcast is paused. The mark "Repeat" of M9 holds for repeat blocks and fill.
- **FR-035**: The newsroom status MUST hold 16 personas and, besides the fields of M10 FR-016 (content of the status), the block
  that the present or last work of the persona belongs to: of two pieces of work the one that began last, empty for work that
  belongs to no block. No fetched text joins it. Route, credentials and limits of the stream stay.
- **FR-036**: The table of M10 FR-019 (work and counts of the personas) MUST change as follows; the rules for `failed` stay.

  | # | Persona | Works while | Counts |
  |---|---|---|---|
  | 6 | Programme announcer | the running order is built, or a gap is filled on air | phrases and links in it, and pieces of fill on air |
  | 8 | Recorded Programmes and Gramophone Library | as before, and while it supplies fill | pairs, episodes and stories supplied |
  | 10 | Programme Engineer | a block plays, to its end | entries played |
  | 15 | News Talks Editor | the episodes of a block are chosen | episodes chosen |
  | 16 | Programme Planner | the day is laid out, at start-up and at the start of a broadcast day | blocks of the day |

  The start of a preparation MUST reset the personas 2 to 9 and 12 to 15 that are not working; the start of a block on air the
  Programme Engineer and the Programme as Broadcast record; the start of a broadcast day the Programme Planner. The Tape machines
  and messengers keep their rule of M10.
- **FR-037**: `status` MUST leave MCP. A loopback route with the control token MUST give the same facts without the mute, and the
  blocks of the day with their states and reasons, the time that was filled and the time that was silent. It MUST refuse a remote
  address that is not loopback. `history` ends without a replacement. From then the director MUST serve no MCP endpoint and no
  mute route, and the setting for the page size of `history` has no effect.
- **FR-038**: An audio output agent MUST run as a program and unit of its own on the director board, in the session that owns the
  sound output. Over MCP it MUST offer exactly four tools: mute, unmute, set the level (0 to 100 %), and read the state (level,
  mute, device connected or not). A level outside the range MUST be refused. It is not a persona and has no card, no LLM and no
  access to a file of the radio, and it MUST open no audio stream.
- **FR-039**: It MUST change only the sink that the radio plays to. When that sink is absent, is not the default one or cannot be
  read, a call MUST change nothing and say so.
- **FR-040**: A mute MUST last until `unmute` or a set local time of each day, a setting of this agent; over a change of block, a
  restart of the director or of the agent, and a sink that goes away and comes back. A set time that passed while the agent did
  not run or the sink was away MUST be made up as soon as both are there. The level MUST stay until the next call. What plays
  while muted counts as aired.
- **FR-041**: The audio output agent MUST accept one credential, a token of its own of at least 32 characters, sent as a bearer
  token. This token MUST open nothing else, and no other credential of the radio opens this agent. A missing or invalid token MUST
  stop the start-up of the agent, and of the display program too, which also MUST refuse one that equals the control token. The
  agent binds only the addresses that its environment gives; unset means loopback.
- **FR-042**: The button of the display MUST call the audio output agent, and the display MUST show its mute state at most 1
  second after a change that the agent made, and at most 3 seconds after one that another program made. While the agent does
  not answer or the device is not connected, the display MUST show no button. From then the director MUST change neither the
  mute nor the level of a sink, and an audio output agent that is absent, slow or broken MUST NOT delay or change what airs.
- **FR-043**: An accepted request MUST write no log line that says "refused" (carried topic `accepted-request-logged-as-refused`),
  and the newsroom page MUST say that all places are taken when the stream answers 429 (`ninth-client-message`).

Stories (User Story 5):

- **FR-044**: The terms of the audio host MUST be read by hand and recorded before anything is fetched from it. When they forbid the
  use, Story 5 ends there, and the milestone exits without it.
- **FR-045**: The two recordings of lab-radio §3.8 "Stories" MUST be imported once, offline, on the workstation, under the fetch
  rules of the pairs import; the radio itself MUST NOT contact the host. Before its first run the import MUST check a redirect
  against robots.txt as it checks the first address (`clip-redirect-robots`). Each story MUST be stored with its Japanese title,
  an English title written by hand, its source, credit and licence, and as a whole recording at the loudness of the pair clips. A
  story with a missing field or a damaged file is left out. The files stay in the state root and are never committed.
- **FR-046**: Stories MUST be fill only (FR-020), each at most twice on one broadcast day, each announced in English like a show.

For all stories:

- **FR-047**: There MUST be 16 cards. The Programme Planner gets its card with the timetable; every card that M11 makes untrue
  MUST change with it, at least those of the Copytaster, the Duty Editor, the Programme announcer, the Library, the Programme
  Engineer and the News Talks Editor (the timetable names its shows). The card check of M10 holds. New work has a persona:
  timetable and dry run, Programme Planner; fill, recovery, the pause and the time of the day, Programme announcer; the supply
  of fill and the stories, Library; the choice for each news block and the memory of dropped items, Duty Editor; what another
  block holds, Copytaster.
- **FR-048**: Period names MUST NOT appear in code. There MUST be no time signal, because a block can start up to 60 seconds early.
- **FR-049**: The running orders, logs, stores and fetch state of the M10 build MUST stay readable, and what aired then counts as
  aired.
- **FR-050**: A missing or invalid new setting MUST stop the start-up of the program that needs it and name the key, never the
  value. The bind address of FR-041 may be unset.
- **FR-051**: `dotnet test` MUST need no board, no audio device and no live model. Inputs and fixtures are hand-written; no feed
  item, episode or story is committed.
- **FR-052**: The documents MUST follow in the same milestone: lab-radio (§3.2, §3.3 and §3.5 where M11 replaces a row, with
  the rule on a missing ident in §3.3 "Segment fallback", §3.7 with its Proposed rows settled and the pause in "No silence",
  §3.8, §5.1, §5.2, §5.4, §8, §9.2, §12), the role map, the grounding (§6, the time signal), the research document,
  `deploy/README.md` (its checks read the new status route and use the pause), `deploy/labradio.env.example`,
  `THIRD-PARTY-NOTICES.md` (new packages and the stories), the README, and the constitution (Purpose, the exception for
  `history`; Principle I, from which build the agent alone sets the mute, and no MCP endpoint of the radio; only through its
  own Spec Kit step).

Changes to earlier requirements:

- **FR-053**: M11 replaces: the one daily slot and the `programme_id` of a day (M1 FR-033, FR-034); probe and lead-in before each
  programme, except before the first block and when the sink is back (M1 FR-028, FR-030); a programme without its ident is skipped
  (M1 FR-029); a last good bulletin that has aired (M1 FR-024); a development run of one programme without a resume (M1 FR-037, M5
  FR-015); one podcast fetch a day for NHK (M3 FR-008, M9 FR-003); one episode for each programme (M3 FR-014, M9 FR-006); dated
  shows as a reserve and replays as the last choice (M9 FR-006, FR-020); a stock only after the programme (M9 FR-023); mute as
  part of a programme (M4 FR-010 to FR-015, M8 FR-018 and FR-026); the MCP server of the director (M4 FR-001, FR-002, FR-008 and
  FR-009, M10 FR-013); the current programme of page and `status` (M4 FR-005, FR-021, FR-023); 15 personas and their reset (M10
  FR-001, FR-016, FR-020).

### Key Entities

- **Timetable** (new, a setting): the blocks of a day in order.
- **Block** (new): id, broadcast day, planned start, end, news or not, pairs or not, shows or the block that it repeats, state.
- **RunningOrder, AsRunEntry** (M1, extended): the id of the block; a mark for fill.
- **Silence record** (new, in the as-run log): start, length and reason.
- **Reservation** (new): the items, pairs and episodes that blocks still hold; it follows from running orders and checkpoints.
- **Pause** (new, in the state root): whether the broadcast is paused, and since when.
- **Dropped items** (new): the ids of the items that a check dropped.
- **Dry run** (new, a report): 7 days of the timetable with episodes, hours and requests.
- **Story** (new, in the state root): Japanese and English title, recording, source, credit, licence.
- **Speaker state** (new, held by the audio output agent): level, mute, device connected or not.
- **Audio output token** (new, a secret): opens the audio output agent and nothing else.
- **Persona state** (M10, extended): the block of the present or last work. **Persona card**: a 16th one.
- **Removed**: the slot of the day; the mute record of the director; `status` and `history` as MCP tools.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (Stock gate): before the build starts, the hours of episodes that have not aired are counted on the board
  and recorded: 1 of 1; fewer than 21 do not stop the build, because the stock fills during it, then with the highest number
  of downloads a day that the M10 build allows. Before the first broadcast day on the board: the archive holds at least 21
  hours of episodes that have not aired, and the dry run of the timetable for 7 days needs at most 20 requests to any host on
  any UTC day: 2 of 2. The dry run sends 0 requests and changes 0 files.
- **SC-002**: pass (start-up check), each fault stops start-up and names the key: (1) the first block is not at the start of the
  window; (2) a start is not later than the one before; (3) a start is outside the window; (4) a start is no time; (5) a block is
  shorter than half the preparation lead; (6) a fifth news block; (7) a show that is not configured; (8) a dated show; (9) neither
  shows nor a block to repeat; (10) both; (11) a repeat in the first half; (12) a block of the second half that is no repeat; (13)
  a repeat that names no block of the first half; (14) two repeats of one block; (15) more than 20 planned requests to one host;
  (16) the old slot setting: 16 of 16. A timetable that is set to empty starts, and a missing one does not: 2 of 2. The starts are
  right on the two days on which the clock changes: 2 of 2. Every other new setting stops start-up when it is missing, the bind
  address of FR-041 excepted, and when it is invalid: 0 exceptions.
- **SC-003**: pass (choice and repeat): (1) three shows of a block take turns; (2) a block takes episodes until none fits; (3) one
  that is too long is passed over with 0 requests; (4) a show with nothing new gives the one that aired longest ago; (5) a block
  of the first half takes no episode of the same day; (6) a repeat has the same episodes in the same order, with 0 requests; (7)
  an episode that was cut airs whole in the repeat; (8) one that failed to play does not; (9) the repeat of a failed block chooses
  from its shows; (10) no episode starts a third time, fill included; (11) the pairs of the repeat are others: 11 of 11.
- **SC-004**: pass (reservation), while one block is on air: the next one does not take its (1) news item, (2) pair or (3)
  episode; (4) the turn counts an episode that is still to play; (5) what a block did not air is free after its end, as far as
  FR-005 allows; (6) what a preparation chose stays reserved over a restart; (7) two preparations that choose at the same
  moment share nothing: 7 of 7.
- **SC-005**: pass (Overlap gate), on a fake clock: 5 kill-and-resume runs with one block on air and the next in preparation,
  killed in the news step, the pairs step, the choice of the episodes, the build of the running order, and after the planned start
  of the late block: 5 of 5 end with one running order for each block, 0 duplicate records and 0 content entries played twice. The
  same with two preparations at once, killed in the middle of both: 3 of 3; one of two that run at once fails or is cancelled and
  the other one ends as it would alone: 2 of 2. A director that was off during two whole blocks gives each a record with its
  reason and plays neither: 1 of 1.
- **SC-006**: pass (development run): (1) three blocks of 10 minutes play one after another and end with one sign-off; (2) a named
  show; (3) nothing counts as aired; (4) it goes on after a restart; `busy` (5) while the broadcast is on and (6) beside another
  run; (7) `off_air` when it cannot end inside the window; (8) status 400 for 7 blocks, for 4 minutes and for more than 2 hours: 8
  of 8.
- **SC-026**: pass (pause): (1) the entry on air ends as `played`, and nothing of the broadcast airs after it; (2) no preparation
  of a block and no download of the stock starts; (3) the reply says that an entry still plays, and a later call that nothing
  runs; (4) a development run then plays; (5) after a restart the broadcast is still paused, and an unfinished preparation waits
  for the resume; (6) resume is `busy` during a development run; (7) after resume the block of that time goes on with what still
  fits, and the next one starts on time; (8) a block that passed has a record with the reason `paused`; (9) both routes refuse a
  remote address, no credential and the read-only token: 9 of 9. On the board one pause, one development run and one resume, with
  no change of a setting: 1 of 1.
- **SC-007**: pass (clean-up), after 40 simulated broadcast days: (1) 0 checkpoints of blocks that ended; (2) 0 files of ended
  blocks older than 7 days; (3) 0 unneeded speech files older than 30 days in both hosts; (4) 0 missing files that a kept
  record needs; (5) every pair clip and story is there; (6) the as-run log is complete: 6 of 6. Without Story 5, (5) counts
  the pair clips.
- **SC-008**: pass (Full day gate, simulated): 3 of 3 whole windows on a fake clock (enough new episodes; replays only; no new
  story in the feeds), each with 0 gaps over 10 seconds between an `ended` record and the next `started` record, 0 news items and
  0 NHK bulletins that a block had already played, at most 20 requests to any host on any UTC day, every block from 60 seconds
  before to 10 seconds after its planned start, the ident first in every block, and one sign-off, at most 60 seconds before the
  end.
- **SC-009**: pass (faults of the Full day gate): (1) a preparation ends with an error; (2) one reaches its time limit; (3) one is
  ready 20 minutes late; (4) the director restarts in the middle of an episode; (5) it restarts in the middle of a preparation;
  (6) the sink is gone for 20 minutes; (7) an episode file does not play; (8) the speech host does not answer for 2 hours; (9) the
  writer host does not answer and there is no new NHK bulletin; (10) the archive and the pool of pairs are empty: 10 of 10 filled,
  or logged with a reason, and the block after the fault starts on time.
- **SC-010**: pass (fill): (1) the episode that aired longest ago comes first, also when the block does not name its show; (2)
  one that does not fit is passed over for the next one; (3) one that has not aired only when no aired one fits; (4) a story
  when no episode fits; (5) pairs, down to one; (6) pairs first while a block is late, which then starts after one piece; (7)
  0 requests; (8) records marked as fill and counted as aired; (9) a link that cannot be spoken is left out; (10) no synthetic
  voice in a block before its ident has played, the sign-off included; (11) a damaged file is passed over; (12) a story of 6
  minutes does not bridge a late block; (13) a story starts no third time on one day; (14) an ident that plays only at the
  third try is followed by the news of the block, and the links air again: 14 of 14. When the terms of FR-044 forbid the
  stories, (4), (12) and (13) do not apply: 11 of 11.
- **SC-011**: pass (logs), from the counted reads of the windows of SC-008: at most 1 complete read of each log after a start and 0
  later: 3 of 3. On the director board a start with the logs of a simulated year is ready to play within 60 seconds: 3 of 3.
- **SC-012**: pass (stock in the broadcast): (1) a download runs while a block is on air; (2) none while a preparation runs, never
  two at once; (3) it stops at the hours and (4) at the number a day; (5) the show with the fewest covered blocks comes first; (6)
  an episode that waits for its repeat is not removed; (7) a download that hangs delays no entry and no preparation: 7 of 7.
- **SC-013**: pass (news): (1) an aired item is not chosen; (2) nor a reserved one; (3) nor one that a check dropped, with 0 calls
  of the writer for it; (4) nor a dropped headline from Japanese; (5) an item lost to a failure of the writer is chosen again; (6)
  with no item the newest NHK bulletin airs; (7) one that has aired does not; (8) the last good bulletin with an aired item does
  not air, and (9) one without does; (10) with nothing new the block airs without news; (11) with an index that cannot be written
  the bulletin and its headlines from Japanese air: 11 of 11.
- **SC-014**: pass (NHK fetches): (1) one before each of four news blocks; (2) none again after a failure before the next one; (3)
  none while its host is on hold; (4) with four downloads and robots.txt at most 20 requests that day: 4 of 4.
- **SC-015**: pass (page and display): the page shows (1) the block on air, (2) every block of the day with its state, (3)
  run-time fill, (4) the next start before the first and (5) after the last block, (6) that no broadcast is planned; the display
  shows (7) the first entry of a new block within 500 ms and (8) the next start in local time when idle; (9) both mark a repeat
  and (10) say that the broadcast is paused: 10 of 10.
- **SC-016**: pass (newsroom status): 16 of 16 personas go from `waiting` to `working` to `done` in a recorded day, with the
  counts of M10 FR-019 and FR-036; with one block on air and one in preparation the block of every persona is right at 5 of 5
  moments; the start of a preparation leaves state and count of the Programme Engineer unchanged: 1 of 1; two clients get the same
  changes: 1 of 1; 0 fetched texts in the streams.
- **SC-017**: pass (routes and credentials): the audio output agent refuses no credential, a wrong token, the control token, the
  page token, the read-only token and its own token in a URL: 6 of 6; its token is refused on every route of the radio that needs
  a credential, 0 exceptions; the status route refuses a remote address, no credential, the sign-in cookie and the read-only
  token: 4 of 4; the MCP endpoint and the two mute routes of the director are gone: 3 of 3; the token stops start-up when it is
  missing or too short for the agent, and missing or equal to the control token for the display: 4 of 4; accepted requests of the
  LAN page, the newsroom page and the stream write 0 "refused" lines; the ninth client reads that all places are taken: 1 of 1; 0
  secrets in logs.
- **SC-018**: pass (mute, Full day gate, on the board): (1) mute in the middle of an entry silences it at once, and its records
  are those of a played entry; (2) unmute brings the sound back in the middle of an entry; (3) mute lasts over a change of block
  and a restart of the director; (4) the set time ends it; (5) a set time that passed while the agent did not run ends it at the
  next start; (6) with another default sink nothing changes and the call says so: 6 of 6. The set time is a few minutes ahead, not
  a day. In the build of Story 1, on a fake sink, a mute lasts over a change of block and ends with the broadcast day: 2 of 2.
- **SC-019**: pass (audio output agent): (1) a new level is heard in the middle of an entry; (2) a level of -1 or 101 is refused;
  (3) the state gives level, mute and device; (4) mute and level last over a restart of the agent; (5) without the device the
  state says so; (6) a set time that passed without the device is made up; (7) the speaker is still muted when the device comes
  back before that time; (8) the agent offers exactly four tools and opens no audio stream; (9) the display shows a change of mute
  within 1 second: 9 of 9. The running orders and as-run records of a simulated window are the same with the agent, without it,
  with one that stops and with one that hangs: 3 of 3; the display then shows the entry and no button: 1 of 1; the director makes
  0 changes of mute or level.
- **SC-020**: pass (Full day gate, on the board), development runs count: 6 of 6 short blocks play in a row, with 1 planned
  restart in the middle of a block; the next `started` record comes within 60 seconds of the stop command; the next
  block starts on time; every entry but the cut one is `played`, also those that play while speech is made: 0 failed. An entry that no
  longer fits before the end of its block is `skipped`, `hard_out`, and does not count as failed (clarified 2027-01-01, after the test).
- **SC-021**: pass (stories): the terms are recorded: 1 of 1. If they allow the use: every stored story has all fields of FR-045, 0
  exceptions; (1) a redirect that robots.txt disallows gets no request; (2) a damaged file and (3) a missing title are left out; (4)
  the loudness is that of the pair clips; (5) the radio sends 0 requests to the host; (6) a story airs as fill with its
  announcement on the board: 6 of 6; 0 story files are tracked.
- **SC-022**: pass (cards): 16 of 16 pass the card check; the new and the changed ones have 0 false limits by a review against the
  grounding and the code; a search of the product code finds 0 period names outside the card files.
- **SC-023**: pass (records): a running order, an as-run log, an item store, an episode store with its archive, a fetch state and
  a pool of pairs of the M10 build are read: 6 of 6; a news item, a pair and an episode that aired under M10 count as aired: 3 of
  3; the ids of a day's blocks sort in the order of air, and none has the form of an earlier id: 0 exceptions.
- **SC-024**: pass: the tests of M0 to M10 pass with no changed expectation except those that the plan lists, and
  `scripts/verify.sh` passes with no board, audio device or live model: 1 of 1.
- **SC-025**: pass: the documents of FR-052 describe M11: 9 of 9; the exit record holds the results, the carried topics, the
  memory left on the GPU board after the runs, and the process table (sessions against the plan of 8, range 6–11; late-task share;
  escaped defects): 4 of 4 parts. The session count and the memory set no pass limit.

## Assumptions

Defaults that this draft chose where lab-radio leaves the question open (§12, "M11 specification topics"):

- Planned starts are fixed and do not follow the block before, as the news times were fixed points in the period; a block starts
  up to 60 seconds early rather than after a silence (FR-002, FR-017).
- Two preparations can run at once, although one at a time would do for long blocks: overlapping runs are the MAF concept of the
  milestone, and a block may then be as short as half the preparation lead (FR-006, FR-010).
- The date of a broadcast day is the local one: the window lies inside one local day, but can span two UTC dates (FR-008).
- Fill is not part of a repeat (FR-004).
- A block of the second half is always a repeat, as lab-radio §3.7 "Broadcast day" says; each block is repeated at most once
  (FR-006).
- The NHK bulletin takes the place of the news; it does not follow a bulletin that has stories (FR-030).
- A pause lets the entry on air end, which can take as long as an episode; a restart of the director while it is paused cuts the
  entry at once. A pause has no time limit (FR-054).
- A development run goes on after a restart, so SC-020 tests the same recovery; it cannot be stopped by a call, hence its limit of
  2 hours (FR-016).
- Files of a block are kept 7 days, unused speech 30 days (FR-013). A story that bridges a late block has at most 5 minutes
  (FR-020).
- `history` has no replacement: the as-run log is a file on the board, and the status route shows the day (FR-037).
- Stories air on the room speaker only and are fill only; the timetable cannot name them (FR-033, FR-046).
- The first part keeps the present mute with a provisional end, so that the audio output agent can come in part 4 (FR-015).

Carried topics of the M10 exit record, and three of the M9 one:

| Topic | In M11 | Reason |
|---|---|---|
| `accepted-request-logged-as-refused`, `ninth-client-message` | yes, FR-043 | Story 4 changes the credentials and the page |
| `fresh-news-lost-with-phrase-index` | yes, FR-032 | Story 3 changes what airs in the news |
| `slow-stop-of-the-director` | in part, SC-020 | A stop is heard now; the 60 seconds count from the stop command. The cause stays open if they hold |
| `milestone-ids-in-comments` | yes, last phase | The constitution forbids them; no behaviour changes |
| `clip-redirect-robots` (M9) | yes, FR-045 | To fix before the next import run |
| `model-server-memory-over-time` (M9) | measured, SC-025 | Four bulletins a day mean more calls |
| `development-run-side-effects` (M9) | ends, FR-016 and FR-054 | No development run while the broadcast is on |
| `one-with-short-magnitude` | no | It departs from the numbers rule of lab-radio §3.4: bug extension |
| `title-case-copy` | no | Needs a change of the overlap rule of lab-radio §3.4 |
| `voice-waits-after-resume`, `page-other-readers` | no | Low; no part of M11 changes them |
| `fake-servers-real-time-limits` | no | Needs an amendment of the constitution |
| `site-role-listings` | no | Comes with the next update of the site |

Facts and limits:

- Internal lab measurement: a preparation without a download took about 40 seconds. In one recorded run the 21 gaps between two
  entries had a median of 0.5 seconds and a highest value of 3.0 seconds, the pause inside a pair. 5 pairs took 41 seconds, so the
  shortest fill is about 8 seconds. The pool has 1,251 pairs.
- The fit rule of M1 FR-029 (whole units) adds the play margin to every entry, so a piece of fill needs more room than its length.
  The plan sets the margin so that the shortest fill still fits into the 60 seconds of FR-017; SC-008 fails otherwise.
- The pairs return sooner than today: 5 in each of 14 blocks use the pool in about 18 days, pairs as fill not counted.
- Not verified, each with its check: how many hours of new episodes the archive holds now (SC-001, before the build); speech made
  while an episode plays, on the board (SC-020); the terms of the audio host of the stories (SC-021); the memory of a director
  that runs many blocks without a restart (research §9.11 found it flat for 6,000 small runs; SC-008 runs three whole windows in
  one process, native memory is not covered).
- The shows that passed their check state 840.3 hours, about 120 days at 7 hours of different episodes a day (lab-radio §3.7
  "Supply").
- An episode longer than its block never airs, so a show with long episodes needs a long block; the dry run shows it (FR-027).
- The Mainichi's own items fill about two bulletins a day (lab-radio §3.7 "News in the broadcast"), so NHK fills the others.
- The checks of the texts do not change, so their known limits and the error rate of the headlines from Japanese (28 %, accepted
  2026-12-28) hold for up to four bulletins a day.
- The Japanese of the stories is above N5–N4 (lab-radio §3.8 "Stories").
- No program holds all tokens, so none can check that all differ; the deployment guide says it, and the display program compares the
  two that it has (FR-041).
- No exit check waits for a broadcast day: whole windows run on a fake clock, and the board checks use short blocks.
- Estimate: 8 sessions, range 6–11, inferred, not measured: 6 (5–8) for parts 1 to 4 without the audio output agent (lab-radio §8),
  1 for the agent, 1 (0–2) for the stories. The first cut is the extra NHK fetches of FR-031 (lab-radio §8). A useful stop is after
  Story 2 and after each later story.
- Lab times are UTC (AGENTS.md 2.3).
