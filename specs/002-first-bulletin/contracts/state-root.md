# Contract: director state root (M1)

All paths are relative to the director's `LabRadio:StateRoot` (`<state-root>`). No other host
reads them (constitution I). Record fields are in [../data-model.md](../data-model.md).

## Layout

```text
<state-root>/
├── audio/<id>.wav                         # M0: downloaded speech audio, by content hash; lead-in WAV
├── source/
│   ├── hosts/<feed-host>.json             # fetch state per host (FR-003)
│   └── mainichi-en/items.json             # FeedItem store (FR-001); unreadable: items.json.bad-<time>
├── gate/gate-results.jsonl                # GateResult rows (FR-017)
├── news/last-good-bulletin.json           # last good bulletin (FR-023)
├── phrases/index.json                     # phrase index (FR-020)
├── replay/writer.jsonl                    # replay corpus (FR-038)
├── running-orders/<programme_id>.json     # one RunningOrder per programme (FR-028)
├── programmes/<programme_id>.preparation.json   # preparation counter (FR-035)
└── as-run/as-run.jsonl                    # as-run log, one writer (FR-032)
```

Folders are created on first write.

## Write rules (FR-041)

- **JSON file**: write `<name>.tmp` in the same folder, flush to disk, rename over `<name>`. A
  cut write leaves the old file whole. `*.tmp` and `*.part` files are deleted at start-up.
- **JSONL file**: append one UTF-8 JSON object and `\n`, then flush to disk. If the file does not
  end with `\n`, write `\n` first. Only one writer per file: `as-run.jsonl` (the as-run log
  service), `gate-results.jsonl` (the news executor), `writer.jsonl` (the recording client).
- **Read**: unknown fields are ignored; a record with a missing required field, or a null where
  its type allows none, is unreadable: a JSONL line that is unreadable is skipped and counted
  (count only, no content), a JSON file is unreadable as a whole.
- JSON form: snake_case names, string enums in snake_case, UTC times with offset, numbers of
  seconds for durations.

## Files

### `source/hosts/<feed-host>.json`

```json
{"host":"<feed-host>","stop_reason":null,"next_fetch_at":"2026-12-15T09:00:00+00:00",
 "current_interval":10800,"feed_floor":0,"request_day":"2026-12-15","request_count":3,
 "robots":{"fetched_at":"2026-12-15T06:00:00+00:00","status":"rules","body":"User-agent: *\n..."},
 "validators":{"<feed-url>":{"etag":null,"last_modified":null}}}
```

`stop_reason` `http_403` or `http_451` stops the source across restarts. It is cleared only by
deleting this file (operator action); the daily count and robots cache start again.

### `source/mainichi-en/items.json`

`{"items":[FeedItem, ...]}`; merged by `item_id`, first copy kept. No pruning in M1. An
unreadable store is renamed to `items.json.bad-<yyyyMMddTHHmmssfffZ>` (UTC) on any read; one
error log names its state-root-relative path and the store counts as empty. Reads and merges
share one lock, so a reader never renames a store that a merge has just written. Start-up does
not delete `.bad-` files.

### `gate/gate-results.jsonl`

One `GateResult` per line:

```json
{"item_id":"https://news.example/articles/1","verdict":"drop","rule":"number","token":"two decades","overlap_score":3,"programme_id":"2026-12-15","feed_id":"mainichi-en","at":"2026-12-15T06:47:02+00:00"}
```

### `news/last-good-bulletin.json`

One last good bulletin. Its entries' `audio_key`s are pinned: a later retention step must not
delete `audio/<audio_key>.wav` while this file names them.

### `phrases/index.json`

`{"phrases":{"<continuity text>":{"id":"<64 hex>","seconds":3.81}}}`.

### `replay/writer.jsonl`

One replay record per answered live call; on load the last record per `key` wins.

### `running-orders/<programme_id>.json`

One `RunningOrder`; written once by `RunningOrderExecutor`, read by playout. A programme-level
as-run record for the same `programme_id` wins over it. A file that playout cannot read (missing,
not JSON, or a required field missing) gets a programme-level record, reason
`running_order_unreadable`, and nothing airs; the file stays in place (FR-028).

### `programmes/<programme_id>.preparation.json`

`{"programme_id":"2026-12-15","starts":1}`, written before the run starts.

### `as-run/as-run.jsonl`

One `AsRunEntry` per line:

```json
{"programme_id":"2026-12-15","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:41+00:00","outcome":"played","reason":null}
{"programme_id":"2026-12-16","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-16T07:00:00+00:00","at":"2026-12-16T06:45:00+00:00","outcome":"skipped","reason":"news_omitted"}
```

`reason` values are the closed lists of [../data-model.md](../data-model.md) (FR-048). The
programme-level list includes `workflow_failed` (a run that ends with a workflow error event or
with no output); `preparation_failed` means only that the restart run is used up.

Times in the examples are illustrative UTC values, not the lab's schedule.
