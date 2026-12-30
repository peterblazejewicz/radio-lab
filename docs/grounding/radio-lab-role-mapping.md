# 1940s Radio Newsroom to `radio-lab` Role Mapping

| | |
|---|---|
| Version | 3.1.0 |
| Date | 2026-12-30 |
| Status | Maps the personas onto agents and components. Not a decision source: it follows [lab-radio.md](../ideas/lab-radio.md) and may be amended |
| Grounding | [1940s-radio-newsroom.md](1940s-radio-newsroom.md) |

## 1. Purpose

This document maps the 16 personas of [1940s-radio-newsroom.md](1940s-radio-newsroom.md) onto the agents and components of `radio-lab`. It is the one role-to-component table. Decided 2026-12-29: **groundings > personas > agents**; a persona comes first, then its agent. Code uses modern broadcast terms (AGENTS.md W.3); period names stay here, on the cards and in the illustrations.

**Today** is the code of M10 (agents). Everything under **Planned** is not built. Planned milestones: M11 (non-stop radio), M12 (music), M13 (languages).

## 2. Role map

Each persona has a card and a reported state; persona 16 gets them in M11 (non-stop radio). "Planned" lists only what comes on top. The workflow step `SelectExecutor` calls the classes of personas 2, 5 and 12.

| # | Persona | Period artifact → record | Today: component | Agent kind | Planned |
|---|---|---|---|---|---|
| 1 | Tape machines and messengers | Agency tape → `FeedItem`, `EpisodeRecord` | `FeedSourceService`, `FeedReader`, `FetchEtiquette` in the director host: fetch clock, RSS, fetch state per host | Mechanical | M13: more Japanese sources, each after its terms check |
| 2 | Copytaster | Sorted and spiked tape | `ItemFilter`: repeats, age limit, aired items (not in a development run), wire copy | Mechanical | None |
| 3 | Sub-Editor | Copy for the ear → `Brief` | Writer host on the GPU board, op `write` over A2A (Gemma 4 E4B): 1–2 spoken sentences from the title; its instruction forbids the name of the source, and role 4 drops a text with it | LLM | None |
| 4 | Chief Sub-Editor | Initialled story → `GateResult`; the built bulletin → the news `SegmentResult` | `NewsExecutor` (at most 5 items, 60 s, date line, attribution); `RestatementGate` (numbers, names, overlap; drop, never rewrite) | Mechanical | None |
| 5 | Duty Editor | Stories in order → `SelectedItems`; the shift decision → `SegmentResult` status | `StoryChoice`: news source, newest first, at most 8 items, no story twice; `LastGoodBulletinExecutor` behind `AddSwitch` | Mechanical | M11: chooses for each news block, remembers dropped items |
| 6 | Programme announcer | Ident and links → continuity entries; the `RunningOrder` | `RunningOrderExecutor`: ident with the voice statement, links, sign-off, segment order; ends before air | Mechanical | M11: keeps the day to time (overrun, gap, recovery) in a component that runs during the broadcast. M12: LLM, asks for music |
| 7 | Pronunciation Unit | Card index | Front end of the speech host (`PiperFrontEnd`, `SpokenForm`, `WordCheck`); no name table, so nothing confirms the reading of a name | Mechanical | None |
| 8 | Recorded Programmes and Gramophone Library | Catalogue card → `EpisodeRecord`, `PairRecord` | `EpisodeArchive`, `EpisodeStock`; `PairPool`, `PairsExecutor` (choice by rotation). The Tatoeba import is an offline tool. No music | Mechanical | M11: supplies the fill. M12: LLM with two tools, finds or renders music |
| 9 | Newsreader | Spoken audio → `speak` reply `{id, seconds}` | Speech host, op `speak` over A2A: `SpeechAgent`, a separate GPL executable (AGENTS.md L.1–L.3) | Tool | None |
| 10 | Programme Engineer | Fader and meters → `gain_db` and outcome of an entry | `PlayoutService`: the only component that opens the speaker; air clock, hard out by whole units, gain; `MuteControl` | Mechanical | M11: continuous playout; mute moves out (section 5) |
| 11 | Programme as Broadcast record (a registry clerk) | Filed script → `AsRunEntry` | `AsRunLog` (the only writer), `AsRunReader`; one record for a skipped programme | Mechanical | None |
| 12 | Monitor | Foreign copy → `FeedItem` | `JapaneseHeadlines`: allowed sections of the Japanese feed, which the feed reader of role 1 fetches | Mechanical | None |
| 13 | Translator | Translated story → `WriteResult` | Writer host, op `translate` over A2A, two instances: director board (CAT-Translate 3.3B), GPU board (Gemma 4 E4B); both texts are needed | LLM | M13: longer texts, each kind only after its measurement |
| 14 | Language Supervisor | Checked translation → `GateResult` | `TranslationGate`: code checks both texts; the first, the second or none airs | Mechanical | M13: LLM as judge after the code checks, only when its measurement passes |
| 15 | News Talks Editor | The talk → the podcast `SegmentResult` | `PodcastCandidateExecutor`, `EpisodeChoice`: by rule, no link to the news | Mechanical | None |
| 16 | Programme Planner | Weekly schedule → timetable | None: one programme a day at a configured time | Mechanical | M11: built, with its check at start-up |

## 3. Period practices that support a decision

1. **Separation of desks (roles 2–5, 9, 12–14).** Selection, wording, the check and voicing stay separate, which also contains LLM failures and isolates the GPL speech host.
2. **Check of a translation (role 14).** The check stays apart from both translation models.
3. **Copy deadline and hard out.** Preparation starts before the slot; playout never runs past the end of the on-air hours.
4. **Shadowing (roles 5 and 8).** The last good bulletin, which carries its own date line, covers a failed shift; from M11 (non-stop radio) the archive covers a failed block.
5. **Self-identification (period practice of role 9, carried by the role 6 ident).** The 1940 reader named themselves; the ident states that the voice is synthetic.
6. **Fixed points, repeats and fill-up records (roles 16 and 6, M11).** The timetable starts from the news times, the second half of the day repeats the episodes of the first, and records fill a gap.

Two rules are project rules, not period practice:

- **One output (role 10).** One component owns the speaker and is idempotent by programme and entry. In the period, editors could also cut the microphone.
- **The check drops, it does not rewrite (roles 4 and 14).**

Differences from period practice:

- The period order was build, initial, read; in `radio-lab` the check runs before speech and the running order is built after speech.
- The Duty Editor takes the newest story first, not the most important one. The check of facts is with role 4; the period gave it to the Duty Editors and correspondents.
- The Monitor reads and does not listen. The Translators work into English, two for each headline.
- The Planner plans a day, not a week, and a check in code replaces the approval of the schedule.
- Period recordings were edited; `radio-lab` plays podcast episodes whole and unmodified because of today's licence terms.

## 4. Agents, cards and handoffs

An agent is one persona with a name, one responsibility, stated limits, at least one skill, and a card.

| Kind | Meaning | Today | Planned |
|---|---|---|---|
| LLM agent | Calls a local model; may use tools | 3, 13 | M12: 6, 8. M13: 14 |
| Tool agent | No LLM; another process calls it | 9 | No change |
| Mechanical agent | Code inside its host | The other 13, of which 16 has no code yet | 11 from M12, 10 from M13 |

An agent can change its kind; its card stays.

**Cards.** One card file for each of the personas 1 to 15, in `src/LabRadio.Shared/Personas/Cards/`. Each skill names code that runs, and a test checks it; each limit is marked period or project, as in the grounding, and says when no code enforces it. The status page and the A2A cards read these files; the public site is planned to read them too. There is one A2A card for each host, with the skills of its personas that others can call: writer host (roles 3 and 13: `write`, `translate`; the instance on the director board `translate` only) and speech host (role 9: `speak`). Role 7 has no skill that others can call.

**Handoffs**

- News: Tape machines > Copytaster > Duty Editor > Chief Sub-Editor > Sub-Editor > Chief Sub-Editor.
- Japanese news: Monitor > Copytaster > Duty Editor > Chief Sub-Editor > both Translators > Language Supervisor > Chief Sub-Editor. Only when the first news source supplied the stories; no English story, no Japanese part.
- Failed news: Chief Sub-Editor > Duty Editor > Programme announcer.
- Recordings: News Talks Editor and Programme announcer ask the Library.
- Speech: Chief Sub-Editor, Library (English side of the pairs) and Programme announcer > Newsreader, helped by the Pronunciation Unit.
- Air: Programme Planner (from M11) > Programme announcer > Programme Engineer > Programme as Broadcast record.

## 5. Outside the personas

These are the building and its equipment, not staff, as are the start of a run, checkpoints and resume. OpenTelemetry and the replay corpus are development tools.

| Element | Today | Planned |
|---|---|---|
| Audio output agent | None. Mute is an MCP tool and the button of the touch display | M11: an agent of its own over MCP: mute, unmute, level, state. The radio plays on without it |
| Status page | `GET /page/newsroom`, with sign-in, fed by the AG-UI stream `POST /newsroom`: state, start time and count of each persona, and its card; no headline and no fetched text. Agents outside the radio read the stream with the read-only token | M11: each block. After M13: as an MCP App |
| LAN page | The current programme, with sign-in | M11: each block |
| Touch display | The entry on air, readings, mute button | M11: each block; its button calls the audio output agent |
| Text stream | None | After M13: safe text for agents on the LAN, listen only |
| MCP tools | `status`, `history`, `mute`, `unmute` | M11: `status` and `history` go; mute moves to the audio output agent |

## 6. Changelog

- 3.1.0 (2026-12-30): today is M10 (agents): the classes of roles 2, 5 and 12, the cards, the status page, four MCP tools.
- 3.0.0 (2026-12-29): 16 personas mapped onto agents, with kinds, cards and handoffs; today apart from planned; project rules apart from period practices; the column "Fit" removed.
- 2.1.1 (2026-12-13): modern mapping follows lab-radio.md 2.9.0 (nippon.com title-only, programme-level as-run records).
- 2.1.0 (2026-12-13): the modern mapping follows lab-radio.md 2.8.0 (news executor builds the bulletin; `RunningOrderExecutor` holds continuity and the running order; `speak` reply `{id, seconds}`; DevUI dropped). Period roles, artifacts and practices unchanged; the freeze now covers only them.
- 2.0.0 (2026-12-13): updated once for lab-radio.md 2.0.0 (playout as a hosted service, writer in process until the cross-board milestone, static ident and date line, no milestone column) and frozen. The newsroom alignment documents are archived.
- 1.2.0 (2026-12-12): review round 2: the gate under the Chief Sub-Editor; role 8 as the catalogue and its request executors.
- 1.1.0 (2026-12-12): rewritten for the fact-checked grounding.
- 1.0.0 (2026-12-12): first version.
