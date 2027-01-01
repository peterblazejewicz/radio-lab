# Data model: M11 Non-stop Radio

Adds to the data models of M1 to M10, which stay in force except where [spec.md](spec.md) FR-053 replaces a rule. JSON rules are
those of M1 (`RecordJson.Options`). New fields of present records are optional and absent on the wire when unset, so files of the M10
build stay readable (FR-049). File forms: [contracts/records.md](contracts/records.md).

## Timetable and block (memory, from the configuration)

| Block field | Type | Rules |
|---|---|---|
| id | text | `yyyy-MM-ddTHHmm`, local; in a development run `yyyy-MM-dd.<n>` (research.md R2) |
| broadcast day | date | local date of the window |
| planned start | instant | local time under the DST rule of `ProgrammeClock` |
| end | instant | planned start of the next block, or end of the window; the hard out |
| news, pairs | yes or no | |
| shows | feed ids | at least one lasting show; empty for a repeat block |
| repeats | block id or none | a block of the first half of the same day |
| last | yes or no | the last block of the day or of a development run: the one with the sign-off |

`Timetable.BlocksOf(day)` gives the blocks of a local day. The checks of FR-006 are in
[contracts/configuration.md](contracts/configuration.md).

## State of a block (FR-033)

One state each; the first row that holds decides.

| State (wire) | Holds when |
|---|---|
| `on_air` | playout has begun it and has not gone on to the next one; it can begin up to 60 s before its planned start |
| `filled` | its time has passed, it had no running order, and fill played in it |
| `ended` | its time has passed, or the next block has begun |
| `ready` | its running order is written |
| `in_preparation` | its preparation runs, or waits with a checkpoint |
| `planned` | none of these |

```text
planned → in_preparation → ready → on_air → ended
               │ fails               ↑
               └──────────────→ on_air (fill only) → filled
```

Beside the state stands the reason of its block-level record, if it has one (`missed_slot`, `preparation_timeout`,
`preparation_failed`, `workflow_failed`, `paused`, …).

## What may air: broadcast, pause, development run (`BroadcastControl`)

| `Broadcast.state` (wire) | Holds when | Leaves by |
|---|---|---|
| `on_air` | a timetable is set and there is no pause | `pause` |
| `pausing` | the pause is set and an entry, a preparation or a download of the broadcast still runs | the end of the last one; `resume` |
| `paused` | the pause is set and nothing of the broadcast runs | `resume`, refused while a development run is on |
| `none` | the timetable is empty and there is no pause | a change of the setting; `pause` |

- **Pause** (`playout/pause.json`): the time since when. The file is there while the pause holds, over restarts and days.
- **Development run** (`playout/development-run.json`): `requested_at`, the time of the request; `minutes` of a block; `feed_id`, the named
  show or none; `blocks`, each with `id`, `start_at` and `end_at`. It is written before the reply and removed when the run has ended: after
  its sign-off, or at the end of its last block. After a restart it goes on from this file.
- The window of on-air time holds for both. The times of a development run lie inside it.

## Reservations (memory; `checkpoints/<block-id>/choices.json`)

| Field of a choice file | Type | Rules |
|---|---|---|
| `block_id` | text | |
| `block` | `end_at`, `news`, `pairs`, `shows`, `repeats` | the block as the timetable had it when the preparation started; the file is written then. After a restart, another definition in the timetable drops the preparation (research.md R5) |
| `items` | ids | news items and Japanese headlines that the selection step took |
| `pairs` | ids | |
| `episodes` | list of feed id, episode id | in order; one that fails to download or to be measured is taken out again |
| `downloads` | number | enclosure requests of this preparation, counted before each request; at most 2, also over a restart |

- A block holds what its choice file names until its running order is written, then what the entries of its running order and of its fill
  order name, until it ends (FR-011).
- A choice happens inside the lock of `Reservations`: read what is held, choose, claim, write the file. No request inside the lock.
- A step that runs again takes the place of its own claims of the same kind.
- **Exception**: a repeat block may take the episodes of its earlier block.
- A development run holds its choices in the same way; it skips the check "has aired", not the check "is held".

### Starts of an episode on a broadcast day (FR-005)

starts = `started` records of the episode in blocks of the day + blocks of the day that hold it and have not started it + 1 when the repeat
of a block that names it has not begun and does not hold it yet.

| Asked by | Free when |
|---|---|
| a block that is no repeat | starts = 0 |
| a repeat block, for an episode of its earlier block | fewer than 2 `started` records |
| a repeat block that chooses from the shows; planned and run-time fill | starts ≤ 1 |

Development blocks have a day of their own in this sum: the run.

## Episodes of a block (FR-003, FR-004)

1. Shows of the block in turn: the oldest last airing first, never aired before all others, a tie in the order of the timetable. A held
   episode counts as an airing now. The shows of which this block has taken an episode come after all others, in the order in which it
   took them. A lasting show of which no run has played an episode is left out, unless the run names it.
2. Of the show in turn the newest episode that has not aired, fits, and is stored or was never requested (at most 2 requests in one
   preparation); if none, the stored one that aired longest ago and fits. Episodes that failed in two scheduled runs are out.
3. If the show has none, the next show in turn. The step ends when no show has one, or when its time limit ends; what is ready airs.

Time left for step 2 = length of the block − `FitAllowance` − the NHK bulletin taken − (for each episode taken: its seconds, the seconds of
its link when known, two gaps).

`EpisodeChoice` stays free of input and output, so the dry run uses it too.

## Fill (FR-018 to FR-021)

| Order | Piece | First | Not when |
|---|---|---|---|
| 1 | stored episode of any lasting show, with its link | aired longest ago; one that has not aired only when no aired one fits | starts > 1 (above); held; failed in two scheduled runs; a show of which no run has played an episode; file missing or damaged |
| 2 | story, with its link | aired longest ago, never aired first | two starts on the day; file missing or damaged |
| 3 | pairs, 5 down to 1, with a link | fewest airings | held; clip missing |

| Case | Difference |
|---|---|
| the block is late and still in preparation | pairs first, then stories of at most 5 minutes; an episode or a longer story only when none of these fits |
| the ident of the block has not played | no link, no English sentence; one Japanese clip is a piece |
| last block | the play limit of the sign-off is kept free |
| a link has no recording | the piece airs without it |
| an English sentence of the pairs has no recording | the piece has its Japanese clips alone; the preparation asks the speech host for it first, run-time fill does not |

Fill counts as aired in a scheduled block. Its records have `fill` set. A feed id goes on episodes as before; a story has its id in `ref_ids`.

## Records that change

| Record | New | Rules |
|---|---|---|
| `RunningOrder` | – | `programme_id` holds the block id. The ident entry is absent when the preparation could not get it. Fill order: the same record in `<block-id>.fill.json`, indexes and units from `RunningOrder.FillIndexBase` (100,000) on, one unit added at a time |
| `RunningOrderEntry` | `fill` | true on every entry of a fill piece, planned or not |
| `EntryKind`, `UnitKind` | `story` | |
| `AsRunEntry` | `fill`; `seconds` | `seconds` only on a silence record: its length |
| `AsRunEvent` | `silence` | block-level form (no entry index), kind `programme`, `at` = start of the silence, no outcome, a reason |
| `AsRunReason` | `paused`, `nothing_fits`, `not_running` | |
| `SegmentReason` | `not_planned` | the block does not have this part |
| `EpisodeAiring` (memory) | – | counts blocks as programmes |
| `FeedFetchState` | `last_fetch_for` | the block that the last fetch of a podcast feed was for, also one that failed at robots.txt |

A block has at most one block-level `ended` record. It stands beside records of fill, never beside records of planned entries. A silence
record belongs to the block in whose time it starts and does not end it. A silence over several broadcast days gives one record for each,
from the start of its window at the earliest, so it then belongs to the first block of the day. With an empty timetable only a development run
has silence records, from its first entry on.

## As-run facts (`AsRunIndex`, memory)

Folded from the log, one record at a time (research.md R7): aired and played item ids with their last time; airings of each pair; for each
episode last airing, last failure, runs in which it failed; feeds of which an episode has played; starts of each story; block-level
records; whole records of the last 8 days. "Aired" stays: `ended`, `played`, not a development id (FR-014).

`GateResultIndex`: the last result for each block and item; from it the dropped item ids and the drop rates of 7 days.

## Story (`stories/stories.jsonl`)

| Field | Rules |
|---|---|
| `id` | the story's own id in the hand-written list, unique |
| `title`, `title_en` | Japanese title; English title written by hand |
| `audio_key`, `seconds` | SHA-256 of the WAV file; its length |
| `source`, `credit`, `licence` | public address of the recording; credit line; licence name |

A line with a missing or empty field, a repeated id, or a missing or damaged file is passed over.

## Persona state (M10, extended)

| Field | Change |
|---|---|
| `id` | 16 values; `PersonaId` gets `Timetable` = 16, id `timetable` |
| `block` | new: id of the block of the piece that began last; empty text when that piece belongs to no block |

| Reset by | Personas (when not working) |
|---|---|
| start of a preparation | 2 to 9, 12 to 15 |
| start of a block on air | 10 `playout`, 11 `as_run_record` |
| start of a broadcast day | 16 `timetable` |
| never at these | 1 `feed_intake`: its rule of M10 |

A persona that works for a block keeps its state and its count at a reset. One that works only for no block, as for a download of the stock,
works on with the count 0: every count starts again with a preparation (M10 FR-020), and no block loses one.

Work and counts change as in the table of FR-036. `recordings` also works while it supplies fill; `continuity` works for each gap that it
fills on air; `playout` works from the first entry of a block to its end. `timetable` works while the blocks of a day are laid out and
counts them. A gap with no block, and work for the stock or a feed, has an empty `block`.

## Speaker state (audio output agent)

| Field | Type | Rules |
|---|---|---|
| `level` | 0 to 100, or none | the last value read; none before the first |
| `muted` | yes or no | |
| `connected` | yes or no | the configured sink is the default one and could be read |

State file of the agent (`audio-output.json`, own folder): `muted_at` (none when not muted), `level` (none before the first call). Rules:

| Event | Action |
|---|---|
| `mute`, `unmute`, `set_level` | sink first, then the file; without the device neither |
| the device comes back, or the agent starts with it | set level and mute from the file; a mute whose set time has passed since `muted_at` ends instead |
| the set time passes | with the device: unmute and clear `muted_at`; without it: when it comes back |
| the sink has another mute or level than the file, with no return of the device | nothing: somebody else changed it; `state` shows what the sink says |

The next set time after `muted_at` is the first occurrence of the local time after it, under the DST rule of `ProgrammeClock`. A `muted_at` later than now stays as it is and the mute holds: after a restart the clock can be behind until its first sync.

## Dry run report (text)

For each block: id, planned start, length, parts, episodes with show, length and `new`, `replay` or `repeat`, fill time, time without
content. For each day: hours new, replayed, missing; requests for each host and UTC day. At the end: hours of stored episodes that have not
aired, the highest number of requests to one host on one day, pass or miss for each of the two parts of the Stock gate, limits of the report.

## Files in the state root of the director

| Path | Life |
|---|---|
| `checkpoints/<block-id>/` with `choices.json` | until the running order is written or the block ends |
| `running-orders/<block-id>.json`, `<block-id>.fill.json`; `programmes/<block-id>*.json` | 7 days after the end of the block; unfinished ones longer |
| `audio/<key>.wav` | speech: 30 days after its last use, unless needed (research.md R19); pair clips always |
| `playout/pause.json`, `playout/development-run.json` | while they hold |
| `playout/on-air` | touched every 10 s while an entry plays |
| `playout/mute.json` | Stories 1 to 3; the update to Story 4 removes it |
| `stories/` | always |
| `as-run/as-run.jsonl`, `gate/gate-results.jsonl` | always, only appended |
