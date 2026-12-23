# Contract: director state root (M4 additions)

Adds to the M1 to M3 forms ([../../004-podcast-full-programme/contracts/state-root.md](../../004-podcast-full-programme/contracts/state-root.md)
and the earlier ones). Every JSON file is written atomically (temp file and rename, M1). Values are
invented. `RunningOrder`, `AsRunEntry`, `PairRecord`, `EpisodeRecord` and `GateResult` do not
change; mute writes no as-run record (the entry outcome `muted` stays unwritten).

## `playout/mute.json` (new, FR-014)

```json
{"on":true,"programme_id":"2026-12-23","changed_at":"2026-12-23T07:12:40+00:00"}
```

Written by playout's mute control only, when mute turns on; `unmute` and the end of mute's
programme remove it (a failed removal is retried at each entry boundary and after the gate
release), so the file exists only while mute is on. Missing = off with no change time. A file that
does not parse, or a record with `on` true and no `programme_id`, = off and one error log line. At
start-up, before playout goes on, the director applies it to the sink: on for a programme that has
not ended mutes the sink; otherwise the sink is unmuted and the file is removed: a file of an
ended programme, a file with `on` false, a record with `on` true and no `programme_id`, and a
file that does not parse.

## `programmes/<programme_id>.segments.json` (new; decided 2026-12-23)

```json
{"programme_id":"2026-12-23","segments":[
 {"kind":"news","status":"fallback","reason":"no_items","bulletin_built_at":"2026-12-22T06:41:09+00:00"},
 {"kind":"pairs","status":"ready","reason":null,"bulletin_built_at":null},
 {"kind":"podcast","status":"omitted","reason":"episode_too_long","bulletin_built_at":null}]}
```

Written by `RunningOrderExecutor` before the running order of the same programme, and also when
no running order is written because every segment was omitted (`content_omitted`); read by
`status` and the LAN page. Missing (a programme before M4) = segments unknown. Values are the
existing `SegmentKind`, `SegmentStatus` and `SegmentReason` wire names.

## `keys/` (new, FR-020)

The data-protection key ring of the director (`key-<guid>.xml`), written by ASP.NET Core data
protection. Never deleted by the director; deleting it ends every sign-in cookie. Not encrypted
at rest; it stays in the untracked state root, never in the repository, a fixture or a log.

## `source/hosts/<host>.json` (two optional fields)

| Field | Type | Rules |
|---|---|---|
| `last_request_at` | time? | the UTC time of the last request sent to the host (robots.txt, feed, enclosure, each hop); absent before M4 |
| `last_outcome` | string? | the HTTP status as three digits (`"200"`, `"304"`, `"503"`), or a fixed code: `transport_error`, `redirect_limit`, `redirect_refused`, `body_too_large`, `headers_refused`; absent before M4 |

An M3 file without them reads unchanged; an M3 build ignores them (unknown fields are ignored).
