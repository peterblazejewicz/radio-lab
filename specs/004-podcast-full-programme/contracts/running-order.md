# Contract: segment results, running order and as-run log (M3 additions)

Adds to the M1 and M2 forms ([../../002-first-bulletin/contracts/state-root.md](../../002-first-bulletin/contracts/state-root.md),
[../../003-japanese-pairs/contracts/state-root.md](../../003-japanese-pairs/contracts/state-root.md)).
M3 only adds enum values and one optional field (FR-023, FR-024). Values are invented; times are
illustrative UTC values.

## New values

| Type | Added (wire) | Use |
|---|---|---|
| `SegmentKind` | `podcast` | the podcast candidate's result |
| `EntryKind` | `link`, `episode` | the two link phrases; the episode |
| `SegmentReason` | `no_episode`, `episode_too_long`, `source_stopped`, `download_failed`, `episode_unreadable` | podcast omitted reasons; the podcast also uses `budget_exhausted` and `executor_failed` (FR-015) |

Appended at the end of each enum. No new `AsRunReason`: `hard_out`, `player_failed`,
`unit_incomplete` and `content_omitted` cover the M3 cases.

## New optional field

`publisher_link` (string, absent = null) on `SegmentEntry` and `RunningOrderEntry`: set on an
`episode` entry only (FR-014).

## Podcast `SegmentResult`

```json
{"kind":"podcast","status":"ready","reason":null,"entries":[
 {"kind":"episode","audio_key":"<64 lower hex>","seconds":659.3,
  "display_text":"<show title>: <episode title>","credit":"<credit line>",
  "ref_ids":["https://podcast.example/episodes/0001"],"publisher_link":"https://podcast.example/"}]}
{"kind":"podcast","status":"omitted","reason":"episode_too_long","entries":[]}
```

Exactly one per run (FR-002); `ready` holds one `episode` entry; `omitted` holds none and one
reason; no `fallback`.

## `running-orders/<programme_id>.json` (link and episode entries)

The pairs unit and the podcast unit after one news unit (here units 2 and 3), then the sign-off:

```json
{"index":5,"unit":2,"kind":"link","audio_key":"<64 lower hex>","seconds":2.4,"gap_after":0.5,"gain_db":0.0,"display_text":"Now, five sentences in Japanese.","credit":null,"ref_ids":[]}
{"index":16,"unit":3,"kind":"link","audio_key":"<64 lower hex>","seconds":3.6,"gap_after":0.5,"gain_db":0.0,"display_text":"And now, <show title>, from <publisher>.","credit":null,"ref_ids":[]}
{"index":17,"unit":3,"kind":"episode","audio_key":"<64 lower hex>","seconds":659.3,"gap_after":0.5,"gain_db":-9.0,"display_text":"<show title>: <episode title>","credit":"<credit line>","ref_ids":["https://podcast.example/episodes/0001"],"publisher_link":"https://podcast.example/"}
{"index":18,"unit":4,"kind":"sign_off","audio_key":"<64 lower hex>","seconds":4.1,"gap_after":0.0,"gain_db":0.0,"display_text":"This is Lab Radio. That is the end of today's programme.","credit":null,"ref_ids":[]}
```

(Shown one entry per line; in the file they are elements of `entries`.)

- Unit order: ident; news units; the pairs unit (link, pairs); the podcast unit (link, episode);
  the sign-off (FR-018). An omitted segment has no unit and no link; a link that cannot be
  rendered and is not in the phrase index is left out and its unit starts with its content.
- The pairs link names the number of `pair_japanese` entries in the unit as an English word, one
  to five; for one: "Now, one sentence in Japanese." (research.md "Notes for the specification"
  5).
- An `episode` entry's `audio_key` names `episodes/<audio_key>.mp3`; every other entry's names
  `audio/<audio_key>.wav` (FR-023).
- With news, pairs and podcast all omitted no file is written and the programme-level as-run
  record has reason `content_omitted` (FR-019).

## `as-run/as-run.jsonl` (additions)

```json
{"programme_id":"2026-12-20","entry_index":16,"event":"ended","kind":"link","ref_ids":[],"scheduled_at":"2026-12-20T07:01:58+00:00","at":"2026-12-20T07:02:02+00:00","outcome":"played","reason":null}
{"programme_id":"2026-12-20","entry_index":17,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/0001"],"scheduled_at":"2026-12-20T07:02:03+00:00","at":"2026-12-20T07:13:03+00:00","outcome":"played","reason":null}
{"programme_id":"2026-12-21","entry_index":17,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/0002"],"scheduled_at":"2026-12-21T07:02:03+00:00","at":"2026-12-21T07:02:03+00:00","outcome":"skipped","reason":"hard_out"}
```

- "Aired" for an episode: an `ended`, `played`, `episode` record under a scheduled `programme_id`
  (FR-010, FR-025). A development run's record does not count.
- A failed `link` entry records `failed`, `player_failed`; the rest of its unit still plays
  (FR-022).

## Compatibility (FR-024, SC-013)

- The M3 build reads an M2 `RunningOrder` and an M2 as-run log unchanged: no field changed, no
  value removed; a prepared M2 running order airs as M2 would.
- An M2 build cannot read an M3 running order with `link` or `episode` entries (unknown enum
  value) and records `running_order_unreadable` (M1); it skips `link` and `episode` as-run lines
  as unreadable. A mirror test in M3: a running order with an unknown kind ends
  `running_order_unreadable`.
