# Lab radio: after v1

| | |
|---|---|
| Version | 1.4.1 |
| Date | 2026-12-30 |
| Status | Parked. Not input to a specification |
| Decisions | [lab-radio.md](lab-radio.md) |
| Research | [lab-radio-research.md](../research/lab-radio-research.md) |

This document keeps the ideas, decisions and tests that v1 does not build. They were decided or researched before review round 3 (2026-12-13), which moved them here from `lab-radio.md` 1.2.0. Each needs a fresh decision before it enters a milestone; no budget covers any of them. More podcasts, an episode archive and a non-stop broadcast left this document on 2026-12-27: they are M9 and M11 of [lab-radio.md](lab-radio.md) (section 3.7). On 2026-12-29 a use for FunctionGemma and stories read in Japanese left it too (section 3.8 there), and the MCP desk was dropped: MCP has two uses only.

## 1. Later milestones

The old milestone names (M6–M9 of `lab-radio.md` 1.2.0) are kept as names, not as numbers.

| Milestone | MAF concept | Contents |
|---|---|---|
| Fan-out and critic | Concurrent agents over two model hosts | A second model host, a different model family; a group-chat critic with a turn cap (`RoundRobinGroupChatManager`); the OSS watch content (section 3) |
| Radio asks you | Request ports with defaults and expiry | Spoken comprehension questions about the pairs; the answers adjust only the level of later pairs; optional AG-UI desk lesson (E-2: a chat-protocol desk workflow behind one `MapAGUIServer` route, with a keyed session store) |
| Handoff and Magentic | Handoff and Magentic as measured experiments | An LLM orchestrator (Magentic, or agents as tools) on a capable model, against the code workflow as the fallback |

## 2. Deferred features

| Feature | Decided or researched before | Notes |
|---|---|---|
| Playout as an A2A agent | Playout was a code-only `AIAgent` behind A2A in v1 until 2026-12-13 | v1 uses a hosted service; an agent repeats the M0 lesson. Revisit if a second consumer of playout appears |
| Weekly judge | A more capable model checks a weekly sample: 10 bulletins with outcome `played`, joined through the as-run log to the brief and the source item, and 20 aired Japanese sentences; every claim, name and number must be in the source; results to `history`, the weekly pass rate to `status` | v1 keeps the replay corpus and the as-run to source join. Not the judge of M13 (languages), which rejects single translations before air |
| Pair matching by embeddings | A small embedding model ranks pairs by closeness between their English and the bulletin; vectors built at import; candidates `bge-small-en-v1.5` (MIT) and `all-MiniLM-L6-v2` (Apache-2.0) through a hand-written ONNX `IEmbeddingGenerator` (research §5.8) | Unchecked option: llama-server's OpenAI-compatible embeddings endpoint through an existing Microsoft.Extensions.AI generator. Expect few gains over keyword overlap: the vocabulary gap stays |
| Pronunciation name table | A lab-written name table (name → IPA) overrides the G2P for known names, with a miss log; grows by commit only. The override is not a lookup: sherpa-onnx has no inline phoneme syntax, so the merge needs word segmentation and alignment with the G2P output; its specification must state that algorithm | First after-v1 item if K3 counts fewer than 16 of 20 Japanese names as recognisable |
| Measured levels | Measure integrated loudness and true peak once per file (FFmpeg `ebur128` as a child process, GPL build: separate process only); one constant gain per entry toward −18 LUFS (Tatoeba clips are already normalised once at import, to −16 LUFS; this item sets one target for all files), true peak at or below −1 dBTP; files never change; level the LAN page too | K7 (levels without modification): 20 pair clips, 5 bulletins, 3 episodes; every applied gain equals min(target gain, peak headroom); every entry at or below −1 dBTP; 3 of 3 episode file hashes unchanged |
| Podcasts that M9 cannot take yet | Let's Talk in Japanese! and the other shows on anchor.fm (the terms are to be read by hand; robots.txt redirects off the host), Nihongo con Teppei for beginners (audio over HTTP only), Real Gaijin (served as `binary/octet-stream`), the shows on Podbean (EASY JAPANESE PODCAST, Kinboshi Sumo, theTokyoBill: its terms bar offline readers and collections, so they need permission), Yuru gengogaku radio (the certificate of its website is for another host name, research §4.4), NHKラジオニュース (podcast terms not read), Japan Eats! (the robots.txt of its audio host does not allow the episodes, research §4.4). Excluded: News in Easy Japanese (Lingopie), no evidence of a human voice | Each needs its show check (lab-radio.md section 9.2) and a change of the rule that stops it |
| Pointer feeds | BBC Asia filtered to Japan and Japan Forward as titles with credit on the LAN page, routed by `AddSwitch` on `terms_class` (v1 until 2026-12-13) | Cut in review round 4; `AddSwitch` in v1 routes the news `SegmentResult` by status (round 5) |
| Room-speaker replay | A replay on the room speaker with its own `replay_id`, inside the on-air hours, not counted for the cooldown (v1 until 2026-12-13) | Cut in review round 4 |
| Browser replay of past programmes | The LAN page plays the stored files of past programmes (speech and Tatoeba only, never the podcast), not on the as-run log (v1 M4 until 2026-12-13) | Cut in review round 8; v1 plays the current programme only |
| Persistent pending questions | A pending file in the state root, start-up reconciliation, and K2 with restart cases (v1 until 2026-12-13) | With "Radio asks you"; the stub of M7 kept them in memory, removed with M10 |
| Cross-feed dedupe | `Select` removes the same story from two feeds by title-token overlap | Needed when nippon.com and Mainichi air together |
| Source as a remote agent | A custom `AIAgent` for the source, after a second consumer exists (Wikipedia) | |
| Japanese speech agent (E2) | E2 test: 20 JMA and kantei sentences through an in-house kana annotator and the Kokoro `jf_alpha` voice (libmoonshine, its own process); a capable model marks reading errors; one-off acceptance test. In production the agent receives Japanese text only, never translates, and rejects a sentence with an unreadable span, over the 128-unit input limit, or not in Japanese; a model re-checks a sample at intervals | Open: the Japanese G2P dictionary licence in moonshine-voice. Test: the in-house kana route must report unreadable digits and names instead of dropping them |
| Classifier model | FunctionGemma 270M as the baseline (internal lab measurement, provisional: beside E2B on the GPU board, 44 of 46 correct calls, 0 of 91 false calls, p50 about 250 ms); added only when a topic class gets its own behaviour, kept only if it beats a keyword rule; the handoff stand-in for the Handoff and Magentic milestone | Any small model suited to the boards may replace it. M12 (music) measures FunctionGemma for another task, the tool calls of the music requests (lab-radio.md section 3.8) |
| Second model host | A different model family as an independent critic, chosen by a short bake-off; one warm llama-server. Recovery: a health probe and systemd restart, callers fall back to the GPU board's writer | Test: the host stays responsive for a day of warm-server use |
| Contribution queue | Cut from v1; keep a friction log of MAF .NET problems | At most a weekly static segment |
| Vector store and story arcs | Optional after the Handoff and Magentic milestone | The data drive must not bring them back by default |
| Kokoro on the GPU board | An experiment; measure memory first | |
| MCP and A2A spec watching | MCP and A2A are core to the learning goals: spec watching in the first OSS release; AG-UI and A2UI stay shallow | |

## 3. OSS watch (secondary content)

Track examples and documentation, and report the **lifecycle of features**, not only issue and PR traffic.

**Sources.** Issues, PRs and discussions are intent, not outcome. They give only evidence links (title, URL). Events come from the **merged state of the repository at two points in time**, compared by code: stable release tags for API-level events, and `main` with a one-day settle for new samples. No model reads diffs.

**Bulletin shape.**

- First the news: 0–5 lifecycle events, under a minute, with a hard cap. Overflow goes to the LAN page. On most days there is no news, because events are sparse outside release days.
- Then one **daily talk about a feature**, 3–4 minutes.

**Daily talk.**

- One season of 30–40 units in a playlist file. Code picks the next unit each day. No crawler, no 1,100-unit catalogue.
- A unit is one feature: a concept page (only its C# part) as the body, plus at most one sample (README plus code at or below about 1.2k tokens) as the worked example.
- When an event touches a unit's anchors, that unit moves up the queue.
- Generation in 3–4 sections of about 150 words each, input cap about 2k tokens. Narrate the flow, never the lines. At most 3–5 identifiers, said once in speakable form.
- Code checks that every CamelCase token and every number in the script is verbatim in the source.
- The audio names its source ("based on sample X; the code is on the page"). The LAN page carries the code, the link at the commit, the transcript, the package and version.
- Every unit carries a **licence class** (see "Parked decisions" below).
- Writer evidence (internal lab measurement): stock E4B ignores requested length (72 words when 100–180 were asked; 6 of 10 runs ended early). `-c 2048` silently truncates prompts over about 1.6k tokens. A 4-minute talk (about 900 tokens) takes about 45 s on the GPU board and about 100 s on the NPU board.

**Event taxonomy.** Code decides that an event happened and its type, from the place where the maintainers put the text. Air the source's own word (breaking, obsolete, removed); never relabel it.

| Event | Detected by code from | Notes |
|---|---|---|
| E1 (new example) | New sample folder (csproj) on `main` that survives one day | MAF only in the first OSS release. In Avalonia the sample comes in the feature PR: de-duplicate by PR. |
| E2 (graduated) | Release section "Now Stable"; first stable version of a package; Unshipped → Shipped public API at GA | Removing `[Experimental]` is **not** promotion. |
| E3 (replaced) | E4 or E5 plus a successor that the source states: `[Obsolete("use X")]`, a "Migration:" paragraph, a "Recommended action" table, a DEPRECATIONS.md row, a schema "Use …" comment, a sample folder rename | The successor link needs the 3-part check below. |
| E4 (deprecated or breaking) | `[BREAKING]` PR title in a stable release; release section "Obsoleted APIs"; new page under `breaking-changes/<ver>/`; new constant in `Obsoletions.cs`; schema `@deprecated` / `[deprecated = true]` set-difference; `[Obsolete]` grep at tags | The `[Obsolete]` grep stays, but it is not the primary detector. |
| E5 (removed) | Anchor gone without deprecation; `*REMOVED*` public API lines at GA; `[Experimental]` type removed | Removals fired more often than deprecations in the research window. |

"Aired before" is a modifier from the ledger, not an event type. These event ids are not the Japanese directions E1–E3 of the research document.

**Successor check.** A model may extract the old and new names from one capped paragraph. Code accepts the pair only if:

1. both strings are verbatim in the evidence,
2. the old symbol resolves at the previous tag, and
3. the new symbol resolves at the new tag.

If any check fails, air the degraded form: "breaking change in X, details on the page", with no successor claim. No human confirms a successor link; the code successor check alone decides (decided 2026-12-12).

**Ledger.** An append-only file from the first OSS release.

- Each entry has a code-assigned ID plus anchors: sample path, public type (class level), package ID, diagnostic ID (for example `MAAI001`, `MCP9005`, `EXTOBS0003`), and later a docs URL.
- The display name comes from source text (README H1 or type name).
- Seed it silently on day 1 as "known, not aired". If not, the first bulletin announces every existing sample as new.
- Code merges or aliases entries by its rules. A manual edit is a development fix only, never curation (decided 2026-12-12).

**Depth by source.**

| Source | Treatment in the first OSS release |
|---|---|
| microsoft/agent-framework (`dotnet/` paths) | Full lifecycle (E1–E5) |
| MCP spec | Released `schema/<date>/` folders only: new folder, `@deprecated` set-difference. Join spec → SDK → MAF pin (for example SEP-2577 → `MCP9005` → MAF's pin of `ModelContextProtocol` 2.4.0). |
| A2A spec | Tags on `main` only: `[deprecated = true]` set-difference in `a2a.proto`, plus `CHANGELOG.md` |
| AG-UI | Release radar only (DEPRECATIONS.md row diff later) |
| A2UI | Poll `specification/versions.json` status only |
| Other watched repos | Release radar only. A second repo gets lifecycle depth only after the first OSS release. |

Never watch spec drafts, `dev-1.1`, SEP PRs or TSC votes: they are previews.

**Podcasts (from the first OSS release).** Plain RSS. A transcript may only be string-matched against names already in the ledger ("episode N mentions X, which we aired on Tuesday, at minute 14"). It never creates an event, is never summarised as fact, and is never read on air. ASR misspells identifiers (".NET" → "Donna"), so misses are expected, and that is the safe direction.

**Parked decisions.**

- Bulletin shape: news (0–5 lifecycle events, hard cap) plus one daily talk about a feature. Event cap: same as the Japan news (at most 5, under a minute, overflow to the LAN page).
- Lifecycle depth: MAF .NET has priority; full lifecycle tracking for MAF only in the first OSS release.
- Season playlist: a capable model on the best available inference platform builds the playlist; no hand edits.
- Licence class per unit: *open* (MIT, Apache-2.0, CC-BY-4.0) or *personal-only* (current MAF Learn text, avalonia-docs). Fetch personal-only units per talk, with no bulk mirror; keep their derived text out of any shared repository; prefer the open source when both cover a feature.
- No hand-merged ledger, no hand-edited playlist, no human successor confirmation: code or a model decides.
- The OSS podcast feeds (.NET Rocks, Merge Conflict, AI DevOps, Hanselminutes) are candidates.

**Assumptions to test.**

- [ ] **Events, not updates, keep the OSS brief short.** Test: count events per day after filters against the cap.
- [ ] **The daily talk is worth hearing and correct.** Test (bake-off): 10 units through E4B on the GPU board with sectioned generation: 4 concept pages, 4 median samples, 2 protocol pages. Measure the identifier and number check pass rate, seconds per talk, and the count of wrong statements found by a review with a more capable model. Pass: at least 8 of 10 with no wrong statement. If samples fail and pages pass, samples become page-only worked examples.
- [ ] **Lifecycle events have a useful base rate and can be detected by code.** Test (90-day backtest): MAF `[BREAKING]` PRs and "Migration:" paragraphs, the extensions release sections, `Obsoletions.cs`, ASP.NET breaking-change pages, `*REMOVED*` lines, sample renames. Measure detection against a hand label, the share with a validated old/new pair, false pairs among validated ones (must be 0), the share degraded, and events per week by type.
- [ ] **Spec diffs reproduce the changelog and join to the SDK.** Test (half a session): diff MCP 2025-11-25 against 2026-07-28, and A2A v0.3.0 against v1.0.0. Check that the `@deprecated` / `[deprecated = true]` and added-type diff matches the prose changelog, and that each deprecation joins to an `MCP900x` or an a2a-dotnet `[Obsolete]`. If not, protocols stay talk material only.
- [ ] **Bounded wording is safe for events.** Test: replay 50 capped evidence records through E4B and through the second model. Count outputs that pass the identifier and claim checks. Target 95 % or better. Below that, use a fixed template with no model for event E3 and event E4.

**Not doing.**

- **Issues, PRs and discussions as the event source.** They are intent; they serve only as evidence links.
- **A model that reads diffs or decides that an event happened**, or creates ledger keys or successor links. Successor names pass the 3-part check or are not aired.
- **Relabelling the source's word** (breaking, obsolete, removed).
- **Tracking `main` for API-level events, or airing preview and nightly releases.**
- **Lifecycle depth on all eight repos.** MAF .NET only in the first OSS release; AG-UI and A2UI stay shallow.
- **Watching spec drafts, `dev-1.1`, SEP PRs or TSC votes.**
- **Announcing the day-1 snapshot as news.**
- **A talk in the first milestones, a 1,100-unit catalogue, a crawler or "daily forever".** One season playlist.
- **A standalone talk on a code-only sample** with no README, or with code above the cap.
- **YouTube** in any form.
- **Claims or summaries from transcripts, speech-to-text on the boards, or transcript text on air.**
- **Roslyn or schema parsers** before grep and set-difference prove insufficient.
- **Dropping the `[Obsolete]` detector** on the evidence of one 30-day window.

## 4. Later corpora (Wikipedia, Aozora and Gutenberg)

The source agent can take Wikipedia later (as a remote source agent). See research §7.2 (Aozora Bunko, Gutenberg, LibriVox) and §7.3 (Wikipedia and Wikimedia). Conclusions:

- Wikimedia's REST and Action API endpoints (summary, extract, featured feed) are offered resources, so they fit the access rule. The User-Agent carries a project URL (Decided).
- Japanese Wikipedia text is far above N4. No simplified-Japanese Wikimedia project exists. Credit line: "Wikipedia: <title>, CC BY-SA 4.0".
- Stories for children by Niimi Nankichi with a Japanese human reading are in M11 (non-stop radio), lab-radio.md section 3.8.
- Classic literature in Japanese translation (Aozora Bunko) is far above N5–N4. Gutenberg pairs have English human audio (LibriVox) but no Japanese human audio.
- Wikimedia client: the User-Agent carries a project URL as its contact, no personal email; respect `Retry-After` and the rate limits for unauthenticated clients.
