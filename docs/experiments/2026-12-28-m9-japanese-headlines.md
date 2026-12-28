# Japanese headlines gate, M9 part 4 entry: record

| | |
|---|---|
| Date | 2026-12-28 |
| Gate | Japanese headlines, M9 part 4 entry (docs/ideas/lab-radio.md §9.2) |
| Question | Can local models write English news from Japanese headlines with no wrong claim, name or number after the code checks? |
| Machines | GPU board (Gemma 4 E4B, the writer model); workstation (every other model, the checks) |
| Pass threshold | First form: 14 of 20 pass the checks, 0 of them wrong. Second form (decided 2026-12-28): 8 of 20 pass, 0 of them wrong |
| Result | **Miss.** First form: stopped at the development count. Second form: 12 of 20 pass, 2 of them wrong |
| Decision | Missed; error rate accepted, decided 2026-12-28. Part 4 of M9 builds the second form (section 9). The 60 headlines with their marks are the benchmark for a better local model, 28 % is the number to beat |

All counts in this record: Internal lab measurement. Headlines, translations and marks stay in the untracked state root;
this record holds no headline.

## 1. First form: one model, a table of names

Gemma 4 E4B, an answer by schema, names only from the table. On the 18 development headlines of the allowed sections 13 passed.
16 of 20 was out of reach, so nothing was frozen. By one reading 6 of the 13 said something that the headline does not say, and no
rule saw it.

## 2. Second form: two models, code checks

- **Translation.** CAT-Translate 3.3B and Gemma 4 E4B translate each headline apart from each other, temperature 0, prompt cache off.
- **Checks,** each on both translations: no Japanese; the same numbers as the headline; a name only when the table has it or both
  models write it the same way; the same kinds of institution. No check compares the meaning of the two texts.
- **Air.** The first model's text when it passes, else the second's, else nothing.
- **Rehearsal** on the 18 development headlines, on which the rules had been tuned: 10 passed, 0 wrong, twice the same.
- **Freeze.** The first model, prompts, rules, word lists, target and the meaning of "wrong" were frozen by SHA-256 (section 5)
  before the counted headlines were fetched. The second model is the file that the board has served since M1; its hash was read after the run.
- **Headlines.** Copies of the feed file in a public web archive, no article page. The rule, written before the fetch: the 10 latest
  days with a copy within 15 minutes of 15:40 UTC; of each day the 6 oldest headlines of the allowed sections. The first 2 of each day
  are the counted set (20), the other 4 are recorded only (40). None was used before.
- **Marks.** One reader (a large language model, Opus) marked every translation of every model on a sheet in random order without
  model names, before a verdict was opened. Name readings that were in doubt were looked up; two that could not be found count as
  wrong.

## 3. Results

| Set | Passed the checks | Right | Wrong |
|---|---|---|---|
| Counted, 20 | 12 | 10 | **2** |
| Recorded only, 40 | 24 | 16 | 8 |
| Together, 60 | 36 | 26 | 10 (28 %) |

What the 10 wrong ones have in common: the checks compare the two models, so an error that both make, or one that is no name, number
or institution, passes. Seen: a surname that both misread, a place name translated as ordinary words, "in five games in a row"
turned into "five in a row", a tense, a wrong object, a suspicion told as a fact.

Other setups on the same 60 headlines, recorded only:

| Setup | Aired | Wrong |
|---|---|---|
| Code checks, then Gemma 4 12B as judge | 35 | 9 |
| Code checks, then Qwen3.5 9B as judge | 32 | 8 |
| Code checks, llm-jp 4.2 8B with Gemma 4 E4B as the second model | 40 | 8 |
| Gemma 4 12B as judge, no code checks | 58 | 33 |
| Qwen3.5 9B as judge, no code checks | 44 | 19 |
| CAT-Translate 3.3B alone | 60 | 35 |

The code checks halve the errors; a judge on top removes one or two more. No setup had fewer than 20 % wrong.

## 4. Limits

One reader, no native speaker. Some marks are strict (a tense, a shortened party name), but at least one error in the counted set
and four in the other are plain, so the result does not depend on them. The headlines were about ten weeks old. The time limit of a call was
met by the second model: at most 2.2 s a headline on the GPU board. The first model ran on the workstation; its time on a board is
not part of this run.

Two points differ from the gate text: the headlines came from archived copies of the feed, not from the radio's fetch tool, and a
language model marked them, not the operator. Neither can turn the miss into a pass: the plain errors stay.

## 5. Files (SHA-256)

Frozen before the fetch:

| File | SHA-256 |
|---|---|
| rules, prompts and word lists of the check tool, together | `26a7107252f348af8e78e63e05e63ecb56fbd34f5807a80069c2c7079073b82d` |
| CAT-Translate 3.3B, 4-bit GGUF | `3291c9ed2d55feba6bce21141e59feff8470379889327367d77a7d41f294f64c` |
| CAT-Translate 3.3B, `tokenizer.json` | `7d59e63a3188c11f74698e68ecb2360471536f1218ca3a01b13e619e8d19f18a` |
| run script | `9c8845541e6da75357058a98692631e4c7734ce7f9b2c944e9ef87ebcf43764d` |
| script of the other setups | `8ce92672dba41fe6d69170435fa47221f7035e79ba1d21fbbb6c59770c7259df` |
| selection rule | `6c9e385d57bd61502fb326c12135ce287be16f6503de3f44a394f3469d1b226f` |

Pinned at or after the fetch:

| File | SHA-256 |
|---|---|
| counted set | `68f894d5b02a1dcb1c3978eb48aca6becd525d182287a2c7297946e002861f95` |
| recorded-only set | `44184bcfc5a6b747153ce597f2e34ce8eb72f170eafdf2c7a7b7eaab63e8b7d9` |
| marks, counted set | `43621d0388843481c1f10dad3a33316eda61de4ad36fea6f50603d230a0e6b3f` |
| marks, recorded-only set | `4838f16b2869a9ec0213a46f5ca5dfce0c6736eea3c2248b73574a62d24f39de` |
| Gemma 4 E4B, `gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf` | `df0fd4ee07072c607c29a0a1cb4f98918426cca12f45a2776bdd6ee6d09a4de3` |

The check tool is a disposable spike under `spikes/m9-japanese-headlines/` (untracked). Its frozen files, in `src/Headlines/data/`;
the combined hash above is the SHA-256 of the lines "name, space, hash" of these and the rule files in the order of `Data.cs`:

| File | SHA-256 |
|---|---|
| `translate-b.txt`, prompt of the first model, CAT-Translate | `4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549` |
| `translate-a.txt`, prompt of the second model, Gemma | `15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed` |
| `japanese-names.txt` | `b4589d884b98eee093705b8cd34c8f428121004f98770bf31b88a2feec675f9a` |
| `institution-words.txt` | `3a9d21351158741674a89a02b7c334650857c85821e4d8c84807bff7890113a5` |
| `number-counters.txt` | `d7e11e39935fa7782134b71bd8f3b42be0e380a46aa1b7edd4278d2f18e231f1` |
| `number-exceptions.txt` | `d59c30e7e2c28e176f19b03e72da9be4a89a8e598f027e7003272217652d6f0f` |
| `unread-number-words.txt` | `87b932e4ed99f9f3b1debc6a81f315b0a3d9d5242f32c6b6181613dfe6c026ea` |
| `common-words.txt` | `3d5801a140f69f2c1756bbb3aa60575770cdc73c1d105a6a2313facd9d912b8f` |
| `japanese-sections.txt` | `a7a4d97235cc237e1e627e335b06b89d46773553ac46ed0d9b44adeefb3c43b2` |

Changed after the gate: `japanese-names.txt` has 643 rows, SHA-256 `10a63acd4231bc54d8fb52a2778815517eb8dd7e524d79cfd83fe5b431d70782`:
all 627 rows, 11 longer rows for known exceptions and 5 bare city names (decided 2026-12-28, FR-039).
`common-words.txt` has 39,081 words, SHA-256 `1dade27c74a42436da9c49d8763cafe01c5184aa52edb43f14b59f3ba3c547d6`: 16 names of places and
organisations are out, because the name check let them pass always, for example "China" for a headline on 中国電力. `number-exceptions.txt`, SHA-256
`b4072b26fb2f79c152b7ab902506d685fac5732188c0c07ae5e6491e5fa66bc4`, no longer holds the name of a person. The 60 recorded answers give
the same 60 verdicts with the three files.

Changed after the first run on the boards (2026-12-28; 5 headlines, 0 aired: 3 `name`, 2 `number`): 初 in a headline reads as the
number 1, so "first" passes, and `common-words.txt` has the added word `prefectural`, SHA-256
`cf0e91bd662a47ec139a5953ce031dad2f9c1134e4ada765453e430e26e8ada0`. The 60 recorded answers give the same 60 verdicts.

Rule code: `JapaneseNumbers.cs`, `NameTable.cs`, `PairGate.cs`, and `IsJapanese` in `TranslationGate.cs`. In the state root under `m9/`:
the 60 headlines with token ids in `npu/in.json`; recorded answers and verdicts in `headlines/runs/past-counted/` and `past-extra/`,
`pairs.jsonl` (`aired` is the first model, `other` the second) and `verdicts.jsonl`.

## 6. Comparison with frontier models

Run on 2026-12-28. A measurement only; no cloud model enters the product. The same 60 headlines, the same plain prompt, one answer
each, effort `medium`. The six texts of a headline (four Claude models, the two local models) stood on one sheet in random order
without model names. Two readers (large language models, Opus) marked all 360 apart from each other, with the frozen meaning of
"wrong"; their verdicts agree on 349. A range gives reader 1 and reader 2. "Serious": the sentence makes a listener believe
something false about who did what, how many, or whether it is a fact.

| Model | Wrong of 60 | Serious | Wrong of the 36 that the radio would air | Median seconds | Dollars for 60 |
|---|---|---|---|---|---|
| Claude Sonnet 5.6 | 1–2 | 0–1 | 0 | 1.5 | 0.08 |
| Claude Opus 5.6 | 5–6 | 1 | 0 | 1.1 | 0.10 |
| Claude Fable 5.2 | 4–6 | 0 | 2–3 | 2.6 | 0.56 |
| Claude Haiku 5.5 | 14–16 | 3 | 4–5 | 0.8 | 0.002 |
| Gemma 4 E4B (local) | 28 | 8–10 | 9 | 2.3 | none |
| CAT-Translate 3.3B (local) | 34–35 | 13–15 | 15 | 2.1 | none |
| **Both local models with the code checks** | airs 36 | 2 of 36 | **9–10 (25–28 %)** | | none |

- The new marks repeat the result of section 3 (10 of 36). Of those 9 to 10 errors 2 are serious; most are a misread name.
- The checks help: they air 36 headlines with 2 serious errors; the first model alone has 7 on the same 36.
- Of the errors of Claude Fable 5.2, 4 are no translation errors: a note or prompt text left in the answer (3) and one empty answer.
- The seconds of the local models come from an NPU board of the director board's class, each model working alone.

Limits: the readers are of the same family as four of the six models, which may favour them. For a few marks the readers used
news reports, so a text can count as wrong for something that the headline alone leaves open.

**Two models on one NPU board** (same day, llama.cpp Hexagon, Internal lab measurement): both stay loaded in two processes. Median
seconds a headline, alone and at the same moment: CAT-Translate 2.1 and 2.9 (highest 5.5), Gemma 4 E4B 2.3 and 2.8 (highest 8.3).
Neither model's texts changed (20 of 20 each). Against the recorded run, 15 of the 60 texts of the first model differ in single words.

## 7. Placement of the first model: NPU against CPU

Same day, one board of the director board's class (NPU, linux-arm64), llama.cpp, the frozen model file; Internal lab measurement.
"Busy": four workers load the fast cores, a harder load than the radio makes.

| Measure | NPU | CPU |
|---|---|---|
| Seconds a headline, quiet: median, highest | 1.9, 3.6 | 3.3, 6.0 |
| Seconds a headline, busy: median, highest | 1.9, 3.6 | 21.2, 72.8 |
| Speed left for the other work | 88 % | 49 % |
| Energy above idle a headline, quiet | 13.5 J | 17.0 J |
| The 60 headlines through the checks | airs 36, the same ones as the recorded run | airs 36, the same ones |
| Texts that differ from the recorded run | 15 of 60, 4 of them aired | 39 of 60, 12 of them aired |

**Decided 2026-12-28:** CAT-Translate runs on the NPU of the director board. The CPU breaks the 7 s limit of a call when the board
is busy. A model server that is killed can block the NPU until a restart of the board, so it is always stopped with SIGTERM, and
without it only the Japanese headlines are missing.

Server of the measurement: a public llama.cpp build with the Hexagon backend. Its release, URL and SHA-256 are in the state root
(`m9/npu/engine.txt`), because the publisher would name the board. The process ran on the fast cores.

```text
LD_LIBRARY_PATH=<engine>/lib  ADSP_LIBRARY_PATH=<engine>/lib;<DSP library folder>  GGML_HEXAGON_OPBATCH=2048  GGML_HEXAGON_NDEV=1
<engine>/bin/llama-server -m <model-root>/<CAT-Translate GGUF> --host <loopback> --port PORT -dev HTP0 -ngl 99 --no-host \
  -t 4 -fa on -np 1 -c 2048 -ub 512 --cache-ram 0
```

## 8. Beside the running radio (before any code, 2026-12-28)

Internal lab measurement. Pass: every call within 7 s, at least 0.5 GB of memory available, 0 processes ended for lack of memory.

| Part | Calls in time | Median | Highest | Lowest memory available | Result |
|---|---|---|---|---|---|
| `write` with `--no-cache-prompt`, GPU board | 10 of 10 | 1.2 s | 1.6 s | above the limit at every reading | Pass |
| first model on the NPU, director board, services of the radio running | 60 of 60 | 2.1 s | 3.7 s | above the limit at every reading | Pass |

- With the prompt cache the same 10 `write` calls took 1.0 s (median) and 2.8 s (highest); 8 of 10 texts are equal.
- The NPU server was ready after 2.5 s and ended 0.2 s after SIGTERM. Without the pin to the fast cores 10 calls took
  as long (median 2.1 s), so the pin is not needed. Without the link folder of the DSP library the server does not start.
- `/completion` states the end of an answer in `stop_type`: `eos` for each of the 60, `limit` for an answer cut at 5 tokens.

## 9. Product code against the record (2026-12-28)

Internal lab measurement, on the workstation, from the state root.

| Check | Result |
|---|---|
| Verdict and chosen text of the 60 recorded answers in the product, before and after the three changes of section 5 | 60 of 60 equal |
| Prototype against product: crossed pairs of the recorded answers / generated strings | 7,200 / 1,000,000, 0 differences (before the change of the word list) |
| Token ids of the 60 prompts against the original tokenizer | 60 of 60 equal |
