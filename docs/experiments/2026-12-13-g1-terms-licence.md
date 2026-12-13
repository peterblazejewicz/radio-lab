# G1 (terms and licence layout), 2026-12-13

| | |
|---|---|
| Gate | G1, pre-specification ([lab-radio.md](../ideas/lab-radio.md) §9.1) |
| Status | Done. G1 passes: both restatable feeds and the podcast are usable for private, non-commercial use, under the fetch etiquette (section 4) |
| Machine | Workstation only |

## Criteria (quoted from lab-radio.md §9.1)

> Terms read by hand, in one sitting: Mainichi (利用規約), nippon.com, the NHK WORLD English podcast. The piper-phonemize package's build targets read. Pass: at least 1 of the 2 restatable feeds and the podcast are allowed; the answer on copying `espeak-ng-data` is recorded.

Fallbacks: feeds follow the source chain of §3.2; with no podcast, the M3 second branch carries the pointer list (superseded in lab-radio 2.5.0: pointer feeds are after v1); with data copied at build, publish excludes it and deploy fetches it.

## 1. Licence layout: `espeak-ng-data` and the piper-phonemize package

Package `com.github.csukuangfj.piper.phonemize` 1.6.1 from nuget.org, SHA-256 `c8a5c90a744945c885779d77f37a3c3f7e71d3bab0dbe7936920dde11a9edde4`, licence expression `GPL-3.0-or-later` (nuspec).

What the package holds:

- `contentFiles/any/any/espeak-ng-data/`: 355 files, about 18 MB, declared in the nuspec with `buildAction="Content"` and no `copyToOutput`.
- `build/com.github.csukuangfj.piper.phonemize.targets`: one target, `CopyEspeakNgData`, `AfterTargets="Build"`, which copies the whole folder to `$(OutputPath)espeak-ng-data`.
- Managed `piper-phonemize.dll` for net10.0 and older frameworks; native code in per-runtime dependency packages (`runtime.linux-arm64` and others).

What reaches the output, measured with three throwaway projects (net10.0, SDK 10.0.303) that reference only this package. Build is `-c Release`; publish is `-c Release -r linux-arm64 --self-contained`:

| Project | `espeak-ng-data` files after build | `espeak-ng-data` files after publish | Package binaries after publish |
|---|---|---|---|
| `Microsoft.NET.Sdk` console | 355 | 0 | 2 (`piper-phonemize.dll`, `libpiper_phonemize_core.so`) |
| `Microsoft.NET.Sdk.Web` | 355 | 0 | 2 |
| `Microsoft.NET.Sdk.Web`, `ExcludeAssets="build;contentFiles"` | 0 | 0 | 2 |

Answer to the open question (research §13, question 26): **yes, the package copies `espeak-ng-data` at build**, into the build output (`bin/`, ignored by git). **Publish does not carry it**, because the copy targets `$(OutputPath)` only and the content items are not marked for copy. No GPL data enters a tracked file or the publish folder by default, so AGENTS.md L.5 holds with no change to the reference.

Recommendation for the specification:

- Keep the plain `PackageReference` in the speech host, so local builds and in-process tests find the data next to the executable.
- Deploy fetches `espeak-ng-data` with a pinned hash. The simplest pinned source is this same package: extract `contentFiles/any/any/espeak-ng-data/` from the `.nupkg` whose SHA-256 is given above, so the data and the native library always match.
- A publish check in M0: the publish folder of the speech host holds no `espeak-ng-data`.

## 2. Terms

### nippon.com (backup restated feed)

Read 2026-12-13 at https://www.nippon.com/en/copyright/ (the site has no separate terms-of-use page). Its robots.txt allows all agents.

- Reproduction: "users may not republish or otherwise reproduce all or any part of the information on this website", without prior written approval, "unless as otherwise provided for in the relevant laws of Japan (e.g. fair use, or printing a copy for personal use)".
- Modification, adaptation, translation, derivative works: no clause.
- AI, machine learning, text and data mining, automated access, bots: no clause.
- RSS: no feed-specific terms; the feed channel carries no copyright or licence element.
- Governing law: "All rights to information on this website are protected under Japanese law." No last-updated date.

Reading for the gate: nothing forbids a private restatement of facts in new wording, and no AI clause exists. The bulletin never airs feed text verbatim (lab-radio.md §11.2), so the reproduction clause is not triggered by the restatement itself. Decision (2026-12-13): accepted as the backup restated feed, under the fetch etiquette of section 4.

### The Mainichi (primary restated feed): read by hand

The host bars AI agents in robots.txt (checked 2026-12-13: `ClaudeBot`, `Claude-Web`, `anthropic-ai`, `GPTBot`, `ChatGPT-User` and others are disallowed), so no agent read its pages (lab-radio.md §11.1). A person read the copyright page on 2026-12-13.

- Use without the copyright holder's permission "for all purposes other than personal or non-commercial, is prohibited". Personal, non-commercial use is therefore allowed.
- The policy follows the guidelines of the Japan Newspaper Publishers & Editors Association. The rest of the page covers educational copies.
- No clause names AI, automated processing, data mining, modification or restatement. The terms are vague on these points.

Decision: Mainichi stays the primary restated feed, for personal, non-commercial use, under the fetch etiquette of section 4. Nothing from the feed is committed to the repository.

### NHK WORLD-JAPAN English radio podcast: read by hand

The NHK host bars AI agents in robots.txt (checked 2026-12-13). A person read the NHK Online Services Terms of Use (English translation, last revised 2026-10-01; the Japanese version prevails).

- Article 8 forbids reprinting, copying, reproducing, modifying, publicly transmitting "or otherwise using … any Content … except where such use is permitted under the Copyright Act". Private reproduction for one's own use is within what the Copyright Act permits.
- Article 8 names AI only for collecting data "by circumventing technical measures … (including … robots.txt …) for the purpose of developing or training AI". The radio trains no model and fetches only the offered podcast feed and its enclosure.
- Article 8 also forbids actions "for the purpose of commercial gain" and "excessive loads" on the services.

Decision: the podcast is allowed as planned: the feed's own enclosure, whole and unmodified, on the private room speaker only, never re-hosted, with no commercial purpose, under the fetch etiquette of section 4.

## 3. Result

| Item | Result |
|---|---|
| `espeak-ng-data` copied at build | Yes, to the build output only; publish carries none. Recorded. |
| nippon.com | Accepted as the backup restated feed: no clause against a private restatement. The evidence is the absence of a clause; re-read the page if the feed becomes primary |
| Mainichi | Primary restated feed: personal, non-commercial use allowed; no AI clause |
| NHK WORLD English podcast | Allowed as-is for private playback (Copyright Act private use); the AI clause does not apply |
| G1 pass | **Pass**: both restatable feeds and the podcast are allowed; `espeak-ng-data` answer recorded |

## 4. Fetch etiquette (decided 2026-12-13)

The terms are silent or vague on automated fetching, so the radio fetches every source as a good net citizen, under self-imposed rules: it identifies itself, keeps a self-imposed rate limit, and fetches only the offered feeds and their enclosures. The rules and their evidence are in the research document and the decision row in lab-radio.md; the specification writes one provider per source that follows them.
