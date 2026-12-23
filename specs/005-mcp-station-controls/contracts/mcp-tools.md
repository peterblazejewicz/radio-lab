# Contract: MCP tools of the director host (M4)

The director serves MCP over Streamable HTTP, stateless, at `POST /mcp` (research.md R2). Every
request carries `Authorization: Bearer <control token>`; a missing or wrong token, or the sign-in
cookie alone, gets 401 before any tool runs (FR-002). Exactly four tools (FR-001). Replies are
`CallToolResult` with `structuredContent` and one text block holding the same JSON. JSON rules
are M1's: snake_case names, string enums in snake_case, UTC times in ISO 8601 with `+00:00`.
Values below are invented. A contract test pins every field name with literals (SC-005 case 3).

| Tool | Annotations | Arguments |
|---|---|---|
| `status` | `readOnlyHint` true, `idempotentHint` true, `openWorldHint` false | none |
| `history` | `readOnlyHint` true, `idempotentHint` true, `openWorldHint` false | `programme_id`?, `from`?, `to`?, `page_size`?, `continuation`? |
| `mute` | `readOnlyHint` false, `destructiveHint` false, `idempotentHint` true, `openWorldHint` false | none |
| `unmute` | as `mute` | none |

## Errors (FR-004, FR-009)

`isError` true and `structuredContent` `{"schema_version":1,"error":"<code>"}`; never an address,
host name, port, path, URL of a lab host, token, cookie or exception text.

| Code | Tool | When |
|---|---|---|
| `invalid_filter` | `history` | `programme_id` together with `from` or `to` |
| `invalid_range` | `history` | one bound alone, a bound that does not parse, or `to` ≤ `from` |
| `invalid_page_size` | `history` | `page_size` below 1 or above `LabRadio:Mcp:HistoryMaxPageSize` |
| `invalid_continuation` | `history` | a continuation that does not decode, has another version, a negative offset or another filter |
| `sink_control_failed` | `mute`, `unmute` | the sink-mute command exited non-zero, did not start, or did not exit within `LabRadio:Playback:SinkControlTimeout`; nothing changed (FR-010) |
| `state_not_saved` | `mute`, `unmute` | the state changed in memory, the mute file write (`mute`) or removal (`unmute`, retried by playout) failed (the reply fields are present too) |
| `internal_error` | all | any other failure |

## `status` (FR-005 to FR-007)

```json
{"schema_version":1,
 "programme":{"programme_id":"2026-12-23","development":false,
   "start_at":"2026-12-23T07:00:00+00:00","hard_out_at":"2026-12-23T08:00:00+00:00",
   "phase":"airing","skip_reason":null,
   "segments":[{"kind":"news","status":"fallback","reason":"no_items"},
               {"kind":"pairs","status":"ready","reason":null},
               {"kind":"podcast","status":"omitted","reason":"episode_too_long"}]},
 "playout":{"state":"airing","entry_index":4,"kind":"news_item","unit":1},
 "mute":{"on":false,"programme_id":null,"changed_at":"2026-12-22T19:04:11+00:00"},
 "health":{
   "speech":"ready","model_server":"unreachable",
   "feeds":[{"feed_id":"news-a","role":"news","enabled":true,"stopped":false,"stop_reason":null,
             "last_request_at":"2026-12-23T04:31:02+00:00","last_outcome":"200",
             "backoff_until":null,"requests_today":3,"daily_cap":20}],
   "enclosure_hosts":[{"feed_id":"podcast-a","index":0,"stopped":false,"stop_reason":null,
             "last_request_at":null,"last_outcome":null,"backoff_until":null,
             "requests_today":0,"daily_cap":20}]},
 "gate_drops":{"window_days":7,"unparsable_lines":1,
   "feeds":[{"feed_id":"news-a","items_checked":31,
             "drops":{"number":2,"name":1,"overlap":0,"empty":0}}]}}
```

- `programme`: the current programme, else the day's scheduled programme (research.md R8); null
  only before the first programme. `phase`: `not_prepared`, `preparing`, `waiting_to_air`,
  `airing`, `ended`, `skipped`; `skip_reason` the programme-level reason when `skipped`, else
  null. `segments`: null when unknown (no segment file, or not yet built).
- `playout.state`: `idle`, `probing`, `airing` (with `entry_index`, `kind`, `unit` of the entry on
  air); the three fields are null for `idle` and `probing`. Mute does not change it.
- `mute.changed_at`: null when mute has not changed since the start of the director host and no
  mute file exists.
- `health.speech`: `ready`, `not_ready`, `unreachable`; `health.model_server`: `ready`,
  `unreachable`. `last_outcome`: the HTTP status as three digits or a fixed failure code (see
  [state-root.md](state-root.md)); null before the first request recorded by M4.
- `gate_drops`: rows with `at` in the 7 days up to the call, one per (`programme_id`, `item_id`),
  the last row; `items_checked` counts pass and drop rows of the feed.

## `history` (FR-008, FR-009)

Arguments: `programme_id` (string), or `from` and `to` (ISO 8601 with an offset; `at` ≥ `from`
and `at` < `to`), or neither; `page_size` (integer, default and maximum
`LabRadio:Mcp:HistoryMaxPageSize`); `continuation` (string, from the previous reply, same
filter).

```json
{"schema_version":1,
 "records":[{"programme_id":"2026-12-22.1","entry_index":0,"event":"ended","kind":"ident","ref_ids":[],
             "scheduled_at":"2026-12-22T10:00:00+00:00","at":"2026-12-22T10:00:05+00:00",
             "outcome":"played","reason":null,"development":true}],
 "continuation":"MS4xMDAuOWYzYzBhMWI3ZDJlNDQ1Ng"}
```

- `records`: `AsRunEntry` as stored, in log order, each with `development`. `continuation`: null
  when no further record matches; else base64url without padding of `1.<offset>.<fingerprint>`
  (research.md R9). Clients treat it as opaque.

## `mute` and `unmute` (FR-010 to FR-015)

```json
{"schema_version":1,"outcome":"muted",
 "mute":{"on":true,"programme_id":"2026-12-23","changed_at":"2026-12-23T07:12:40+00:00"}}
```

- `outcome` of `mute`: `muted` (the sink-mute command has ended with success; the entry on air
  plays on and is recorded as without mute), `already_muted`, `nothing_to_mute` (no programme in
  progress; mute stays off).
  `outcome` of `unmute`: `unmuted` (the sink-unmute command has ended with success; the sound is
  back at once, also mid-entry), `not_muted`.
- A reply that changed nothing ran no sink command and wrote no file and no as-run record
  (FR-015). A failed sink command gives the error `sink_control_failed` and changes nothing.
