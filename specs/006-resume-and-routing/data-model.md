# Data model: M5 resume and routing

Adds to the M1 to M4 data models
([../005-mcp-station-controls/data-model.md](../005-mcp-station-controls/data-model.md) and the
earlier ones), which stay in force. `AsRunEntry` changes in `LabRadio.Contracts`; every other type
is internal to `LabRadio.Director.Host`. File forms: [contracts/as-run.md](contracts/as-run.md),
[contracts/state-root.md](contracts/state-root.md). Reasons for the design:
[research.md](research.md). New types of the carried refactors: [refactor-map.md](refactor-map.md).

## AsRunEntry (changed; `LabRadio.Contracts`)

| Field | Change |
|---|---|
| `event` | new value `started`; `ended` as before |
| `outcome` | nullable: null on `started` only; new value `interrupted` |
| `reason` | null when `played`, `started` or `interrupted` |
| `at` | on `started`: the time before the player starts; on `interrupted`: the time of the write at the next start |
| the others | unchanged; a `started` record carries the same entry fields as its `ended` record |

Rules (FR-002 to FR-005):

- At most one `started` record per entry; none for a skipped entry.
- `started` is on storage before the player starts, lead-in included.
- A programme with any entry record, `started` included, gets no programme-level record.
- A programme that ended without a programme-level record has exactly one `ended` record per entry.
- "Aired" = `ended` with outcome `played` of a scheduled programme; unchanged.

## Programme ended (new rule; `Playout/`)

Input: the records of one programme and its `RunningOrder`, null when missing or unreadable.

| Records | Running order | Ended |
|---|---|---|
| a programme-level record | any | yes |
| an `ended` record for every entry | readable | yes |
| an entry with no record, or with `started` only | readable | no |
| no programme-level record | missing or unreadable | no |

Used by mute, by the resolver of `status` and the page, and by playout.

## States of one entry

| State | Records | Next |
|---|---|---|
| no record | none | plays or is skipped, by the rules below |
| on air | `started` | `ended`: `played`, or `failed` with `player_failed` or `shutdown` |
| cut by a crash | `started`, host not running | at the next start `ended` with `interrupted`; never plays again |
| ended | `ended` | none; the entry is done |
| skipped | `ended` with `skipped` and a reason, no `started` | none |

What a restart does with the entries that have no record, by the `ended` records of the unit and the
ident:

| Recorded so far | Entries without a record |
|---|---|
| the ident is not `played` | `skipped`, `ident_unavailable` |
| of the unit: only links, any outcome | play under the fit check |
| of the unit: any other entry | `skipped`, `unit_incomplete` |
| of the unit: nothing | play under the fit check and the unit rules of M1 to M3 |
| any, and the hard out has passed | `skipped`: `ident_unavailable`, else `unit_incomplete` when another entry than a link is recorded, else `hard_out` |

## StoredCheckpoint (new; `Programme/`)

What the store returns for the newest file of a programme; null when the folder holds none.

| Field | Type | Rules |
|---|---|---|
| `info` | `CheckpointInfo` | session id = `programme_id`; checkpoint id from the file name |
| `build` | string | the build that wrote it; usable only when equal to the present build |
| `step` | integer | the superstep number, for the log |
| `finished` | bool | no queued message |

A file that does not parse, or has no `build`, `checkpoint` or queue member, throws `JsonException`:
damaged. The start reads only the newest file.

## BuildStamp (new; `Programme/`)

One string: the module version ids of the director host, the contracts, the shared project and the
MAF Workflows assembly, joined. Compared for equality only.

## Preparation (changed; `PreparationRunner`)

`starts` in `programmes/<programme_id>.preparation.json` (M1) keeps its form; its second start is
the one resume. "Usable" = readable, of the present build and accepted by the workflow.

| Running order or programme-level record | Slot | `starts` | Newest checkpoint | Decision | `starts` after |
|---|---|---|---|---|---|
| exists | any | any | any | nothing starts; no record | same |
| none | too late | any | any | `missed_slot` | same |
| none | in time | 2, or unreadable | any | `preparation_failed` | same |
| none | in time | 0 | any (deleted) | first start, from the beginning | 1 |
| none | in time | 1 | usable, finished | `workflow_failed` | same |
| none | in time | 1 | usable, not finished | resume | 2 |
| none | in time | 1 | none, damaged or of another build | from the beginning, as the one resume | 2 |

What a run carries, by how it starts:

| | First start | Resume | From the beginning, as the one resume |
|---|---|---|---|
| Workflow object | new | new | new |
| `start_at`, `hard_out_at` | from the clock | from the checkpoint | from the clock (the same values) |
| Speech readiness | checked now | from the checkpoint | checked now |
| Backstop | now + lead | now + lead | now + lead |
| Branch budgets | when the branch runs | when the branch runs again | when the branch runs |
| Writer in `live` mode | model server | corpus, then model server | corpus, then model server |

How a run ends:

| End | Record | Checkpoints |
|---|---|---|
| running order written | none; playout takes it | deleted |
| nothing to air, error event, no output, exception in a live host, backstop | one programme-level record with its reason | deleted |
| host stop | none | kept |
| kill | none | kept; at the next start used or deleted |

A development run writes checkpoints and never resumes; its leftovers are deleted at start-up.

## News result (US3, news routing; contingency cut)

`SegmentResult` keeps its fields.

| Executor | Emits | To |
|---|---|---|
| news | `ready` | pairs, podcast candidate, running order |
| news | `omitted` with the reason of the failure | last-good-bulletin loader |
| last-good-bulletin loader | `fallback` or `omitted`, with the same reason | pairs, podcast candidate, running order |
