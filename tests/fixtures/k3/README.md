# K3 fixtures

Hand-written for this repository. No third-party data, no feed text; every sentence is invented.

- `expansion.json`: 7 classes (`month_day`, `dollars`, `yen`, `percent`, `ordinal`, `clock_time`, `decimal_year`), 3 items each. Each item has a carrier `sentence` and `expected`, the read-aloud forms of that sentence.
- `edge-cases.json`: input for the K3 runner. Kinds: `digits` (6), `date` (6), `abbreviation` (6), `name` (20 Japanese place, era and family names in Hepburn romaji), `two_sentence` (18 briefs of 42 to 60 words; real briefs are fewer than 20).

Rule for `expected`: every common AP-style read-aloud form, fully written in words, differing from `sentence` only in the expanded token. A form added later is reported as amended.

The SHA-256 of `expansion.json` is recorded in the M0 experiment record before its first run.
