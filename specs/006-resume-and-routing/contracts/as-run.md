# Contract: as-run log (M5)

Changes the `as-run/as-run.jsonl` form of M1
([../../002-first-bulletin/contracts/state-root.md](../../002-first-bulletin/contracts/state-root.md)),
whose write and read rules stay: one JSON object per line, flushed to disk, one writer, a line that
does not parse is skipped and counted. Record rules: [../data-model.md](../data-model.md). Values
are invented.

An entry that plays has two lines:

```json
{"programme_id":"2026-12-24","entry_index":3,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:31+00:00","outcome":null,"reason":null}
{"programme_id":"2026-12-24","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:41+00:00","outcome":"played","reason":null}
```

A content entry cut by a crash: the second line is written at the next start, before anything plays.

```json
{"programme_id":"2026-12-24","entry_index":4,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:42+00:00","outcome":null,"reason":null}
{"programme_id":"2026-12-24","entry_index":4,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:01:20+00:00","outcome":"interrupted","reason":null}
```

A continuity phrase cut by a crash or a stop plays again: one more `started` line, then its one
`ended` line, with `interrupted` when it can no longer play.

```json
{"programme_id":"2026-12-24","entry_index":0,"event":"started","kind":"ident","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:02+00:00","outcome":null,"reason":null}
{"programme_id":"2026-12-24","entry_index":0,"event":"started","kind":"ident","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:14+00:00","outcome":null,"reason":null}
{"programme_id":"2026-12-24","entry_index":0,"event":"ended","kind":"ident","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:20+00:00","outcome":"played","reason":null}
```

A skipped entry and a programme-level record have one `ended` line, as in M1.

## Reader rules

- `event`: `started`, `ended`. `outcome`: null on `started`; on `ended` one of `played`, `skipped`,
  `failed`, `muted` (not written), `interrupted`.
- An entry has ended when it has an `ended` line; a `started` line alone does not end it. Only a
  continuity phrase can have more than one `started` line.
- "Aired" is an `ended` line with outcome `played` of a scheduled programme; nothing else.
- The `at` of an `interrupted` line is the time of its write, not the time of the crash.
- `started` lines count as records: a programme with one never gets a programme-level record.

## Compatibility

| Log | Read by | Result |
|---|---|---|
| M4 | M5 | unchanged: every entry with a line has ended |
| M5 | M4 (rollback) | M4 skips and counts the lines with `started` or `interrupted`; an entry that was interrupted then has no record and can play again that day |
