# G2 (Tatoeba join and playback)

Date: 2026-12-13. Status: **G2 PASSES.** Join: 1,253 pairs against 200. Playback: 20 of 20 played, 19 of 20 pass all three listening checks against 16.
No Tatoeba sentence text and no audio is committed (AGENTS.md L.6). Data stays in the state root.

## Criteria (docs/ideas/lab-radio.md section 9.1, row G2)

- Pass: "At least 200 pairs with an English link and a Japanese length of 20 characters or less (40 programme days without a repeat). 20 sampled clips: 20 of 20 play with `pw-play`; at least 16 of 20 are complete, clearly audible and match their English. Report the keyword matches for the 20 G3 leads (information only)."
- Fallback: "Under 200: widen the length filter once; still under, pairs by rotation without matching."

## Sources (official weekly exports, official site, all dated 2026-12-12 UTC)

| File | Bytes | Export time (UTC) | SHA-256 |
|---|---|---|---|
| `sentences_with_audio.tar.bz2` | 6,385,335 | 06:35 | `64e5201287bdf4a5a5464300b398d5f16f2da3e7d54d021245832f6a0d929347` |
| `per_language/jpn/jpn_sentences.tsv.bz2` | 3,419,224 | 06:39 | `a8c1d6bf8d68bc566c4f563ac68dd8946ccbd8ddc2a76d84ba37243518582b37` |
| `per_language/eng/eng_sentences.tsv.bz2` | 24,978,545 | 06:39 | `95f3a21d112ecd4a90f5169120054607165fc3c8444f3247a92e6e4a3eb67272` |
| `per_language/jpn/jpn-eng_links.tsv.bz2` | 1,456,855 | 06:50 | `0a378ced15449eddfa73c37a38206b195336eb8b7d6f4cc059ca2182053e13a5` |

Deviation from the plan: the per-language Japanese-English links file and per-language sentence files were used instead of the full `links` (151 MB) and `sentences` exports. They are the same data, smaller. `sentences_with_audio` is the full export (all languages); the join keeps rows whose sentence is in the Japanese sentence file.

## Method

- Length: Unicode code points of the NFC-normalised text (all characters, including punctuation).
- "Direct link": a row in the Japanese-English links file whose English id exists in the English sentence file.
- Licence filter: licence field starts with `CC BY` (covers `CC BY` and `CC BY-NC`, any version). Empty licence is excluded.
- Counting unit: Japanese sentences (one licensed recording each in this data; recordings equal sentences).
- Multiple English links: one English sentence per pair everywhere (pool, sample, display, matcher): the lowest English sentence id. The pool has 1,253 pairs, one per Japanese sentence.
- Level: Tatoeba carries no level; the Japanese length stands in for level in the matcher tie-break (shorter first).

## Counts

| # | Measure | Value |
|---|---|---|
| | Japanese audio recordings (6,332 sentences) | 6,420 |
| | licence empty / CC BY 4.0 / CC BY-NC 4.0 | 5,111 / 27 / 1,282 |
| 2a | recordings with CC BY or CC BY-NC (documented: 1,309) | 1,309 (matches); 1,309 distinct sentences |
| 2b | of those, with at least one direct English link | 1,294 (2,577 Japanese-English link pairs) |
| 2c | of those, length <= 20 | **1,253** sentences (2,520 link pairs); threshold 200: **PASS** |
| 2d | length <= 25 | 1,286 sentences (2,565 link pairs) |
| 2d | length <= 30 | 1,291 sentences (2,572 link pairs) |
| 2e | contributors in the <= 20 set | 4 |
| 2e | licence split in the <= 20 set | CC BY-NC 4.0: 1,238 recordings; CC BY 4.0: 15 recordings |
| | length min / median / max in the <= 20 set | 3 / 11 / 20 |

Licensed sentences without an English link: 15 (14 at <= 20). Without a length filter the margin over 200 is already large, so the fallback is not needed. At one programme day of 5 pairs, 1,253 sentences cover 250 days without a repeat.

Note: 1,238 of 1,253 passing recordings are CC BY-NC 4.0. The credit line must carry the licence per clip; the NC limit applies to every on-air use of those clips.

## Audio access

- Route: `https://tatoeba.org/audio/download/<audio id>` (answers with a redirect to the language-prefixed path, then an MP3 body).
- Evidence: the official downloads page documents this URL pattern under "Downloading audio" and links it to the `sentences_with_audio` export; `robots.txt` has no Disallow for audio paths (it disallows sentence listings, users, comments, activity, page parameters, CSS and JS) and sets `Crawl-delay: 8`.
- The fetch tool waits 9 s between requests. 20 clips were fetched, one request each, with a generic client name. One 8-clip repeat happened by mistake when an old build ran again (a skip check looked for the wrong file name); the repeats were deleted. The site saw 28 requests in total.

## 20 sampled clips

- Sample: from the passing set only (<= 20, licensed, English-linked), seed `20261213`, Fisher-Yates over ascending sentence ids, first 20; lowest English id per sentence.
- Licence of the sentence texts (Japanese and English), separate from the audio licence: CC BY 2.0 FR for Tatoeba sentences by default (a subset is also CC0 1.0). Source: https://tatoeba.org/en/downloads and https://tatoeba.org/en/terms_of_use (section 6.2). The audio licence is set per contributor (CC BY or CC BY-NC here). The display credit needs both.
- Credit fields per clip (contributor, licence, plus sentence and audio id) are in the manifest in the state root. The clip files also embed the contributor and profile URL in ID3 tags.
- Licences in the sample: 19 CC BY-NC 4.0, 1 CC BY 4.0; 4 contributors.

| Property | Result |
|---|---|
| Container / codec | MP3 / mp3 (20 of 20); ffmpeg decodes all 20 without error |
| Sample rate | 32,000 Hz (19 clips), 44,100 Hz (1 clip) |
| Channels | 1 (mono), 20 of 20 |
| Bit rate (one clip checked) | 48 kb/s |
| Duration min / median / max | 1.38 s / 2.16 s / 3.87 s |
| Size | 9,195 to 34,138 bytes |

## Matcher

`spikes/g2-tatoeba-join/` (local, untracked: a disposable experiment, AGENTS.md rule 8.10), .NET 10 console project. Commands:

```
dotnet run -c Release -- join <jpn_sentences> <eng_sentences> <links> <sentences_with_audio> <out-dir> [seed]
dotnet run -c Release -- fetch <out-dir>
dotnet run -c Release -- probe <out-dir>
dotnet run -c Release -- match <pool.tsv> <leads.txt> [--max-len N] [--aired ids.txt]
dotnet run -c Release -- bundle <out-dir> <script-path>
```

`match` reads the pool written by `join` and a text file of leads (one per line). Per lead it prints the best pair (sentence ids, Japanese length), the overlap count, the shared words and the number of tied candidates.

Rules (lab-radio.md section 3.2, "Pair selection"): lower-case; split into words of letters; drop the possessive `'s`; drop words under 3 letters and stop-list words; strip plurals (`ies` to `y`, `sses`/`ches`/`shes`/`xes`/`zes` drop `es`, final `s` dropped except `ss`, `us`, `is`); overlap is the count of shared distinct stems. Ties and zero overlap: shorter Japanese length (level stand-in), then least recently aired (ids from `--aired`, oldest first; never aired ranks first), then lowest sentence id.

Per lead the matcher also prints each shared word with its document frequency (how many of the 1,253 pool sentences contain the stem) and marks "RARE MATCH" when the rarest shared word occurs in 10 or fewer pool sentences. The flag does not change the selection order. The matcher scores only the lowest-id English sentence of each pair (the first run scored every English link; changed).

Test on 5 headlines written for the test (rain and trains; ministers and trade; typhoon and schools; stocks and the yen; an author's prize). Every lead found overlap 1 (one shared common word), with 4 to 14 tied candidates, so the level tie-break chose the pair. Document frequencies of the shared words: 1, 7, 6, 1 and 9, so all 5 leads are flagged "rare match". In a pool of 1,253 short everyday sentences nearly every content word is rare, so a threshold of 10 does not separate topical matches from chance matches. No lead found overlap 2 or more, which supports the idea document's "expect few matches". A zero-overlap lead returned the shortest sentence; listing that id as aired moved the choice to the next candidate.

## Board playback step

`spikes/g2-tatoeba-join/board/play-clips.sh <clip-dir> <manifest.tsv> <log-file> <volume>` records the versions of `pw-play`, PipeWire and libsndfile and the default sink, then plays the 20 clips in manifest order with `pw-play` at the given volume. It prints the English text before each clip, logs per clip the audio id, sample rate, probed duration, `pw-play` exit code and wall-clock play time, and pauses 3 s between clips. A listening sheet (per clip: complete, clearly audible, matches English, note; the 44.1 kHz clip is marked) is generated in the state root by the `bundle` command. The script was first tested only with a stub player on the workstation.

### Run on the board (2026-12-13, 12:04 UTC)

Board: the director board (NPU class, linux-arm64), `pw-play` (PipeWire) with libsndfile, which decodes MP3 from 1.1.0. Output: a USB speakerphone, the PipeWire default sink.

- **Level.** A test clip at `pw-play --volume=0.6` with the sink at 0.40 was barely audible. The counted run used stream volume 1.0; the sink read 0.64 at the start of the run (it was raised between the check and the run). The radio needs a deliberate output level: the sink volume set at deploy, or the configured gain of M4.
- **Lead-in.** Each clip was preceded by 0.7 s of silence (a separate `pw-play` of a silent WAV), so that the start of a clip is not lost while the USB output wakes. The script takes the silent file as an optional fifth argument.
- **Playback.** 20 of 20 clips played, `pw-play` exit code 0 for each, 1.6 to 4.1 s per clip, the 44.1 kHz clip included. A first run was stopped after 13 clips and run again from the start; only the second run is counted.
- **Board load** (500 ms samples, 135 s): CPU load median 1 %, maximum 10.6 %; PipeWire working set 14 MB; NPU idle.

### Listening check

| Check | Result |
|---|---|
| Complete | 19 of 20 (the 44.1 kHz clip's "barely audible" mark was entered in this column; it is a loudness finding) |
| Clearly audible | 20 of 20 marked yes |
| Matches the English | 20 of 20 |
| All three | **19 of 20** (threshold 16): **PASS** |

The one clip that failed is the only 44.1 kHz recording. The sample rate is not the cause: measured with ffmpeg `ebur128` on the workstation, its integrated loudness is -29.0 LUFS (peak -13.2 dBFS), while the other 19 clips are -14.4 to -19.1 LUFS (peaks -0.1 to -2.4 dBFS). It is recorded about 12 dB quieter than the rest.

**Check of the fix.** A copy of that clip normalised with ffmpeg `loudnorm` (target -16 LUFS, true peak -1.5 dBFS; measured afterwards -17.3 LUFS, peak -4.5 dBFS) was played right after the original, same lead-in and levels. Result: the original was barely audible, the normalised copy clearly audible.

**Consequence for the design (proposed):** the offline Tatoeba import measures each clip's integrated loudness and either normalises it to one target or drops clips below a floor (for example -24 LUFS). Normalising at import costs nothing at air time and keeps one gain per source kind valid for the pairs.

## Keyword matches for the 20 counted G3 leads (2026-12-17, information only)

Input: the 20 items of the G3 counted set (Mainichi own items, run 2026-12-17). Main run: the 20
form-T briefs of the counted run, the English the pairs step receives; cross-check: the 20
titles. Matcher and pool unchanged from G2 (`match`, 1,253 pairs, length 20 or less). The spike
was built in Debug with the analyzers off, because the repository's analyzer and format rules,
added after G2, now apply to it; its code was not changed. Lead files and matcher output stay in
the state root.

| Measure | Briefs | Titles |
|---|---|---|
| Leads with overlap 1 or more | 20 of 20 | 20 of 20 |
| Overlap 1 / overlap 2 | 19 / 1 | 19 / 1 |
| "RARE MATCH" flag (rarest shared word in 10 or fewer pool sentences) | 18 of 20 | 18 of 20 |
| Tied candidates per lead, min / median / max | 1 / 7 / 18 | |
| Distinct pairs chosen | 16 (3 pairs chosen twice or more) | |
| Same pair as for the brief | | 13 of 20 |

Reading of the 20 brief matches (one pass, the pair against the news subject):

- Topical (the pair is about the news subject): 0 of 20.
- Loosely related (one shared theme, not the story): 2 of 20 (a marriage; a worker).
- The shared word has another sense in the pair: 7 of 20 (for example `sentence`, `cut`, `free`,
  `deep`, `show`, `call`).
- The shared word is a general word (`japan`, `japanese`, `english`, `help`, `thank`, `worry`,
  `night`): the other 11.

Result: the G2 finding holds on real leads. Every lead gets a match, but the match is chance: no
pair is topical, and the "RARE MATCH" flag fires on 18 of 20, so it does not separate topical
matches. Decided 2026-12-17: keyword matching leaves v1; pairs go by rotation (lab-radio 2.9.8),
as a seeded mix of the least-aired pairs (lab-radio 2.9.9, section 3.2).
