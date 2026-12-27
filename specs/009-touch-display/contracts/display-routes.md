# Contract: display routes (M8)

Adds to the control routes of M1 and M7, whose rules stay in force: JSON of `RecordJson.Options` (snake_case, UTC times
with `+00:00`; only `next_start_local` is a local time without an offset). Values below are invented. Contract tests pin every route, name, code and status as a literal.

## Routes

| Route | Does |
|---|---|
| `GET /control/display` | gives the present state |
| `POST /control/display/mute` | mutes the room speaker (`MuteControl.MuteAsync`) |
| `POST /control/display/unmute` | unmutes it (`MuteControl.UnmuteAsync`) |

No route has a body, a query or a parameter. The checks run in this order, before anything is read or changed:

| Status | Body | When |
|---|---|---|
| 401 | none | missing or wrong control token |
| 429 | none | 4 display requests are being served, the three routes together; no queue |
| 403 | none | the remote address is missing or not loopback |
| 500 | none | any other failure; one error log line with the type of the exception |

## `GET /control/display`: 200

```json
{"phase":"on_air",
 "cue":{"programme_id":"2026-12-15","entry_index":8,"started_at":"2026-12-15T07:03:12.3456789+00:00"},
 "entry":{"kind":"pair_japanese","text":null,
   "japanese":[{"text":"犬","reading":"いぬ"},{"text":"が"},{"text":"水","reading":"みず"},{"text":"を"},
     {"text":"飲","reading":"の"},{"text":"む。"}],
   "english":null,"credit":"<credit line of the pair>; readings added"},
 "muted":false,"can_mute":true,"next_start_local":null}
```

| Field | Rule |
|---|---|
| `phase` | `on_air` with a cue, else `idle` |
| `cue`, `entry` | null when idle; both come from one read of the cue, so the content is that of the cue |
| `entry.kind` | the kind of the entry in the running order (`EntryKind`, never `programme`) |
| `entry.text` | the text of the running order; null for a pair |
| `entry.japanese` | for both entries of a pair: the parts in order; one part without a reading when no readings are given; else null. `reading` is absent when a part has none |
| `entry.english` | on `pair_english`: the text of the running order. On `pair_japanese` in a segment that airs in Japanese only: the English of the pool after the entry has ended, when the Japanese of the pool is that of the running order. Else null |
| `entry.credit` | the credit of the running order, or null. `; readings added` follows only when the reply gives a reading |
| `muted` | `MuteControl.State` |
| `can_mute` | true while a programme holds the programme gate: from the start of a preparation to the end of the programme |
| `next_start_local` | date and time of the next scheduled start in the time zone of the programme, without an offset: it is only shown; null on air |

Null fields are written. `muted`, `can_mute` and `next_start_local` are values of their own and can be one reply newer or
older than the cue. Idle:
`{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":false,"next_start_local":"2026-12-16T07:00:00"}`.

The reply has no schema version: no control route has one, and director and display are deployed together.

## `POST /control/display/mute` and `/unmute`

| Outcome of `MuteChange.Outcome` | Status | Body |
|---|---|---|
| `muted`, `already_muted`, `nothing_to_mute`, `unmuted`, `not_muted` | 200 | `{"outcome":"muted","muted":true}` |
| one of these, mute file not saved | 200 | the same; `MuteControl` writes its error line |
| `sink_control_failed` | 500 | `{"outcome":"sink_control_failed","muted":false}` |

`muted` is the state after the call. A repeat changes nothing more. The command goes on when the caller leaves, as in
M4. As in M4 too, an entry that is about to start waits for each sink command that runs or is queued before it, then for its
own: the mute applied again while mute is on, or an unmute that is still pending. A command that hangs is killed after
`DirectorSettings.SinkControlTimeout`, which includes the check of the default sink.

What the display shows:

| Reply | Display |
|---|---|
| 200 with `muted` or `unmuted` | takes `muted`; no message |
| 200 with `already_muted`, `not_muted` or `nothing_to_mute` | takes `muted`; no message |
| 500 with `sink_control_failed`, or no reply within the time-out | the message for 5 s and the state that the director last reported |
| any other status, or a body that cannot be read | as no reply: the message for 5 s and the state that the director last reported |

## Log and trace

| What | Level | Holds |
|---|---|---|
| a state request answered 200 | none | no line; the handler clears the recorded flag of its request span, so no span is exported |
| a touch | information | mute or unmute, outcome; programme id as scope |
| a sink command that fails | error (M4) | mute or unmute |
| a failed check of the default sink | warning, before the error line | another default sink, or not readable; no sink name |
| a refused or failed request | as for the other control routes | a 429 gives a span and no line; the display asks every 5 s while the connection is lost, so a wrong token does not fill the log |

Two framework categories go to Warning for the whole director, beside `Microsoft.AspNetCore.Hosting.Diagnostics`:
`Microsoft.AspNetCore.Routing.EndpointMiddleware` and `Microsoft.AspNetCore.Http.Result`. The other routes of the
director lose these framework lines too; the lines of the tools and triggers stay.

No URL, log line, span or process argument holds the token or a text of an entry.
