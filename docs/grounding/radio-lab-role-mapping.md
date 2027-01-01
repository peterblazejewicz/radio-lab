# 1940s Radio Newsroom to `radio-lab` Role Mapping

| | |
|---|---|
| Version | 3.2.0 |
| Date | 2026-12-31 |
| Status | Maps the personas onto agents and components. Not a decision source: it follows [lab-radio.md](../ideas/lab-radio.md) and may be amended |
| Grounding | [1940s-radio-newsroom.md](1940s-radio-newsroom.md) |

## 1. Purpose

This document maps the 16 personas of [1940s-radio-newsroom.md](1940s-radio-newsroom.md) onto the agents and components of `radio-lab`. It is the one role-to-component table. Decided 2026-12-29: **groundings > personas > agents**; a persona comes first, then its agent. Code uses modern broadcast terms (AGENTS.md W.3); period names stay here, on the cards and in the illustrations.

**Today** is the code of M11 (non-stop radio). Everything under **Planned** is not built. Planned milestones: M12 (music), M13 (languages).

## 2. Role map

Each persona has a card and a reported state, with the block that it works for. "Planned" lists only what comes on top. The workflow step `SelectExecutor` calls the classes of personas 2, 5 and 12.

| # | Persona | Period artifact → record | Today: component | Agent kind | Planned |
|---|---|---|---|---|---|
| 1 | Tape machines and messengers | Agency tape → `FeedItem`, `EpisodeRecord` | `FeedSourceService`, `FeedReader`, `FetchEtiquette` in the director host: fetch clock (a dated show before each news block, a lasting show once a day), RSS, fetch state per host | Mechanical | M13: more Japanese sources, each after its terms check |
| 2 | Copytaster | Sorted and spiked tape | `ItemFilter`: repeats, age limit, aired items (not in a development run), items that another block holds, wire copy | Mechanical | None |
| 3 | Sub-Editor | Copy for the ear → `Brief` | Writer host on the GPU board, op `write` over A2A (Gemma 4 E4B): 1–2 spoken sentences from the title; its instruction forbids the name of the source, and role 4 drops a text with it | LLM | None |
| 4 | Chief Sub-Editor | Initialled story → `GateResult`; the built bulletin → the news `SegmentResult` | `NewsExecutor` (at most 5 items, 60 s, date line, attribution); `RestatementGate` (numbers, names, overlap; drop, never rewrite) | Mechanical | None |
| 5 | Duty Editor | Stories in order → `SelectedItems`; the shift decision → `SegmentResult` status | `StoryChoice`: for each news block, news source, newest first, at most 8 items, no story twice, none that a check dropped; `LastGoodBulletinExecutor` behind `AddSwitch` | Mechanical | None |
| 6 | Programme announcer | Ident and links → continuity entries; the `RunningOrder` | `RunningOrderExecutor`: ident with the voice statement, links, segment order, planned fill, sign-off of the last block; `GapFiller` with `FillChoice` fills gaps during the broadcast (late or failed block, restart); `BroadcastControl`: pause and resume | Mechanical | M12: LLM, asks for music |
| 7 | Pronunciation Unit | Card index | Front end of the speech host (`PiperFrontEnd`, `SpokenForm`, `WordCheck`); no name table, so nothing confirms the reading of a name | Mechanical | None |
| 8 | Recorded Programmes and Gramophone Library | Catalogue card → `EpisodeRecord`, `PairRecord` | `EpisodeArchive`, `EpisodeStock`, `EnclosureDownload`; `PairPool`, `PairsExecutor` (choice by rotation); `StoryStore`; `FillChoice` supplies the fill. The Tatoeba and story imports are commands of an offline tool. No music | Mechanical | M12: LLM with two tools, finds or renders music |
| 9 | Newsreader | Spoken audio → `speak` reply `{id, seconds}` | Speech host, op `speak` over A2A: `SpeechAgent`, a separate GPL executable (AGENTS.md L.1–L.3) | Tool | None |
| 10 | Programme Engineer | Fader and meters → `gain_db` and outcome of an entry | `BlockPlayer` with `BlockAir`: the only component that opens the speaker; block after block, hard out at the end of each by whole units, gain; `SilenceRecorder`. Mute is not its task (section 5) | Mechanical | None |
| 11 | Programme as Broadcast record (a registry clerk) | Filed script → `AsRunEntry` | `AsRunLog` (the only writer), `AsRunIndex`; records per block, fill marked, silences, one record for a block without a running order | Mechanical | None |
| 12 | Monitor | Foreign copy → `FeedItem` | `JapaneseHeadlines`: allowed sections of the Japanese feed, which the feed reader of role 1 fetches | Mechanical | None |
| 13 | Translator | Translated story → `WriteResult` | Writer host, op `translate` over A2A, two instances: director board (CAT-Translate 3.3B), GPU board (Gemma 4 E4B); both texts are needed | LLM | M13: longer texts, each kind only after its measurement |
| 14 | Language Supervisor | Checked translation → `GateResult` | `TranslationGate`: code checks both texts; the first, the second or none airs | Mechanical | M13: LLM as judge after the code checks, only when its measurement passes |
| 15 | News Talks Editor | The talk → the podcast `SegmentResult` | `PodcastCandidateExecutor`, `EpisodeChoice`: episodes of a block by rule, turns of its shows, not by the news of the day; a repeat block takes those of the block that it repeats; a bulletin of a dated show only in the place of omitted news | Mechanical | None |
| 16 | Programme Planner | Weekly schedule → timetable | `Timetable`: the blocks of each day from the configured timetable, checked at start-up; `DryRun`: the next 7 days with episodes and requests | Mechanical | None |

## 3. Period practices that support a decision

1. **Separation of desks (roles 2–5, 9, 12–14).** Selection, wording, the check and voicing stay separate, which also contains LLM failures and isolates the GPL speech host.
2. **Check of a translation (role 14).** The check stays apart from both translation models.
3. **Copy deadline and hard out.** Preparation starts before the planned start of a block; playout never runs past the end of the block.
4. **Shadowing (roles 5 and 8).** The last good bulletin, which carries its own date line, covers a failed shift; from M11 (non-stop radio) the archive covers a failed block.
5. **Self-identification (period practice of role 9, carried by the role 6 ident).** The 1940 reader named themselves; the ident states that the voice is synthetic.
6. **Fixed points, repeats and fill-up records (roles 16 and 6, M11).** The timetable starts from the news times, the second half of the day repeats the episodes of the first, and records fill a gap.

Two rules are project rules, not period practice:

- **One output (role 10).** One component owns the speaker and is idempotent by block and entry. In the period, editors could also cut the microphone.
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
| Mechanical agent | Code inside its host | The other 13 | 11 from M12, 10 from M13 |

An agent can change its kind; its card stays.

**Cards.** One card file for each of the personas 1 to 16, in `src/LabRadio.Shared/Personas/Cards/`. Each skill names code that runs, and a test checks it; each limit is marked period or project, as in the grounding, and says when no code enforces it. The status page and the A2A cards read these files; the public site is planned to read them too. There is one A2A card for each host, with the skills of its personas that others can call: writer host (roles 3 and 13: `write`, `translate`; the instance on the director board `translate` only) and speech host (role 9: `speak`). Role 7 has no skill that others can call.

**Handoffs**

- News: Tape machines > Copytaster > Duty Editor > Chief Sub-Editor > Sub-Editor > Chief Sub-Editor.
- Japanese news: Monitor > Copytaster > Duty Editor > Chief Sub-Editor > both Translators > Language Supervisor > Chief Sub-Editor. Only when the first news source supplied the stories; no English story, no Japanese part.
- Failed news: Chief Sub-Editor > Duty Editor > Programme announcer. With no news in a news block, the News Talks Editor puts a bulletin of a dated show in its place.
- Recordings: News Talks Editor and Programme announcer ask the Library.
- Speech: Chief Sub-Editor, Library (English side of the pairs) and Programme announcer > Newsreader, helped by the Pronunciation Unit.
- Air: Programme Planner > Programme announcer > Programme Engineer > Programme as Broadcast record.

## 5. Outside the personas

These are the building and its equipment, not staff, as are the start of a run, checkpoints and resume. OpenTelemetry and the replay corpus are development tools.

| Element | Today | Planned |
|---|---|---|
| Audio output agent | A program of its own over MCP: mute, unmute, level, state. Not a persona, no card. The radio plays on without it | None |
| Status page | `GET /page/newsroom`, with sign-in, fed by the AG-UI stream `POST /newsroom`: state, start time, count and block of each persona, and its card; no headline and no fetched text. Agents outside the radio read the stream with the read-only token | After M13: as an MCP App |
| LAN page | The block on air and the blocks of the day with their states, with sign-in | None |
| Touch display | The entry on air, readings; when idle the next start or that the broadcast is paused; its mute button calls the audio output agent | None |
| Text stream | None | After M13: safe text for agents on the LAN, listen only |
| MCP tools | `mute`, `unmute`, `set_level`, `state` of the audio output agent only | None |
| Control routes | Pause, resume, development run and status, control token, loopback only | None |

## 6. Changelog

- 3.2.0 (2026-12-31): today is M11 (non-stop radio): blocks, persona 16 built, held items at the Copytaster, fill and pause, the audio output agent; `status` and `history` are gone from MCP.
- 3.1.0 (2026-12-30): today is M10 (agents): the classes of roles 2, 5 and 12, the cards, the status page, four MCP tools.
- 3.0.0 (2026-12-29): 16 personas mapped onto agents, with kinds, cards and handoffs; today apart from planned; project rules apart from period practices; the column "Fit" removed.
- 2.1.1 (2026-12-13): modern mapping follows lab-radio.md 2.9.0 (nippon.com title-only, programme-level as-run records).
- 2.1.0 (2026-12-13): the modern mapping follows lab-radio.md 2.8.0 (news executor builds the bulletin; `RunningOrderExecutor` holds continuity and the running order; `speak` reply `{id, seconds}`; DevUI dropped). Period roles, artifacts and practices unchanged; the freeze now covers only them.
- 2.0.0 (2026-12-13): updated once for lab-radio.md 2.0.0 (playout as a hosted service, writer in process until the cross-board milestone, static ident and date line, no milestone column) and frozen. The newsroom alignment documents are archived.
- 1.2.0 (2026-12-12): review round 2: the gate under the Chief Sub-Editor; role 8 as the catalogue and its request executors.
- 1.1.0 (2026-12-12): rewritten for the fact-checked grounding.
- 1.0.0 (2026-12-12): first version.
