# Data model: M9 More Content

Adds to the data models of M1 to M8, which stay in force. No field is removed or gets a new meaning. JSON rules are those of
M1: snake_case, unknown fields ignored. "Optional" means: absent in older records, left out when null. Wire forms are in
[contracts/records.md](contracts/records.md) and [contracts/translate.md](contracts/translate.md).

## Show (feed list entry of role `podcast`)

The fields of M3 and:

| Field | Type | Rules |
|---|---|---|
| `url` | URL | unique in the feed list |
| `kind` | `dated` or `lasting` | required |
| `gain` | dB, −40 to 0 | required; added to the podcast gain |
| `max_item_age` | duration | required for `dated` (1 h to 7 days); must be absent for `lasting` |
| `enclosure_hosts` | list of host rules | an exact name, or `*.<domain>` with at least two labels in the domain |
| `show_title`, `publisher` | text | no Japanese character |

From Story 3 on, hosts can repeat.

## EpisodeRecord (extended)

| Field | Type | Rules |
|---|---|---|
| `feed_bytes` | long, optional | the enclosure `length`; null when missing, 0 or unreadable; refreshed by a later read |
| `enclosure_url` | text | now refreshed by a later read while `requested_at` is null |

Key: feed id (the store's folder) and `episode_id`. The store keeps every record with `requested_at`, and of the others the
newest `Podcast:MaxEpisodesPerShow`.

States:

```text
known ──request──▶ requested ──file measured──▶ stored ──removed from the archive──▶ gone
                       └──failure──▶ lost
```

- `requested_at` set and `sha256` null = lost. `sha256` set and no file = gone. Neither is ever requested again.
- Aired and failed plays are not states of the record: they come from the as-run log.

## Archive

Derived, not stored: the files `episodes/*.mp3`, those in progress (`*.part.mp3`) included.

| Value | Rule |
|---|---|
| used size | sum of the file sizes; at most `Archive:MaxBytes` |
| protected | named by a running order that has not ended (one dated two or more UTC days ago counts as ended); or the stored one that the present preparation falls back to; or not aired and of a configured show, unless it failed twice or is a dated one over its age limit; or named by no readable record while a store cannot be read |
| order of removal | no record names it; show not configured; failed twice; aired, longest ago first |
| dated shows | the M3 rule for each show, and files over the age limit |
| stock | stored episodes of lasting shows that have not aired and did not fail twice, in seconds |

## Turn and airings

All from the `ended` records of the as-run log:

- `EpisodeAiring`: feed id, episode id, last `at` with outcome `played`, and the scheduled programmes with outcome `failed`, reason
  `player_failed` (number, last `at`). Scheduled programmes only. "Failed twice" = failed in two scheduled programmes.
- Shows that have played: the feed ids with a `played` episode record of any run, development runs included.

Turn = the lasting shows that have played, by their latest airing or failed play, never first, then list order.

## Candidate

The choice gives an ordered list of candidates and, for the log, each show that was passed over with one reason.

| Field | Values |
|---|---|
| `show`, `episode` | the show and its record |
| `kind` | `new` or `replay` |
| `stored` | whether the file is there |
| `reason` (of a show passed over) | `not_played` (no played episode yet), `no_episode`, `too_long`, `too_large`, `store_unreadable` |

## SegmentEntry, RunningOrderEntry, AsRunEntry (extended)

| Field | Records | Rules |
|---|---|---|
| `feed_id` | all three | optional; set on `episode` entries |
| `replay` | the first two | optional; `true` for a replay, else absent |

## FetchState (one for each host, extended)

Optional map `feeds`, key = feed URL:

| Field | Meaning |
|---|---|
| `next_fetch_at` | the feed's next fetch |
| `feed_floor` | from `ttl` or `syn`, seconds |
| `gone_interval` | present wait after 404 or 410, seconds; absent after a good fetch |
| `last_programme_day` | programme day of the last request for the feed (podcast) |
| `last_request_at`, `last_outcome` | of the feed itself |

Per host, unchanged: stop, hold, current interval, count of the day, robots.txt, next request. New per host: optional
`robots_forbidden`, `true` when the good read stands for a 403 of an audio-only host; else absent.

## Story 4

- **SelectedItems**: `from_japanese`, optional: the list of items from Japanese.
- **NameRow**: `japanese` (unique in the table), `english`. Places and organisations only.
- **WriteEnvelope**: a second op, `translate`. Payload (`title`, `allow_recorded`) and result (`text`, may be empty; `prompt_sha256`;
  `model_file`; `source`; `recorded`) are those of `write`; one reply holds the text of one model.
- **GateRule**: two more values, `japanese_text` and `institution`. An older build skips such rows as unreadable.
- **GateResult** of a translation: `overlap_score` is 0, the value for "not computed", because the rule for shared words does not apply.
- **Evaluation case**: headline, the recorded answers of both models, expected verdict (`first`, `second` or `drop:<rule>`).
