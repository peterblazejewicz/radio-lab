# Bug Assessment: speech agent misreads written forms in English text

- **Slug**: speech-misreads-written-forms
- **Created**: 2026-12-14
- **Source**: pasted text (K3 expansion measure of the M0 exit record, and a reviewed remediation proposal)
- **Verdict**: valid
- **Severity**: medium

## Report (verbatim or summarized)

The K3 (pronunciation front end) expansion measure at M0 exit
(`docs/experiments/2026-12-13-m0-exit.md` §5, fixture `tests/fixtures/k3/expansion.json`, 7 classes
of 3 items) reported misreads in every class:

| Class | Expanded | Misread |
|---|---|---|
| `month_day` | 0 of 3 | "Dec." read as "dek"; its period ends the sentence before the day |
| `dollars` | 0 of 3 | currency word before the number; "$3.50" read as "dollar three point five zero" |
| `yen` | 1 of 3 | "¥500", "¥2.4 trillion": "yen" first; "150 yen" passes |
| `percent` | 2 of 3 | "45%": one vowel variant (distance 1) |
| `ordinal` | 2 of 3 | "100th" read as "one hundred" + "th" |
| `clock_time` | 0 of 3 | "a.m."/"p.m." read as letters; the difference is in how the expected forms phonemise (distance 1–2) |
| `decimal_year` | 2 of 3 | "1995" read as "nineteen hundred ninety-five" |

The M0 specification (US4/AC5, SC-006) required only that the measure report the classes for a
decision before the M1 specification starts, so M0 met its acceptance text. The defect is in what
the speech agent delivers: news text with these forms is read wrongly on air. It was found while
M0 was implemented and is fixed here rather than deferred.

## Symptom

A `speak` request whose text holds an abbreviated month with a day, a currency amount with a
prefix sign, a suffixed ordinal or a 19xx year is synthesised with a wrong reading (wrong word
order, a spelled fragment, a false sentence break or an unnatural year form). Expected: the
AP read-aloud form listed in the fixture.

## Reproduction

1. Run the explicit K3 expansion measure (`ExpansionMeasureTests`, explicit test in
   `tests/LabRadio.Speech.Host.Tests/K3/`) against the pinned fixture.
2. Read the per-class report: the misread items above are listed.
3. Or send `speak` with "Tickets cost $3.50 at the gate." and listen: "dollar three point five
   zero".

## Suspected Code Paths

- `src/LabRadio.Speech.Host/Synthesis/SpeechService.cs:44-49` (`SpeakAsync`): the request text
  goes from the length cap straight to `wordCheck.TryPhonemize`; nothing expands written forms.
- `src/LabRadio.Speech.Host/FrontEnd/PiperFrontEnd.cs` (`Phonemize`): espeak-ng G2P reads the
  forms as observed and splits sentences at the abbreviation period.
- `src/LabRadio.Speech.Host/Synthesis/SpeechService.cs:72`: `OutputCheck.Check(samples,
  text.Length, …)` sizes the duration check by the request text length.
- `src/LabRadio.Speech.Host/Storage/SynthesisProfile.cs`: `FrontEndVersion` is the front-end
  package version, so a code-side rule change would not change `profile_hash`.
- `tests/LabRadio.Speech.Host.Tests/K3/ExpansionMeasureTests.cs:34-35`: the measure calls
  `PiperFrontEnd.Phonemize` directly, so it cannot see an expansion step.

## Root Cause Hypothesis

By design (lab-radio §3.3 "Pronunciation": "v1 uses the G2P readings only"), no text
normalisation runs before G2P, and espeak-ng's English rules do not reorder prefix currency signs,
do not expand month abbreviations with a period, read "100th" as a number plus a suffix, and read
"1995" as a quantity. Confidence: high (each misread is recorded per item).

## Proposed Remediation

**Preferred**: a deterministic speech-side expander for five classes, before G2P.

- One `internal static` class in `src/LabRadio.Speech.Host/FrontEnd/`, called in
  `SpeechService.SpeakAsync` after the length cap and before `wordCheck.TryPhonemize`. Rules run
  in a fixed order; a matched span is not matched again.
- Rules and examples:

  | Class | Rule | Example |
  |---|---|---|
  | `month_day` | Month abbreviation with period (Jan., Feb., Mar., Apr., Jun., Jul., Aug., Sep., Sept., Oct., Nov., Dec.) + space + digit → full month; digits kept | "Dec. 13" → "December 13" |
  | `dollars` | `$`, `US$`, `€`, `£` + amount + optional scale word → amount, scale, unit; singular for 1; exactly two decimals and no scale → whole units plus cents | "$3.50" → "3 dollars 50 cents"; "$1,250" → "1,250 dollars"; "€40 million" → "40 million euros"; "$1" → "1 dollar"; "$0.50" → "50 cents" |
  | `yen` | `¥` + amount + optional scale word → amount, scale, "yen" | "¥500" → "500 yen"; "¥2.4 trillion" → "2.4 trillion yen" |
  | `ordinal` | 1–999 with the matching suffix → ordinal words; a wrong suffix stays | "100th" → "one hundredth" |
  | `decimal_year` | bare 4-digit token 1101–1999, last two digits not 00, no comma or decimal, not next to a currency sign or word, "%" or "percent" → two pairs in words | "1995" → "nineteen ninety-five"; "1905" → "nineteen oh five"; "2026", "2.5", "1900" unchanged |

- `percent` and `clock_time`: accept the G2P reading; judged by a listening check.
- Value rule: expansion changes reading order and spelling, never a value. Run-time invariant:
  the digit sequence of every reorder match is unchanged; the word rules (ordinals 1–999, years
  1101–1999) are verified over their full range in tests.
- Failure (exception or broken invariant): the request text goes on unexpanded and a warning
  names the rule; no new error code.
- `OutputCheck` receives the spoken length. The `invalid_text` cap stays on the request text.
- The `no_phonemes` detail quotes the word of the spoken text (equal to the request word unless a
  rule rewrote it).
- Audio key: see open question 1.
- .NET: `[GeneratedRegex]` on a static partial class with `RegexOptions.CultureInvariant`;
  `[0-9]`, not `\d`; no `NonBacktracking`; ordinal string comparison; invariant-culture
  formatting; one constant per unit word; an in-file word table for 0–999. No new package.

**Alternatives**:
- Writer-prompt rule (the writer emits spoken forms): rejected; the writer keeps every number as
  written for the restatement gate, and an LLM can change a digit.
- sherpa-onnx English rule pack (`english-tn.fst`, NeMo grammars, Apache-2.0): applied only on
  sherpa's text path, which this host does not use (phoneme-codepoint path); it would replace the
  front end and the word check. Kept as a later review item, not this fix.
- A small text-normalisation model: no ready English model for .NET or ONNX, unmeasured on the
  board, and a risk of changed digits.
- Humanizer.Core for number words: no year pairs, and a new dependency; cut.

**Files likely to change**:
- `src/LabRadio.Speech.Host/FrontEnd/` (new expander class)
- `src/LabRadio.Speech.Host/Synthesis/SpeechService.cs`
- `src/LabRadio.Speech.Host/Storage/SynthesisProfile.cs` or `AudioStore` key input (open question 1)
- `tests/LabRadio.Speech.Host.Tests/K3/ExpansionMeasureTests.cs`
- new expander tests and a held-out fixture under `tests/fixtures/k3/`
- `specs/001-skeleton-speech-agent/contracts/a2a-speak.md` (`no_phonemes` detail),
  `data-model.md` (audio key)
- `docs/ideas/lab-radio.md` §3.3 "Pronunciation" and the K3 paragraph (one recorded decision per
  class, the value rule, changelog)
- `.specify/memory/constitution.md` principle II (open question 5)
- `docs/experiments/2026-12-13-m0-exit.md` §7 (open item closed by reference)

**Tests to add or update**:
- A held-out fixture of 3 new items per rule class, pinned by SHA-256 before the first rule is
  written; the 21-item fixture stays unchanged.
- Exact-string tests for every rule row and: "$1.00", "$0.01", "$1,250.75", "$3.5 million",
  "Sept. 5", "Dec. 14, 1995", "the 1995 earthquake", "fiscal 1995", an amount before a final
  period.
- Negative cases (output equals input): "May 5", "1,995 people", "1995 yen", "2005", "1990s",
  "HK$5", "$3-5 million", "10-15%", "3-1", "2.4.1", "No. 1", "U.S.", "21th",
  "10 a.m. Officials said".
- Properties: digit sequence preserved; ordinals 1–999 and years 1101–1999 over the full range;
  the expander is idempotent.
- The K3 measure passes each item through the expander first.
- Pass bar: 3 of 3 for `month_day`, `dollars`, `yen`, `ordinal`, `decimal_year` on both
  fixtures; a listening check (3 of 3 understood with the right value) for `percent` and
  `clock_time` and one item per rule class; 0 negative cases changed.

## Risks & Considerations

- Value safety: the expander runs after the restatement gate (M1) approved the text, and
  principle II says gate output "is never rewritten". The value rule and the digit invariant
  bound this; the wording needs a recorded decision (open question 5).
- Pattern collisions in news text (other currency prefixes, ranges, scores, version strings,
  "No.", "U.S."): tight anchors and one negative test each.
- Circular pass bar: rules written against the same 3 items they are measured on; the held-out
  fixture and the listening check address it.
- Cache: a rule change must change the audio key, or stored audio with the old reading is served.
- The explicit K3 measure is not run by the build gate; exact-string gate tests carry the
  regression protection.
- Scope: English only. Japanese normalisation is out of v1 (the only synthetic voice is English;
  Japanese on air is human-voiced). Its corrected rules are parked as input to the after-v1
  Japanese speech agent (E2).
- Other period abbreviations ("No.", "Inc.", "Gov.", "U.S.") were never measured for a false
  sentence break.

## Open Questions

Recommended answers in brackets; each needs a decision before `/speckit-bug-fix`.

1. [NEEDS CLARIFICATION: audio key on the spoken text, or on the request text plus a rule-version
   field in `profile_hash`?] [Recommended: spoken text; a rule change then changes the key by
   itself, and no version field can be forgotten.]
2. [NEEDS CLARIFICATION: on a rule failure, fall back to the request text and log, or return an
   error?] [Recommended: fall back and log; no new error code.]
3. [NEEDS CLARIFICATION: tell a year from a quantity by the AP comma convention with exclusions,
   or only after a preposition or month?] [Recommended: comma convention with the listed
   exclusions.]
4. [NEEDS CLARIFICATION: implement all five rule classes now, although three never occurred in
   the 50 development briefs?] [Recommended: yes; the rules are small and the misreads certain.]
5. [NEEDS CLARIFICATION: record the value rule as a constitution PATCH clarification of principle
   II, or in the decision document only?] [Recommended: constitution clarification, because the
   words "never rewritten" are there.]
6. [NEEDS CLARIFICATION: measure other period abbreviations as an extra K3 class?]
   [Recommended: yes, measurement only, before M1 closes.]
