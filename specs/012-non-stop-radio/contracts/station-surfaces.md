# Contract: page, display and newsroom status (M11)

Changes to the contracts of [M4](../../005-mcp-station-controls/contracts/), [M8](../../009-touch-display/contracts/display-routes.md)
and [M10](../../011-newsroom-agents/contracts/newsroom-status.md); what is not named here stays. All three read the same facts
(`StationDay`), so they cannot disagree on the block on air.

## LAN page `GET /page`

| Part | Content |
|---|---|
| block on air | as a programme today: units, texts, credits, audio of generated speech and pair clips; run-time fill in the order in which it began. Episodes and stories: title, credit and link, "room speaker only" |
| blocks of the day | for each: planned start in local time, parts (news, pairs), show titles or "Repeat of <HH:mm>", one state |
| before the first and after the last block | the next start in local time |
| paused | "The broadcast is paused.", beside the list of the blocks; also with an empty timetable |
| empty timetable, not paused | "No broadcast is planned." |
| development run | its block as the block on air, marked as a development run |

States as words: planned, in preparation, ready, on air, ended, filled. The audio route serves the entries of the block on air only, those
of its fill order included.

## Display `GET /control/display`

| Field of `DisplayState` | Change |
|---|---|
| `phase`, `cue`, `entry` | unchanged; `cue.programme_id` is the block id |
| `paused` | new, true or absent: the broadcast is paused, also with an empty timetable, and nothing plays |
| `next_start_local` | when idle: planned start of the next block, or of the block of now while it is late and nothing of it has a record; null when nothing is planned or `paused` |
| `muted`, `can_mute` | until Story 4; then gone |

| Idle | Text |
|---|---|
| next block known | "Next programme: yyyy-MM-dd HH:mm", as today |
| paused | "The broadcast is paused" |
| nothing planned, not paused | the station name alone |

"Repeat: " (`RunningOrderExecutor.RepeatMark`) stands before an episode that has aired, in repeat blocks and fill too.

### Mute button (from Story 4)

The display asks the audio output agent ([audio-output-agent.md](audio-output-agent.md)), not the director.

| Speaker state | Button |
|---|---|
| connected, not muted | "Mute" |
| connected, muted | "Unmute", and the mark "Muted" |
| not connected, no answer within `LabRadio:Display:RequestTimeout`, an error | none |

- It asks every 500 ms, and at once after a touch; a change that the agent made, by a call or at its set time, shows within 1 s. One that
  another program made at the sink shows after the next look of the agent, within 3 s.
- The two connections are independent: a lost agent never hides the entry on air, a lost director never hides the button.
- A failed touch shows a message for 5 s, as today.

## Newsroom status `POST /newsroom`

- 16 personas in each snapshot; `timetable` is the last one.
- Exactly six fields for each: the five of M10 and `block`, always present:

```json
{"id":"playout","name":"…","state":"working","started_at":"…","count":12,"block":"2026-12-30T0900"}
```

- `block` is the id of the block of the piece of work that began last, or an empty text. An id has a date and a time only, so no
  fetched text joins the stream.
- Route, credentials, limits, events and ends stay.

## Newsroom page

- Each persona shows its block: planned start in local time, or "development run"; nothing when empty.
- `source.js` also reports that all places are taken (429). The page then says "All places are taken." and tries again every 5 s.

## Log of accepted requests (FR-043)

`ControlTokenAuthenticationHandler` writes "refused" only when the request is refused. A request that the cookie or the read-only token
opens writes no such line. A refused request writes one line with the name of the credential and "missing" or "not accepted".
