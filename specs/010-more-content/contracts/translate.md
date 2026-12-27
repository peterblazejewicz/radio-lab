# Contract: Japanese headlines (Story 4)

Built only after the gate passed (research.md R17). Adds to
[write.md](../../007-writer-across-boards/contracts/write.md); every rule there stays for `write`.

## Op `translate`, version 1, on `POST /writer/message:send`

```json
{"op":"translate","version":1,"idempotency_key":"translate:<sha256 of the title>:<32 hex>",
 "payload":{"title":"<headline>","names":[{"japanese":"<form in the headline>","english":"<form of the table>"}],"allow_recorded":false}}
```

| Field | Rule | Error |
|---|---|---|
| `title` | as `write` | `invalid_title` |
| `names` | a list, may be empty; at most 20; both forms not empty | `invalid_envelope` |
| `allow_recorded` | as `write` | `invalid_envelope` |

```json
{"op":"translate","version":1,"idempotency_key":"<as sent>","result":{"text":"<English>",
 "names":[{"japanese":"…","english":"…"}],"prompt_sha256":"<64 hex>","model_file":"<file>.gguf","source":"model","recorded":true}}
```

Errors as `write`, and `invalid_answer` ("The model server gave an answer that does not match the schema."). The codes of
`write` do not change. An older writer host answers `unsupported_op` under op `write`; the director accepts that reply, drops the
item and builds the English bulletin. Update the writer host first. The agent card gets the skill `translate`.

The corpus stays `writer.jsonl`; the hash in the key covers prompt and schema together.

## Prompt rules (frozen by SHA-256 before the gate run)

One or two sentences; each starts with "The", "A", "An" or "In"; only the names given, any other person, place or organisation by a
general word; offices in lower case; numbers in digits, with thousand, million, billion or trillion, and none of the unread number words below; nothing that the headline does not say; no
Japanese; no source name.

## Gate rules, in this order

| Rule | Drops when |
|---|---|
| `invalid_answer` | the writer host replied `invalid_answer` |
| `empty` | the text is blank |
| `japanese_text` | the text has a Japanese character |
| `number` | a value of the text (`NumberRule`) is not among the values of the headline (research.md R15), or the text has an unread number word |
| `name` | a candidate (`NameRule.IsCandidate`) is not on the stop list and not a word of a mapped English name; or an entry of `names` is not a row of the table, or its forms are not in the headline and in the text |

Unread number words, whole words in any case: half, twice, dozens, hundreds, thousands, millions, billions, trillions, noon,
midnight. They drop the item also when the headline has the same value.

Each rule writes one `GateResult`. Any other writer error drops the item with no gate row, as today. `RuleDrops` in `status`
gets the two new rules.

## Data files (director, embedded, changed by commit only)

| File | Form | Start-up check |
|---|---|---|
| `Gate/Data/japanese-names.txt` | `<Japanese> = <English>`, `#` for comments | unique Japanese form; both sides not empty |
| `Source/Data/wire-credits-ja.txt` | one agency name on a line | not empty |

Rows of the name table: places and organisations; no row is added for a person. No form with two common readings, none that stands
for two places or organisations. A place name that is also a common surname has a row with the bare name: 石川 = Ishikawa; 石川県 =
Ishikawa Prefecture is a row of its own. A review of every row checks this (SC-014).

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
