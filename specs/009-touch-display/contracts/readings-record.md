# Contract: readings in the pool and in the import log (M8)

Files of the import state root. They are never committed. Values below are invented.

## `pairs/pool.jsonl`: optional field `readings`

```json
{"pair_id":9000001,"ja":"犬が水を飲む。","…":"…","readings":[{"text":"犬","reading":"いぬ"},{"text":"が"},
 {"text":"水","reading":"みず"},{"text":"を"},{"text":"飲","reading":"の"},{"text":"む。"}]}
```

| Rule | Text |
|---|---|
| place | last field of `PairRecord`; absent when null, so a record without readings is written as before |
| part | `text`, not empty; `reading`, hiragana, absent when there is none |
| join | the texts put together are exactly `ja` |
| kanji | a part with a reading holds only kanji (々 counts as kanji) |
| one form | parts without a reading that stand side by side are joined |

| Value | Meaning |
|---|---|
| absent | not done, or not judged |
| list | done; a sentence in kana only, or with no certain reading, is one part without a reading |

An empty list is never written. Who reads the field checks the join first; when it fails, the sentence counts as one
without readings, and the pair stays a candidate. A field of another shape (a part without `text`, a null part, not a
list) is a line that does not parse, as for every other field: the readers skip and count it, and the command
`readings` ends with 78 before a write. A pool of M2 to M7 is read as before; the M7 build ignores the field.

## `import/import-log.jsonl`: record `readings`

One per finished sentence, after the pool write.

```json
{"event":"readings","at":"2026-12-28T10:00:00+00:00","pair_id":9000001,
 "versions":{"analyser":"1.10.0.0","dictionary":"<sha256 of sys.dic>","rules":1,"prompt":"<sha256>","model":"<name>"},
 "without":[{"start":3,"word":"一日","reason":"held_back"}]}
```

| Field | Rule |
|---|---|
| `versions.analyser` | assembly version of the analyser package |
| `versions.dictionary`, `versions.prompt` | SHA-256 of the file, computed at run time |
| `versions.rules` | a constant that covers table, word building and alignment; raised by hand with each change of them, except one that changes no sentence of a pool made with this version |
| `versions.model` | `LabRadio:Readings:JudgeModel` |
| `without` | each word with a kanji that has no reading, in order; empty when there is none |
| `without[].start` | UTF-16 index of the word in the sentence |

| Reason | When |
|---|---|
| `no_reading` | the analyser gives none, or one that is not kana |
| `held_back` | a word of the two classes with no row in the [table](readings-table.md), or one of its whole words without a reading |
| `not_aligned` | the kana of the word match the reading in no way, or in more than one |
| `judged_wrong` | the judge marks the word `wrong` and names another reading |
| `not_judged` | no valid answer to two requests (a refused connection ends the run instead); stands for every kanji word of the sentence |

A sentence is done again when one of these holds: `readings` is absent; the join fails; it has no log record; the
versions of its last record differ.

## `pairs/readings-notice.txt`

The bytes of the dictionary's `COPYING`, written before the first pool write. It is copied to the board with the pool.

## Normal import run (M2 command)

It keeps `readings` of a pair with the same pair id and an equal `ja`, also when the recording changed, and drops them
when `ja` changed. A pair whose new recording is not stored in that run has left the pool; it comes back without
readings, and the next `readings` run judges it. It writes no `readings` log record.
