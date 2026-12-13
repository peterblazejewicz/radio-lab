# 1940s Radio Newsroom to `radio-lab` Role Mapping

| | |
|---|---|
| Version | 2.1.1 |
| Date | 2026-12-13 |
| Status | Period roles, period artifacts and period practices are frozen (historical grounding). The modern mapping (records and `radio-lab` components) follows the decision document and may be amended. Background for illustrations; not a decision source. Decisions are in [lab-radio.md](../ideas/lab-radio.md) |
| Grounding | [1940s-radio-newsroom.md](1940s-radio-newsroom.md) |

## 1. Purpose

This document maps the 11 period roles of [1940s-radio-newsroom.md](1940s-radio-newsroom.md) onto the `radio-lab` v1 design in [lab-radio.md](../ideas/lab-radio.md) 2.9.0. It is the one role-to-component table. Code uses modern broadcast terms (AGENTS.md W.3); period names stay here and in the illustrations. The role view does not drive scope or milestones.

## 2. Role map

| # | Period role | Period artifact → record | `radio-lab` component | Fit |
|---|---|---|---|---|
| 1 | Tape machines and messengers | Agency tape → `FeedItem` | Source service in the director host: fetch clock, RSS readers (Mainichi; nippon.com and the NHK podcast feed from M3), per-host fetch state | Strong |
| 2 | Copytaster | Sorted and spiked tape | `Select` executor: per-feed filters, age limit, repeats and aired items removed, feed choice (from M3), at most 8 items | Strong |
| 3 | Sub-Editor | Copy for the ear → `Brief` | Writer (`ChatClientAgent`, Gemma 4 E4B), called by the news executor with a new session per item (nippon.com items in the title-only form); behind A2A from M6 (a thin custom `AIAgent`): 1–2 spoken sentences per item; never names the source | Adapted |
| 4 | Chief Sub-Editor | Initialled story → `GateResult`; the built bulletin → the news `SegmentResult` | `RestatementGate` (the initials as a code check: numbers, names, overlap; drop, never rewrite) inside the news executor, which builds the bulletin (item order, at most 5 items, the 60 s cap, the date line and attribution) | Adapted: the check is code; the bulletin is built after speech, for measured durations |
| 5 | Duty Editor | The shift decision → `SegmentResult` status | Segment-fallback policy and the air-or-silence rule (configuration); from M5 `AddSwitch` routes the news status to the last-good-bulletin loader | Adapted (composite) |
| 6 | Programme announcer | Ident, date line and links → continuity entries | `RunningOrderExecutor` (continuity and the running order, a stateful executor): static ident with the voice statement, links, sign-off, segment order, the `RunningOrder` | Adapted |
| 7 | Pronunciation Unit | Card index | v1: G2P readings on the phoneme-codepoint path. The name table is after v1 | Partial in v1 |
| 8 | Recorded Programmes and Gramophone Library | Catalogue card → `PairRecord`, `EpisodeRecord` | Catalogue records and their request executors (pairs, podcast candidate). The Tatoeba import is an offline tool; episodes are fetched by the source | Adapted |
| 9 | Newsreader | Spoken audio → `speak` reply `{id, seconds}` | Speech agent: a custom `AIAgent` behind A2A, a separate GPL executable (AGENTS.md L.1–L.3) | Adapted |
| 10 | Programme Engineer | Fader and meters → as-run entries | Playout hosted service: the only component that opens the speaker; air clock, hard out by whole units, configured gain, mute | Adapted |
| 11 | Programme as Broadcast record | Filed script → `AsRunEntry` | Playout's as-run log (its only writer), with a programme-level record for a skipped day; MCP `history` from M4 | Strong |

Outside the period roles: the touch display (stretch) serves the listener; OpenTelemetry and the replay corpus are development tools.

## 3. Period practices that support a decision

1. **Separation of desks (roles 2–4, 9).** Selection, wording, the check and voicing stay separate, which also contains LLM failures and isolates the GPL speech host.
2. **One output (role 10).** One component owns the speaker and is idempotent by programme and entry.
3. **The check drops, it does not rewrite (role 4).**
4. **Copy deadline and hard out.** Preparation starts before the slot; playout never runs past the end of the on-air hours.
5. **Shadowing (role 5).** The last good bulletin, which carries its own date line, covers a failed shift.
6. **Self-identification (period practice of role 9, carried by the role 6 ident).** The 1940 reader named themselves; the ident states that the voice is synthetic.

Differences from period practice: the period order was build, stamp, read; in `radio-lab` the check runs before speech and the running order is built after speech. Period recordings were edited; `radio-lab` plays podcast episodes whole and unmodified because of today's licence terms.

## 4. Changelog

- 2.1.1 (2026-12-13): modern mapping follows lab-radio.md 2.9.0 (nippon.com title-only, programme-level as-run records).
- 2.1.0 (2026-12-13): the modern mapping follows lab-radio.md 2.8.0 (news executor builds the bulletin; `RunningOrderExecutor` holds continuity and the running order; `speak` reply `{id, seconds}`; DevUI dropped). Period roles, artifacts and practices unchanged; the freeze now covers only them.
- 2.0.0 (2026-12-13): updated once for lab-radio.md 2.0.0 (playout as a hosted service, writer in process until the cross-board milestone, static ident and date line, no milestone column) and frozen. The newsroom alignment documents are archived.
- 1.2.0 (2026-12-12): review round 2: the gate under the Chief Sub-Editor; role 8 as the catalogue and its request executors.
- 1.1.0 (2026-12-12): rewritten for the fact-checked grounding.
- 1.0.0 (2026-12-12): first version.
