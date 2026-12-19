# Quickstart: validate M2 (Japanese pairs)

Runnable checks for [spec.md](spec.md). Contracts: [contracts/](contracts/). Placeholders:
`<state-root>`, `<import-state-root>`, `<ffmpeg-path>`, `PORT`, `<token>`,
`https://tatoeba.example`; real values live only in untracked files or the shell environment
(AGENTS.md 9.1–9.3). Commands run from the repository root.

## Prerequisites

- The M1 prerequisites ([../002-first-bulletin/quickstart.md](../002-first-bulletin/quickstart.md)).
- The director keys of [contracts/configuration.md](contracts/configuration.md) in the director's
  untracked environment file, with `PreparationLead` 00:20:00.
- On the workstation: FFmpeg (any build that has the `ebur128`, `silenceremove`, `areverse`, `pan`,
  `volume` and `ametadata` filters; the recipe was checked with 8.1), a bzip2 tool, and the
  `LabRadio__Import__*` keys in the shell environment, with `<import-state-root>` under
  `.experiments/`.

## 1. Build and test on the workstation (SC-004 to SC-010, SC-012 to SC-014, SC-016)

```text
dotnet build -c Release
dotnet test -c Release
reuse lint
git ls-files | grep -v "^tests/LabRadio.Tests/Fixtures/tatoeba/" | grep -E "pool\.jsonl|sentences|jpn-eng|\.wav$"
```

Expected: 0 warnings; every test passes with no board, audio device, model server, FFmpeg or
network; the run includes the selection cases (SC-004, 15 of 15), the 300-programme rotation
(SC-005), the slot cases (SC-006), the pairs-executor failure cases (SC-007, 9 of 9), the
fallback cases (SC-008, 10 of 10), the playout cases (SC-009, 5 of 5), the import cases (SC-010,
27 of 27), the configuration and record cases (SC-013, 12 of 12), the robots.txt cases (SC-016,
15 of 15 for the feeds, 15 of 15 for the import); the M1 cases still pass, except the M1 robots.txt
tests whose expected result FR-027 changes (a 403, 429 or 451 on robots.txt; the reads and
requests after a 5xx or a transport error), which are updated to FR-027. The
`git ls-files` line prints nothing: no file from the import output, the exports or the clips is
tracked (SC-012); the hand-written export fixtures are the only such names, and are excluded.

## 2. Get and unpack the exports (FR-001)

From the official Tatoeba downloads page, at most once a week: `sentences_with_audio.tar.bz2`,
the per-language `jpn_sentences.tsv.bz2`, `eng_sentences.tsv.bz2` and `jpn-eng_links.tsv.bz2`,
and optionally `sentences_CC0.tar.bz2`. Unpack them into `<import-state-root>/import/exports/`
under the names of [contracts/import-state-root.md](contracts/import-state-root.md):

```text
bunzip2 -k jpn_sentences.tsv.bz2 eng_sentences.tsv.bz2 jpn-eng_links.tsv.bz2
tar -xjf sentences_with_audio.tar.bz2
tar -xjf sentences_CC0.tar.bz2
```

Record the member name of the CC0 archive; if it differs from `sentences_CC0.csv`, rename it
(research.md R11).

## 3. First import on the workstation (US2, SC-011)

```text
dotnet run --project src/LabRadio.Pairs.Import -c Release
```

Expected before the first request: the join counts (pairs about 1,253, the G2 count), the crawl
delay (8 s), the CC0 source used. Then one line per clip. Checks, recorded in the M2 exit record:

- The `robots` record has `status` `rules` and the run has no `robots_review` record. A
  `robots_review` record or console warning means the run fetches under a stored read after a
  server error: review the source's robots.txt, licence and terms before the next run (FR-027).
  Exit 75 means robots.txt could not be read: run again later; exit 69 means the source is
  stopped.

- FFmpeg started with the runner's cleared environment. If it did not, note the error, set the
  smallest environment that works, and record which variables (research.md R13).
- The first clip lines show `content_type` `audio/*` and `final_host` equal to the clip host, and
  the hop count per clip. A refused redirect (`redirect_refused`) on every clip means the route
  left the host: stop and decide (plan.md "Risks").
- Open one `source_url` from the pool in a browser: it shows the sentence (research.md R11).
- At the end, or after Ctrl+C once at least 200 clips are stored (the pool is usable at any
  point): `pool_size` ≥ 200; `min_request_gap` ≥ the crawl delay; every `stored` clip record has
  `before` and `after` measures, `after.tp_dbtp` ≤ -1.5, and every clip whose gain was not capped
  (gain = -16 − before I) has `after.i_lufs` within -16 ± 0.5 LU. Record the counts of
  `dropped` by reason; if `below_floor` drops more than a few percent, note it (research.md R16).

## 4. Second run (SC-010 case 20 on real data, SC-011)

Run the same command again. Expected: no `request` record for a clip whose source is stored; only
pairs that are new or failed before are requested; the pool keeps its records.

## 5. Replay run with pairs on the workstation (US1, US4)

Copy the pool and its clips into the director's workstation state root by the copy step of
section 6 (the same procedure, local paths). Then run the director in replay mode as in M1
quickstart §2 and trigger a development run:

```text
curl -s -X POST -H "Authorization: Bearer <token>" http://localhost:PORT/control/prepare
```

Expected: `running-orders/<day>.1.json` holds the ident, the news units, one pairs unit of 5 pairs
(`pair_japanese` with `gain_db` = the Tatoeba gain and `gap_after` = the pair pause, then
`pair_english`), and the sign-off; the dashboard shows `executor.process pairs` with 5 `speak`
spans under it. With the speech host stopped, a new run's pairs unit holds Japanese entries only.
Renaming the pool file away gives a running order with no pairs unit.

## 6. Copy to the director board (FR-007, SC-015)

From the workstation, by the steps in `deploy/README.md`: copy the clips named in the pool into
the director's `<state-root>/audio/` (skip existing names), then copy `pairs/pool.jsonl` to
`<state-root>/pairs/pool.jsonl.tmp` and rename it to `pool.jsonl` on the board. Expected: every
pool record's clip exists on the board; record the space the clips use (about half a gigabyte or
less, research.md R16).

## 7. Board check: three programmes (US5 scenarios 1 and 2, SC-001, SC-002)

Deploy the M2 build with `PreparationLead` 00:20:00 and the new keys. Let 3 scheduled programmes
air (or 3 programmes inside the on-air hours). Listen at the room speaker.

Expected per programme: ident, news, 5 pairs (Japanese clip, pause, English), sign-off, every
entry ended before `hard_out_at` (3 of 3). Over the 15 Japanese clips: 15 of 15 `played`; the
listening check marks at least 14 of 15 complete and clearly audible beside the English voice, 0
of 15 barely audible. The clips play at their own rate (32 or 44.1 kHz mono WAV). Note whether the
3 s pause feels right.

## 8. Board check: three development runs (US5 scenario 3, SC-003)

Trigger 3 development runs in a row. Expected: 15 distinct `pair_id`s over the 3 running orders.

## 9. Speech-level method check (research.md R13, R16)

On the workstation, measure one speech WAV from the director's `audio/` with the import's measure
command (`ebur128=peak=true:metadata=1:dualmono=false`). Expected: an integrated loudness inside
the recorded speech range (-24.1 to -25.8 LUFS, Internal lab measurement), so the -9 dB gain
compares like with like.

## 10. Session count (SC-015)

Count the M2 sessions against the plan of 2 (range 2–3, lab-radio §8). The follow-up work after
the exit record counts as M2 work: work on 2026-12-19 is inside session 3; a later session is
recorded as a dated addendum to the exit record.

Record every count of sections 3–10 in the M2 exit record under `docs/experiments/` (redacted,
AGENTS.md 5.8): no sentence text, no contributor name, no host or path of the lab.
