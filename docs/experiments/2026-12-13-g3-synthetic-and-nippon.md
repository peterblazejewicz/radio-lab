# G3 (20-lead writer measurement): development evidence on synthetic and nippon.com items

| | |
|---|---|
| Date | 2026-12-13, 15:23–15:45 UTC |
| Kind | Development runs on the workstation GPU. **Not the counted G3 run; no PASS or FAIL is stated; no item counts toward a G3 criterion; the results do not pick the T or F form.** |
| Why | The counted set (20 Mainichi own items) needs about three days of scheduled fetches. These runs test the writer and gate presumptions of sections 3.3 and 3.4 of `lab-radio.md` now, so that the specification can start with them marked provisional (section 9.1). |
| Plan | Proposal reviewed by an external reviewer and an advisor review, and changed after both; the reviews are kept in the state root. |
| Code | The G3 spike (`spikes/g3-writer-measurement/`, local and untracked, AGENTS.md rule 8.10), unchanged; frozen prompts checked by hash (`writer-v2-title.txt` `08b7668f…`, `writer-v2-fragment.txt` `f5a6c981…`). Generator: `<state-root>/experiments/g3/tools/synth_items.py`, SHA-256 `0ff5e15b039fc5fc3359787e2ee0b44c9190e7f21c9e79fc3ad7718590ae3911`. |
| Data | Items, briefs and review sheets stay in the state root (`<state-root>/experiments/g3/`), never in the repository. |

## Set-up

- Writer: llama.cpp CUDA build 9590 on the workstation GPU, loopback only, `-ngl 99 -c 4096 -np 1`; `gemma-4-E4B-it-Q4_K_M.gguf` (the development file, not the board's QAT file); `temperature 0`, `seed 42`, `max_tokens 200`; per-item budget 20 s. Same set-up as the earlier development runs.
- Generator: Qwen3.5-9B Q4_K_M on the same server build, thinking off (`--reasoning off`), `temperature 0.9`, one seed per attempt. A different model family from the writer.
- One run per variant. Determinism is already shown (20 of 20 on the workstation, 5 of 5 on the board).

## Sets

**nippon.com.** One fetch with the radio's fetch tool (`fetch --min-interval-minutes 720`, robots.txt checked, User-Agent `LabRadio/0.1`), 15:23 UTC: HTTP 200, 20 items. All 20 links are `/en/articles/`; no syndicated news link and no wire credit, so all 20 are own items. The items are mostly features, with title-case titles.

**Synthetic Mainichi-style set.** The generator prompt holds a structure description, a category and a topic area only: no feed text and no real article. Code checks: a title of 6–20 words in sentence case; a lead of at least 200 characters; no non-Latin text, no wire dateline, no duplicate title; the first sentence must run past the cut, as in real leads. Lead shape per category (10 planned): 1 empty lead, 5 with an own dateline (`<CITY> -- `), 4 plain; the lead is then cut at 150 characters, mid-word, as the Mainichi feed does.

- A first set was discarded: the generator wrote title-case headlines (80 % of title words after the first capitalised, against 22 % in the Mainichi development fetch). The names rule takes capitalised source words as allowed names, so title case loosens the gate.
- Kept set: 64 items (title-case rejects 218, short first sentences 15). Per category: numbers 7, dates 8, times 5, ordinals 8, Japanese names 7, aliases 9, source in title 10, plain 10. Shapes: 32 dateline, 24 plain, 8 empty. Capitalised title words: 15 %. `Select` kept 64 of 64.

## Results

| Run | Items | Pass | Drops per rule | Source names in output | Calls within 20 s | Median latency (excluding first) |
|---|---|---|---|---|---|---|
| nippon.com, T | 20 | 20 | — | 0 | 20 of 20 | 956 ms (the generator ran on the same GPU; not comparable) |
| Synthetic, T | 64 | 52 | overlap 12 | 0 | 64 of 64 | 316 ms |
| Synthetic, F | 64 (56 with a fragment, 8 title-only fallbacks) | 19 (14 with a fragment) | overlap 45 | 0 | 64 of 64 | 535 ms |

Pass per category (T / F): numbers 4/7, 0/7; dates 4/8, 1/8; times 5/5, 2/5; ordinals 6/8, 4/8; Japanese names 7/7, 1/7; aliases 9/9, 3/9; source in title 7/10, 3/10; plain 10/10, 5/10. Per lead shape (T / F): dateline 26/32, 6/32; plain 19/24, 8/24; empty 7/8, 5/8.

- **T drops:** 10 of 12 are a run of 8 or more words of the title in the brief; the writer restated the title almost word for word. The rule works as written.
- **F drops:** 41 of 45 are a run from the lead fragment. The writer often appends the cut fragment verbatim after the restated title, including its unfinished end. The rule catches every such case.
- **Real-data comparison:** in the earlier development runs on Mainichi own items, F dropped 1 of 4 items with a fragment for overlap (a small sample).

## Spot check (agent; a human check of the same sheets is still open)

- 14 passing F briefs with a fragment, against the full generated lead: 0 added claims; **3 end with the unfinished words of the cut fragment** (a broken last sentence on air). The gate does not detect this.
- 7 passing T briefs of the "source in title" category: each names the speaker in the story (a ministry, an agency, a court), never the publisher. 0 source names.
- 5 T drops: all are near-verbatim restatements of the title; 0 false drops.
- 20 nippon.com T briefs, against their titles: 4 have problems the gate cannot see: an invented actor (a feature's own publication restated as an act by the country), a wrong grammatical subject, a tense change that alters the claim (an event that has happened, restated as future), and one awkward phrasing.

## Early-risk flags (criteria set before the runs)

| Flag | Result |
|---|---|
| nippon.com T passes fewer than half of the own items | No (20 of 20) |
| Plain category under 7 of 10 in T or F | **Yes, F** (5 of 10) |
| One gate rule drops 20 or more items (16 or more of 64) | **Yes, F** (overlap 45) |
| A guessed or cut-off ending in a passing brief | **Yes, F** (3 of 14 passing briefs with a fragment) |
| A source name in a brief | No |

## What this changes and what it does not

- Specification notes (provisional, section 12 of `lab-radio.md`): F's verbatim fragment append and cut-off endings; feature titles (nippon.com) restate badly as news sentences, and the gate cannot see wrong subjects or changed tense.
- Not changed: the frozen prompts, the gate code, the overlap limit (8), the writer word cap (K3), pair matching, the T/F rule of section 9.1. The counted G3 run decides on 20 real Mainichi own items on the GPU board.
- Limits: synthetic items are cleaner and more uniform than real copy; categories name the gate's known traps only; the workstation file words briefs differently from the board's QAT file (identical verdicts, different text).
