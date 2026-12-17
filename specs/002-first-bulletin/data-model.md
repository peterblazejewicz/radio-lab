# Data model: M1 first bulletin

Records marked **contracts** live in `LabRadio.Contracts` (Apache-2.0, FR-042); the others are
internal to `LabRadio.Director.Host`. File layouts and JSON forms are in
[contracts/state-root.md](contracts/state-root.md). JSON: snake_case names, string enums in
snake_case, unknown fields ignored on read (FR-041). Times are UTC `DateTimeOffset` values
written in ISO 8601 with offset `+00:00`; durations and `seconds` are numbers of seconds. Every
value in a closed list below is one constant in the type that owns it.

## FeedItem (contracts)

| Field | Type | Rules |
|---|---|---|
| `item_id` | string | canonical link: `rdf:about`, else `link`; absolute URI; scheme and host lower case; no fragment (FR-001) |
| `feed_id` | string | `mainichi-en` in M1 |
| `source_name` | string | `The Mainichi` in M1 |
| `title` | string | white space collapsed; not empty (an item without a title is skipped) |
| `lead` | string | the feed description, white space collapsed; may be empty |
| `published_at` | time? | `dc:date`; null when missing or unparsable |
| `fetched_at` | time | time of the fetch that first stored the item |
| `url` | string | the item `link` as served |

## Fetch state (per host)

| Field | Type | Rules |
|---|---|---|
| `host` | string | lower case |
| `stop_reason` | string? | `http_403` or `http_451`; set → no request to the host |
| `next_fetch_at` | time | earliest next feed request (interval, jitter, backoff, `Retry-After` or the cap: the later of the next UTC midnight and the normal next fetch) |
| `current_interval` | duration | the base or the doubled interval, at most 24 h |
| `request_day` | date | UTC date of `request_count` |
| `request_count` | int | requests of `request_day`, 0–20; robots.txt and redirect hops count |
| `robots` | object? | `fetched_at`, `status` (`rules`, `unavailable`, `unreachable`), `body` (text, within the size cap) |
| `validators` | map | per feed URL: `etag`, `last_modified` (strings, as received) |
| `feed_floor` | duration | the larger of the `ttl` and the `syn` period of the last parsed feed body; 0 when the body has neither |

Transitions: `next_fetch_at` passes → check stop, cap, robots (read again when older than 24 h)
→ request → 200 (store, `feed_floor` from the body, reset interval) | 304 (no change, reset interval) | `Retry-After` |
error (double) | 403 or 451 (stop, terminal until the file is deleted) | the cap stops the attempt
(before its first request, after the robots.txt request or after a redirect hop): `next_fetch_at` =
the later of the next UTC midnight and the normal next fetch.

## Brief (contracts)

| Field | Type | Rules |
|---|---|---|
| `item_id` | string | stamped by the host; the model never echoes it |
| `text` | string | the writer's reply text as returned |

## GateResult (contracts)

| Field | Type | Rules |
|---|---|---|
| `item_id` | string | |
| `verdict` | enum | `pass`, `drop` |
| `rule` | enum? | `number`, `name`, `overlap`, `empty`; null on pass |
| `token` | string? | the failing span, name part or shared run; `""` for rule `empty`; null on pass |
| `overlap_score` | int | longest shared run in words, 0 when not computed (`empty`) |
| `programme_id` | string | |
| `feed_id` | string | |
| `at` | time | |

Readers dedupe by (`programme_id`, `item_id`), last row wins (FR-017).

## Writer call (internal)

- `WriterInput`: `item_id`, `title`, `user_message` (the `[user]` section of the frozen T prompt
  rendered with the title alone: `Title: <title>`). This rendered user message is the "writer
  input text" everywhere: in FR-038, in the replay key and in `ReplayRecord.input`.
- `WriterReply`: `status` (`ok`, `writer_error`), `text`, `error` (`timeout`, `transport`,
  `http_status`, `reasoning`, `replay_miss`), `finish_reason`. Only `ok` goes to the gate.

## SegmentResult (contracts)

| Field | Type | Rules |
|---|---|---|
| `kind` | enum | `news` in M1 |
| `status` | enum | `ready`, `fallback`, `omitted` |
| `reason` | enum? | null when ready; else the fresh-news failure: `speech_unavailable`, `writer_unavailable`, `continuity_failed`, `no_items`, `all_items_dropped`, `budget_exhausted`, `executor_failed` |
| `entries` | list | `SegmentEntry`; ready and fallback: date line, attribution, 1–5 items; omitted: empty |

`SegmentEntry`: `kind` (`date_line`, `attribution`, `news_item`), `audio_key` (64 lower hex),
`seconds` (> 0 and ≤ `LabRadio:Speech:SegmentLimit`), `display_text`, `credit` (`The Mainichi` on news entries), `ref_ids` (the
`item_id` of a news item; empty otherwise).

Invariant: Σ(`seconds` + entry gap) over the entries < 60 and at most 5 `news_item`s (SC-004).

News segment states: started → (speech down | writer unhealthy) → fallback path; started →
looping → ready (≥ 1 item) | fallback path (0 items, continuity failure, exception); fallback
path → fallback (last good bulletin ≤ 48 h, WAVs present) | omitted.

## Last good bulletin (internal)

| Field | Type | Rules |
|---|---|---|
| `build_time` | time | when the ready run ended |
| `programme_id` | string | a scheduled id only (FR-037) |
| `date_line` | string | its own date line text |
| `source` | string | `The Mainichi` |
| `english_text` | list of string | item texts in order |
| `ref_ids` | list of string | item ids in order |
| `entries` | list | `SegmentEntry` as aired |

Written only by a scheduled run that ends ready; never by fallback, omitted or development runs.
Its `audio_key`s are kept from pruning.

## RunningOrder (contracts)

| Field | Type | Rules |
|---|---|---|
| `programme_id` | string | `yyyy-MM-dd` (the UTC date of `start_at`, FR-034), or `yyyy-MM-dd.<n>` for a development run |
| `start_at` | time | |
| `hard_out_at` | time | > `start_at` |
| `entries` | list | `RunningOrderEntry`, `index` 0..n-1 in play order |

`RunningOrderEntry`:

| Field | Type | Rules |
|---|---|---|
| `index` | int | 0-based, unique |
| `unit` | int | 0 ident; 1 date line + attribution + first item; 2.. each further item; last: sign-off |
| `kind` | enum | `EntryKind`: `ident`, `date_line`, `attribution`, `news_item`, `sign_off` |
| `audio_key` | string | 64 lower hex; `audio/<audio_key>.wav` exists when written |
| `seconds` | double | > 0 and ≤ `LabRadio:Speech:SegmentLimit` |
| `gap_after` | double | `Programme:EntryGap`; 0 on the last entry |
| `gain_db` | double | ≤ 0 (speech kind gain) |
| `display_text` | string | the spoken text |
| `credit` | string? | `The Mainichi` on news entries |
| `ref_ids` | list of string | item ids of a news item |

## AsRunEntry (contracts)

| Field | Type | Rules |
|---|---|---|
| `programme_id` | string | |
| `entry_index` | int? | null on a programme-level record |
| `event` | enum | `ended` in M1 (`started` from M5) |
| `kind` | enum | `EntryKind`: an entry kind, or `programme` (programme-level records only) |
| `ref_ids` | list of string | copied from the entry |
| `scheduled_at` | time | the programme's `start_at`; for `running_order_unreadable`, the time of the read |
| `at` | time | when the record is written |
| `outcome` | enum | `played`, `skipped`, `failed`, `muted` (no M1 path writes `muted`) |
| `reason` | enum? | null when played |

Closed reason lists (FR-048):

- Programme level (`kind` `programme`, `outcome` `skipped`): `missed_slot`,
  `preparation_timeout`, `preparation_failed` (restart run used up), `workflow_failed` (the run
  ended with a workflow error event or with no output), `news_omitted`, `ident_unavailable`,
  `running_order_failed`, `running_order_unreadable` (playout cannot read the running order),
  `sink_unavailable`, `hard_out`.
- Entry level: `hard_out`, `unit_incomplete`, `sink_unavailable`, `ident_unavailable` (outcome
  `skipped`; the last one for every remaining entry once the ident entry did not play);
  `shutdown`, `player_failed` (outcome `failed`).

Rules: a programme has either one record per entry or one programme-level record, never both;
a programme-level record makes its `programme_id` terminal; "aired" = `ended` with `played`
under a scheduled `programme_id` (a development run's records never count as aired; FR-006).

## Phrase index (internal)

Map: continuity text → `{id, seconds}`. Updated after every continuity `speak` whose WAV is
stored; a lookup counts only when `audio/<id>.wav` exists and validates.

## Replay record (internal)

| Field | Type | Rules |
|---|---|---|
| `key` | string | SHA-256 hex of `<prompt_sha256>\n<input>\n<model_file>` |
| `prompt_sha256` | string | the frozen prompt hash |
| `input` | string | the writer input text (`WriterInput.user_message`) |
| `response` | string | reply text |
| `reasoning` | string? | reasoning text, when the reply had any |
| `finish_reason` | string? | as returned |
| `model_file` | string | `LabRadio:Writer:ModelFile` |
| `at` | time | |

## Preparation counter (internal)

`{programme_id, starts}`; `starts` is written as the run's number before the run begins: 1 for
the first run, 2 for the one restart run. A start that reads 2 records `preparation_failed`.

## Workflow messages (internal)

- `PrepareProgramme` (start message) = `ProgrammeWindow` (workflow state, scope `programme`):
  `programme_id`, `start_at`, `hard_out_at`, `speech_ready` (bool).
- `SelectedItems`: `items` (0–8 `FeedItem`s, in order).
- `ProgrammeOutcome` (the only workflow output): `programme_id`, `status` (`written`,
  `skipped`), `reason` (a programme-level reason of `RunningOrderExecutor`: `news_omitted`,
  `ident_unavailable`, `running_order_failed`; null when written).

## Programme lifecycle (derived from the state files)

| State | Evidence |
|---|---|
| scheduled | no counter, no running order, no as-run record |
| preparing | counter written, no running order, no programme-level record |
| skipped (terminal) | programme-level record (any reason) |
| running order written | running-order file, no as-run record, before `start_at` or waiting for the probe |
| airing | running-order file and some entry records |
| done (terminal) | a record for every entry |

Transitions: scheduled → preparing (`start_at - lead`, `missed_slot` check passes) | skipped
(`missed_slot`); preparing → running order written | skipped (`news_omitted`,
`ident_unavailable`, `running_order_failed`, `preparation_timeout`, `preparation_failed`,
`workflow_failed`);
preparing → preparing (one restart run) ; running order written → airing | skipped (`hard_out`,
`sink_unavailable`, `running_order_unreadable`, or found after `hard_out_at` with no record); airing → done (also a file found
after `hard_out_at` with some records: each unrecorded entry `skipped`, reasons of FR-028).
