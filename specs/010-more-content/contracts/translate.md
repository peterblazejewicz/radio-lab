# Contract: Japanese headlines (Story 4)

Adds to [write.md](../../007-writer-across-boards/contracts/write.md); every rule there stays for `write`. The setup is the one of
the [gate record](../../../docs/experiments/2026-12-28-m9-japanese-headlines.md) (missed; error rate accepted, decided 2026-12-28).

## Two instances of the writer host

One executable, installed twice; each instance has one model (contracts/configuration.md, "Writer host: roles"). Placement: decided
2026-12-28.

| | First | Second |
|---|---|---|
| Runs on | director board, loopback only | GPU board, as since M6 |
| Role | `translator` | `writer` |
| Ops | `translate`; `write` gets `unsupported_op` | `write`, `translate` |
| Model | CAT-Translate 3.3B, 4-bit GGUF, a llama-server of its own on the NPU, on loopback | Gemma 4 E4B, the writer model on the present llama-server |
| Route | `/completion`, the prompt as token ids | `/v1/chat/completions`, system and user message |
| Request | temperature 0, `n_predict` 200, `cache_prompt` false, stop `</s>` | temperature 0, seed 42, output cap 128 |
| Prompt cache | off in the request | off with the server flag `--no-cache-prompt` |
| Text | trimmed; empty when `stop_type` is `limit` or the text has reasoning; a missing or unknown `stop_type` is `model_error` | trimmed; empty when `finish_reason` is not `stop` or the reply has reasoning |

`n_predict` and the output cap are `LabRadio:Model:MaxOutputTokens` of the instance. An answer that ends at the cap is cut and
counts as empty for both models (decided 2026-12-28). The longest measured answer of the first model has 56 tokens; at its speed on the
NPU the 7 s limit of a call ends an answer after about 100 tokens, before the cap.

## Op `translate`, version 1, on `POST /writer/message:send`

```json
{"op":"translate","version":1,"idempotency_key":"translate:<sha256 of the title>:<32 hex>",
 "payload":{"title":"<headline>","allow_recorded":false}}
```

```json
{"op":"translate","version":1,"idempotency_key":"<as sent>",
 "result":{"text":"<English>","prompt_sha256":"<64 hex>","model_file":"<file>.gguf","source":"model","recorded":true}}
```

- Payload, result and error codes are those of `write`, so both ops use the same types. The reply holds the one text of the instance's
  model. `text` may be empty: the model gave no text, its answer was cut, or it held reasoning.
- `unsupported_op` always goes out under op `write`, also from an older writer host. The director accepts that reply, drops the item and
  builds the English bulletin. Update both writer hosts first. The agent card of an instance names the ops of its role.
- Each instance keeps its own corpus `writer.jsonl`, one line for each call: the key holds the prompt hash, the title and the model file.
- The token ids come from the `tokenizer.json` of the model's publisher, never from the GGUF, whose vocabulary splits words differently
  (research.md R12). Special tokens count in the template only: one written in a title stays text.
- Prompts, frozen by SHA-256, plain text, no schema and no list of names:

| Prompt | Form | SHA-256 |
|---|---|---|
| first model | no `[system]` and `[user]` lines: the whole file, not trimmed, is the template | `4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549` |
| second model | `[system]` and `[user]`, as the prompt of `write` | `15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed` |

The prompt loader gets the expected hash and the form from the code that names the prompt; a `[system]`/`[user]` prompt without these
lines still stops start-up.

## Calls of the director

For each item the director asks the first instance, then the second, one call at a time, each under the present limits of the writer client
(`LabRadio:Writer:CallTimeout`, `RetryDelay`, `ItemBudget`; one retry when the host or its model server gave no answer). When the
first one gives no text, the second is not asked: the item is dropped anyway. Two replies with the same `model_file` count as a
writer error, because the checks need two models.

Time, with the start values: a call that fails twice takes 8 + 1 + 8 = 17 s, so an item takes at most 34 s. At most 8 items are
selected and at least 1 is English: 60 s (`HealthWait`) + 17 + 7 × 34 = 315 s of the 600 s of `NewsBudget`; 285 s stay for speech.
At the highest measured times (3.7 s and 2.2 s, gate record sections 8 and 4) 7 items take 41 s.

## Checks in the director

**Choice**: the first text when it passes against the second; else the second when it passes against the first; else the item is dropped.
The checks of one text, in this order; the first one that fails gives the rule:

| Rule | Fails when |
|---|---|
| `empty` | either text is blank |
| `japanese_text` | the text has a character of U+3000–30FF, 31F0–31FF, 3400–4DBF, 4E00–9FFF, F900–FAFF, FF00–FFEF or 20000–3FFFF (wider than the check of show titles) |
| `number` | a value of the text (`NumberRule`, its exempt "one" left out) is not among the values of the same kind in the headline (research.md R15; 27年 gives 27 and 2027), or the text has an unread number word |
| `name` | a part of the text that `NameRule` takes as a name is not in the other text, not in the English name of a table row whose Japanese form is in the headline, not a common word, and not a split or joined form of words of the other text |
| `institution` | one of the two texts names a kind of institution that the other does not |

- Unread number words, whole words in any case: half, twice, dozens, hundreds, thousands, millions, billions, trillions, noon,
  midnight. They fail the text also when the headline has the same value.
- A number of the headline that is missing in the text does not fail it.
- Table rows of a headline: after NFKC, longest form first, no overlap; a form that starts or ends in katakana or Latin letters counts
  only where the headline does not go on in the same script (インド is not in インドア).
- Each item writes one `GateResult`: a pass, or the rule and token of the first text; `overlap_score` is 0. A writer error drops the item
  with no gate row, as today. `RuleDrops` in `status` gets the two new rules `japanese_text` and `institution`.

## Data files (director, changed by commit only)

| File | Content | Start-up check |
|---|---|---|
| `Gate/Data/japanese-names.txt` | `<Japanese> = <English>`, `#` for comments | unique Japanese form; both sides not empty |
| `Gate/Data/institution-words.txt` | the words of each kind of institution | not empty |
| `Gate/Data/number-counters.txt`, `Gate/Data/number-exceptions.txt` | counters after a kanji numeral; words with a numeral that is no number | not empty |
| `Gate/Data/unread-number-words.txt` | the unread number words above | not empty |
| `Gate/Data/common-words.txt` | common English words and titles of persons; the words are SCOWL data | not empty |
| `Source/Data/japanese-sections.txt` | one allowed section code of an item link on a line, three digits | not empty; unique |

- The bytes are those of the gate record, section 5, with its later changes. A change follows FR-032: the 60 headlines run again.
- `common-words.txt` holds no word that a headline uses almost only as the name of a place or an organisation.
- 初 in the headline gives the number 1, so "first" passes; without 初 or a 1 it fails with `number`.
- `common-words.txt` holds third-party data (AGENTS.md L.6): a separate file beside the build output, never compiled in; its notices in
  `LICENSES/LicenseRef-SCOWL.txt`, without contact details, `REUSE.toml` names no person (AGENTS.md 6.2); the changes in a README beside it.
- Rows of the name table: places and organisations; no row is added for a person. The row gives the usual meaning in news; a form may
  stand for two when the English form is the same; a known exception gets a longer row, and the longest form wins. A place
  name that is also a common surname has a row with the bare name: 石川 = Ishikawa; 石川県 = Ishikawa Prefecture is a row of its own. A review of every row checks this (SC-014).

## Bulletin

```text
unit: date line · "From The Mainichi." · first English item
unit: English item …
unit: "From Japanese headlines of The Mainichi, translated by a language model." · every item from Japanese
```

- The third part exists only when an English item of The Mainichi passed. The phrase and the first item are checked together against
  the 60 s; at most 5 items in all.
- The phrase cannot be rendered: no item from Japanese; the English part airs.
- The kind of the phrase is `attribution`; items are `news_item` with their `item_id`.
