# Contract: records, state root, routes and `status` (M9)

Adds to the contracts of M1 to M8. Values in the examples are invented.

## Running order and as-run log

An `episode` entry of a running order:

```json
{"index":21,"unit":9,"kind":"episode","audio_key":"<64 lower hex>","seconds":2592.4,"gap_after":0.5,"gain_db":-11.0,
 "display_text":"<show title>: <episode title>","credit":"<credit line>","ref_ids":["<episode id>"],
 "publisher_link":"https://podcast.example/","feed_id":"<feed-id>","replay":true}
```

Its as-run records have `"feed_id":"<feed-id>"`. Both fields are absent on every other kind; `replay` is absent when the episode
has not aired before. A record without `feed_id` is valid: an `episode` record then counts for the first dated show.

## State root

| Path | Change |
|---|---|
| `source/<feed-id>/episodes.json` | one for each show; optional `feed_bytes`; at most `Podcast:MaxEpisodesPerShow` records without `requested_at` |
| `episodes/<sha256>.mp3` | the archive: stays after air for a lasting show; removed only by the rules of data-model.md "Archive" |
| `episodes/<url-hash>.part.mp3` | counts in the used size; deleted at start-up |
| `source/hosts/<host>.json` | optional `feeds` and `robots_forbidden`; one file for each host met |

```json
"feeds":{"https://feeds.example/show-a":{"next_fetch_at":"2027-01-05T15:40:00+00:00","feed_floor":0,
 "last_programme_day":"2027-01-04","last_request_at":"2027-01-04T15:41:10+00:00","last_outcome":"200"}}
```

The top-level `next_fetch_at` and `feed_floor` are still written. A build of M8 reads every file of this build; with several shows
configured it does not start, so a rollback needs the old environment file too (quickstart.md §8).

## `POST /control/prepare`

Token and loopback rules, 202, 403, 409 and 500 as before. New: an optional query value `feed`.

| Request | Reply |
|---|---|
| no `feed` | the turn decides; a lasting show with no played episode is left out |
| `feed` = id of a configured show | 202; only this show is considered; a stored or never requested episode, aired or not, but none that failed twice (data-model.md "Turn and airings") |
| any other value, empty, or twice | 400 `{"error":"unknown_feed"}`; no preparation starts; the value is not repeated |

While the stock service downloads, the reply is 409 `busy` (`DevelopmentTrigger.BusyOutcome`).

## `status` (MCP), schema version 4

Every tool and error reply has `"schema_version":4`. `health.feeds[]` gives `last_request_at` and `last_outcome` of the feed itself,
not of its host. New top-level fields:

```json
"archive":{"used_bytes":734003200,"limit_bytes":10737418240,"episodes":14,"stock_hours":9.6},
"shows":[{"feed_id":"<feed-id>","kind":"lasting","has_played":true,"last_aired_at":"2027-01-04T16:12:40+00:00",
 "lost_episodes":0}]
```

`shows` has the configured shows in list order; `has_played` is true when the as-run log has a played episode of the show, development
runs included, and a lasting show with false takes no turn; `last_aired_at` is null when a show never aired. The result of the last fetch of a
show is in `health.feeds[]` under the same `feed_id`. A value whose store or folder cannot be read is null: `lost_episodes`,
`used_bytes`, `episodes`, `stock_hours`. `episodes` counts complete files, `used_bytes` also part files; `stock_hours` has one decimal; a running
download counts in `lost_episodes` until its file is recorded. `history` records have the optional `feed_id`.

Story 4, schema version 5 in every reply (the build of Stories 1 to 3 runs on the board with 4): `health` gets `translator` and `translator_model_server`, after `model_server` and with the values of
`writer` and `model_server`, for the writer host of role `translator`. Both are null without a `news_japanese` entry.

## LAN page and display

- Next start: `yyyy-MM-dd HH:mm` in the local time of the programme, no zone name.
- Replay: "Repeat: " before the text of the episode, on the page and in the text of `GET /control/display`.
- No route serves a file of `episodes/`.

## Log lines (FR-043)

| Event | Fields |
|---|---|
| show passed over | feed id, reason (data-model.md "Candidate") |
| episode chosen | feed id, episode id, kind, stored or not |
| download | feed id, episode id, outcome |
| removal | SHA-256, reason (`no_record`, `show_not_configured`, `play_failed`, `aired`, `dated_aired`, `dated_too_old`), used size after it |
| items skipped by a read | feed id, check, number |
| feed redirect to another host | feed id, the other host |

No enclosure URL with a query string, no token, no title. An episode id is written whole, also when the feed gives a URL as the id.
