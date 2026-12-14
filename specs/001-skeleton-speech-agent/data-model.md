# Data model: M0 skeleton and speech agent

Records live in `LabRadio.Contracts` (Apache-2.0) unless marked internal. Wire forms are in
[contracts/](contracts/). No record holds a speech-internal type (AGENTS.md L.3).

## Envelope (contracts)

| Field | Type | Rules |
|---|---|---|
| `op` | string | `speak` in M0 |
| `version` | int | 1 |
| `idempotency_key` | string | 1–128 chars, `[A-Za-z0-9._:-]`; the director builds it from `op`, the text hash and a call id; a retry reuses it |
| `payload` | `SpeakPayload` | request only |
| `result` | `SpeakResult?` | reply only; exactly one of `result` and `error` |
| `error` | `SpeechError?` | reply only |

- `SpeakPayload`: `text` (string).
- `SpeakResult`: `id` (string, 64 lower-case hex), `seconds` (double, > 0, three decimals).
- `SpeechError`: `code` (closed list, [a2a-speak.md](contracts/a2a-speak.md)), `message`,
  `detail` (string?, no secrets or host details).
- Serialisation: `System.Text.Json` with snake_case names; unknown fields ignored; a codec in the
  contracts project used by both sides; round-trip tests in `LabRadio.Tests`.

## Synthesis profile (speech host, internal)

| Field | Source |
|---|---|
| model, voices, tokens file hashes | asset manifest |
| `espeak-ng-data` tree hash | asset manifest |
| front-end package version | build (1.6.1) |
| `sid`, `speed` | configuration |

`profile_hash` = SHA-256 over the canonical JSON of these fields. It changes when any asset, the
voice or the speed changes, so stored audio from another profile is never returned.

## Audio key and stored audio (speech host, internal)

- `id` = lower-case hex SHA-256 over `profile_hash` + `\n` + the UTF-8 spoken text (the request
  text after expansion; lab-radio §3.3 "Pronunciation"), so a change of the expansion rules
  changes the key.
- File: `<state root>/speech/audio/<id>.wav`, 24 kHz mono 16-bit PCM; written as `<id>.part`
  then flushed and renamed; `seconds` = samples / 24000. A stored file whose WAV header or size
  does not validate is deleted and treated as absent. A sidecar is not needed: `seconds` is read from the
  WAV header when a stored file is returned.
- Lifecycle: absent → synthesising (under the lock) → stored. A crash leaves at most a `.part`
  file, deleted at start-up. No pruning in M0.

## Front-end word check (speech host, internal)

- Words: split on white space; punctuation at a word's ends is kept for phonemising but not
  required to have phonemes.
- Allow-list: Unicode letters of the Latin script (with diacritics and macrons), ASCII digits,
  white space, the punctuation `. , ; : ! ? ' ‘ ’ " “ ” - – — … ( ) % & /`, and the currency signs
  `$ ¥ € £`. Whether espeak reads a sign in the right order is measured by the expansion fixture,
  not by this check. The list is checked against the G3 development briefs in the state root
  before it is fixed.
- Order: (1) allow-list, (2) the word alone phonemises to something other than punctuation,
  space or stress marks, (3) every phoneme codepoint of the full text (after the `c` + U+0327 →
  `ç` merge) is in the `tokens.txt` map. The first failing word is reported in `detail`; when
  only the full text produces the missing phoneme and no single word does, `detail` is its
  codepoint, `U+XXXX`.
- Empty sentences from the phonemiser are removed before synthesis.

## K3 expansion fixture (tests)

`tests/fixtures/k3/expansion.json`, hand-written (AGENTS.md L.6), no feed text:

```json
{
  "version": 1,
  "rule": "AP read-aloud forms; every common variant",
  "classes": [
    {
      "class": "month_day",
      "items": [
        { "sentence": "The vote was held on Dec. 13 in Tokyo.",
          "expected": ["The vote was held on December thirteen in Tokyo.",
                       "The vote was held on December thirteenth in Tokyo."] }
      ]
    }
  ]
}
```

Classes: `month_day`, `dollars` (with `$`; one item may use `€` or `£`), `yen` (at least one
item with `¥`, one written "yen"), `percent`, `ordinal`, `clock_time`, `decimal_year`; 3 items
each (21). Result per item: `expanded` or `misread` with the item's phoneme string and the
closest expected one. Report per class: n of 3, misread items, and the count of K3 input briefs
that contain the class.

## Output check (speech host, internal)

| Check | Rule (constants, calibrated at M0, then fixed) |
|---|---|
| Not silent | peak ≥ 0.05 and at least 30 % of 20 ms frames above -40 dBFS |
| Duration | between 0.5× and 2× of (characters / 14 + 0.3 × sentences) seconds |

## Asset manifest

See [contracts/asset-manifest.md](contracts/asset-manifest.md). Entities: asset (name, URL,
archive SHA-256, format, target), extracted file (path, SHA-256), tree (path prefix, tree hash).

## Director audio copy (director host, internal)

- File: `<director state root>/audio/<id>.wav`; download to `<id>.part`, accepted only on status
  200, size = `Content-Length`, and RIFF chunk size + 8 = file size; flushed, then renamed. An
  existing final file skips the download only when its RIFF chunk size + 8 equals its size;
  otherwise it is deleted and downloaded again. `*.part` files are deleted at start-up.

## Ident run (director host, internal)

States: idle → rendering (A2A `speak`, one retry) → downloading (one retry) → playing (lead-in,
then the ident) → idle. Outcome: `played`, or `failed` with a reason
([speech-http.md](contracts/speech-http.md)). A second call while not idle gets `busy`. Each
run is one trace and one log line with the outcome and reason.
