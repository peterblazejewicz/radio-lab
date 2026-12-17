# Contract: import state root (M2)

The Tatoeba import (`src/LabRadio.Pairs.Import`) runs on the workstation only and writes only
under `LabRadio:Import:StateRoot` (`<import-state-root>`; FR-001, SC-010 case 27). Nothing under
it is tracked (AGENTS.md 5.8, L.5, L.6). Record fields are in [../data-model.md](../data-model.md).

## Layout

```text
<import-state-root>/
├── import/
│   ├── exports/                     # the operator's unpacked exports; the import only reads them
│   │   ├── jpn_sentences.tsv
│   │   ├── eng_sentences.tsv
│   │   ├── jpn-eng_links.tsv
│   │   ├── sentences_with_audio.csv  # tab-separated, as exported
│   │   └── sentences_CC0.csv        # optional (research.md R11)
│   ├── fetch/<clip-host>.json       # clip fetch state (FR-003)
│   ├── import-log.jsonl             # import log (one writer: the import)
│   ├── sources/<audio_id>           # each downloaded clip as received; never copied to a board
│   └── work/                        # .part downloads and FFmpeg intermediates of the clip in flight
├── audio/<audio_key>.wav            # normalised clips, named by the SHA-256 of the WAV (FR-005)
└── pairs/pool.jsonl                 # the pair pool (FR-005)
```

Folders are created on first write. At the start of a run the import deletes `*.tmp` and `*.part`
under the root and empties `import/work/`.

## Write rules

- JSON and the pool: written whole (`<name>.tmp`, flush, rename), as the director's rule (M1).
- `import-log.jsonl`: append one JSON object and `\n`, flush; one writer.
- A clip body goes to `import/work/<audio_id>.part` and is renamed to `import/sources/<audio_id>`
  only after its status, content type and size checks. A source file means "already stored":
  its URL is never requested again (FR-003).
- A normalised WAV is renamed into `audio/` only after the after-measure passes; then its pool
  record is added and the pool rewritten whole.

## `import/fetch/<clip-host>.json`

```json
{"host":"tatoeba.example","stop_reason":null,"next_request_at":"2026-12-18T10:00:08+00:00","backoff_until":null,"backoff":0}
```

`stop_reason` `http_403` or `http_451` stops the source across runs. It is cleared only by
deleting this file (operator action). robots.txt is read again at the start of every run and is
not kept in this file.

## `import/import-log.jsonl`

One record per line (data-model.md "Import log records"); the values below are invented:

```json
{"event":"request","at":"2026-12-18T10:00:00+00:00","path":"/audio/download/9200001","kind":"clip","status":302,"ended_at":"2026-12-18T10:00:00.4+00:00"}
{"event":"clip","at":"2026-12-18T10:00:09+00:00","audio_id":9200001,"pair_id":9000001,"result":"stored","reason":null,"http_status":200,"content_type":"audio/mpeg","final_host":"tatoeba.example","hops":1,"bytes":21840,"source_channels":1,"source_rate":32000,"before":{"i_lufs":-18.42,"tp_dbtp":-4.74},"after":{"i_lufs":-16.0,"tp_dbtp":-2.32},"gain_db":2.42,"seconds":2.16,"audio_key":"<64 lower hex>"}
```

The log holds ids, paths, statuses and measures only: no sentence text, no contributor name, no
absolute path (AGENTS.md 6.1, 10.1).

## Copy to the director (FR-007)

Only `audio/<audio_key>.wav` of the pool's records and `pairs/pool.jsonl` leave the workstation,
by the copy step of [state-root.md](state-root.md) and `deploy/README.md`. `import/` never leaves
the workstation.
