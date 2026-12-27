# Data model: M8 touch display with readings

Wire forms: [contracts/display-routes.md](contracts/display-routes.md) and
[contracts/readings-record.md](contracts/readings-record.md).

## Shared records (`LabRadio.Contracts`)

| Type | Fields | Rule |
|---|---|---|
| `ReadingPart` (new) | `Text`, `Reading?` | `TextOf(parts)` joins the texts; import and director use it for the join check |
| `PairRecord` (extended) | + `Readings?`, last parameter | null: not done or not judged; else a list whose texts are `Ja` |
| `CueEvent` (new) | `ProgrammeId`, `EntryIndex`, `StartedAt` | `StartedAt` is the `at` of the `started` record |
| `DisplayState` (new) | `Phase`, `Cue?`, `Entry?`, `Muted`, `CanMute`, `NextStartLocal?` | one reply; holds the three route constants |
| `DisplayPhase` (new) | `OnAir`, `Idle` | derived from the cue |
| `DisplayEntry` (new) | `Kind`, `Text?`, `Japanese?`, `English?`, `Credit?` | content of the cue's entry |
| `DisplayMuteReply` (new) | `Outcome`, `Muted` | reply of a touch |

`RunningOrder` and `AsRunEntry` do not change.

## Readings at import (`LabRadio.Pairs.Import/Readings/`)

```text
sentence --analyser--> words --table--> words with a reading, a table reading or a reason
  --alignment--> parts
  --judge (only words with an analyser reading)--> parts without the rejected ones --> pool, then log
```

| Word comes from | Before the judge | Listed for the judge |
|---|---|---|
| analyser, reading aligned | shown | yes |
| a row of the table | shown | no; stands with its reading in the sentence |
| the two classes, no row; or 十分, 人気, 一月, 何分 as one word | `held_back` | no |
| analyser, reading not kana or none | `no_reading` | no |
| reading does not match in exactly one way | `not_aligned` | no |

| Judge's answer | Result |
|---|---|
| valid; `right`, or `wrong` with the same or no reading | kept |
| valid; `wrong` with another reading | that word loses its reading, `judged_wrong`; the named reading is not used |
| not valid, an HTTP status other than 200, no answer in time, twice | the whole sentence has no `Readings`, table readings included; `not_judged` for each kanji word |

A sentence with no listed word is done without a request.

## Cue (`LabRadio.Director.Host/Playout/`)

`PlayoutCue(RunningOrder Order, RunningOrderEntry Entry, DateTimeOffset StartedAt, bool Ended)`: one immutable value
behind `PlayoutService.Cue`, beside `PlayoutService.State`, which does not change.

```text
null --`started` record of an entry--> (entry, Ended false) --its `ended` record--> (entry, Ended true)
  --`started` record of the next entry--> (next entry, Ended false) ...
  --end of the air, also by a stop or a failure--> null
```

| Case | Cue |
|---|---|
| lead-in | set before the player starts |
| gap, probe between two units | the last entry stays |
| probe before the first entry; programme-level skip | null |
| skipped entry or unit, hard out | never set for it |
| resume | null until the first new `started` record |
| failed entry | stays with `Ended` until the next start |

## Display state (`LabRadio.Director.Host/Display/`)

One singleton builds the reply. It keeps two values under a private lock that only display requests take:

| Value | Key | Read again |
|---|---|---|
| the `PairRecord` of the cue, or null | programme id, entry index | with the next cue; a missing or unreadable pool is kept as null too |
| the next start | on-air day, length of the as-run file before the read | when one of the two changes |

- Readings: the pool's Japanese equals the running order's (ordinal) and the join holds; else one part.
- English on a Japanese entry: the running order has no `pair_english` with the same pair id, the cue has `Ended`, and
  the Japanese is equal.
- Next start, in the time zone of the programme (`ProgrammeClock.LocalTime`): today's `ProgrammeDay.StartAt` until the as-run log has a record with today's `ProgrammeDay.ProgrammeId`;
  then the next day's. A development run has another id and does not count.
- `CanMute`: a property of `MuteControl` (the programme gate has a holder), which `MuteControl.MuteAsync` uses too.

## Display program (`LabRadio.Display`)

| Input | Set by |
|---|---|
| last state | each valid reply; its `Muted` is not taken when the request left before the reply of a touch came |
| time since the last answer (a reply that is valid) | monotonic clock; starts with the program |
| touch under way | the touch, until its reply or the time-out |
| message, with its start | a failed touch; not an outcome that changes nothing |

A pure function gives the screen. The first match wins:

| Condition, looked at after each request | Screen |
|---|---|
| a request had no answer, and the last answer is at least the time-out ago | "No connection to the radio"; no entry, no button, no message |
| no state yet | empty and dark |
| `on_air` | entry, credit; button when `CanMute` or `Muted`; message for 5 s |
| `idle` | station name (one constant in `LabRadio.Shared`, which the LAN page uses too), "Next programme: 2026-12-16 07:00", the local time of the reply as it is; button when `CanMute` or `Muted`; message for 5 s |

- "No answer" to a request for the state is a refused connection, a time-out, a status other than 200 or a body that
  cannot be read. The reason is logged once per loss. A reply to a touch does not count for the time since the last
  answer.
- The button says `Mute` or `Unmute` after the last reported `Muted`. The message is "That did not work". While a touch is under way it takes no other.
- An equal state changes no control, so no frame is drawn.
- A text that does not fit at the least size is cut at its end with "…", never inside a part with a reading.

## Settings types

`DisplaySettings` (six keys) and `ReadingSettings` (four keys and the import state root):
[contracts/configuration.md](contracts/configuration.md).
