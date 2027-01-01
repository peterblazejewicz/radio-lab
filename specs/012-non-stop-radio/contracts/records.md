# Contract: records and files (M11)

JSON of `RecordJson.Options`: snake_case names, enums as snake_case text. A reader of M11 reads every file of the M10 build (FR-049). A
build before M11 skips log lines with a value that it does not know and counts them as unreadable. Rules of the values:
[data-model.md](../data-model.md).

## Ids

| Id | Form | Pattern |
|---|---|---|
| block | broadcast day and planned start, local | `^\d{4}-\d{2}-\d{2}T\d{4}$` |
| development block | date and number, as a development run of M1 | `^\d{4}-\d{2}-\d{2}\.\d+$` |
| programme of M1 to M10 | date | `^\d{4}-\d{2}-\d{2}$` |

The field stays `programme_id` in all records.

## Running order and fill order

`running-orders/<block-id>.json`, written once. New on an entry: `"fill": true`, absent when false; kind `story`.

`running-orders/<block-id>.fill.json`: the same record. It appears with the first run-time entry of the block (an ident before a late block,
or one that the running order lacks, counts too) and grows by whole units; `index` and `unit` start at 100,000. Its `start_at` and
`hard_out_at` are those of the block.

```json
{"index":100001,"unit":100001,"kind":"link","audio_key":"…","seconds":2.9,"gap_after":0.5,"gain_db":0,"display_text":"…","credit":null,"ref_ids":[],"fill":true}
```

The ident and the sign-off in a fill order have no `fill` mark: they are not fill.

## As-run log

`as-run/as-run.jsonl`, appended only. New:

| Record | Form |
|---|---|
| entry of fill | as an entry record, with `"fill": true` |
| silence | `{"programme_id":"2026-12-30T0900","entry_index":null,"event":"silence","kind":"programme","ref_ids":[],"scheduled_at":"…","at":"…","outcome":null,"reason":"nothing_fits","seconds":84.2}` |

| Reason (new) | On |
|---|---|
| `paused` | an entry, or a block without a running order, that the pause kept off the air; a silence |
| `nothing_fits` | a silence: no fill fits, or the stores have none |
| `not_running` | a silence: the director did not run; one record for each broadcast day |

`sink_unavailable` also stands on a silence. `scheduled_at` is the planned start of the block. `(programme_id, entry_index)` stays unique
over planned and run-time entries.

## State files

```json
playout/pause.json            {"since":"2026-12-30T09:12:00+00:00"}
playout/development-run.json  {"requested_at":"…","minutes":10,"feed_id":null,"blocks":[{"id":"2026-12-30.1","start_at":"…","end_at":"…"}]}
checkpoints/<id>/choices.json {"block_id":"…","block":{"end_at":"…","news":true,"pairs":true,"shows":["show-a"],"repeats":null},"items":[],"pairs":[],"episodes":[{"feed_id":"…","episode_id":"…"}],"downloads":1}
```

`playout/on-air` is empty; its write time counts. A pause file that cannot be read counts as a pause, with an error in the log, because
silence is the smaller fault than a broadcast into a development run. A development-run file that cannot be read counts as none, with
an error.

## Stories

`stories/stories.jsonl`, one line for each story, and `stories/audio/<audio_key>.wav`:

```json
{"id":"story-01","title":"…","title_en":"…","audio_key":"…","seconds":151.3,"source":"https://recordings.example/…","credit":"…","licence":"…"}
```

WAV as `StoredWav` (16-bit PCM, mono). The audio files are copied first, then the list by rename, as for the pair clips.

### Story list (input of the import, hand-written, untracked)

A JSON list of objects with `id`, `title`, `title_en`, `audio_url` (`https`), `source`, `credit` and `licence`. A missing or empty field leaves
the story out and is logged with its `id`; so do an `audio_url` or a `source` without `https`, Japanese characters in `title_en`, and
the `id` or `audio_url` of an earlier story. `audio_url` is the final address: a redirect to another host is refused, because that host
has rules of its own. The credit names the collection, not a private person (AGENTS.md 6.1).

## Fetch state

`source/hosts/<host>.json`, in the state of a feed: `"last_fetch_for":"2026-12-30T0900"`, absent before the first. `last_programme_day` of an
earlier build is read and written no more.
