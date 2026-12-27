# Feature Specification: M8 Touch Display with Readings

**Feature Branch**: `feature/m8` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-26

**Status**: Draft

**Milestone**: M8 (display, stretch): no MAF concept; it serves the listener

**Gates touched**: Readings, M8 entry (lab-radio §9.2), passed 2026-12-26 with 0 of 20 sentences with a wrong
reading ([record](../../docs/experiments/2026-12-26-m8-readings.md)). The cases of K2, K4, K5 and K6 keep passing.

**Input**: User description: "M8 (touch display with readings), feature 009: while a sentence pair plays on the room
speaker, the touch display of the director board shows its Japanese with readings and its English, in step with the
sound, and a touch mutes the speaker."

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio"), §3.1 ("Learner"), §3.5
("Mute", "LAN trust rule"), §4.2 ("Readings"), §5.4 (`CueEvent`), §6, §8 (M8 row), §9.2 ("Readings, M8 entry") and §12
("display write path"). Research: [docs/research/lab-radio-research.md](../../docs/research/lab-radio-research.md) §5.6
and §10.5. M8 builds on the specifications of M0 ([001](../001-skeleton-speech-agent/spec.md)) to M7
([008](../008-question/spec.md)); an earlier requirement applies unchanged unless this specification says otherwise.

Not in M8: answering a question on the display and "Radio asks you"; volume; replay; starting a programme by touch;
Japanese speech synthesis; machine translation; a dictionary look-up or a quiz; levels per word; readings for news and
podcasts; readings on the LAN page; a second display or a display on another machine; AG-UI; a presence sensor; a
change on the GPU board; a MAF version change; non-stop radio; suspected defects, which go through the bug extension.

## Clarifications

### Session 2026-12-26

- Q: What is the display program? → A: a .NET application that draws on the screen itself, without a desktop; no browser, no terminal.
- Q: How does the state arrive? → A: the display asks for the whole present state every 250 ms.
- Q: What moves the cue, and what is the limit? → A: the `started` record; the entry is drawn at most 500 ms after the time of that record. A lead-in counts as part of its entry.
- Q: When does the English appear? → A: with the English entry, from the running order. In a segment that airs in Japanese only, the English of the pool shows when the Japanese entry has ended.
- Q: Where do the readings of an entry come from? → A: the pool, by pair id, once per cue, and only when its Japanese is the text of the running order.
- Q: What form have the readings? → A: a list of parts, each a text and an optional reading in hiragana.
- Q: How is a word without a clean split shown? → A: kanji that stand together in a word are one part with one reading; no match with the kana, or more than one, gives no reading.
- Q: What happens to the two classes that the analyser gets wrong as a rule? → A: a closed table gives the certain readings; every other word of the classes gets none.
- Q: Which model judges, and does a new run judge again? → A: one local model, Gemma 4 12B in the evidence, chosen by settings; only new, changed and not judged sentences, or all when a version changed.
- Q: What does one doubtful word do to its sentence? → A: only that word has no reading; it carries no mark.
- Q: What do other entries show? → A: news and phrases their whole text (one that does not fit: Session 2026-12-27); a podcast its show credit and episode title; a kana-only sentence shows as it is.
- Q: When does the mute button show? → A: when a mute is possible (from the start of a preparation to the end of the programme) or mute is on.
- Q: What does a failed touch show? → A: the button is closed until the reply or the time-out; then a short message and the state that the director last reported.
- Q: What happens without the director, the screen or the touch panel? → A: "No connection to the radio" after the time-out; without a screen or panel the program ends and its unit starts it again.
- Q: What does the idle screen show? → A: the station name and the next scheduled start, also after today's programme; always on, dark, no clock and no health sign.
- Q: Where do the readings live, and who is credited? → A: in the state root with the pool, never committed; the dictionary notice beside them; the display reply adds "readings added" to the credit; the stored credit does not change.
- Q: Do the readings go on the LAN page? → A: no.
- Q: A touch display can be a sound device; what if the default sink is not the sink of playout? → A: the director checks this before it changes the sink, and answers `sink_control_failed`; a board check covers a plug-in and a reboot.
- Q: What shows that the filter of the import works? → A: beside the exit sample, the 9 mistakes that the gate record found are not shown.
- Q: How are digits before a counter read? → A: digits carry no reading; the counter has its own when it is certain. Numerals in kanji and their counter are one part.
- Q: Which checks were missing? → A: screen sizes and contrast, notice and credit, replug, lost director, a change over MCP, the bound on requests, old and new pools, and a normal import run after the readings: one counted case each.
- Q: Which changes of the sink does the check of the default sink cover? → A: every one, the automatic ones too; a check that fails counts as a failed command, and an automatic change is tried again at the next entry boundary.
- Q: What English does a Japanese-only segment show when the pool has no equal Japanese? → A: none, the same rule as for the readings.
- Q: What does the idle screen show after the start time, before the first entry? → A: today's start, until the first `started` record or the end of the programme.
- Q: Is the correction of the research document counted? → A: yes, it is the sixth document of SC-016.
- Q: Do the clauses on traces, polling, the state root, the analyser and a missing screen get a count? → A: yes, one case each in SC-017.
- Q: Which times are settings? → A: the time-out of a request to the director, a sixth required setting; it is the limit of a touch and of the lost connection. The 250 ms of FR-013 and the 5 s of a message are fixed.
- Q: Which screen wins when a touch has no reply and the director is lost? → A: the lost connection; no button and no message.
- Q: Which changes of the sink with a wrong default sink are counted? → A: also the mute applied again before an entry, the change at start-up, and a default sink that cannot be read.
- Q: Which rows of the closed table are certain? → A: a reading before a counter only for the counters and contexts that
  the table names, the same for 一人 and 二人; the rest is held back.
- Q: Are readings kept when a pair gets another recording? → A: yes, by pair id and equal sentence.
- Q: Can the running order of the programme on air be unreadable for the display? → A: no; the cue comes from the running
  order that playout holds, so that edge case is removed.
- Q: Does the display program export telemetry over OTLP? → A: no; it is a client program that serves nothing, not a
  host; it logs to its standard output.
- Q: What do the 4 mm and 5 mm of a text measure? → A: the font size.
- Q: How does the display program end when a well-formed output is not found, and when no font has Japanese? → A: the
  first counts as an absent screen (the unit starts it again); the second ends with 78, because a restart does not help.
- Q: And when the import ends before the new recording is stored? → A: the pair has left the pool and counts as new; the
  next readings run judges it.

### Session 2026-12-27

- Q: Does the 500 ms limit count while the display is away? → A: no; it counts only while the display runs and is
  connected. The exit check leaves out and lists the entries that start during its own stop or replug.
- Q: What shows when a text does not fit whole at the least size? → A: it is cut at its end with "…"; the voice still
  speaks all of it.
- Q: Does a refusal, an error status or a reply that cannot be read count as no answer? → A: yes; the lost connection
  shows after the time-out, and the display logs the reason.
- Q: What does a touch show whose outcome changes nothing? → A: the state that the director reports, no message.
- Q: Is a number word that the analyser gives as one word a number with a counter? → A: no; it is an ordinary word, and
  the judge checks its reading; the exceptions are in the next answer.
- Q: What of a word with two common readings that the judge does not tell apart? → A: 十分, 人気, 一月 and 何分 get no
  reading until a dictionary settles them.
- Q: Is 月 after a digit always がつ? → A: no; before あたり, ごと, ぶん and similar words it gets no reading.
- Q: How does the log tell a wrong default sink from a failed command? → A: by one warning line more, before the error
  line of M4.
- Q: Does anything check the rows of the closed table before the run over the pool? → A: yes; two models look at each
  row once, with an example sentence. A row can then only be removed or narrowed.
- Q: In which time does the idle screen show the next start? → A: in the local time of the programme, as the spoken date
  line has the local date; without a zone name.
- Q: How often does the display ask while the connection counts as lost? → A: every 5 s, so that a director that refuses
  does not log each refusal four times a second.
- Q: What happens when the model server goes away in the middle of a readings run? → A: the run ends; the sentences not
  yet done stay as they are, and the next run does them.

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker and the touch display) and the **operator**
(runs the import, deploys, controls the radio over MCP).

### User Story 1 - Every Japanese sentence has checked readings (Priority: P1)

The operator runs the offline import over the present pair pool. Each kanji word of each Japanese sentence gets its
reading in hiragana, set over the kanji that it belongs to. A reading that is doubtful is left out and the reason is
recorded; the sentence stays in the pool and on air.

**Why this priority**: without checked readings the display teaches wrong ones, or shows none.

**Independent Test**: run the import on a copy of the pool with a fake judge, and compare the pool before and after:
same pairs, same clips, readings added; run it again and see that nothing is judged twice.

**Acceptance Scenarios**:

1. **Given** a pool without readings, **When** the import adds them, **Then** no clip is requested, no other field of a
   record changes, and each word with a kanji has a reading or a recorded reason.
2. **Given** a word that mixes kanji and kana, **When** its reading is set, **Then** only the kanji carry a reading and
   the parts put together are exactly the sentence.
3. **Given** a reading that the judge rejects, that cannot be aligned or that a rule holds back, **When** the pool is
   written, **Then** that word has no reading and the pair can still be chosen for a programme.
4. **Given** a pool with readings, **When** the import runs again with the same inputs, **Then** the judge is asked
   for nothing.
5. **Given** a pool, a running order or an as-run log that an earlier build wrote, **When** the new build reads it,
   **Then** it is read as before.

---

### User Story 2 - The display follows the programme (Priority: P1)

The listener persona hears a sentence pair and sees its Japanese with readings, then its English when the English
sentence plays, and the credit. For any other entry the display shows its text or title and its credit. With no
programme it shows a quiet idle screen with the next start.

**Why this priority**: it is the milestone: text in step with the sound.

**Independent Test**: play a programme with a fake player on a fake clock and read the state of the display after each
entry; then play one programme on the director board and compare the log of the display with the as-run log.

**Acceptance Scenarios**:

1. **Given** a programme on air, **When** an entry starts, **Then** the display shows that entry within the limit of
   FR-017.
2. **Given** a Japanese entry of a pair, **When** it plays, **Then** the display shows the Japanese with its readings
   and not yet the English; **When** the English entry plays, **Then** the English is added and both stay until the next
   entry. In a segment that airs in Japanese only, the English is added when the Japanese entry has ended.
3. **Given** a pair whose sentence in the pool differs from the running order, **When** it plays, **Then** the display
   shows the Japanese of the running order without readings.
4. **Given** a display program that is started in the middle of an entry, **When** it is ready, **Then** it shows that
   entry without a touch.
5. **Given** no programme on air, **When** the display is on, **Then** it shows the idle screen with the next start.

---

### User Story 3 - A touch mutes the room speaker (Priority: P2)

The listener persona touches one button and the room speaker is silent at once; another touch brings the sound back,
also in the middle of an entry. The button always shows the state that the director reports.

**Why this priority**: mute works over MCP since M4; the button makes it usable in the room.

**Independent Test**: with a fake sink, touch mute and unmute and read the sink; mute over MCP and read the button.

**Acceptance Scenarios**:

1. **Given** a programme on air, **When** the button is touched, **Then** the default sink is muted and the button
   offers unmute; the programme plays on.
2. **Given** mute turned on over MCP, **When** the display gets the next state, **Then** the button offers unmute.
3. **Given** a sink command that fails, or a default sink that is not the sink of playout, **When** the button is
   touched, **Then** the display says so and the button shows the state that did not change.
4. **Given** the idle screen, **When** a programme is in preparation or mute is still on, **Then** the button is there
   and works; **When** neither is so, **Then** there is no button.

---

### User Story 4 - The radio does not notice the display (Priority: P2)

The listener persona hears the same programme whether the display is there, absent, slow, stopped or broken.

**Why this priority**: the radio is for listening; the display is an extra.

**Independent Test**: play the same programme without a display, with a slow one and with one that stops, and compare
the running orders and the as-run logs.

**Acceptance Scenarios**:

1. **Given** a display that is absent, stopped or reads slowly, **When** a programme is prepared and aired, **Then** its
   running order and its as-run log are those of a run without a display.
2. **Given** a caller without the control token or from another machine, **When** it calls a display route, **Then** it
   is refused and nothing changes.
3. **Given** a display that lost the director, **When** the director answers again, **Then** the display shows the
   present entry by itself.
4. **Given** a touch display that was unplugged, **When** it is plugged in again, **Then** the picture returns without
   a command on the board.

### Edge Cases

- A sentence in kana only, or a word without a reading: the text shows as it is, with no mark (FR-014).
- A word that has kanji and an irregular reading for the whole word (今日, 大人): one part with one reading (FR-003).
- Kana inside a word that can match the reading in more than one place: the word gets no reading (FR-003).
- A text of the longest news item, or a long title: it is wrapped and made smaller, and cut at its end with
  "…" only when it does not fit at the least size (FR-015).
- The gap between two entries, and a probe of the sink between two units: the last entry stays (FR-012).
- The lead-in before the first entry or after an idle gap: the entry shows while it is still silent (FR-012).
- The probe before the first entry: the idle screen stays (FR-012).
- A skipped entry or unit: the display never shows it (FR-012).
- The host crashes in the middle of an entry and starts again: the display shows what plays after the resume (FR-012).
- A touch without a reply while the director is lost: the lost connection shows, not the message (FR-019).
- Two touches in quick succession: the second is taken only after the reply to the first (FR-019).
- The mute file cannot be saved: the display shows the changed state, as MCP reports it (FR-019).
- The display program starts before the director: it shows the lost connection and keeps asking (FR-016).
- It starts without a screen or a touch panel, or loses one: it ends and its unit starts it again (FR-021).
- An unmute at the end of the programme that fails: as in M4; the display shows what the director reports (FR-018).

## Requirements *(mandatory)*

### Functional Requirements

Readings at import:

- **FR-001**: The offline import MUST give the Japanese sentence of each pair its readings, as data in the pool record.
  A morphological analyser MUST propose the written reading (読み) of each word, never the pronunciation (発音). The import
  MUST be able to do this on an existing pool with no request to the clip source and no change of another field. The
  analyser and its dictionary run only at import; no host of the radio and not the display program loads them.
- **FR-002**: The sentence MUST be stored as a list of parts in order. A part has a text and an optional reading in
  hiragana. The texts put together MUST be exactly the sentence. A part with a reading MUST hold at least one kanji and
  no kana. The spoken Japanese and the sentence text MUST NOT change.
- **FR-003**: The reading of a word MUST be set over its kanji only: kana of the word that the reading repeats is a part
  without a reading. Kanji that stand together in one word are one part with one reading, so an irregular reading of a
  whole word is never split. When the kana of the word do not match the reading, or match it in more than one way, the
  word MUST get no reading, reason `not_aligned`. Digits never carry a reading. A number in kanji and its counter are
  one part with one reading, also when the analyser gives them as two words.
- **FR-004**: Code MUST handle the two classes that the analyser gets wrong as a rule (gate record, section 3): the word
  何 read alone, and a number with a counter. A closed table MUST give the readings that are certain, among them 月 after
  a digit (not before a word such as あたり, where it can be ひとつき), 何 as なん before です and の and as なに before を, が, か and も, and, only for the counters and in the contexts that
  the table names, 一人, 二人 and 何 before a counter; the plan lists the table, and a row with a known exception is not in
  it. A reading of the analyser for any other word of the two classes MUST NOT be used: the word gets no reading, reason
  `held_back`. The words 十分, 人気, 一月 and 何分 have two common readings that the judge does not tell apart: each gets
  no reading, reason `held_back`, when the analyser gives it as one word; split, the table has no row for it either. Any other number word that the analyser
  gives as one word (一つ) is in neither class: it is judged as an ordinary word (FR-005).
- **FR-005**: A local model on the workstation, chosen by settings, MUST judge each sentence that has a reading from the
  analyser. A word is rejected when the model marks it wrong and names another reading than the given one; it then has
  no reading, reason `judged_wrong`. The reading that the model names MUST NOT be used. A word without a reading from
  the analyser has the reason `no_reading`. A sentence for which the model gives no valid answer after one more try MUST
  stay without readings, reason `not_judged`, and the next run tries it again.
- **FR-006**: For each sentence the import log MUST record the versions of the analyser, dictionary, rules, prompt and
  model, and the reason of each word without a reading. A new run MUST judge only sentences that are new, that changed,
  that have the reason `not_judged`, or whose recorded versions differ. An interrupted run MUST lose at most the
  sentence in work. A run whose model server can no longer be reached MUST end and leave the sentences that it has not
  done as they are.
- **FR-007**: The readings MUST stay in the state root with the pool and are never committed. The notice of the
  dictionary MUST be stored beside them. The stored credit of a pair MUST NOT change; the display reply MUST add
  "readings added" to the credit of a pair whose readings it gives. An import run that adds or refreshes pairs MUST keep
  the readings of a pair whose sentence did not change, also when its recording changed. A pair whose new recording is
  not stored in that run has left the pool and counts as new.

Records:

- **FR-008**: The readings MUST be an optional field of `PairRecord`. A pool, a running order and an as-run log of M2 to
  M7 MUST stay readable, a pool with readings MUST stay readable for the M7 build, and the choice of pairs MUST NOT
  depend on readings; a line of the pool that does not parse is skipped, as before, also when its readings are the
  reason. The running order and the as-run log MUST NOT change.

Cue and display routes:

- **FR-009**: The director host MUST give the display the present state on request: the phase (on air or idle), the cue
  (`CueEvent`: programme id, entry index, start time), the content of that entry, the mute state, whether a mute is
  possible, and the next start when idle. One reply MUST be consistent: the content is that of its cue.
- **FR-010**: The display routes MUST need the control token and MUST refuse a remote address that is not loopback, each
  before anything is read or changed. They are: read the state, mute, unmute. No token and no text of an entry may
  appear in a URL, a log, a trace or a process argument.
- **FR-011**: The content of an entry MUST come from the running order: kind, text and credit; only the English of a
  segment that airs in Japanese only comes from the pool (FR-014). The readings MUST come from the pool by pair id, once
  per cue, and only when the Japanese in the pool is exactly the text of the running order; else the Japanese MUST be
  given without readings. The running order is the one that playout holds. A pool that cannot be read MUST NOT reach
  playout.
- **FR-012**: The cue MUST move to an entry when its `started` record is written and the entry goes to the player, and
  its start time MUST be the time of that record. It MUST stay through a gap and a probe until the next entry starts,
  and end with the programme. Before the first `started` record there is no cue. An entry that is skipped never gets
  one. After a resume the cue follows the entries that play.
- **FR-013**: The display MUST be a program of its own on the director board, with its own unit, that draws on the
  screen without a desktop. It MUST ask the director for the state every 250 ms over the display routes, one request at
  a time, and every 5 s while the lost connection of FR-016 shows. It MUST NOT read the state root.
- **FR-014**: For a pair it MUST show the Japanese with each reading above its kanji and the credit while the Japanese
  sentence plays, add the English when the English entry plays, and keep both until the next entry. In a segment that
  airs in Japanese only, the English of the pool MUST be added when the Japanese entry has ended, and only when the
  Japanese in the pool is the text of the running order. Before that moment the English MUST NOT be in the reply. A part
  without a reading shows without any mark. Japanese MUST be drawn with Japanese glyph forms.
- **FR-015**: For any other entry it MUST show the text, or the title of an episode, and the credit if there is one. A
  text MUST be shown whole: wrapped, and smaller when it is long, but not smaller than the least size of FR-020. Any
  text, that of a pair too, that does not fit at the least size MUST be cut at its end with "…", never inside a part
  with a reading; the reply of the director carries it whole.
- **FR-016**: With no programme on air it MUST show a dark idle screen, always on, with the name of the station and the
  next scheduled start as date and time to the minute, in the time zone of the programme, without a zone name: today's until its programme has a `started` record or
  has ended, also by a skip, else that of the next day, also before the first programme. It shows no clock and no health
  sign. When the director gives no answer for the time-out of FR-023, it MUST show "No connection to the radio", no
  button and no entry, and MUST go back to the present state by itself when the director answers. A refusal, an error
  status and a reply that cannot be read count as no answer to a request for the state, and as no reply to a touch,
  except the failed sink control of FR-019; the display MUST log the reason, once per loss, without the
  token and without a text.
- **FR-017**: An entry that starts while the display runs and is connected MUST be on the screen at most 500 ms after
  the start time of its cue. The display MUST log, for each entry, the programme id, the entry index and the time at
  which it was drawn, on the clock of the same machine, and no text.

Touch:

- **FR-018**: The display MUST have one button. It mutes and unmutes the room speaker with the meaning of M4: the same
  outcomes, states and end of mute. It MUST show when a mute is possible or mute is on, on the idle screen too, and only
  then. It MUST show the state that the director reports, also after a change over MCP, within 1 s of that change.
- **FR-019**: After a touch the button MUST take no further touch until the reply or the time-out of FR-023. When the
  sink control fails or no reply comes, the display MUST show a short message for 5 s and the last state that the
  director reported; a change that comes late shows with the next state. A change that worked but was not saved
  (`state_not_saved`) counts as a change, without a message. An outcome that changes nothing (`already_muted`,
  `not_muted`, `nothing_to_mute`) shows the reported state, without a message. The lost connection of FR-016 wins over the message and the
  button. The display never shows a state that it only expects.
- **FR-020**: The button MUST be at least 15 mm high and wide on the screen; text and button MUST have a contrast of at
  least 4.5 to 1; the font size of the readings is at least 4 mm and of all other text at least 5 mm, by a scale that is
  a setting.

Operation:

- **FR-021**: When the screen or the touch panel is absent at the start or gets lost, the display program MUST end with
  an exit code on which its unit starts it again, and the picture MUST be back within 60 s of a replug without a command
  on the board. It MUST choose the output and the touch panel by settings, never by a number that a replug can change. A
  well-formed output that is not found counts as an absent screen.
- **FR-022**: A display that is absent, slow, stopped or broken MUST NOT delay, change or end a preparation or a
  programme. A display request MUST hold no lock that playout needs while it reads files, and the number of requests
  that are served at once MUST be bounded.
- **FR-023**: The address of the director, the control token, the output, the touch panel, the text size and the
  time-out of a request to the director (1 to 10 s) MUST be settings of the display program from its environment. All
  six are required. A missing or invalid value MUST end start-up with exit code 78 and name the key, never the value.
  The address MUST be a loopback address. A machine without a font for Japanese MUST also end start-up with 78.
- **FR-024**: The display program and the display routes MUST follow the present rules for logs and traces (M0,
  AGENTS.md rule 10). The display program is a client, not a host: it serves nothing and logs to its standard output,
  without OTLP. The regular state request MUST NOT add a span or a log line each time.
- **FR-025**: `dotnet test` MUST need no board, no display, no audio device and no live model.

Changes to earlier requirements:

- **FR-026**: Before every change of the sink's mute, by a call or by itself, the director MUST check that the default
  sink is the sink that playout uses. When it is not, or cannot be read, the sink MUST NOT be changed and the check
  counts as a failed command of M4: a call answers `sink_control_failed`, and a change by itself gives one error line
  and is tried again at the next entry boundary. A failed check MUST also give one warning line before the error line,
  which says that the default sink is another one or cannot be read, and names no sink. A director without a sink has
  nothing to check. This adds to M4; its
  other rules stay.
- **FR-027**: lab-radio is corrected: §3.5 "Mute" (the check of FR-026), §4.2 "Readings" (the rule in code and the
  judge), §5.2 (display component), §5.4 (`PairRecord`, `CueEvent`), §6, §7.1 (new packages), §9.2 (the readings gate,
  passed), §11.3 (the named change in the credit) and §12 ("display write path", decided). The research document, §5.6, is corrected: the notices of the
  dictionary have a part of the UniDic Consortium.

### Key Entities

- **Reading part** (new): a piece of the Japanese sentence and, over kanji, its reading in hiragana.
- **PairRecord** (extended): the optional list of parts.
- **Reading log record** (new, import log): pair, versions, and the reason of each word without a reading.
- **CueEvent** (new): programme id, entry index and start time of the entry that plays.
- **Display state** (new): phase, cue, content, mute state, whether a mute is possible, and next start, in one reply.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (readings gate, entry): at most 2 of 20 sentences with a wrong reading. Passed 2026-12-26: 0 of 20.
- **SC-002**: pass (import): every word with a kanji of every pair of the pool has a reading or a recorded reason; the
  parts of every sentence put together are the sentence; 0 requests to the clip source; 0 other fields changed; a second
  run asks the judge 0 times; the notice of the dictionary lies beside the pool.
- **SC-003**: pass (shown readings): of 20 sentences with at least one shown reading from the finished pool, picked by a
  rule that is pinned before the run and that leaves out every sentence of the gate record and, when the check is
  repeated after a fix, every sentence judged before (all that are left when they are fewer than 20), at most 2 have a wrong one.
  Of the 9 mistakes that the gate record names (8 in its sample of 150, one more counter in the sentences of section 2)
  0 are shown.
- **SC-004**: pass (alignment), each with its expected parts: (1) one kanji; (2) kanji only, two or more; (3) kanji and
  then kana; (4) kana and then kanji; (5) kana between kanji; (6) kana at both ends; (7) katakana and kanji in one word;
  (8) a digit before a kanji; (9) the repetition mark 々; (10) the same kanji twice in a sentence with two readings; (11)
  an irregular reading of a whole word; (12) the same kana in the reading of the kanji and after it, one way to match;
  (13) more than one way to match: no reading; (14) kana that do not match: no reading; (15) a kana-only sentence; (16)
  punctuation and Latin letters: 16 of 16.
- **SC-005**: pass (rules), each with its own test: every row of the closed table of FR-004 gives its reading, and 3
  words of each class that are not in the table get none; a number word that the analyser gives as one word keeps its
  reading for the judge, but the four words that FR-004 names get none. Before the run over the pool, two models have each looked at every row once with an example
  sentence, and each row that one of them doubts is removed or narrowed; a row that FR-004 names goes to a decision
  first.
- **SC-006**: pass (judge), with a fake model: (1) accepted; (2) wrong with another reading; (3) wrong with the same
  reading: kept; (4) an answer that is not valid, twice; (5) no answer; (6) a run that is interrupted and goes on; (7) a
  changed version judges again; (8) an unchanged one does not: 8 of 8.
- **SC-007**: pass (records): (1) a pool without readings, (2) a running order and (3) an as-run log, each in the forms
  that M2 to M7 wrote, are read with 0 changes; (4) the same programme id picks the same pairs with and without
  readings; (5) the record of the M7 build reads a pool with readings; (6) a normal import run keeps the readings of
  every pair whose sentence did not change, also when its recording changed: 6 of 6.
- **SC-008**: pass (trust): each of the 3 display routes refuses a missing token, a wrong token and a remote address
  that is not loopback, with no change: 9 of 9; 0 secrets and 0 entry texts in logs, traces, URLs and process arguments.
- **SC-009**: pass (cue), on a fake clock: the display state follows (1) every entry of a full programme with news,
  pairs and podcast; (2) a skipped unit; (3) a hard out; (4) a resume after a crash in a phrase; (5) a resume after a
  crash in a Japanese sentence; (6) a gap and the lead-in; (7) the end of the programme; (8) a programme-level skip; (9)
  a display that starts in the middle of an entry; (10) a director that is lost and returns; (11) a probe between two
  units: 11 of 11.
- **SC-010**: pass (content): (1) a pair with readings; (2) a kana-only sentence; (3) a word without a reading; (4) a
  text that differs from the pool; (5) a pair that is not in the pool; (6) a pool that cannot be read; (7) news; (8) an
  episode; (9) a phrase without credit; (10) idle before today's programme; (11) idle before the first programme; (12)
  idle after today's programme and (13) on a skipped day: the start of the next day; (14) a long
  news text: whole when it fits at the least size, and the longest permitted one cut at its end with "…"; (15) the English of a Japanese-only segment, after its entry and not before; (16) none when the
  pool has another Japanese; (17) the credit with the named change; (18) idle after the start time with no entry yet:
  today's start: 18 of 18.
- **SC-011**: pass (touch): mute, unmute, mute over MCP, unmute over MCP, a sink command that fails, a file that cannot
  be saved, a reply that does not come, a second touch before the reply, the end of the programme while mute is on, no
  programme, a preparation in progress, mute still on with no programme, and a default sink that is not the sink of
  playout (over the display, over MCP, at the unmute by itself, at the mute applied again before an entry, and at
  start-up; a change by itself is tried again at the next entry boundary), a default sink that cannot be read (each of
  these six with its warning line), and a touch whose outcome changes nothing: 19 of 19.
- **SC-012**: pass (isolation): with the display absent, stopped in the middle of an entry, and reading slowly, the
  running order and the as-run log are the same as without it: 3 of 3.
- **SC-013**: pass (settings): each required setting of the display missing and each setting invalid ends start-up with
  exit code 78, names the key and does not show the value: 12 of 12.
- **SC-014**: pass (director board, one full programme): every played entry is drawn at most 500 ms after its start,
  from the log of the display against the as-run log, without the entries that start during the stop or the replug of
  this check, each listed in the exit record; 5 of 5 pairs show the text and the readings of the pool; mute and
  unmute by touch change the sink within 1 s of the touch: 2 of 2; the display unit is stopped and started in the middle
  of the programme and shows the present entry at most 15 s after its start; the programme reaches its sign-off with
  every entry `played`; the touch display is unplugged and plugged in once and the picture is back within 60 s: 1 of 1;
  after that replug and after a reboot the default sink is the sink of playout: 2 of 2.
- **SC-015**: pass: the tests of M0 to M7 pass with no changed expectation except those that the plan lists, and
  `scripts/verify.sh` passes with no board, display, audio device or live model: 1 of 1.
- **SC-016**: pass: lab-radio, `deploy/README.md`, `deploy/labradio.env.example`, `THIRD-PARTY-NOTICES.md` and the
  README status describe M8, and the research document is corrected: 6 of 6; the exit record holds the results, the
  carried bugs and topics, and the process table (sessions against the plan of 3, range 2–3; late-task share; escaped
  defects): 3 of 3 parts. The session count sets no pass limit.
- **SC-017**: pass (limits and clauses), on a fake clock where time counts: (1) the lost connection shows after the
  time-out, also when each reply is a refusal, an error status or not readable, with one log line per loss; (2) the button shows a change over MCP within 1 s; (3) display requests above the bound are refused and
  playout goes on; (4) state requests add no span and no log line; (5) the display asks every 250 ms, one request at a
  time, and every 5 s while the connection is lost; (6) the display program has no setting for the state root and reads nothing from it; (7) no host of the radio
  and not the display program references the analyser or its dictionary; the display program ends with an exit code on
  which its unit restarts (8) without a screen and (9) without a touch panel: 9 of 9.
- **SC-018**: pass (screen), computed from the layout at two scales: the size of the button, of the readings and of the
  other text, the contrast, and the Japanese glyph forms: 10 of 10.

## Assumptions

- A browser would need a compositor and a way to send the token when it opens a page; that is why the display is a .NET
  application. Its packages are checked in the plan.
- The display and the director run on the same machine, so one clock measures FR-017.
- Internal lab measurement, 2026-12-26 (gate record): the analyser is wrong in 8 of 150 sentences; the rules of FR-004
  are expected to cover 6 of the 8; Gemma 4 12B found the other 2 and rejected 0 of 40 right sentences. SC-003 checks
  both.
- A picture and a touch without a desktop, and the return of the picture after a replug, are not yet checked on the
  director board; the first board check of the implementation verifies picture and touch, before the screen is built on
  them; SC-014 verifies the replug.
- Only the director board changes. The import runs on the workstation.
- The next daily programme is the only next start that the display knows; a development run has none.
- Contingency: M8 is the stretch milestone. A useful stop is after User Story 2, with mute still over MCP. A cut is
  decided separately.
- Lab times in tracked files are written in UTC (AGENTS.md 2.3); the local time of FR-016 exists only at run time.
