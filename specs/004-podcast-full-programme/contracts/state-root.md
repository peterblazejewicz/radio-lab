# Contract: director state root (M3 additions)

Adds to the M1 and M2 contracts ([../../002-first-bulletin/contracts/state-root.md](../../002-first-bulletin/contracts/state-root.md),
[../../003-japanese-pairs/contracts/state-root.md](../../003-japanese-pairs/contracts/state-root.md)),
which stay in force. Paths are relative to the director's `LabRadio:StateRoot` (`<state-root>`).
Record fields are in [../data-model.md](../data-model.md). Values in the examples are invented;
times are illustrative UTC values, not the lab's schedule.

## Layout additions

```text
<state-root>/
├── episodes/<sha256>.mp3            # a downloaded episode, by the SHA-256 of its bytes; never changed (FR-013)
├── episodes/<url-hash>.part         # a download in progress; deleted on failure and at start-up
├── source/<feed-id>/episodes.json   # the episode store of the podcast feed (FR-009)
├── source/<feed-id>/items.json      # M1 form, one per news feed (nippon.com added); pruned by the join window (FR-030)
└── source/hosts/<host>.json         # M1/M2 form + backoff_until; one per feed host and enclosure-only host
```

## Write and read rules

- `episodes.json`: written whole (temporary name, then rename) under the store's lock, by the
  source service (merge) and the podcast candidate (`requested_at`, then `sha256` and
  `seconds`). `requested_at` is written and flushed before the enclosure request is sent. An
  unreadable file is kept as it is: no merge, the podcast omitted `no_episode`, a log line; the
  repair is in `deploy/README.md`.
- `episodes/`: every write, rename and delete goes through `EpisodeStore` (the source
  component); the download writes only into the sink it gives, and retention and the start-up
  sweep ask it to delete.
- `episodes/<url-hash>.part`: `<url-hash>` is the SHA-256 of the enclosure URL, 64 lower hex. The
  body streams into it; it is renamed to `<sha256>.mp3` only after the whole body is read, its
  size equals `Content-Length` when one was sent, and the meter reads it. Any failure deletes it;
  the start-up temp-file sweep deletes every `episodes/*.part`.
- `episodes/<sha256>.mp3`: the retention sweep (at each podcast candidate start and at start-up)
  keeps only the file of the newest episode, in choice order, whose file is stored and that has no
  `ended`, `played`, `episode` as-run record under a scheduled `programme_id` (a development run's
  plays do not count); `EpisodeStore` deletes every other file at its request. The start-up sweep
  also deletes a file that no record names. Playout reads it and deletes nothing.
- `items.json`: a merge keeps a stored item that the fetched feed still lists, with its stored
  `fetched_at`; it drops every other stored item whose `fetched_at` is older than
  `Feed:JoinWindow` plus the feed's `MaxItemAge` plus the last good bulletin's maximum age (48 h)
  plus `Programme:PreparationLead`.
- Nothing under `episodes/` or `source/` is ever committed (AGENTS.md L.5, L.6, 5.8).

## `source/<feed-id>/episodes.json`

```json
{"episodes":[
 {"episode_id":"https://podcast.example/episodes/0001","show":"<show title>","title":"<episode title>",
  "enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,
  "published_at":"2026-12-20T05:00:00+00:00","fetched_at":"2026-12-20T05:50:00+00:00",
  "credit":"<credit line>","publisher_link":"https://podcast.example/",
  "terms_checked_on":"2026-12-13","requested_at":"2026-12-20T06:41:00+00:00",
  "sha256":"<64 lower hex>","seconds":659.3}
]}
```

Before the download `requested_at`, `sha256` and `seconds` are null; after a failed download
`requested_at` is set and the other two stay null.

## `source/hosts/<host>.json` (addition)

The M1/M2 form, every field with its meaning, and one optional field `backoff_until` (absent =
null, so an M1 or M2 file reads and a stored stop survives the deploy; an M2 build ignores it):

```json
{"host":"<feed-host>","stop_reason":null,"next_fetch_at":"2026-12-21T06:12:00+00:00",
 "current_interval":1800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,
 "robots":{"fetched_at":"2026-12-20T06:10:00+00:00","status":"rules","body":"User-agent: *\n..."},
 "robots_good_read":{"fetched_at":"2026-12-20T06:10:00+00:00","status":"rules","body":"User-agent: *\n..."},
 "robots_failed_at":null,"next_request_at":"2026-12-20T06:41:30+00:00","backoff_until":null,
 "validators":{"<feed-url>":{"etag":"\"abc\"","last_modified":null}}}
```

- The podcast feed writes `next_fetch_at` = the next programme day's fetch time after every
  outcome, never earlier than `backoff_until` or the floor.
- An enclosure request counts in `request_day`/`request_count` of the enclosure host (robots.txt
  and every redirect hop included), updates `next_request_at`, and sets `backoff_until` on a
  `Retry-After` or a failure; it never reads or writes `next_fetch_at` or `validators`.
- A host that serves a feed and enclosures has one file. Two feeds on one host stop start-up.

## Compatibility (FR-024, SC-013)

The M3 build reads an M1 item store and an M1 or M2 fetch state unchanged (no `backoff_until`
means none). `source/mainichi-en/` keeps its name.
