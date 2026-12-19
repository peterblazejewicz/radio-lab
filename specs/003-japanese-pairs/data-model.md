# Data model: M2 Japanese pairs

Adds to the M1 data model ([../002-first-bulletin/data-model.md](../002-first-bulletin/data-model.md)),
which stays in force. Records marked **contracts** live in `LabRadio.Contracts` (Apache-2.0,
FR-024); the others are internal to `LabRadio.Director.Host` or `LabRadio.Pairs.Import`. File
layouts and JSON forms are in [contracts/state-root.md](contracts/state-root.md) (director) and
[contracts/import-state-root.md](contracts/import-state-root.md) (import). JSON rules are M1's:
snake_case names, string enums in snake_case, unknown fields ignored, a missing required field or
a disallowed null makes a record unreadable. Every value in a closed list below is one constant
in the type that owns it. No M1 field is removed, renamed or given a new meaning (FR-022).

## PairRecord (contracts, new)

| Field | Type | Rules |
|---|---|---|
| `pair_id` | long | the Japanese sentence id; unique in the pool |
| `ja` | string | the Japanese sentence, NFC-normalised; not empty |
| `en` | string | the English sentence, as exported; not empty |
| `en_id` | long | the lowest English sentence id linked to `pair_id` (FR-002) |
| `audio_id` | long | the lowest audio id of the sentence with a CC BY or CC BY-NC recording whose contributor field is not empty (FR-002, FR-006) |
| `audio_key` | string | 64 lower hex: the SHA-256 of the normalised WAV; `audio/<audio_key>.wav` |
| `seconds` | double | > 0; the length of the normalised WAV |
| `ja_length` | int | Unicode code points of the NFC text; ≥ 1 (readable); ≤ 20 to be a candidate (the level filter, FR-009) |
| `source_url` | string | the public sentence URL, `<clip host>/en/sentences/show/<pair_id>` |
| `credit` | string | `Tatoeba, <source_url>; audio: <contributor>, <audio_licence>, loudness-normalised; text: <text_licence>` |
| `text_licence` | string | `CC0 1.0` when both sentences are in the CC0 export; else `CC BY 2.0 FR` |
| `audio_licence` | string | the recording's licence as exported: `CC BY <version>` or `CC BY-NC <version>` |
| `loudness_lufs` | double | integrated loudness after normalisation; at least the loudness floor of the run that stored it |
| `true_peak_dbtp` | double | true peak after normalisation; ≤ -1.5 |

Readable (FR-009, spec edge cases): every field present and of its type, `ja` and `en` not
empty, `ja_length` ≥ 1, `seconds` > 0, `audio_key` 64 lower hex, `pair_id` unique (a second
record with the same `pair_id` is skipped and counted). An unreadable record is skipped and
counted, and is no candidate.

## Pair pool

- `pairs/pool.jsonl` in a state root: one `PairRecord` per line, in no particular order (FR-009 does
  not depend on order). Written only whole (temporary name, then rename) by the import and by the
  copy step (FR-007). The director only reads it.
- A later import keeps a record only while the join gives its pair the same audio id: a changed
  audio id removes the record and the new recording is fetched, so the credit never names the new
  recording's contributor for the old WAV.
- One clip per record: `audio/<audio_key>.wav`, mono `pcm_s16le` at the source sample rate.

## Candidate and choice (director, internal)

- Candidate: a readable record with `ja_length` ≤ 20 whose `audio/<audio_key>.wav` exists with a
  valid RIFF size (FR-009).
- Airing count of a pair: the `ended` as-run records with outcome `played`, kind
  `pair_japanese` and `ref_ids` = [`pair_id`], under a scheduled `programme_id` (a scheduled
  programme), or under any `programme_id` (a development run, FR-010).
- Choice: `seed = SHA-256(UTF-8(programme_id))`; `rank = SHA-256(seed ‖ UTF-8(pair_id decimal))`;
  from the lowest airing count up, a whole group while it fits, else the remaining places from
  that group in ascending rank (unsigned bytes; ties by `pair_id`); at most 5 (research.md R6).
- Air order: `ja_length` ascending, then `pair_id` ascending.

## SegmentResult (contracts, M1; additions)

| Field | M2 change |
|---|---|
| `kind` | gains `pairs` |
| `status` | unchanged: `ready`, `fallback`, `omitted` |
| `reason` | the segment failure; gains `pool_unavailable`, `no_candidates`, `english_failed`; the pairs segment also uses `speech_unavailable`, `budget_exhausted`, `executor_failed` |
| `entries` | pairs ready: per pair `pair_japanese` then `pair_english`; pairs fallback: `pair_japanese` only; omitted: empty |

`SegmentEntry` of a pair: `kind` `pair_japanese` (`audio_key` from the pool, `seconds` from the
pool, `display_text` = `ja`) or `pair_english` (`audio_key` and `seconds` of the rendered English,
`display_text` = `en`); both `credit` = the pair's credit line and `ref_ids` = [`pair_id`
decimal].

Pairs segment states: started → pool read (missing, read error or no readable line → omitted
`pool_unavailable`) → candidates (none → omitted `no_candidates`) → chosen (the pairs budget ends
before it → omitted `budget_exhausted`, FR-014) → speech not ready
(fallback `speech_unavailable`) | English loop → ready (1–5 pairs) | fallback (`english_failed`,
`budget_exhausted`). A caught exception → omitted `executor_failed` before the choice, fallback
`executor_failed` after it. Only a cancelled run token ends the executor without a result.

## Slots (director workflow state, internal, new)

| Field | Type | Rules |
|---|---|---|
| `news` | `SegmentResult?` | the news result; null until it arrives |
| `pairs` | `SegmentResult?` | the pairs result; null until it arrives |

State of `RunningOrderExecutor`, key `slots`, private scope, one value per run (starts empty).
Transitions: empty → one slot filled (no output) → both filled (build once, one
`ProgrammeOutcome`). A second result of a filled kind is ignored. A run that ends with a slot
empty has no output: `workflow_failed` (FR-016).

## RunningOrder (contracts, M1; additions)

`RunningOrderEntry` changes only in its value ranges:

| Field | M2 rule |
|---|---|
| `unit` | 0 ident; 1..k the news units of M1 (when news is not omitted); k+1 the pairs unit (when pairs is not omitted); last: sign-off |
| `kind` | gains `pair_japanese`, `pair_english` |
| `gap_after` | `Programme:PairPause` on a `pair_japanese` entry followed by its `pair_english`; else `Programme:EntryGap`; 0 on the last entry |
| `gain_db` | `Playback:Gain:Tatoeba` on `pair_japanese`; `Playback:Gain:Speech` on every other kind; ≤ 0 |
| `display_text` | the Japanese or English sentence on pair entries |
| `credit` | the pair's credit line on pair entries |
| `ref_ids` | [`pair_id` decimal] on pair entries |

Invariant: within the pairs unit every `pair_english` directly follows the `pair_japanese` of the
same `pair_id`; a pairs unit holds 1–5 pairs.

## AsRunEntry (contracts, M1; additions)

- `kind` gains `pair_japanese`, `pair_english`; `ref_ids` of a pair entry is [`pair_id`].
- Programme-level reasons: `content_omitted` added (news and pairs both omitted); `news_omitted`
  stays readable and is never written by M2 (FR-018). The other closed lists are M1's.
- "Aired" for news stays M1's, read only from `news_item` records; "aired" for pairs reads only
  `pair_japanese` records (research.md R9).

## ProgrammeOutcome (director workflow output, internal)

`reason` of a skipped outcome of `RunningOrderExecutor`: `content_omitted`, `ident_unavailable`,
`running_order_failed` (M1's `news_omitted` is no longer produced).

## Programme lifecycle (M1; changed transitions)

preparing → skipped now takes `content_omitted` in place of `news_omitted`; preparing → running
order written also when the news is omitted and the pairs are ready or in fallback (ident, pairs
unit, sign-off). A preparation whose run ends with a slot empty → skipped `workflow_failed`
(M1).

## Feed fetch state (director, M1; additions, FR-027)

`source/hosts/<feed-host>.json` keeps every M1 field with its M1 meaning; the robots.txt decision
is the one under "Import records" (same fields, same rules).

| Field | Type | M2 rule |
|---|---|---|
| `robots` | object? | M1, unchanged: the last read; `rules` or `unavailable` for a good read, `unreachable` for any other |
| `robots_good_read` | object? | new, optional (absent = null): as in the clip fetch state |
| `robots_failed_at` | time? | new, optional (absent = null): as in the clip fetch state |
| `next_request_at` | time? | new, optional (absent = null): the `Crawl-delay` spacing, written before each request (start + delay) and after it (end + delay); no floor |

Transitions (M1 order): stop → not due → cap → robots.txt decision (a 403 or 451 stops the
source; no fetch allowed → no feed request, the next attempt at the normal next fetch or a later
`Retry-After` end) → feed request. Each feed fetch under stored rules logs the review warning
(the time of the read; review the source's robots.txt, licence and terms).

## Import records (import, internal)

### Export rows

| File | Columns used |
|---|---|
| `jpn_sentences.tsv`, `eng_sentences.tsv` | sentence id, language, text |
| `jpn-eng_links.tsv` | two sentence ids (either order) |
| `sentences_with_audio.csv` | sentence id, audio id, contributor, licence (the fifth column is not read) |
| `sentences_CC0.csv` (optional) | sentence id (four columns; the other three are not read) |

### Join counts (FR-002)

`JoinCounts`, logged in `run_started`: `japanese_sentences`, `with_licensed_audio`,
`linked_to_english`, `within_length`, `pairs`; per file `lines_skipped`.

The per-run counts `kept`, `added`, `removed`, `failed` and `dropped` are not join counts; they
are logged in `run_ended`.

### Clip fetch state (per host)

| Field | Type | Rules |
|---|---|---|
| `host` | string | lower case |
| `stop_reason` | string? | `http_403` or `http_451`; set → no request, now or after a restart |
| `next_request_at` | time | the crawl-delay spacing: written before each request (start + delay) and after it (end + delay) |
| `backoff_until` | time? | the end of a `Retry-After` or backoff wait; null when none |
| `backoff` | duration | the current doubled backoff in seconds, at most 24 h; 0 after a success |
| `robots_good_read` | object? | the last good robots.txt read (FR-027): `fetched_at`, `status` (`rules` or `unavailable`), `body` (text, within the size cap, empty for an empty 2xx body; null when `unavailable`); null before the first; optional (absent = null) |
| `robots_failed_at` | time? | the first server error (429 or 5xx) on robots.txt since the last good read; null when none, cleared by a good read; optional (absent = null) |

The next request waits until the later of `next_request_at` and `backoff_until`.

### robots.txt decision (feeds and import, FR-027)

| Reply | Result |
|---|---|
| 2xx, body within the size cap | good read, `rules` (an empty body: no restrictions): `robots_good_read` replaced, `robots_failed_at` cleared |
| 4xx other than 403, 429, 451 | good read, `unavailable` (no restrictions): as above |
| 403 or 451 | `stop_reason` `http_403` or `http_451` |
| 429 or 5xx | `robots_failed_at` set if null; until it + 12 h, no request but robots.txt; then the rules of `robots_good_read` if its `fetched_at` is at most 30 days old, each fetch logging the review warning; else no request but robots.txt |
| timeout, transport error, redirect over the limit or off the host, body over the size cap, any status not named above (a 1xx, for example) | no request but robots.txt; `robots_good_read` not used; `robots_failed_at` unchanged |

A `Retry-After` (cap 24 h) on any of them holds every request, robots.txt included, to its end.
Between any two requests to the host the `Crawl-delay` of the rules in use applies (cap 24 h;
the import's floor 8 s). A good read is used for 24 h; while `robots_failed_at` is set, and
after an unreachable read, robots.txt is read at each next attempt.

### Import log records

| `event` | Fields |
|---|---|
| `run_started` | `at`, `import_version`, `ffmpeg_version` (first line of `ffmpeg -version`), `text_licence_source` (`cc0_export` or `cc_by_only`), the `JoinCounts` |
| `robots` | `at`, `status` (`rules`, `unavailable`, `stopped` (403 or 451), `server_error` (429 or 5xx, no fetch allowed), `stored_rules` (429 or 5xx, the last good read in use), `unreachable` (timeout, transport error, redirect over the limit or off the host, body over the cap, any status not named)), `http_status` (null when none), `crawl_delay` (seconds, after the floor), `good_read_at` (the `fetched_at` of the read in use; null unless `stored_rules`), `robots_failed_at` (null when none) |
| `robots_review` | `at`, `path` (the clip path), `good_read_at`, `robots_failed_at`: one per clip request under `stored_rules`; the console prints the same warning, which asks for a review of the source's robots.txt, licence and terms |
| `request` | `at` (request start), `path` (path and query only), `kind` (`robots`, `clip`, `redirect`), `status` (HTTP status or null), `ended_at` |
| `clip` | `at`, `audio_id`, `pair_id`, `result` (`stored`, `dropped`, `failed`), `reason` (null when stored), `http_status`, `content_type`, `final_host`, `hops`, `bytes`, `source_channels`, `source_rate`, `before` and `after` (`i_lufs`, `tp_dbtp`; null when not measured), `gain_db`, `seconds`, `audio_key`, `stderr_tail` (only when `reason` is `measure_failed`: FFmpeg's standard error as the runner captured it, its last 4,096 characters, redacted whole first (the input and output paths replaced by `<source>` and `<output>`, any other absolute path by `<path>`, AGENTS.md 10.1), then cut to its last 512 characters) |
| `run_ended` | `at`, `stored`, `dropped`, `failed`, `kept`, `added`, `removed`, `pool_size`, `min_request_gap` (seconds between consecutive request starts; null with fewer than 2), `stop_reason` (null, `http_403` or `http_451` (any request, robots.txt included; exit 69), `robots_unreachable` (robots.txt cannot be read and FR-027 allows no fetch; exit 75), `interrupted`) |

Closed `reason` list of a clip: `dropped`: `below_floor` (after-loudness under the floor, or no
measurable loudness), `true_peak_over` (after-TP above -1.5 dBTP), `measure_failed` (FFmpeg exit
code other than 0, truncated output, or an output WAV whose header cannot be read); `failed`: `robots_disallowed`, `http_status`,
`redirect_limit`, `redirect_refused`, `body_too_large`, `content_type`, `timeout`, `transport`,
`source_stopped` (each pair not yet fetched after a 403 or 451 on a clip request, with no request;
after a robots.txt stop or exit 75 the pairs not reached get no clip record). No record holds
sentence text or a contributor name.

### Clip life (one unit of work)

not stored → requested (body held in memory, capped) → source stored (`import/sources/<audio_id>`) → normalised
(`import/work/`) → `audio/<audio_key>.wav` + pool record | dropped (logged; source kept) | failed
(logged; requested again by the next run). A stored source with no WAV is normalised again on
each run that is not stopped, with no request.
