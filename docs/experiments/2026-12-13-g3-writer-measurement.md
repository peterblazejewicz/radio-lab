# G3 (20-lead writer measurement): development runs and counted-run plan

| | |
|---|---|
| Date | 2026-12-13 |
| Gate | G3, [lab-radio.md](../ideas/lab-radio.md) section 9.1 |
| Kind | Development runs on the workstation; this record states no PASS or FAIL for them. The counted run (2026-12-17) and the G3 result are in [2026-12-17-m1-exit.md](2026-12-17-m1-exit.md) §9. |
| Code | `spikes/g3-writer-measurement/` (.NET 10) (local, untracked: a disposable experiment, AGENTS.md rule 8.10); 207 unit tests, all passing. The prompt files are pinned by the SHA-256 values below |

## Criteria (quoted from section 9.1)

> 20 real Mainichi title-and-lead items through E4B on the GPU board and the gate code of section 3.4. Pass: at least 14 of 20 pass the gate; 0 passing items contain a claim that is not in the title or lead (counted per item); 0 of 20 drops caused by a source name; 20 of 20 calls end within the per-item budget. Report drops per rule and per token. The items are kept as K3 input and fixtures.

The criteria were revised in lab-radio.md 2.4.0 (section 9.1): Mainichi own items only, variants T and F with a rule that picks the v1 form, and the counted items stay in the state root, never committed.

Fallback (quoted): "A prompt revision and a rerun; then title-only input. If both fail, the work stops for a decision."

## Set-up

- Machine: workstation GPU, llama.cpp CUDA build 9590 (`llama-server`, loopback only), `-ngl 99 -c 4096 -np 1`. `-np 1` keeps the whole context in one slot; the server reported `n_ctx = 4096` and 1 slot.
- Model: `gemma-4-E4B-it-Q4_K_M.gguf` (Gemma 4 E4B instruct, Q4_K_M), the development file. The server log warns that its embedded Gemma 4 chat template is outdated and applies workarounds; every run records the template SHA-256 (`55572b8d…`).
- Development set: the 20 items of one Mainichi English RSS 1.0 fetch, 2026-12-13 09:41 UTC. Items, briefs and review sheets stay in the state root (`<state-root>/experiments/g3/runs/<label>/`), never in the repository.
- Request: `temperature 0`, `seed 42`, `max_tokens 200`, one call per item with a new message list (system + user), `chat_template_kwargs: {"enable_thinking": false}`. Server defaults for the other samplers (recorded per run in `run-meta.json`).
- Per-item budget: a parameter, 20 s. The first call after model load is reported separately.

### Thinking mode

Gemma 4 has a thinking mode in this build. With no request argument, `llama-server` renders `<|think|>` into the system turn (log line `chat template, thinking = 1`). The writer sends `chat_template_kwargs.enable_thinking = false` with every request; `/apply-template` then renders no `<|think|>`. The server flag `--reasoning off` gives a byte-identical render (checked on build 9590). The runner checks the rendered prompt before the first call, and stops if a reply has a `reasoning_content` field or a thinking or turn marker in its text (`ReasoningGuard`). No run stopped.

## Prompt versions

| Prompt file | SHA-256 | Status |
|---|---|---|
| `spikes/g3-writer-measurement/prompts/writer-v1.txt` | `9bc94a62dba17ada96adb609c25b56444dfd77fb4fb4ce6319d671cf9df17b20` | Round 1 (title + cut lead). Superseded by v2 |
| `spikes/g3-writer-measurement/prompts/writer-v2-title.txt` | `08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c` | Variant T. Frozen for the counted run |
| `spikes/g3-writer-measurement/prompts/writer-v2-fragment.txt` | `f5a6c981a40e335a9f99d5a7dad942fa7e926d416744899e93e94da61fb66cd6` | Variant F. Frozen for the counted run |

v1 needed no revision (at least 14 of 20 in every run). v2 adds to both variants: "Keep the names of the people, organisations and places in the title." and "Keep every number as written." The F prompt marks the lead as cut off and says to use only facts that appear completely in it and never to finish or guess the missing part. **The F prompt is frozen on thin evidence: 5 development items of the feed's own, of which 4 had a fragment.** The development set is not widened with wire items.

## Results (Internal lab measurement)

| Run | Input | Pass of 20 | Drops per rule | Drops per token | Source-name drops | Latency min / median / max (ms) | First call (ms) |
|---|---|---|---|---|---|---|---|
| dev-v1-run1 (after model load) | title + cut lead | 17 | overlap 2, number 1 | number "two"; overlap runs of 13 and 8 words | 0 | 220 / 320 / 422 (19 calls) | 481 |
| dev-v1-run2 | title + cut lead | 17 | overlap 2, number 1 | same | 0 | 220 / 318 / 423 | 343 |
| dev-v1-run3 | title + cut lead | 17 | overlap 2, number 1 | same | 0 | 220 / 320 / 422 | 348 |
| dev-v1-run4-final-code (after model load) | title + cut lead | 17 | overlap 2, number 1 | same | 0 | 218 / 319 / 425 | 484 |
| dev-v1-title-only | title | 17 | overlap 2, number 1 | same | 0 | 219 / 319 / 422 | 347 |

- Items with no complete sentence in the lead (title only): 19 of 20.
- Briefs that add nothing beyond the title: 19 of 20 (code count: no lead-only word in the brief). The one item with a lead used it.
- Name-rule drops: 0. Briefs that name a source (publisher or wire service): 0.
- Calls within the 20 s budget: 20 of 20 in every run. Generated tokens per brief: 11 to 25; decode about 72 tokens/s.
- Overlap score (longest shared run) per item, run 1: passing briefs 2 to 7; drops 8 and 13.
- Determinism: runs 1 to 4 give byte-identical briefs for 20 of 20 items, verdicts included, also for the two runs that start right after model load. Run 4 used the committed code (two tokeniser fixes made after runs 1 to 3: a missing space after a full stop splits words; a fraction word does not add to a number); its counts equal runs 1 to 3. The title-only run differs only on the one item with a lead.

Criteria count (development set, not a G3 verdict): 17 of 20 pass the gate; passing items with an added claim: pending human review (the code pre-mark lists new words for 15 passing briefs, mostly paraphrase verbs); 0 of 20 source-name drops; 20 of 20 calls within budget.

## Findings on the gate rules (rules left as specified)

1. **The lead cut leaves the title only (section 3.3, 4.1).** In this fetch every non-empty lead is 150 characters (section 4.1 said 162 at the time; corrected in lab-radio 2.4.0). The first sentence of a lead is longer than that in 18 of 19 leads, so 19 of 20 items reach the writer as title only. The one remaining sentence ends with a period followed directly by a capital letter, with no space; the cutter accepts this as a sentence end after a lower-case word. In practice the G3 input is title-only, and the section 9.1 fallback ("then title-only input") is already the main path. Round 2 removed the missing-space sentence end (decided), so the cut gives no sentence for any of the 20 leads.
2. **Numbers rule: unit words with a value (section 3.4).** A brief restated a span of 20 years as "two decades". The rule ignores units, so the value 2 is not in the source and the brief drops. The restatement is correct. "decade" (×10) is not a number word in section 3.4; "dozen" was read as 12.
3. **Overlap rule against short sources (section 3.4).** With title-only input the source is one title of 10 to 17 words. One brief repeated a title almost word for word (shared run 13: a copy). One brief shared an 8-word run with a 13-word title while it changed the rest (drop at limit 8). Passing briefs reached at most 7. These were the data points for the limit; round 2 fixed it at 8.
4. **No source-name check in the gate (section 3.4).** Many leads start with a dateline that names a wire service in brackets. When a lead's first sentence survives the cut, the dateline joins the source set, and a brief that names the wire service passes the names rule. Not seen here, because no dateline survived the cut. Options: strip the dateline before the writer, or check briefs against the source-name list. Round 2 decided: wire items are dropped by `Select`, and the remaining dateline is stripped.
5. **Empty writer text (section 5.4).** `GateResult.rule` lists number, name and overlap. A blank brief passes all three. The code adds the rule value `empty`, which drops it.
6. **Names rule interpretations.** Cardinal and ordinal number words are on the stop list as function words. Without this, a sentence-initial "Two" drops even when the numbers rule accepts the value. The numbers rule checks their values. An inflected sentence-initial word drops when the source has another form ("Tickets" against "Ticket"; unit test, not seen in the runs). The alias table was frozen before the runs at 9 rows. One brief needed the row for the dotted short form of a country name.
7. **Folded month abbreviations.** Read as: "Dec." and "Sept" fold to the month name (on the stop list). Month names are not values; a day number after a month is a value.
8. **Normalisation needs ICU.** With `InvariantGlobalization` on, .NET `string.Normalize` returns non-ASCII text unchanged, so NFKC and macron folding fail with no error. The production hosts (self-contained linux-arm64) must run with ICU, and a test must cover the fold.

## Round 2: decisions of 2026-12-13

Decided:

- **Wire copy.** The restated route takes the feed's own items only. `Select` drops an item whose lead dateline or title credits a wire service (`data/agency-tokens.txt`: Kyodo, AP, Reuters, AFP, Jiji, Bloomberg and their long forms, Yonhap, Xinhua; bracketed credits and the dash forms `--`, em dash, en dash, ` - `), and an item whose bracketed credit is not the feed's own (`data/own-credit-tokens.txt`).
- **Dateline strip.** A remaining dateline ("TOKYO --", a bracketed own credit) is removed from the lead before the writer and before the source set. A quoted lead-in followed by `--` is not a dateline.
- **Lead cut.** A sentence end needs white space or the end of the text after it; "word.Capital" is not a sentence end. With this rule all 20 development leads give no complete sentence.
- **Overlap limit:** 8, final. **Per-item budget:** 20 s.
- **News form.** Two variants on the same items: **T** (title only) and **F** (title plus lead fragment). F fragment: dateline stripped first, then the last token always dropped (a cut at a character count cannot show whether the last word is whole); with fewer than 5 words left the item runs as title only. The gate's source set for F is the title plus the fragment as the writer saw it. No new gate rule. For information only, the runner marks each F brief that uses a word from the fragment's last clause.

Filter result on the development set (Internal lab measurement): 20 items; dropped for a wire dateline 15 (10 Kyodo, 5 AP); dropped for a wire credit in the title 0; unknown credit 0; **kept 5**. Of the 5 kept, 3 had an own dateline without credit (stripped), 1 had an empty lead, 1 a quoted lead-in.

### Smoke runs, variant T and F (development, 5 items, `gemma-4-E4B-it-Q4_K_M.gguf`)

| Count | T | F |
|---|---|---|
| Pass of 5 | 4 | 4 |
| Drops per rule | overlap 1 | overlap 1 |
| Overlap drop: shared run | 8 words (title) | 17 words (fragment) |
| Source-name drops | 0 | 0 |
| Calls within 20 s | 5 | 5 |
| Latency after the first call, min / median / max (ms) | 323 / 359 / 379 | 354 / 482 / 659 |
| Brief words, min / median / max | 7 / 13 / 15 | 7 / 14 / 33 |
| Briefs within 30 words (news cap, see below) | 5 | 4 |
| Title-only fallbacks | 0 | 1 (empty lead) |
| Fragment words after the cuts | - | 19 to 21 |
| Briefs with a lead word (code count) | - | 4 |
| Briefs using a word of the fragment's last clause (information) | - | 2 |

Same items in the same order, the same model, server build, chat template and sampling in both runs (`compare-variants` checks this). No F brief finished or guessed the cut-off sentence (code reading; human review pending). The dropped F brief copied the whole fragment, ending on the cut word without completing it; the overlap rule dropped it. One passing F brief states a lead claim more firmly than the lead does; it is left to the reviewer.

News cap by word count: 5 items under 60 s gives 12 s per item; at an assumed 150 words a minute (no speaking rate measured yet, overheads not subtracted) that is 30 words per brief. The rate is a runner parameter.

### Decision rule for the counted run (decided 2026-12-13)

F becomes the v1 form only if all four hold on the counted 20:

1. F passes G3 on its own counts: at least 14 of 20 pass, 0 source-name drops, 20 of 20 within 20 s.
2. 0 passing F briefs with an added claim or a guessed ending.
3. F adds at least one fact beyond the title in at least 10 of 20 items.
4. "Main subject kept" for F is not lower than for T.

Otherwise T is the form if T passes. One guessed ending in a passing F brief rejects F, with no rerun for F. If both fail: T's fallback (one prompt revision, a rerun on a fresh set, then stop).

The comparison records, per variant: passes; drops per rule and per token; overlap drops; latency with the 20 s budget checked per variant; brief length in words; briefs within the news cap by word count. Per F item: fragment words after the cuts, and the title-only fallback. Reviewer columns: added claim; guessed ending (F, also on dropped briefs, reported separately); fact beyond the title (F); main subject kept; drop justified or false drop.

## Commands

The development fetcher follows the fetch etiquette (lab-radio.md section 3.2): User-Agent `LabRadio/0.1`, robots.txt read once a day (the `*` group and the `LabRadio` token), one GET with gzip, a conditional GET when the last response gave validators, no redirects, a 5 MiB cap, at least 180 min since the last Mainichi fetch (doubled per consecutive error, never before `Retry-After`), at most 20 requests a day per host, and a stop with a `STOPPED-<source>.txt` file on 403 or 451. Each attempt writes a new `feed-<UTC time>` folder in the state root. Exit codes: 0 fetched or not modified, 5 stopped, 6 other HTTP error, 7 refused.

```
dotnet run --project spikes/g3-writer-measurement/src/G3Writer -- fetch \
  --url https://mainichi.jp/rss/etc/english_latest.rss --source mainichi --root <state-root>/experiments/g3
dotnet run --project spikes/g3-writer-measurement/src/G3Writer -- collect \
  --root <state-root>/experiments/g3 --source mainichi \
  --dev-feed <state-root>/experiments/g3/<dev-feed>/mainichi-english_latest.rss \
  --out <state-root>/experiments/g3/counted/counted-set.rss
```

`collect` merges every saved fetch, drops the development links, applies `Select`, keeps the first 20 own items by publication time, and reports how many exist so far.

Counted runs on the GPU board's llama-server (`-ngl 99 -c 4096 -np 1`), the QAT UD-Q4_K_XL file, the same counted set; API key from `G3_API_KEY`. The runner stops if a prompt hash differs or a link is in the development set.

```
dotnet run --project spikes/g3-writer-measurement/src/G3Writer -- run --input title \
  --feed <state-root>/experiments/g3/counted/counted-set.rss \
  --exclude-links-from <state-root>/experiments/g3/<dev-feed>/mainichi-english_latest.rss \
  --prompt spikes/g3-writer-measurement/prompts/writer-v2-title.txt \
  --expect-prompt-sha256 08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c \
  --item-budget-seconds 20 --server-url http://<gpu-board>:PORT \
  --out <state-root>/experiments/g3/runs/counted-T --label counted-T
dotnet run --project spikes/g3-writer-measurement/src/G3Writer -- run --input fragment \
  --feed <state-root>/experiments/g3/counted/counted-set.rss \
  --exclude-links-from <state-root>/experiments/g3/<dev-feed>/mainichi-english_latest.rss \
  --prompt spikes/g3-writer-measurement/prompts/writer-v2-fragment.txt \
  --expect-prompt-sha256 f5a6c981a40e335a9f99d5a7dad942fa7e926d416744899e93e94da61fb66cd6 \
  --item-budget-seconds 20 --server-url http://<gpu-board>:PORT \
  --out <state-root>/experiments/g3/runs/counted-F --label counted-F
dotnet run --project spikes/g3-writer-measurement/src/G3Writer -- compare-variants \
  <state-root>/experiments/g3/runs/counted-T <state-root>/experiments/g3/runs/counted-F \
  --out <state-root>/experiments/g3/runs/counted-compare.md
```

## Pending

- Development evidence on 64 synthetic and 20 nippon.com items (2026-12-13, not counted): [2026-12-13-g3-synthetic-and-nippon.md](2026-12-13-g3-synthetic-and-nippon.md). The specification no longer waits for the counted run (`lab-radio.md` 2.9.1, section 9.1).

- Closed 2026-12-17: fetches on the etiquette schedule until `collect` reported 20 own items (34 own items).
- The G3 fetches send the User-Agent `LabRadio/0.1` without the `(+<info-url>)` part of the fetch etiquette, because no info URL exists yet. Decided 2026-12-13: left as it is for G3; the radio's reader takes the URL from configuration.
- Closed 2026-12-17: the counted runs T and F on the GPU board, the review and the decision rule. **G3 PASS with form T** (19 of 20 pass, 0 passing briefs with an added claim, 0 source-name drops, 20 of 20 within 20 s); F fails rule 1 (10 of 20). Counts and set-up: [2026-12-17-m1-exit.md](2026-12-17-m1-exit.md) §9.

## Latency check on the GPU board (development set, 2026-12-13 12:13-12:15 UTC)

Purpose: check the 20 s per-item budget on the counted-run hardware before the counted run. Development items only (the 5 Mainichi-own items of the development fetch); no PASS or FAIL is stated.

Setup: GPU board (Jetson-class, CUDA); a llama.cpp container image with CUDA; model `gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf` (the counted-run file); `llama-server -ngl 99 -c 4096 -np 1` on loopback, reached from the workstation; thinking off per request as before; prompts v2 at their frozen hashes. Metrics: two board metric samplers (about 1 s and 500 ms), with phase markers. Each variant ran 3 times (T, F, T, F, T, F).

| Measure | T (title only) | F (title + fragment) |
|---|---|---|
| Pass of 5 (each run) | 4 | 4 |
| Drops | 1 overlap | 1 overlap |
| Calls within 20 s | 15 of 15 | 15 of 15 |
| First call of the run, ms | 1,324 (just after load), then 899 and 858 | 1,115, 851, 855 |
| Latency excluding the first call, median ms | 1,249-1,261 | 1,168-1,173 |
| Latency, max ms | 1,331 | 1,594 |
| Decode, median tokens/s | 20.1-20.2 | 20.2 |
| Brief words, min-median-max | 9-12-15 | 9-13-14 |
| Identical briefs across the 3 runs | 5 of 5 | 5 of 5 |

- **Budget.** The slowest call was 1.6 s, about one twelfth of the 20 s budget. Prefill was 127-420 tokens/s (the server reuses the cached prompt prefix after the first call, so most calls evaluate only 27-71 new tokens); decode about 20 tokens/s.
- **Model load.** 16.5 s from `docker run` to a healthy `/health`.
- **Board** (board metrics): GPU 98-100 %, CPU about 5 % during the 30 calls. Unloading the model returned its memory.
- **Model file differs from development.** The QAT UD-Q4_K_XL file on the board and the Q4_K_M file on the workstation gave the same verdict on 5 of 5 items for both variants, but identical briefs on only 2 of 5 (T) and 0 of 5 (F). Development results on the workstation therefore do not predict the counted briefs word for word; the counted run must be on the board, as planned.
- No F brief used a word from the fragment's last clause.

Raw logs (marks, metrics CSV, metrics log, server log) are on the board under the project's `runs/` folder; the run folders are in the state root.
