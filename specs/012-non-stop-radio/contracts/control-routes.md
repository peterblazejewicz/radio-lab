# Contract: control routes of the director (M11)

All routes below: control token as a bearer token (401 without it, with a wrong one, with the sign-in cookie or the read-only token) and a
loopback remote address (403 for any other, before anything is read). JSON in the form of `RecordJson.Options`. Instants are UTC.

| Route | Since | Does |
|---|---|---|
| `POST /control/prepare` (`DevelopmentTrigger.Route`) | M1, changed | starts a development run |
| `POST /control/pause` | Story 1 | pauses the broadcast |
| `POST /control/resume` | Story 1 | resumes it |
| `GET /control/status` | Story 4 | the facts of the MCP tool `status`, for blocks |
| `GET /control/display` (`DisplayState.Route`) | M8, changed | the state of the display ([station-surfaces.md](station-surfaces.md)) |
| `POST /control/display/mute`, `/unmute` | M8, until Story 4 | then 404 |
| `/mcp` | M4, until Story 4 | then 404 |

## `POST /control/prepare`

| Query | Valid values | Without it |
|---|---|---|
| `blocks` | 1 to 6 | 1 |
| `minutes` | 5 to 60, for each block | 60; without both numbers at most up to the end of the window |
| `feed` | id of a configured podcast feed | the lasting shows in turn |

`blocks` × `minutes` is at most 120.

| Status | Body | When |
|---|---|---|
| 202 | `{"outcome":"started","programme_id":"2026-12-30.1","blocks":[{"id":"2026-12-30.1","start_at":"…","end_at":"…"}, …]}` | started; `programme_id` is the first block, as before |
| 409 | `{"outcome":"busy"}` | a timetable is set and the broadcast is not `paused`; or a development run is on |
| 409 | `{"outcome":"off_air"}` | now is outside the window; the run would end after it; without numbers fewer than 5 minutes are left |
| 400 | `{"error":"invalid_run"}` | another number, more than 120 minutes |
| 400 | `{"error":"unknown_feed"}` | as before |

Checks in the order 400, `off_air`, `busy`. The run is stored before the reply.

## `POST /control/pause` and `/control/resume`

| Route | Status | Body | When |
|---|---|---|---|
| pause | 200 | `{"broadcast":"pausing","since":"…","running":["entry","preparation","download"]}` | something of the broadcast still runs; `running` has what does |
| pause | 200 | `{"broadcast":"paused","since":"…","running":[]}` | nothing runs any more |
| resume | 200 | `{"broadcast":"on_air"}`, with an empty timetable `{"broadcast":"none"}` | resumed, or not paused before |
| resume | 409 | `{"outcome":"busy"}` | a development run is on; the pause stays |
| both | 500 | – | the file could not be written; nothing changed |

- A repeated pause changes nothing, also not `since`; so asking again tells whether the board is free.
- With an empty timetable a pause is accepted and kept; it matters when a timetable is set. Until the resume the state is `paused`, not
  `none`, on every surface.

## `GET /control/status`

`schema_version` is 6 (the MCP reply had 5). Present parts without a change: `health`, `gate_drops`, `archive`, `shows`, `playout`. Removed:
`mute`, `programme`. New:

```json
{
  "schema_version": 6,
  "broadcast": {"state": "on_air", "since": null, "running": [], "development_run": null},
  "day": {
    "date": "2026-12-30", "start_at": "…", "end_at": "…",
    "on_air": "2026-12-30T0900", "next_start_at": "…",
    "filled_seconds": 1260.5, "silent_seconds": 0,
    "blocks": [
      {"id": "2026-12-30T0900", "start_at": "…", "end_at": "…", "news": true, "pairs": true, "shows": ["show-a"], "repeats": null,
       "state": "on_air", "reason": null, "filled_seconds": 0, "segments": [{"kind": "news", "status": "ready", "reason": null}]}
    ]
  }
}
```

- `day` is the broadcast day of now, before its start and after its end too; null with an empty timetable. `state`: the values of
  data-model.md, "State of a block". `segments` as before; null when unknown.
- `development_run`: null, or its blocks in the same form.
- `filled_seconds`: played fill, planned and run-time. `silent_seconds`: the silence records of the day, and a silence that still lasts.
- A dependency that does not answer gives its known value in `health`, never an error of the route.

## Log

One line for each accepted pause, resume and development run. A refused call logs its outcome. No line has a token.
