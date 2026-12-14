# Bug Fix: speech agent misreads written forms in English text

- **Slug**: speech-misreads-written-forms
- **Fixed**: 2026-12-14
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

A deterministic expander (`SpokenForm`) now rewrites five written forms in the speech host before
G2P: month abbreviation with day, currency amounts, yen amounts, ordinals 1–999 and years
1101–1999. The audio key, the word check and the output check use the spoken text. The open
questions of the assessment were decided on 2026-12-14 with the recommended answers, and the
decision document, the constitution and the M0 contracts record them.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Speech.Host/FrontEnd/SpokenForm.cs` | added | `Expand(text, out failedRule)`; one `[GeneratedRegex]` with the four rule alternatives; digit-string value check; word table 0–999 |
| `src/LabRadio.Speech.Host/Synthesis/SpeechService.cs` | modified | expansion after the length cap; warning `LogExpansionFailed`; spoken text for the word check, the audio key and the output check |
| `src/LabRadio.Speech.Host/Storage/AudioStore.cs`, `Synthesis/OutputCheck.cs`, `FrontEnd/WordCheck.cs` | modified | parameter doc comments: "spoken text" |
| `tests/LabRadio.Speech.Host.Tests/FrontEnd/SpokenFormTests.cs` | added test | rule rows, negative cases, ranges, idempotence, fixture sentences, failure |
| `tests/LabRadio.Speech.Host.Tests/Synthesis/SpeechServiceTests.cs` | added test | 3 tests: key on spoken text, output check on spoken length, word check on spoken text |
| `tests/LabRadio.Speech.Host.Tests/K3/ExpansionMeasureTests.cs` | modified | explicit theory over both fixtures; each item expanded before G2P |
| `tests/LabRadio.Speech.Host.Tests/K3/ExpansionComparison.cs`, `ExpansionComparisonTests.cs` | modified | `DefaultPath(fileName)` |
| `tests/fixtures/k3/expansion-heldout.json` | added | 5 rule classes × 3 items plus measure-only `period_abbreviation` × 3; SHA-256 `ae35965e5a2e0620dcd091adb46c127dbd84efbe8d327f25a4c2b7425f10ccd7`, pinned before the first rule was written |
| `tests/fixtures/k3/README.md` | modified | held-out fixture entry |
| `docs/ideas/lab-radio.md` | modified | 2.9.5: §3.3 "Pronunciation" row, K3 decisions and pass bar, changelog |
| `.specify/memory/constitution.md` | modified | 1.2.5: principle II, expansion is not a rewrite |
| `specs/001-skeleton-speech-agent/data-model.md`, `contracts/a2a-speak.md`, `research.md` | modified | audio key over the spoken text; `no_phonemes` detail; K3 risk line |
| `docs/experiments/2026-12-13-m0-exit.md` | modified | §7 open item closed by reference |

## Diff Highlights

```csharp
string spoken = SpokenForm.Expand(text, out string? failedRule);
if (failedRule is not null)
{
    LogExpansionFailed(logger, failedRule);
}

if (!wordCheck.TryPhonemize(spoken, out int[][]? phonemes, out string? failedWord))
...
string id = AudioStore.KeyFor(profileHash, spoken);
```

## Tests Added or Updated

- `SpokenFormTests`:
  - exact strings for every rule row, plus "Sept. 5", "Dec. 14, 1995", "the 1995 earthquake",
    "fiscal 1995" and an amount before a final period;
  - negative cases ("May 5", "1,995 people", "1995 yen", "2005", "1990s", "HK$5",
    "$3-5 million", "10-15%", "3-1", "2.4.1", "No. 1", "U.S.", "21th", "10 a.m. Officials said",
    "45%");
  - ordinals 1–999 and years 1101–1999 over the full range (distinct, no digit, letters, spaces
    and hyphens only);
  - idempotence;
  - the rule-class sentences of `expansion.json`;
  - amounts of 31 digits (dollars, split dollars and cents, yen), which expand normally.
- `SpeechServiceTests`: the audio key is computed over the spoken text, the word check sees the
  spoken text.
- `ExpansionMeasureTests`: explicit; both fixtures, through the expander.

## Local Verification

- `dotnet build LabRadio.slnx -c Release` → 0 warnings, 0 errors (the build includes the format check).
- `dotnet test --solution LabRadio.slnx -c Release --no-build` → 535 tests: 533 passed, 2 skipped
  (the explicit K3 measure, one row per fixture). Before the fix: 422 tests, 421 passed.
- `reuse lint` → compliant.
- K3 expansion measure with the real front end (Internal lab measurement, workstation):

  | Class | `expansion.json` | `expansion-heldout.json` | Before (M0 exit) |
  |---|---|---|---|
  | `month_day` | 3 of 3 | 3 of 3 | 0 of 3 |
  | `dollars` | 2 of 3 | 2 of 3 | 0 of 3 |
  | `yen` | 3 of 3 | 3 of 3 | 1 of 3 |
  | `ordinal` | 3 of 3 | 3 of 3 | 2 of 3 |
  | `decimal_year` | 3 of 3 | 3 of 3 | 2 of 3 |
  | `percent` (G2P accepted) | 2 of 3 | — | 2 of 3 |
  | `clock_time` (G2P accepted) | 0 of 3 | — | 0 of 3 |
  | `period_abbreviation` (measure only) | — | 1 of 3 | — |

  Misreads after the fix:
  - `dollars` "€40 million" and "$45" (distance 1): the word order is right now. The remaining
    difference is the vowel G2P gives the digits "40" and "45" (/oɹ/), against the vowel of the
    written word "forty" (/ɔɹ/). This is the same variant as `percent`.
  - `period_abbreviation`:
    - "No. 2": the period ends the sentence and "No" is read as the word "no" (distance 4).
    - "Inc.": read as "ink" (distance 10).
    - "U.S." expands correctly.
- Manual checks: none. The listening check runs on the board.

## Deviations from Assessment

- The rules are alternatives of one regex, applied in one pass (month_day, currency/yen, ordinal,
  decimal_year). Each rule sees only the written text, so a span a rule produced is never matched
  again.
- The value check compares digit strings read back from the spoken text, not the written
  characters. A cents value drops its leading zero ("$3.05" → "3 dollars 5 cents"), so a split
  amount compares the unit number and the subunit number separately, each without leading zeros.
  No numeric type is used, so an amount of any length passes.
- The year rule has more exclusions: not before million, billion, trillion or pence, and not next
  to "-" or "–" (ranges). Without them the expander is not idempotent ("€1995 million").
- The fallback (the whole text unexpanded, a warning) is not reachable from any input after the
  review follow-up, so no test exercises it. The value check guards how `Money` builds the spoken
  amount; it catches a construction defect, not bad input.
- The pass bar is not met for `dollars`: 2 of 3 on both fixtures. The cause is the distance-1
  vowel variant above, not the word order. Number words in place of digits would reach 3 of 3,
  but the decided rule keeps the digits. Decided 2026-12-14: the variant is accepted, as for
  `percent`, and `dollars` is judged by the listening check (lab-radio §9.2, K3).
- The decision-document date cell was updated with the version bump. `research.md` lines 75 and
  111 were corrected: they said "no text normaliser" and "key over the UTF-8 text".

## Follow-ups

- Listening check on the board: `percent`, `clock_time` and `dollars` 3 of 3, plus one item per
  other rule class.
- `period_abbreviation`: "No." and "Inc." misread. Decided 2026-12-14: no rule; the class stays
  measure-only.
- `spec.md` (US4 AC5, SC-006), `plan.md`, `quickstart.md` §5 and the data-model fixture section
  describe only `expansion.json`. They are still true but incomplete. Update `spec.md` through
  `/speckit-clarify`, if wanted.
- Deferred by decision: review of the sherpa-onnx English text-normalisation rule pack.
- `/speckit-bug-test slug=speech-misreads-written-forms`; then commit when asked; optional
  `/cupid:review`.

## Review follow-up (2026-12-14)

- `Money` value check: the `decimal` comparison is replaced by a digit-string comparison of the
  numbers read back from the spoken text (commas removed, leading zeros trimmed for a split
  amount). It cannot overflow, so an amount of 31 digits now expands.
- The 11 single-use month-name constants are removed; the `MonthName` switch arms hold the names.
- Rule name `currency` renamed to `dollars` (`DollarsRule`), the K3 class name; it also covers
  €, £ and US$.
- Helper `Count` renamed to `WithUnit`.
- No input makes a rule fail any more. The two failure theory rows and the `SpeechService`
  fallback test are removed; three rows pin the new behaviour in `SpokenFormTests` (31-digit
  dollars, dollars with cents, yen). Test counts: `SpokenFormTests` and `SpeechServiceTests`
  together lose 3 tests and gain 3 rows; total 535, 533 passed, 2 skipped, 0 failed. Build 0
  warnings, 0 errors; `reuse lint` compliant.
