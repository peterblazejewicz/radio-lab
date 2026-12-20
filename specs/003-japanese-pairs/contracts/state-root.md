# Contract: director state root (M2 additions)

Adds to the M1 contract ([../../002-first-bulletin/contracts/state-root.md](../../002-first-bulletin/contracts/state-root.md)),
which stays in force. Paths are relative to the director's `LabRadio:StateRoot`
(`<state-root>`). Record fields are in [../data-model.md](../data-model.md).

## Layout additions

```text
<state-root>/
├── audio/<audio_key>.wav       # M1 speech audio; M2 adds the normalised Tatoeba clips, by the SHA-256 of the WAV
└── pairs/pool.jsonl            # the pair pool: one PairRecord per line (FR-005, FR-007)
```

## Write and read rules

- `pairs/pool.jsonl` and the clips arrive only by the copy step from the workstation (FR-007,
  `deploy/README.md`): first the clips into `audio/` (an existing name is skipped: names are
  content hashes), then the pool to `pairs/pool.jsonl.tmp` and a rename to `pairs/pool.jsonl`. A
  reader sees the whole old or the whole new pool. The director never writes either.
- The pairs executor reads the pool with the strict per-line reader of M1: an unreadable line is
  skipped and counted (count only, no content). A missing file, a read error, or a file with
  lines of which none is readable gives the pairs segment `omitted`, `pool_unavailable`.
- A clip is a candidate only when `audio/<audio_key>.wav` exists with a valid RIFF size; the
  count of pool records without one is logged.
- Clips are never deleted by M2 (no retention step).

## `pairs/pool.jsonl`

One `PairRecord` per line (ids and text are invented placeholders, not Tatoeba data):

```json
{"pair_id":9000001,"ja":"<japanese sentence>","en":"<english sentence>","en_id":9100001,"audio_id":9200001,"audio_key":"<64 lower hex>","seconds":2.16,"ja_length":11,"source_url":"https://tatoeba.example/en/sentences/show/9000001","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: <contributor>, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","text_licence":"CC BY 2.0 FR","audio_licence":"CC BY 4.0","loudness_lufs":-16.0,"true_peak_dbtp":-2.3}
```

## `running-orders/<programme_id>.json` (pair entries)

A pairs unit after the news units (here unit 2), the Japanese entry with the Tatoeba gain and the
pair pause, the English entry with the speech gain and the entry gap:

```json
{"index":4,"unit":2,"kind":"pair_japanese","audio_key":"<64 lower hex>","seconds":2.16,"gap_after":3.0,"gain_db":-9.0,"display_text":"<japanese sentence>","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: <contributor>, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]}
{"index":5,"unit":2,"kind":"pair_english","audio_key":"<64 lower hex>","seconds":2.71,"gap_after":0.5,"gain_db":0.0,"display_text":"<english sentence>","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: <contributor>, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]}
```

(Shown one entry per line; in the file they are elements of `entries`.) In fallback the unit holds
`pair_japanese` entries only, each with `gap_after` = the entry gap. A running order written by
the M1 build is read and aired unchanged (FR-022). An M1 build cannot read a file with pair
entries and records `running_order_unreadable` (M1 FR-028).

## `source/hosts/<feed-host>.json` (additions, FR-027)

The M1 form, every M1 field with its M1 meaning, and three optional fields (absent = null, so
an M1 file reads and a stored stop survives the deploy): `robots_good_read`, the last good read,
and `robots_failed_at` and `next_request_at` (data-model.md "Feed fetch state"):

```json
{"host":"<feed-host>","stop_reason":null,"next_fetch_at":"2026-12-20T09:00:00+00:00",
 "current_interval":10800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,
 "robots":{"fetched_at":"2026-12-20T06:00:00+00:00","status":"rules","body":"User-agent: *\n..."},
 "robots_good_read":{"fetched_at":"2026-12-20T06:00:00+00:00","status":"rules","body":"User-agent: *\n..."},
 "robots_failed_at":null,"next_request_at":"2026-12-20T06:00:01+00:00",
 "validators":{"<feed-url>":{"etag":null,"last_modified":null}}}
```

A 403 or 451 on robots.txt sets `stop_reason` as on the feed request.

## `as-run/as-run.jsonl` (additions)

A played pair entry, and the programme-level skip when news and pairs are both omitted:

```json
{"programme_id":"2026-12-20","entry_index":4,"event":"ended","kind":"pair_japanese","ref_ids":["9000001"],"scheduled_at":"2026-12-20T07:00:00+00:00","at":"2026-12-20T07:00:52+00:00","outcome":"played","reason":null}
{"programme_id":"2026-12-21","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-21T07:00:00+00:00","at":"2026-12-21T06:40:00+00:00","outcome":"skipped","reason":"content_omitted"}
```

`news_omitted` stays readable in older records and is never written by M2 (FR-018). An M1 build
skips `pair_*` and `content_omitted` lines as unreadable (plan.md "Risks").

Times in the examples are illustrative UTC values, not the lab's schedule.
