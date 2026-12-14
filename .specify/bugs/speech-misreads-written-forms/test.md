# Bug Verification: speech agent misreads written forms in English text

- **Slug**: speech-misreads-written-forms
- **Tested**: 2026-12-14
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: verified

## Summary

The reproduction (the K3 expansion measure with the real front end) no longer shows the word-order
misreads: `month_day`, `yen`, `ordinal` and `decimal_year` are 3 of 3 on both fixtures, and
`dollars` is 2 of 3 with only the accepted distance-1 vowel variant. The gate passes with no
regression. The listening check, which the pass bar needs for `percent`, `clock_time`, `dollars`
and one item per rule class, ran on the board with the deployed build and passed.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Reproduction (post-fix) | `dotnet test --project tests/LabRadio.Speech.Host.Tests -c Release --no-build --explicit only --filter-class "*ExpansionMeasureTests"` with `LabRadio__StateRoot` set | pass | 2 of 2; per-class counts below, equal to `fix.md` |
| New / updated tests | `dotnet test --project tests/LabRadio.Speech.Host.Tests -c Release --no-build --filter-class "*SpokenFormTests"` | pass | 109 of 109, negative cases included |
| Regression suite | `dotnet test --solution LabRadio.slnx -c Release --no-build` | pass | 535 total, 533 passed, 0 failed, 2 skipped (the explicit K3 measure) |
| Build and format | `dotnet build LabRadio.slnx -c Release` | pass | 0 warnings, 0 errors; the build runs the format check |
| Licence lint | `uvx --from 'reuse[charset-normalizer]' reuse lint` | pass | compliant |
| Listening check | board room speaker, build of 569f706 deployed; 13 clips through the deployed `speak` route, each after a spoken clip number | pass | `percent` 3 of 3, `clock_time` 3 of 3, `dollars` 3 of 3, `month_day`, `yen`, `ordinal`, `decimal_year` 1 of 1 each: every clip clearly audible and read correctly |

The automated checks ran at commit 569f706 on a clean working tree (Internal lab measurement,
workstation). The listening check ran on 2026-12-14, about 20:40 UTC (Internal lab measurement,
board). The listener judged each clip as a whole (audible, correct reading); the values were not
written down per clip. The clips were the request texts below, the K3 `expansion.json` items:

| Clip | Class | Request text |
|---|---|---|
| 1 | `percent` | Prices rose 2.5% in March. |
| 2 | `percent` | Turnout reached 45% in Osaka. |
| 3 | `percent` | Unemployment fell to 3.8% last month. |
| 4 | `clock_time` | The train leaves at 9:30 a.m. from Osaka. |
| 5 | `clock_time` | The doors open at 7:45 p.m. for guests. |
| 6 | `clock_time` | The call is set for 10 a.m. on Monday. |
| 7 | `dollars` | The city approved $1,250 for the repairs. |
| 8 | `dollars` | The company paid €40 million for the site. |
| 9 | `dollars` | Tickets cost $3.50 at the gate. |
| 10 | `month_day` | The vote was held on Dec. 13 in Tokyo. |
| 11 | `yen` | Exports earned ¥2.4 trillion last year. |
| 12 | `ordinal` | The team won its 100th game in Tokyo. |
| 13 | `decimal_year` | The bridge was built in 1995 near Osaka. |

## Output Excerpts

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

- `dollars`: "€40 million" → "40 million euros", "$45" → "45 dollars"; distance 1 each, the vowel of
  the digits against the number word (decided 2026-12-14: judged by the listening check).
- `period_abbreviation`: "No. 2" (distance 4) and "Inc." (distance 10) misread; measure-only
  (decided 2026-12-14).

## Residual Risks

- The listening check judged each clip as a whole; it did not record the heard value per clip.
- The fallback path (request text spoken unexpanded, with a warning) has no test: no input reaches
  it since the value check compares digit strings. Only a construction defect in the money rule
  could.
- The year rule's currency-word exclusion matches lower case only ("1995 Dollars" is expanded).
- The character cap counts the request text; the spoken text is longer. The duration check uses
  the spoken length. K3 runs again on the 20 counted G3 items before M1 closes.

## Recommendation

Close the bug: the K3 measure meets the decided pass bar on both fixtures (with the `dollars`
vowel variant judged by ear), the listening check passed on the board, and the gate shows no
regression.
