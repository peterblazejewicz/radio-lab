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
| `at` | on `started`: the time before the player starts; on `interrupted`: the time of the write, at the next start or later |
| the others | unchanged; a `started` record carries the same entry fields as its `ended` record |

Rules (FR-002 to FR-005):

- At most one `started` record per content entry (`news_item`, `pair_japanese`, `pair_english`,
  `episode`); one per start of its play for a continuity phrase (`ident`, `date_line`,
  `attribution`, `link`, `sign_off`); none for a skipped entry.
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
| on air | `started` | `ended`: `played`, or `failed` with `player_failed` or `shutdown` (content only) |
| content, cut by a crash | `started`, host not running | at the next start `ended` with `interrupted`; never plays again |
| content, cut by a stop | `ended`, `failed`, `shutdown` | none; never plays again |
| phrase, cut by a crash or a stop | `started` | open: plays again with a new `started` record; when it can no longer play, `ended` with `interrupted` |
| ended | `ended` | none; the entry is done |
| skipped | `ended` with `skipped` and a reason, no `started` | none |

What a restart does with the open entries (no `ended` record), by the `ended` records of the unit and
the ident. Where the table says `skipped`, an entry with a `started` record gets `interrupted`.

| `ended` so far | Open entries |
|---|---|
| the ident: none | the ident plays first, then the rows below |
| the ident: another outcome than `played` | `skipped`, `ident_unavailable` |
| of the unit: nothing, or only `played` entries, cut content and links with any outcome | play under the fit check and the unit rules of M1 to M3 |
| a cut Japanese sentence | its English sentence is `skipped`, `unit_incomplete` |
| of the unit: another entry with another outcome than `played` (a broken unit) | `skipped`, `unit_incomplete`; behind a broken first news unit the later news units too, as in M1 |
| a content unit `played` whole, or a content entry cut | the sign-off plays under the fit check |
| any, and the hard out has passed | `skipped`: `ident_unavailable` when the ident is not `played` (the ident entry itself `hard_out`), else `unit_incomplete` in a broken unit and for the English sentence of a cut Japanese one, else `hard_out` |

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

`starts` in `programmes/<programme_id>.preparation.json` (M1) keeps its form; it goes up to 5, and each
start after the first one is a resume. A file that cannot be read or parsed counts as 4. "Usable" = readable, of the present build and accepted by the workflow.

| Running order or programme-level record | Slot | `starts` | Newest checkpoint | Decision | `starts` after |
|---|---|---|---|---|---|
| exists | any | any | any | nothing starts; no record | same |
| none | too late | any | any | `missed_slot` | same |
| none | in time | 5 | any | `preparation_failed` | same |
| none | in time | 0 | any (deleted) | first start, from the beginning | 1 |
| none | in time | 1 to 4 | usable, finished | `workflow_failed` | same |
| none | in time | 1 to 4 | usable, not finished | resume | + 1 |
| none | in time | 1 to 4 | none, damaged or of another build | from the beginning, as a resume | + 1 |

What a run carries, by how it starts:

| | First start | Resume | From the beginning, as a resume |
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
