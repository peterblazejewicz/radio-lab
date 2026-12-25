# Contract: director state root (M5 additions)

Adds to the M1 to M4 forms
([../../005-mcp-station-controls/contracts/state-root.md](../../005-mcp-station-controls/contracts/state-root.md)
and the earlier ones). The as-run lines are in [as-run.md](as-run.md). No other file form changes;
`programmes/<programme_id>.preparation.json` keeps its fields; `starts` goes up to 5 and then no run
starts any more. A file that cannot be read or parsed counts as 4.

## `checkpoints/<programme_id>/<sequence>-<checkpoint id>.json` (new, FR-007, FR-011)

```json
{"build":"<module version ids, joined>",
 "checkpoint":{"stepNumber":1,"workflow":{},
   "runnerData":{"instantiatedExecutors":["news"],"queuedMessages":{"pairs":[{}]},"outstandingRequests":[]},
   "stateData":{},"edgeStateData":{}}}
```

- One file per checkpoint, written as a whole (temp file, flush, rename); a cut write leaves the
  files before it. `*.tmp` files are deleted at start-up, as everywhere in the state root.
- `sequence`: decimal, zero-padded to six digits, the highest number of the folder plus one. It
  gives the order; there is no index file. `checkpoint id`: chosen by the store, letters and digits
  only.
- `build`: the stamp of the build that wrote the file ([../data-model.md](../data-model.md)).
- `checkpoint`: the JSON of the MAF Workflows package, unchanged (the example is shortened). Its
  form belongs to that package version; the director reads `stepNumber` and
  `runnerData.queuedMessages` only, and a test pins both names.
- Holds no token, key, header or credential (FR-014). Host-private: a checkpoint is never read from
  outside the state root of the director.
- A file that cannot be written costs one log line, not the preparation.

## Who deletes it (FR-014, FR-015)

Only the preparation runner, always the whole folder of one programme:

| When | Which |
|---|---|
| the running order or the programme-level record is written | the programme's folder |
| before the first start of an id, and before a run from the beginning | the folder of that id |
| at start-up, before a preparation can start | every folder except that of the scheduled programme of the present or the next local day, when it has no running order, no programme-level record and a start left |

A graceful stop deletes nothing. A deletion that fails is logged and tried again at the next start;
the left files are never resumed, and a new run goes on after their highest sequence. An operator
may delete `checkpoints/` while the director is stopped: an unfinished preparation then starts from
the beginning.
