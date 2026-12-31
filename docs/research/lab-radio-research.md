# Lab radio: research synthesis
| | |
|---|---|
| Version | 1.8.1 |
| Date | 2026-12-31 |
| Status | Research synthesis, evidence for the idea document. Milestone numbers in this document are those of the day each finding was made; the current plan is in `lab-radio.md` section 8 |
| Changelog | 1.8.1 (2026-12-31): terms and releases of the stories checked before their import (§8.4). 1.8.0 (2026-12-31): overlapping runs at the pinned version (§9.11) and the MCP client and tools between two programs (§9.7). 1.7.9 (2026-12-31): terms of LibriVox and of the Internet Archive, which hosts its audio; the stories are allowed (§8.4). 1.7.8 (2026-12-30): the content type and the trace ids of a client, corrected (§10.1). 1.7.7 (2026-12-30): M10 is built; a client that vanishes, measured (§10.1). 1.7.6 (2026-12-30): AG-UI server findings (§10.1). 1.7.5 (2026-12-29): milestone numbers M10–M13. 1.7.4 (2026-12-29): Japan Eats! fails its show check, robots.txt of its audio host (§4.4). 1.7.3 (2026-12-28): the digital terms of The Mainichi read by hand, private use allowed (§8.1); structured output against the model server (§9.11). 1.7.2 (2026-12-28): four more show checks (§4.4), terms of the show sites and of the Japanese feed of The Mainichi (§8.1, §8.3). 1.7.1 (2026-12-28): the first four show checks (§4.4). 1.7.0 (2026-12-27): shows for the content expansion (§4.4), MAF facts for overlapping runs, structured output and evaluation (§9.11). 1.6.4 (2026-12-27): the notices of the naist-jdic dictionary name the UniDic Consortium too (§5.6). 1.6.3 (2026-12-13): G3 board figures removed (§2.3). 1.6.2 (2026-12-13): stale passages marked (§9.2 G4 run, §9.10 source host, §10.6, §12.4, §13 questions 19 and 27). 1.6.1 (2026-12-13): two stale implications marked (§5.8 speech language, §13 questions 10–11). 1.6.0 (2026-12-13): G1, G2 and G3 development measurements (§2.3, §5.4, §5.8, §7.1, §13 questions 1, 7, 26); milestone key and stale cross-references updated. 1.5.0 (2026-12-13): G4 measured results (§9.5, §9.1, §9.10). 1.4.0 (2026-12-13): fetch etiquette from the G1 terms readings, decided (§8.6, §13 question 28, §14) |
| Idea | [lab-radio.md](../ideas/lab-radio.md); parked: [after-v1.md](../ideas/after-v1.md) |

This document holds the evidence behind the idea document. It replaces the earlier research reports, their adversarial reviews, and the evidence parts of the earlier Japan-sources idea document. It records findings only. It does not rank the findings and it gives no scores.

Short names used below:

- The current milestones are M0–M13 of `lab-radio.md` section 8 (M11–M13 not built). Findings written earlier use the numbers of their day (M0–M7 before 2026-12-12, M0–M9 from 2026-12-12 to review round 3, M10 for the non-stop radio until 2026-12-29); milestone names are the reliable key.
- G2P is grapheme-to-phoneme conversion. RTF is real-time factor (lower is faster). PDL1.0 is the Japanese Public Data License 1.0 (公共データ利用規約 第1.0版). SRT is the SubRip subtitle format. ASR is speech recognition.
- E4B and E2B are the Gemma 4 E4B and E2B models.

## 1. Method

### 1.1 How the evidence was gathered

| Step | What was done |
|---|---|
| Topic research | Research subagents wrote six reports on 2026-12-12: English-language Japan news feeds; bilingual and Japanese-only sources (with a follow-up on NHK NEWS WEB EASY access); Japanese TTS, translation and kana readings; learner podcasts and open audio; Gutenberg, Aozora Bunko and LibriVox; Wikipedia and Wikimedia. |
| Fetch rules | Each endpoint was fetched one time. Podcast feeds were found through Apple's public iTunes Search API (`feedUrl` field). Model and package facts came from the Hugging Face Hub API, `gh api`, shallow clones and the NuGet flat-container API. No model, TTS engine or program was run. No account was made and no token was obtained. |
| Consolidation | An orchestrator agent wrote a first draft. It re-fetched every claim that decides something. These claims carry the mark "Re-checked" below. |
| Adversarial review, Japan sources | A second model ("Fable") reviewed the draft in two rounds. Round 1 attacked the draft and the first three reports. Round 2 attacked the expanded report, the three later reports and the speech code of an earlier lab project. The orchestrator re-checked each new claim from Fable. |
| MAF fact check | A fact check read the Microsoft Agent Framework (MAF) .NET source in a read-only clone of `microsoft/agent-framework` at `upstream/main` `b9385bb77` (fetched 2026-12-12 08:48 UTC). For `Microsoft.Agents.AI.Workflows`, `.A2A`, `.Hosting.A2A(.AspNetCore)` and `.Mcp`, this commit equals the tag `dotnet-1.29.0` (`05e5fe82a`, 2026-12-07), except one 3-line fix in `IsolationKeyScopedTaskStore.cs` (blank isolation keys, #10731). Microsoft Learn pages were read through the Learn MCP tools. |
| Adversarial review, architecture | Fable reviewed the draft domain-agent architecture and, later, a fact check on AG-UI and human input. The orchestrator re-checked the two V5 (workflow per domain as agent) errors and the DevUI error in the source. |
| Newsroom alignment (2026-12-12, later) | Four research agents: a fact check of the 1940s grounding against period BBC sources; a role-contract dissection against the idea document; audio and speech feasibility (sherpa-onnx source at tag `v2.0.4`, `4d40f91`); MAF fan-in and failure semantics (`microsoft/agent-framework` tag `dotnet-1.29.0`, `PublicAPI.Shipped.txt` and source) and Japanese analysers. Fable advised on the milestone cut; a fresh agent reviewed the proposal adversarially. New facts are in §5.3, §5.6, §5.7, §5.8 and §9.10. |

### 1.2 Evidence marks

| Mark | Meaning |
|---|---|
| **Read** | A primary page, feed, file, API reply or source file was read on 2026-12-12. The source reports used "Fetched" and "Raw" for this. |
| **Re-checked** | Read a second time by the orchestrator, and the claim held. |
| **Stated** | A secondary page, README, comment or document says so. |
| **Inferred** | Reasoning from read facts. No source shows it. |
| **Open** | Not checked. |
| **Internal lab measurement** | Measured in an earlier lab project or recorded in an internal lab note. Not public. |

### 1.3 Limits

- Rates (items a day) come from one fetch, on one Saturday, of feeds that often have a cap. They are single observations, not rates.
- Blocks (HTTP 403, 202 with an empty body) were seen from one EU network with one user agent. The cause (geography, user agent, bot rule) is not separated.
- No legal commentary was read. All law points are Inferred and are not legal advice.
- The research agents are Claude agents. **Decided:** on hosts whose robots.txt disallows AI agents (Kyodo, Jiji, Nikkei, Mainichi, Asahi), research agents fetch only the offered feeds, never pages.

**Implication for the design:** treat every rate and block in this document as one observation. Re-fetch before a design step depends on it.

## 2. English-language Japan news feeds

### 2.1 Feeds found

| Source | Feed (Read 2026-12-12) | Volume in one fetch | Item content | Notes |
|---|---|---|---|---|
| NHK WORLD-JAPAN (text) | **None.** `/nhkworld/data/en/news/all.xml` 404; `.../all.json` is 200 with `{"data": []}`; `.../archive.json` 404; `breaking_en.json` empty. The list API in the site's `api3.json` is marked `"requireKey": true` (not called). | The sitemap `https://www3.nhk.or.jp/nhkworld/data/news/sitemap.xml` (225 KB, 1963 URLs, no `lastmod`) lists 20–28 article URLs a day (2026-12-07 to 12-11: 20, 28, 23, 23, 24). | Article pages are 6 KB JavaScript shells. Only `<title>` and the meta description (one sentence) carry text. | The sitemap is not a news feed. |
| NHK WORLD RADIO JAPAN English podcast | `https://www3.nhk.or.jp/rj/podcast/rss/english.xml` (Re-checked) | **1 item only**, the latest bulletin. Sample: 18:00 JST 2026-12-12, duration 10:59, mp3 of 5,274,478 bytes. | Audio only. Title and description are the same line. No transcript. | Hourly cadence is Inferred from one item. A poller must save the enclosures itself. |
| The Japan Times | `https://www.japantimes.co.jp/feed/` (Re-checked) | 30 items in 26 h, about 27 a day (cap likely 30). Categories: JAPAN 8, WORLD 8, BUSINESS 4, ASIA PACIFIC 4, MORE SPORTS 3, LIFE 2, CULTURE 1, Newspaper 1. | Description about 110 characters; image; `credit` such as "AFP-Jiji". | Topic feeds, article pages, robots.txt and terms return Cloudflare 403. `?cat=` is probably ignored (Inferred). |
| Kyodo News ("Japan Wire by Kyodo News") | No advertised feed. `https://english.kyodonews.net/list/feed/rss4amazon` exists; it appears only in robots.txt under `User-agent: Amazonbot` with `Allow:`. | — | — | A partner path, not offered to readers. See §8. |
| The Mainichi (English) | `https://mainichi.jp/rss/etc/english_latest.rss` (Re-checked), listed on `https://mainichi.jp/english/rss/` | 20 items in 9 h (cap 20). | Lead cut at 162 characters (Re-checked); 150 characters in the fetch of 2026-12-13 (Measured, G3). | RSS 1.0 (RDF). The path `/english/rss/etc/mainichi-flash.rss` redirects to the **Japanese** flash feed. |
| nippon.com (English) | `https://www.nippon.com/list/feed/rss_en` (Re-checked), linked from the home page | 20 items in 16 days, about 1.25 a day, all at 06:00. | Description about 214 characters. Features and culture. | Article pages are server-rendered. |
| Japan Forward | `https://japan-forward.com/feed/` | 12 items in 3 days, about 4 a day. | Description about 356 characters of HTML in one item (median about 260 in a second count). Mostly commentary. | WordPress. |
| Jiji Press English | `https://jen.jiji.com/feed/` | 10 items in 6.4 h (WordPress cap 10). Categories: Society 2, Culture 1, KAZINFORM 6, ADNKRONOS 1. | `content:encoded` about 1,617 characters (item 1). **7 of 10 items are partner-agency content.** | Code must filter by `category`. |
| Nikkei Asia | `https://asia.nikkei.com/rss/feed/nar` | 50 items. **No date fields.** About 22 lines mention Japan. | Title and link only. | Articles paywalled or JavaScript-rendered (Inferred). |
| BBC News | Asia `https://feeds.bbci.co.uk/news/world/asia/rss.xml` (Re-checked); World `https://feeds.bbci.co.uk/news/world/rss.xml` | Asia: 17 items in 3.1 days, **2 about Japan**; `ttl` 15 min. World: 29 items in about 1.6 days. | Description 110–140 characters; thumbnail. Article pages are full text and server-rendered. | **No Japan feed exists** in the BBC feed list. |
| Japan Today | All paths, including robots.txt: Akamai 403 | — | — | Not verified. |
| The Japan News (Yomiuri) | `/feed/`, home page and robots.txt: HTTP 202 with an empty body | — | — | A bot challenge (Inferred). Not verified. |
| Asahi AJW | No feed (`/ajw/rss/ajw.xml` 404). | — | — | Third parties build feeds from the page. |
| Reuters, AP | Not checked directly. | — | — | Open. |

### 2.2 Patterns

- **Format.** Most feeds are RSS 2.0. Mainichi and Nikkei are RSS 1.0 (RDF). A naive `.//item` query fails on RDF. No Atom or JSON feed was found.
- **Caps.** Kyodo 10, Jiji 10, Japan Forward 12, Mainichi 20, nippon.com 20, Japan Times 30, Nikkei 50, NHK podcast 1. Mainichi and Kyodo fill their caps within hours, so a poller must run at least that often.
- **Item body.** Title and link only (Nikkei); one lead of 100–160 characters (Japan Times, BBC, Mainichi); 200–360 characters (nippon.com, Japan Forward); full text (Kyodo partner path, Jiji); audio only (NHK).
- **Scope.** Japan Times, Jiji, BBC Asia and Nikkei mix Japan and world items. Code must filter by category or keyword.
- **Dates.** `pubDate` (RSS 2.0), `dc:date` (RDF), none (Nikkei). Time zones are +0900, UTC and GMT.
- **Dead endpoints.** Old NHK WORLD data URLs are dead. A 200 reply is not proof of a live feed.

**Implication for the design:** an English bulletin about Japan can be built from title and lead only, from a short list of feeds. The parser must handle RDF, missing dates, caps and mixed scope.

### 2.3 Restating Mainichi items: G3 development measurements (2026-12-13)

One Mainichi fetch (20 items, served as text/html) was the development set; the counted G3 run uses a later set with no shared link. Report: `docs/experiments/2026-12-13-g3-writer-measurement.md`. All Measured, internal lab measurement.

- **Wire copy.** 15 of 20 items carried a wire-service dateline: 10 Kyodo, 5 AP. Kyodo is an excluded publisher, and the Mainichi terms cover Mainichi's own content, so the restated route keeps own items only: 5 of 20 here, about 10 a day.
- **Leads.** Every non-empty lead was cut at 150 characters. In 18 of 19 leads the first sentence is longer than that, so with the rule "complete sentences only" (a sentence end needs white space or the end of the text after it) no lead sentence survives: the writer sees the title only.
- **Prompt v1, 20 items, workstation (Q4_K_M, llama.cpp b9590):** input title plus cut lead, which left the title only for 19 of 20 items. 17 of 20 passed the gate in each of 4 runs (one more run on titles alone gave the same counts), byte-identical at temperature 0. Drops: 2 overlap (13- and 8-word runs, both copied phrases), 1 number ("two decades" for a 20-year span). Passing briefs shared at most 7 words with the title. 0 source-name drops.
- **Prompt v2 (keep names, keep numbers as written), 5 own items, variants T (title) and F (title plus cut fragment):** 4 of 5 pass in both. No F brief finished the cut-off sentence; the one F drop copied the whole fragment (a 17-word run).
- **GPU board latency (QAT UD-Q4_K_XL, Jetson-class, CUDA), 30 calls:** 0.85–1.6 s per call against a 20 s budget; decode about 20 tokens/s; prefill 127–420 tokens/s with the prompt prefix cached; model load 16.5 s.
- **Quantisation changes wording.** The board's QAT file and the workstation's Q4_K_M file gave the same verdict on 5 of 5 items, but identical briefs on 2 of 5 (T) and 0 of 5 (F).
- **Thinking mode.** Gemma 4's chat template turns thinking on by default in this llama.cpp build; `chat_template_kwargs.enable_thinking=false` per request and the server flag `--reasoning off` give byte-identical prompts.
- **.NET normalisation.** With `InvariantGlobalization`, `string.Normalize` returns non-ASCII text unchanged with no error (Measured on .NET 10).

## 3. Bilingual and Japanese sources, and pairing from feeds

**Decided:** RSS only. The radio consumes feeds that publishers offer and does not scrape web pages. A genuine resource that a feed links to (a podcast mp3, a JMA XML document) counts as RSS. Text extracted from an HTML page does not.

### 3.1 Bilingual sources (pairing on the article page)

| Source | How a JA item links to its EN item | Fidelity | Volume and lag | Licence |
|---|---|---|---|---|
| Prime Minister's Office (kantei) "actions" pages | JA path = EN path with a `/jp/` prefix, for `/actions/` only (Re-checked, 3 of 3). Statement paths differ in shape. Feeds: JA `https://www.kantei.go.jp/index-jnews.rdf`, EN `https://japan.kantei.go.jp/index-e2.rdf` (RSS 2.0 despite the name). | Each page has a one-sentence lead in both languages (Re-checked). EN pages are labelled **"[Provisional translation]"**. | 25 JA items over 8 days, about 3 a day; EN lags a day or more. JA feed mix: actions 11, discourse 6, tyoukanpress 3, statement 2. | PDL1.0 (stated on the JA policy page only; that it covers the EN host is Inferred). |
| BBC News Japanese | Each article ends with a link to its English original (「英語記事 …」). | Human translation of English journalism. | `https://feeds.bbci.co.uk/japanese/rss.xml` (Re-checked): 38 items, about 2 a day. World news, little about Japan. | BBC RSS clause (§8). |
| nippon.com | `<link rel="alternate" hreflang="ja">` on the article page. IDs differ by language (EN 58372 ↔ JA 57683). | 2 of 3 full translations, 1 shorter adaptation. | About 1.2 a day per language. EN trails JA by 1–5 weeks (Inferred). Some JA items have no EN. | Reproduction needs approval (Stated). |
| Japan Forward | Same slug under `/ja/` (3 of 3). | Adapted, not translated (§3.2). | About 4 a day EN, 3–4 JA. | Personal non-commercial use; no data mining (Stated). |
| MATCHA | Shared numeric ID (`/jp/28008` ↔ `/en/28008`). | Full text in both feeds. | JA `https://matcha-jp.com/jp/feed` (about 3.3 a day), EN `https://matcha-jp.com/en/feed` (about 5 a day). 21 IDs in both feeds (Re-checked). | Travel content, not news. Terms not checked. |
| Global Voices Japanese | Translations of world features. | — | `https://jp.globalvoices.org/feed/`: 10 items in 8 weeks, full text. | Creative Commons (version not pinned). |
| NHK WORLD-JAPAN | **None.** Its `/ja/` is NHK WORLD PREMIUM, not a Japanese edition. | — | — | — |

### 3.2 Pairing from feed data alone

| Source | Pairing from the feeds | What a pair contains |
|---|---|---|
| kantei | **Works.** The `/jp/` rule matches feed links: 6 of 25 EN items had a JA item in the current feeds. | Titles only. The JA title is a full sentence (「高市総理は…を行いました」); the EN title is a headline. They are related, not translations. **The sentence-level lead pair is on the article page, so it is out under RSS only.** |
| Japan Forward | **Works.** 8 of 12 slugs are in both feeds, with the same pubDate. | Title and lead, adapted (different lead text). |
| MATCHA | **Works.** | Full text in both languages; travel. |
| nippon.com | **Does not work.** `hreflang` is only on the page. | — |
| BBC News Japanese | **Does not work.** The link is in the article body. | — |

No source gives sentence pairs from its feeds. Sentence pairs need aligned corpora (§7) or machine translation (§6).

### 3.3 Japanese-only news feeds

| Source | Feed | Item | Notes |
|---|---|---|---|
| NHK NEWS (text) | `https://news.web.nhk/n-data/conf/na/rss/cat0.xml` … `cat7.xml` (Re-checked). Counts in one fetch: cat0 主要 7; cat1 社会 165 in 6 days (about 24 a day); cat2 暮らし 36; cat3 科学・文化 34; cat4 政治 110 (about 18 a day); cat5 経済 99; cat6 国際 147 (about 22 a day); cat7 スポーツ 49. | Title plus a description of 70–100 characters. **In cat4, 63 of 110 descriptions end in 「…」 (cut at 101 characters), 44 end in 「。」. 35 have no complete sentence, 66 have one, 9 have two or more** (Re-checked). In cat0, 2 of 7 are cut. | **The old `www3.nhk.or.jp/rss/news/cat*.xml` URLs return 200 but have been frozen since 2026-08-08.** NHK moved its feeds on 2025-10-01 (Stated). Check `lastBuildDate`, not the status code. |
| NHKラジオニュース (audio podcast) | `https://www.nhk.or.jp/s-media/news/podcast/list/v1/all.xml` (Re-checked) | 166 items over 7 days; hourly bulletins of about 5 min and a 19:57 "NHKきょうのニュース"; mp3; median 5 min (3–55). | Native speed, no transcript. Podcast terms not read. |
| Asahi | `https://www.asahi.com/rss/asahi/newsheadlines.rdf` (served as `text/html`) | 40 items in 2 days; headlines, empty description. | — |
| Mainichi | `https://mainichi.jp/rss/etc/mainichi-flash.rss` | 20 items in 3.5 h; titles only. | — |
| Jiji | `https://www.jiji.com/rss/ranking.rdf` | Access ranking only, 10 items. | — |
| ITmedia | `https://rss.itmedia.co.jp/rss/2.0/itmedia_all.xml` | 50 items in 1.1 days (about 45 a day); tech. | Terms not checked. |
| Cabinet Office | `https://www.cao.go.jp/rss/news.rdf` | JA press releases. | The RSS page forbids redistribution. |
| Yahoo!ニュース | `news.yahoo.co.jp/rss/topics/*.xml` | 403 with an EEA/UK notice page. | Seen from one EU network. |
| Sankei, 47NEWS | 404 (guessed URL); 403 CloudFront | — | Not pursued. |
| Japanese Wikinews | — | 4,104 articles, 5 active users, no new articles. | Closed with all Wikinews editions (§7.3). |

All fetched feeds were UTF-8. No Shift_JIS or EUC-JP was seen. Asahi and Mainichi serve RDF as `text/html`, so the parser must ignore the content type.

### 3.4 Learner-level Japanese

- **NHK NEWS WEB EASY.**
  - `https://www3.nhk.or.jp/news/easy/news-list.json` redirects to `news.web.nhk` and returns 401 `missing_token`: "JWT token is required in the Authorization header" (Re-checked). NHK documents no token and no API.
  - NHK ONE started on 2025-10-01 as a domestic platform. Its English FAQ says: "you will not be able to register or log in from outside of Japan. You will only be able to access limited services such as news articles and program information text." Registration is tied to a reception contract (internet-only 地上契約, 1,100 yen a month, 12-month prepay 12,276 yen). The apps cannot be used outside Japan (Re-checked).
  - **There are two gates.** The FAQ says NHK ONE can be used without an account after a consent step ("purpose of use and your area of residence"). Account registration and streaming are the contract-bound parts. Nobody tested EASY in a browser from outside Japan after consent.
  - The EASY sitemap `https://news.web.nhk/news/easy/sitemap/sitemap.xml` is open (about 91 KB).
  - A third-party tool reuses browser-session cookies with a bearer value after consent; its audio is HLS with an Akamai token (Stated, not verified). That route conflicts with the NHK ONE terms (§8).
  - NHK's only public API is the programme guide (`https://api-portal.nhk.or.jp`, free, one key per app, 24-hour call limit). It carries no news text.
  - None of the 8 NHK RSS feeds links to `news/easy`.
- **MATCHA easy feed** `https://matcha-jp.com/easy/feed` (`ja-easy`): ruby markup in titles and body, but the newest item is 2024-12-01.
- **Watanoc** `https://watanoc.com/feed`: stopped in 2016.
- **NHK WORLD "Easy Japanese"**: a 48-lesson course with audio and text, personal use only, not news, no RSS.
- **Japan Meteorological Agency (JMA).**
  - Forecast overview JSON `https://www.jma.go.jp/bosai/forecast/data/overview_forecast/130000.json`: short, formulaic Japanese near N4 grammar (「東京地方は、曇りや晴れとなっています。」). Japanese only. No source says that this JSON is a supported interface. It is not a feed, so it is out under RSS only.
  - Official Atom feed `https://www.data.jma.go.jp/developer/xml/feed/regular.xml`: 886 entries, of which 114 are 府県天気概況 (prefectural weather overview). Each entry links to an XML data document. One document (VPFG50) holds sentences such as 「東海地方は、晴れまたは曇りで、岐阜県では雨の降っている所があります。」 with full-width digits (「１２日」). Licence PDL1.0. Whether a feed-linked data document counts as RSS is in line with the decided rule (genuine resource), but it was not confirmed for this feed type.

**Implication for the design:** from feeds alone, the radio gets title pairs (kantei, Japan Forward), full-text travel pairs (MATCHA) and short official Japanese (JMA). It gets no sentence pairs and no easy-Japanese news.

## 4. Learner audio and podcasts with synced text

### 4.1 Feeds checked (Read; median durations from `itunes:duration`)

| Show | Feed | Items, newest | Level (stated) | Text in the feed |
|---|---|---|---|---|
| Let's Talk in Japanese! | `https://anchor.fm/s/c56bd1c/podcast/rss` | 471, 2026-12-10; median 10.7 min | JLPT level in each title: N5 2, N4 109, N3 169, N2 145, N1 15, none 31 | SRT on 244 episodes (see 4.2) |
| Japanese Podcast - Easy Everyday News | `https://anchor.fm/s/11775e500/podcast/rss` | 12 (whole show), weekly since 2026-10-22; 9–35 min | "Clear and easy Japanese" | SRT on 12 of 12 |
| News In Easy Japanese (Lingopie) | `https://feeds.castos.com/241n8` | 100 (rolling), about daily; median 3.2 min | "Clear and slow", no JLPT level | Full Japanese script (median about 860 characters) and an English summary in **all 100** descriptions. VTT on 6 of 100, one cue for the whole episode. |
| Nihongo Short Story by Noriko | `https://anchor.fm/s/81109d44/podcast/rss` | 83, stopped 2025-04 | Intermediate and above | Full story text and a vocabulary list in 83 of 83 |
| Learn Japanese with Noriko | `https://anchor.fm/s/1380f800/podcast/rss` | 782 | Intermediate to advanced | Partial transcripts on 91 episodes |
| Nihongo con Teppei | `http://nihongoconteppei.com/feed/podcast` | 1628, 2026-12-11 | Beginners | None |
| Japanese with Shun; Oyasumi Japanese with Shun | `https://feeds.redcircle.com/e8ab057c-683d-4375-a197-2dcc42d4f851`; `https://feeds.redcircle.com/fe1d6a62-5655-4d08-8b11-8001116304ce` | 369; 159; median about 8 min | N5–N4 in titles | None (transcripts on Patreon) |
| The Bite size Japanese Podcast | `https://anchor.fm/s/463a19c0/podcast/rss` | 774 | N3・N2 | Show notes; full transcripts on Patreon |
| Everyday Japanese Podcast; うとうとtime Sleepy Japanese | `https://anchor.fm/s/25d02b0c/podcast/rss`; `https://anchor.fm/s/ecee536c/podcast/rss` | 342; 77 | Intermediate; slow bedtime talk | Notes only; transcripts on a web page |
| YUYUの日本語Podcast | `https://anchor.fm/s/cda85d4/podcast/rss` | 544; median 28.5 min | Japanese only | None |
| Japanese with Teppei and Noriko | `https://teppeinorikojapanese.com/feed/podcast/` | 652, weekly | Conversation | None |
| News in Slow Japanese | `https://newsinslowjapanese.com/feed/podcast/` | 556; 1 item in 2025, 1 in 2026 | N1–N3 | Link to a web page only |
| NHKラジオニュース | §3.3 | 166 | Native news | None |

Dead or promotional feeds: NHK WORLD Easy Japanese Conversation Lessons (last item 2020-09), JapanesePod101 (mostly promos), Coffee Break Japanese (last item 2025-11-27), a second "Coffee Break Japanese" feed by another author (dead), Slow and Easy Japanese with Mana (stopped 2026-09), Comprehensible Japanese Beginner (dead since 2022).

Round 2 added these feeds (Read once): Japanese Swotter – Speaking Drill + Shadowing (`https://rss.buzzsprout.com/1344697.rss`, 5 items, median 10.8 min; the description carries the **English** side of each drill sentence with time marks; the Japanese text is on Patreon); EASY JAPANESE PODCAST (`https://feed.podbean.com/easyjapanese/feed.xml`, 999 items, "mostly JLPT N3", 1 SRT in 999); SAKURA TIPS (stopped 2024-06), japanese_Kirin and GoGen Japanese (no transcript tag).

### 4.2 Timed transcripts (`podcast:transcript`)

Only 3 of 22 live feeds carry the tag. No feed carries `podcast:chapters`, a `podcast:license` tag, or an English transcript.

| Fact | Value | Mark |
|---|---|---|
| Let's Talk in Japanese! SRT supply | 244 of 471 episodes. 2026 by month: January–May 57 of 58; **June–October 0 of 37**; November–December 3 of 9. Episodes with N5 or N4 in the title and an SRT since 2026-06-01: **one** (episode 425.2, 2026-12-10). The archive holds about 61–74 N5/N4 episodes with an SRT. Human-written scripts are sold separately. | Read, Re-checked |
| Format | `application/x-subrip`, hosted on `transcript-files.spotifycdn.com`, served `Cache-Control: private, max-age=0`. Japanese only. | Read |
| Spacing | Spaces separate recogniser tokens, not words. 「12月」, 「一つ目」, 「YouTube」 stay whole; Latin words split ("You Tube"). De-spacing is not one regex. | Read |
| Cue timing | Median 4.9–5.2 s; 90th percentile 7.1–7.4 s; longest 9.8–13.5 s. **45–57 % of cues start in the middle of a sentence** (90 of 199, 154 of 380, 131 of 228). | Read |
| Origin | Almost certainly machine transcripts: "DOTIFY" for Spotify, "Apple PODCAST", the host's name written three ways, punctuation that splits sentences. No feed states the origin. | Inferred (strong) |
| Speech rate | About 260 characters a minute (Easy Everyday News), 271 (an N4-labelled episode), 279 (an N3 episode). Normal conversational speed. "N4" in a title labels grammar, not speed. | Read (computed), Inferred |
| Duration drift | Feed duration and last cue agree today (21:03 against 20:48; 18:20 against 18:10; 35:02 against 35:02). Hosts can insert dynamic ads per download, which would shift every cue. | Read, Inferred |
| Lingopie | No narrator is stated in the feed, the site or the mp3 header. The newest script has 「小数与党」 for 少数与党 (a same-sound kanji error). Content is world news with words far above N4. Script: 33 sentences, median 29 characters, longest 57. | Read; "human voice" is not shown |

Corrected: an earlier report put Lingopie under "human-voiced". Nothing shows that the voice is human.

Corrected: an earlier report gave cues of "3–5 s". The measured median is about 5 s and the longest is 13.5 s.

### 4.3 Open audio with text (official downloads)

| Source | Content | Licence | Notes |
|---|---|---|---|
| Tatoeba audio | 6,420 recordings on 6,332 Japanese sentences (`sentences_with_audio`, 6.4 MB). | Set per contributor. **Empty on 5,111** (4,111 from one contributor), CC BY-NC 4.0 on 1,282, CC BY 4.0 on 27. An empty field means no reuse outside Tatoeba. | **1,309 usable recordings from four contributors.** Median sentence 11 characters, 90th percentile 17, longest 50. Download by id works (`https://tatoeba.org/audio/download/<id>`). 1,294 have an English link (G2, §7.1). |
| CoVoST 2 ja→en (Mozilla Data Collective) | About 2 h of Japanese audio with English translations, 86 MB. | CC-BY-NC-4.0 | `isPaid: false`. Whether the download needs an account: Open. |
| Common Voice Japanese | — | CC0 (Stated) | Not found on Mozilla Data Collective in the first 100 of 113 results. Open. |
| JSUT; JVS | 10 h, 1 speaker, 48 kHz; 100 speakers, about 30 h, 24 kHz. | Audio for research and personal use; no redistribution. | Japanese text only. |
| Kokoro Speech Dataset | LibriVox audiobook segments, 4.27 GB FLAC. | Public domain (Mozilla Data Collective API) | Not aligned to English. |

Corrected: "6,332 Japanese sentences have audio" is true but overstates what can be used. Only 1,309 recordings carry a reuse licence.

**Implication for the design:** no feed gives Japan news at N5–N4 in a human voice with text. Synced text from podcasts means machine transcripts with cue-level times. Tatoeba's 1,309 licensed recordings are the only human-voiced, exactly aligned source with a human English side.

### 4.4 Shows for a non-stop broadcast (2026-12-26)

One request per feed, then a HEAD request for its newest MP3, hop by hop, each after the robots.txt of its host. Hours are the sum of `itunes:duration`; sizes in MB (10^6 bytes) are those of the newest episode. (Read) A human voice is confirmed only for the shows under "Show checks" below. The terms of the hosts are in §8.3.

**The audio passes the fetch rules**

| Show | Feed | MP3 episodes | Hours | Median min | Feed MB | Episode MB |
|---|---|---|---|---|---|---|
| Japanese with Teppei and Noriko (learner) | `https://teppeinorikojapanese.com/feed/podcast/` | 652 | not stated | not stated | 0.5 | 62.9 |
| Kanami Sensei, JLPT N5 (learner) | `https://feeds.transistor.fm/kanami-sensei-nihongo-jlpt-n5` | 7 | 1.1 | 10.8 | 0.05 | 15.6 |
| Kanami Sensei, before N5 (learner) | `https://feeds.transistor.fm/kanami-sensei-nihongo-beginners` | 7 | 1.1 | 10.4 | 0.05 | 15.6 |
| EASY JAPANESE PODCAST (learner, mostly N3) | `https://feed.podbean.com/easyjapanese/feed.xml` | 999 | 173.6 | 10.0 | 8.3 | 24.6 |
| Aozora Bunko readings (Japanese) | `https://api.robotstart.jp/api/v1/feeds/36800492/get-feeds/podcast` | 202 | 18.2 | 4.1 | 0.4 | 2.7 |
| Japan Eats! (English) | `https://rss.art19.com/japan-eats` | 398 | 330.4 | 50.0 | 2.2 | not stated |
| Sumo Kaboom (English) | `https://feeds.fireside.fm/sumokaboom/rss` | 327 | 242.1 | 43.2 | 2.1 | 73.6 |
| Kinboshi Sumo (English) | `https://feed.podbean.com/kinboshisumo/feed.xml` | 88 | 59.5 | 39.7 | 0.3 | 31.8 |
| New Books in Japanese Studies (English) | `https://feeds.simplecast.com/mGaZ_JzH` | 537 | 498.6 | 54.8 | 5.5 | 48.8 |
| theTokyoBill (English) | `https://feed.podbean.com/thetokyobill/feed.xml` | 20 | 2.5 | 7.2 | 0.06 | 6.3 |
| Investing in Japan (English) | `https://feeds.transistor.fm/investing-in-japan-podcast` | 25 | 14.5 | 35.0 | 0.2 | 33.5 |
| Risu Japan (English) | `https://feeds.transistor.fm/risu-japan` | 10 | 9.7 | 62.1 | 0.1 | 91.6 |

- The eleven shows that state a length give 1,351 hours together; without the three on Podbean, which is left out (§8.3), 8 shows give 1,116 hours.
- Japan Eats! failed later: "Show checks", 2026-12-29.
- Not used (2026-12-27): Yuru gengogaku radio (`https://api.robotstart.jp/api/v1/feeds/35d00481/get-feeds/podcast`, 500 episodes, 398.1 h). The website that its feed names sends a certificate for another host name, so its terms cannot be read over a trusted connection. Its feed and audio, on other hosts, passed the fetch rules; check again when the website is repaired.
- Three more shows passed and are not in the table: Koelab podcast (its newest episode is a business diary), Life in Japan (mostly in French) and Pure Life Podcast (travel in general).
- Podbean served three shows from three numbered hosts (`s395`, `s410` and `s422.podbean.com`), so a list of exact hosts does not hold.
- Podbean and Transistor each carry two or more of these shows on one feed host.

**Show checks** (the rule is in `lab-radio.md` §9.2)

| Show | Terms read | File checked | Audio hosts, redirects included | Heard | Result |
|---|---|---|---|---|---|
| Japanese with Teppei and Noriko | 2026-12-27 | 2026-12-27 | `teppeinorikojapanese.com` | 2026-12-28, 3 of 3 | Pass |
| Kanami Sensei, JLPT N5 | 2026-12-27 | 2026-12-27 | `media.transistor.fm`, `audio.transistor.fm` | 2026-12-28, 3 of 3 | Pass |
| Japan Eats! | 2026-12-27 | 2026-12-27 | `rss.art19.com`, `content.production.cdn.art19.com` (seen 2026-12-28) | 2026-12-28, 3 of 3 | Fail, 2026-12-29: the robots.txt of the second host has `Disallow: /episodes` for every agent but those of two companies |
| Sumo Kaboom | 2026-12-27 | 2026-12-27 | `aphid.fireside.fm`, `cdn.fireside.fm` | 2026-12-28, 3 of 3 | Pass |
| New Books in Japanese Studies | 2026-12-27 | 2026-12-28 | `injector.simplecastaudio.com` | 2026-12-28, 3 of 3 | Pass |
| Kanami Sensei, before N5 | 2026-12-27 | 2026-12-28 | `media.transistor.fm`, `audio.transistor.fm` | 2026-12-28, 3 of 3 | Pass |
| Miku Real Japanese | 2026-12-28 | 2026-12-28 | `www.buzzsprout.com`, `audio.buzzsprout.com` (403 for robots.txt) | 2026-12-28, 3 of 3 | Pass |
| Risu Japan | 2026-12-28 | 2026-12-28 | `media.transistor.fm`, `audio.transistor.fm` | 2026-12-28, 3 of 3 | Pass |
| Investing in Japan | 2026-12-28 | 2026-12-28 | `media.transistor.fm`, `audio.transistor.fm` | not heard | Left out for its terms (§8.3) |

Heard: one minute each of the newest, a middle and the oldest episode; counted when the voice is human and the language is the stated one. Six of the seven shows that pass state 840.3 hours together; Japanese with Teppei and Noriko states none. The feed of Miku Real Japanese is `https://rss.buzzsprout.com/1739827.rss` (231 episodes, 87.7 h).

**The audio host answers 403 for robots.txt:** Japanese with Shun (61.6 h), Oyasumi Japanese with Shun (25.2 h) and Miku Real Japanese (87.7 h), all learner Japanese; Krewe of Japan (150.0 h), Sightseeing Japan (193.0 h), Hakkeyoi (58.8 h), Disability News Japan (31.4 h); also ALEX kowai hanashi, RTI Japanese and Hafu Voices. Their audio was not requested on 2026-12-26; Miku Real Japanese passed its show check later.

**Other:** Nihongo con Teppei for beginners has 1,633 MP3 episodes over HTTP only. Real Gaijin arrives as `binary/octet-stream`. The audio host of Abroad in Japan (402.4 h) bars AI agents by name and allows `*`; the audio was not requested. The robots.txt of anchor.fm redirects off the host.

**Implication for the design:** learner Japanese is the scarce kind; most hours are English. The feeds and episodes are larger than the start values of M3.

## 5. Japanese TTS and readings

### 5.1 What ran in the lab (internal lab measurement)

Corrected: an early draft said "No Japanese TTS has run in the lab". That was false. An earlier lab project ran Japanese TTS on lab hardware.

| Fact | Value |
|---|---|
| Engine | Kokoro voice `jf_alpha` (Japanese) and `af_heart` (English), both 24 kHz, inside `libmoonshine.so` from the PyPI wheel `moonshine-voice` 0.1.5, with ONNX Runtime 1.23.2 bundled. C# calls it through P/Invoke, so no Python runs in the speech path. |
| G2P files | `moonshine-voice` carries its own Japanese files: `tts/ja/dict.tsv` and a RoBERTa Japanese character model. |
| Speed, GPU board (Jetson-class, CUDA) | Japanese RTF 0.481 warm and 0.484 cold on a 45-character clip; 0.483 at 192 characters. English and Japanese RTF agree within 2 % (0.481 against 0.492). |
| Speed, director board (NPU class) | The Japanese voice spoke there, but only English `af_heart` was timed: RTF 0.70–0.75 idle and 1.05–1.27 while the NPU decodes. Four threads with no spin gave 0.753 → 0.619 idle and 1.209 → 0.893 busy. **No Japanese-only RTF exists for this board.** |
| Input limit | 192 characters of a repeated kana word gave 20.82 s of sound. 384 characters threw `idx=128 must be within [-128,127]` and gave no sound. The limit is about 128 model units (tokens), not 128 characters. The edge between 193 and 384 characters was never bisected and never tested on a real sentence. The earlier project caps input at 192 characters and cuts longer runs with no word boundary; each cut adds an engine boundary of about 0.87 s. |
| Readings | From kanji, 3 of 8 words were read wrong: 上手 → うわて (not じょうず), 一人 → いちにん (not ひとり), 三匹 → さんき (not さんびき). From kana, 0 of 3 were wrong. One listener, Moonshine 0.0.65. Not repeated on 0.1.5 or on sentences. |
| Kana route | The earlier project sends kana to the voice, never kanji. LibNMeCab 0.10.2 with IpaDicBin gives the readings, and a counter-word table handles counters. The annotator picks the language by script, not markup. |
| Loss report | The utterance builder returns a list of lost spans, each with its surface text and cause; a loss is reported, never silent. An unknown word or an ASCII digit has no reading, and that span is not spoken (cause: no reading). |
| Padding | Each engine call adds 0.7–1.2 s of silence (0.1.5). |
| Joining voices | A polyphase sinc resampler (raises rates only) converts 22.05 kHz to 24 kHz. A level step sets each piece to -22.5 dBFS active speech level (ITU-T P.56); before that gain, a Piper voice sat about 6 dB below Kokoro. Playback is one held ALSA PCM per answer. |
| Display | An in-house Avalonia 12 kiosk ran on an ARM board. A piece carries its display text, a secondary text and its voice. The kiosk and Kokoro compete for the same CPU. |
| Model output format | A fine-tuned E2B kept a three-part plain-text layout in 88.2 % of answers. Stock E2B scored 5.5 % and **stock E4B 2.7 %** on the same rules. Japanese example grammar was 83.5–94 % for the fine-tune and 59.5–95 % for stock models. Judged by an uncalibrated LLM. |

Corrected: "128 characters or more threw an error" is wrong. 192 characters worked; the limit is about 128 model units.

Limits of this evidence:

- RTF does not gate a radio that renders segments before it plays them.
- The readings test covers 8 words, no news word, on an old version.
- "MIT" covers the `moonshine-voice` library code only. The bundled ONNX Runtime has no licence file in the wheel. The licences of CMUdict and the Japanese dictionary were not read; the Kokoro voice files are covered in §8.5. LibNMeCab is GPL/LGPL (LGPL-2.1 elected), and IPADIC's `COPYING` must ship.
- The non-commercial Moonshine Community Licence covers the Japanese **speech-recognition** models (`base-ja`, Tiny), not the TTS path. It applies if the radio uses Moonshine Japanese ASR, for example to align audio with text.

### 5.2 Process-isolation rule

- Internal lab note: libmoonshine and sherpa-onnx must never run in the same process. Each bundles its own ONNX Runtime.
- Other candidates bring more runtimes: VOICEVOX ships `voicevox_onnxruntime-linux-arm64-1.17.3.tgz`; piper-plus uses ONNX Runtime 1.24.3. Whether two of them can share one self-contained .NET host was not checked.
- The idea document's speech row names sherpa-onnx. The stack proven for Japanese is libmoonshine. Both in one design means two processes.

### 5.3 sherpa-onnx facts (Read; shallow clone HEAD `bac966d`, CHANGELOG top 2.0.4)

- No Japanese G2P exists in the sherpa-onnx C++ runtime. A grep for `openjtalk`, `open_jtalk`, `pyopenjtalk` finds no TTS code.
- The `tts-models` release has 655 assets; none has a Japanese name (Re-checked).
- Kokoro multi-lang v1.0 and v1.1 ship English and Chinese lexicons only. The maintainer, on issue #3581 (closed 2026-05-26): "It is the Japanese accent, not the Japanese language." Issues #3028 (open) and #1844 (closed) record the same gap.
- Version 2.x removed espeak-ng and piper-phonemize (#4055). The official .NET examples call the separate NuGet `com.github.csukuangfj.piper.phonemize` and pass the result in `OfflineTtsGenerationConfig.PhonemeCodepoints`.
- Tag v2.0.4 has `PhonemeCodepoints`, `Tokens` and `Extra` in `OfflineTtsGenerationConfig.cs`, and `OfflineTtsSupertonicModelConfig.cs`. NuGet `org.k2fsa.sherpa.onnx` 2.0.4 depends on `runtime.linux-arm64` 2.0.4.
- **Kokoro English front end (Read at tag `v2.0.4`, `4d40f91`).** Each call takes exactly one path: `Tokens`, `PhonemeCodepoints` (the caller supplies the phonemes, for example from piper-phonemize), or lexicon only, when both fields are empty. There is no fallback between paths. On the lexicon-only path a word that is not in `Kokoro.Lexicon` is **dropped silently** (only an "OOV word skipped" log line) (`offline-tts-kokoro-impl.h`).
- `OfflineTtsKokoroModelConfig.Lexicon` takes a comma-separated list of files, loaded in order into one map; a later file overrides an earlier entry. Line format `word(s) || phone1 phone2 …`; a phone that is not in the model's `tokens.txt` is skipped. In 2.x `DictDir`, `DataDir` and `Lang` are deprecated and ignored. No inline phoneme syntax exists.
- The shared `lexicon-en-us.txt` (release `tts-models`, 168,662 lines, "CMUDict + en_list + compounds") has *hokkaido*, *tokyo* and *okinawa*, lacks *ryukyu* and *shinkansen*, and anglicises *mainichi* (`m eɪ n ˈɪ ʃ i`) and *kyodo* (`k aɪ ˈoʊ d oʊ`). Treat it as derived from espeak-ng `en_list` (Inferred): fetch at deploy, never commit (AGENTS.md L.5).
- Phone sets differ: `kokoro-en-v0_19` was trained on espeak IPA, as piper-phonemize emits; `kokoro-multi-lang-v1_0` on misaki symbols, and an upstream README reports durations up to 37 % short when espeak IPA is fed to a v1.0-family model (Stated).
- Answered (G1): the piper-phonemize NuGet copies `espeak-ng-data` into the build output only; `dotnet publish` carries none, so "fetched at deploy" (AGENTS.md L.5) holds.
- **Open PR #3766, "Add Japanese support for Kokoro multi-lang TTS"** (opened 2026-07-18, last update 2026-08-31, not merged). It states: Japanese speakers are sid 37–41 (`jf_alpha`, `jf_gongitsune`, `jf_nezumi`, `jf_tebukuro`, `jm_kumo`); `tokens.txt` covers the Japanese phonemes; v1.0 was trained with misaki's **cutlet-version** G2P, while "the newer pyopenjtalk-based G2P of misaki emits pitch-string characters like `_ ^ -` that are not in v1.0 `tokens.txt`".
- PR #4298 (NFKD before preprocessing; fixes an extra period after full-width 「！」「？」 and emoji as token id −1) merged 2026-12-01; tag v2.0.4 is dated 2026-12-09, so it should contain the fix (not diffed).

### 5.4 Candidate engines

| Candidate | Japanese reading (G2P) | Rate | Licence and status |
|---|---|---|---|
| **Supertonic 3** in sherpa-onnx (`sherpa-onnx-supertonic-3-tts-int8-2026-05-11`, 128,774,318 bytes, about 99M parameters) | **None.** Text is NFKD-normalised, wrapped in `<ja>…</ja>`, and indexed per codepoint (`offline-tts-supertonic-unicode-processor.cc` line 337). No dictionary can correct kanji, date or number readings. `Extra["lang"] = "ja"`; 31 languages plus `na`; default chunk `max_len` 120 characters for ja and ko (300 for others). Vendor chart (an image): **Japanese CER 4.61**, worse than its Korean 3.26 and English WER 2.06. | 44.1 kHz | Weights BigScience OpenRAIL-M; sample code MIT. Paragraph 7 lets the licensor restrict use and asks users to use the latest version. **Upstream archived** ("Development and support have ended"); weights moved to `supertone-oss-archive/supertonic-3`. |
| Kokoro multi-lang in sherpa-onnx + **MisakiSharp** 2.2.0 through `PhonemeCodepoints` | MisakiSharp: pure C# port of misaki `JAG2P()`, Apache-2.0, netstandard2.0, one 69,360,640-byte DLL with UniDic 3.1.0 (BSD-3-Clause) and cutlet-derived kana-to-IPA. Author claims 100.00 % parity (1593/1593 sentences). Single maintainer. | 24 kHz | Not demonstrated. Nobody compared MisakiSharp's output alphabet with `tokens.txt` (the PR #3766 cutlet point). `KokoroSharp` (MIT, ONNX Runtime, no sherpa) already calls `JapaneseG2P.Phonemize` for `ja`. |
| **piper-plus** (`PiperPlus.Core` 0.6.1, net10.0, ONNX Runtime 1.24.3) | Pure C# `DotNetG2P` + `DotNetG2P.MeCab` with naist-jdic | 22.05 kHz | MIT. One model for ja, en, zh, es, fr, pt. Base `zs-v1` marked experimental (`quality_approval=false`). linux-arm64 assets checked under QEMU only. Author benchmark: x86 RTF 0.078 (not ARM, not end-to-end). The Tsukuyomi-chan voice needs a credit and forbids political advocacy. |
| **VOICEVOX CORE** (release 0.17.1, C API `voicevox_core-linux-arm64-0.17.1.zip`) | OpenJTalk with `open_jtalk_dic_utf_8-1.11` and a user dictionary | 24 kHz | Source and build outputs MIT from 0.16. Voice models (VVM) have per-character terms with a credit line. Japanese only. .NET wrapper `VoicevoxCoreSharp.Core` 0.17.2 (third party). |
| libpiper (`OHF-Voice/piper1-gpl` v1.9.1, built from source) + `ja_JP-hi_fi_captain-medium` | C++ OpenJTalk port, byte-identical to the Python phonemizer on golden sentences; skips two pyopenjtalk-plus reading fixes | 22.05 kHz | GPL-3.0; voice dataset CC BY-NC-SA 4.0. Not in sherpa-onnx. |
| Open JTalk 1.11 + Nitech HTS voice | OpenJTalk | — | Modified BSD; voice CC BY 3.0. |
| Style-Bert-VITS2 | Japanese BERT | — | AGPL-3.0; the Rust port `sbv2-api` is alpha. |
| MeloTTS-Japanese | pyopenjtalk + BERT (Python) | — | MIT; no .NET or sherpa path. |

Corrected: "VOICEVOX 0.17.2" is the version of the third-party .NET wrapper. The latest VOICEVOX CORE release is 0.17.1.

No ARM64 speed has been published for any candidate. Jetson CUDA paths were not researched.

### 5.5 Kana against kanji: reading risks

| Risk | Detail |
|---|---|
| Names | 高市 → たかいち. News sentences are dense with names and institutional terms. |
| Dates and digits | 10日 → とおか; full-width digits (「１２日」); era years (令和８年); amounts (66兆3000億円). The proven kana route gives an ASCII digit no reading. |
| Homographs | 今日, 行った, 方. |
| No dictionary | Supertonic has no dictionary to fix a reading. OpenJTalk stacks have a user dictionary (VOICEVOX); libpiper skips two reading fixes. |
| Pitch accent | A learner copies what they hear. No source measures accent errors. Kana input removes reading choice but loses pitch-accent context. |
| Length | Kana is about 1.4–1.8 times longer than kanji text (Inferred). A 100-character NHK description becomes 140–180 kana characters, close to the 192 cap. JMA, Tatoeba (longest 50) and Lingopie (longest 57) are far below it. |
| Two dictionaries | Furigana from IPADIC and speech from UniDic or OpenJTalk can disagree. The page can show one reading while the speaker says another (Inferred). |

### 5.6 Kana readings in .NET (furigana)

| Package | Output | Licence | Platform |
|---|---|---|---|
| `DotNetG2P` + `DotNetG2P.MeCab` 1.10.0 | `IToken.Reading` exposes the written reading (読み, field 7) and `IToken.Pronunciation` the pronunciation (発音, field 8) (`MeCabTokenizer.cs:131-132`, Re-checked 2026-12-12); G2P `ToKana("音声合成")` = オンセーゴーセー also returns pronunciation | Apache-2.0; Open JTalk naist-jdic dictionary, BSD-style (NAIST, The UniDic Consortium and Nagoya Institute of Technology: three notices in its `COPYING`), fetched at deploy. Corrected 2026-12-12: the "NMeCab: BSD" notice line is an algorithm reference ("no NMeCab code was copied"), not a licence conflict; one maintainer | Pure C# |
| MisakiSharp 2.2.0 | `JapaneseTagger` (README: 100 % parity with fugashi on 14,342 parses); its `Reading` is the UniDic `pron` field (発音形), so no furigana | Apache-2.0; UniDic BSD-3-Clause; NOTICE names parts derived from LGPL-2.1 and GPL-3.0 code | netstandard2.0 |
| `LibNMeCab` 0.10.2 + `LibNMeCab.IpaDicBin` 0.10.0 | MeCab port; IPADIC reading field | `GPL-2.0-or-later OR LGPL-2.1-or-later` (LGPL elected; not permissive) | netstandard2.0; last release 2021-03-31 |
| `Kawazu` 1.1.4 | Hiragana, katakana, romaji; furigana and okurigana modes; about 50 MB | MIT (plus NMeCab terms) | Last push 2021-10-25 |
| `Lindera` 7.4.2 | Dictionaries downloaded separately: IPADIC (読み column 11, 発音 column 12), UniDic, NEologd, SudachiDict | MIT; marked experimental | net10.0, native linux-arm64 |
| `MeCab.DotNet` 1.2.0 | IPADIC reading field | `GPL-2.0-only OR LGPL-2.1-only`: excluded by AGENTS.md L.2 | up to net8.0 |
| `Lucene.Net.Analysis.Kuromoji` 4.8.0-beta00018 | IPADIC; reading and pronunciation attributes (not verified in .NET) | Apache project; licence not shown on the NuGet page | Prerelease |
| WanaKana ports | Kana/romaji only | — | — |
| Sudachi | No .NET package; offline CLI only. One `Reading_Form` (読み), no 発音 column. SudachiDict Apache-2.0 | — | — |

A furigana display needs the dictionary's written reading (読み), not the spoken pronunciation (発音) that TTS G2P libraries return (Inferred). None of the tools aligns a reading to its kanji span (okurigana strip); the import tool does that.

**Licence of the output (Inferred, not legal advice).** The readings are made at import by a tool that is never shipped, so the tool's code licence does not reach them. They copy dictionary entries (all candidate dictionaries are permissive; keep the dictionary notice beside the data) and annotate Tatoeba text (CC BY 2.0 FR), so a committed readings file is an adaptation under CC BY 2.0 FR: AGENTS.md L.6 and L.7 apply, and L.5 still forbids committing the dictionary. UniDic is GPL-2.0 / LGPL-2.1 / BSD (triple).

### 5.7 Joining two voices

| Model | Output rate |
|---|---|
| Kokoro (sherpa, libmoonshine) | 24,000 Hz |
| Piper medium, piper-plus | 22,050 Hz |
| Supertonic 3 | 44,100 Hz |
| VOICEVOX CORE | 24,000 Hz (other values "not recommended") |

- Two models in one stream need one output rate and a resampler, plus a loudness match (Inferred; the earlier project did both).
- sherpa-onnx has pause controls: Kokoro `silence_scale`; Supertonic `silence_duration`, default 0.3 s between chunks.
- Audio libraries for linux-arm64 (read from package metadata 2026-12-12, not run): MP3 decode NLayer (MIT), Vorbis decode NVorbis (MIT), resample NAudio.Core `WdlResampler` (MIT; only NAudio's playback and codec back ends are Windows-only), Opus encode Concentus (BSD-style) with Concentus.Oggfile (MIT), loudness libebur128 (MIT) or FFmpeg `loudnorm`/`ebur128` as a separate process (LGPL, GPL in distro builds). ITU-T P.56 `sv56demo` (ITU STL) has a copyleft-style licence: process only. Playback: `pw-play` or `aplay` as a process.
- Code-switching: Supertonic wraps a whole call in one language tag, so one call per language segment is the supported pattern. Kokoro in sherpa mixes English and Chinese lexicons only. MisakiSharp on Latin text inside Japanese was not tested.

### 5.8 Loudness, decoding and playback (newsroom alignment, 2026-12-12)

| Topic | Finding |
|---|---|
| Targets | EBU R 128: −23 LUFS, maximum true peak −1 dBTP. AES TD1008 (2021): speech about −18 LUFS. Apple Podcasts: about −16 LKFS ±1 dB, true peak at or below −1 dBFS. ReplayGain 2.0: reference −18 LUFS, applied by the player at playback, never written into the audio (Stated). |
| Measure | libebur128 1.2.6 (MIT): integrated, momentary, short-term, loudness range, true and sample peak; packaged for arm64 as `libebur128-1` (Read). FFmpeg `ebur128` measures; two-pass `loudnorm` with `linear=true` is a pure gain, and falls back to dynamic mode when the true peak would be exceeded (Read, `filters.texi`). Review round 2: measurement moves after v1 (v1 uses a configured gain per source kind); when it returns, files are measured with FFmpeg `ebur128` as a child process. |
| FFmpeg licence | LGPL-2.1+ by default; the Debian build uses `--enable-gpl --enable-version3`, so the distro binary is GPL-3: a separate process only (Read, Debian `rules`). |
| Play-time gain | One constant gain per file, applied by the player, with the file bytes unchanged, is the ReplayGain pattern. With no dynamics, no cuts and the gain capped by true-peak headroom, a podcast episode keeps "unmodified" status (Inferred; read each show's terms for "alter"). The gated measurement is noisy on 2–5 s clips: clamp their gain. |
| Decode and resample | `pw-cat`/`pw-play` read what libsndfile reads (MP3 through mpg123 from libsndfile 1.1.0) and resample automatically; `--raw` reads PCM from stdin. PipeWire MIT, libsndfile LGPL: a separate process. FFmpeg as a child decodes to f32 PCM on stdout. NLayer 3.0.1 (MIT) decodes MP3 in managed code (Read, NuGet). |
| Cue timing | With one long-lived raw stream, silences written as zero samples, the time from "write of sample n returns" to "sample n is heard" is about constant (pipe capacity + node latency + device buffer). Measure it once with an external microphone: a speakerphone removes its own playback from its microphone (Internal lab note). A precise path is `pw_stream_get_time_n` (libpipewire, since 0.3.50) through P/Invoke (Read, PipeWire docs). |
| Pre-rendered phrases | TTS output is not covered by the copyright of the TTS program (GPL FAQ); the lab writes the input text; Kokoro weights are Apache-2.0. A cache key needs text, model hash, voice, speed, front-end version and lexicon hash (Inferred). Review round 2: the speech store's content-hash key (the text plus one synthesis-profile hash) serves; no separate cache. |
| Embeddings for the matcher | Pair vectors can be built once at import; only the bulletin is embedded on the board, through a hand-written ONNX `IEmbeddingGenerator` adapter (Learn shows Ollama and OpenAI-style implementations only). Candidates: `bge-small-en-v1.5` (MIT, 384 dimensions), `all-MiniLM-L6-v2` (Apache-2.0, ships an arm64 int8 ONNX file). Set the threshold on the shipped quantised file (Inferred). |

- **Tatoeba clip loudness (G2, Measured with FFmpeg `ebur128` on the workstation).** 19 of 20 sampled clips: −14.4 to −19.1 LUFS integrated, sample peaks −0.1 to −2.4 dBFS. One clip (44.1 kHz): −29.0 LUFS, peak −13.2 dBFS, judged barely audible on the room speaker; after `loudnorm` to −16 LUFS (measured −17.3 LUFS) it was clear. The cause is the recording level, not the sample rate.
- **Playback on the director board (G2, Measured).** `pw-play` played 20 of 20 MP3 clips (32 and 44.1 kHz) with exit code 0. At the default sink level the clips were audible only at stream volume 1.0. A 0.7 s silent lead-in was played before each clip (practice; not compared without it). Board load during playback: CPU about 1 %.

**Implication for the design:** a Japanese voice exists in the lab, but only through libmoonshine in its own process. Reading coverage for news words (names, digits, dates) is the open gap, and the lost-span report of the utterance builder is the signal to test. **Decided:** only human-made Japanese goes on air; the speech slice never translates. (Superseded for v1: the v1 speech agent speaks English only; a Japanese voice is after v1.)

## 6. Translation (Japanese to English)

- **Gemma 4 E4B card** (`https://huggingface.co/google/gemma-4-E4B-it`): Apache-2.0; "Out-of-the-box support for 35+ languages, pre-trained on 140+ languages"; MMMLU E4B 76.6 %, E2B 67.4 %; CoVoST E4B 35.54, E2B 33.47. **No JA→EN text-translation number.** GGUF builds exist (`ggml-org/gemma-4-E4B-it-GGUF`, `ggml-org/gemma-4-E2B-it-GGUF`).
- **The only multi-model JA→EN table** is CyberAgent's own, on the `cyberagent/CAT-Translate-3.3b` card (vendor-run; sets BSD, Court, JMed, PFMT, WAT patent; **no news**; no Gemma 4, no Qwen3):

| Model | Average BLEU, Ja → En |
|---|---|
| CAT-Translate-7B | 41.06 |
| CAT-Translate-3.3B | 37.51 |
| translategemma-12b-it | 35.81 |
| CAT-Translate-1.4B | 33.26 |
| CAT-Translate-0.8B | 29.71 |
| translategemma-4b-it | 29.41 |
| plamo-2-translate | 25.92 |
| gemma-2-2b-jpn-it | 16.98 |
| Qwen2.5-14B-Instruct | 9.88 |
| HY-MT1.5-1.8B | 8.95 |

- **Dedicated and general models:**

| Model | Size | Licence | Runtime notes |
|---|---|---|---|
| `Helsinki-NLP/opus-mt-ja-en` (Marian, 2019) | 303,294,189-byte checkpoint | Apache-2.0; Tatoeba ja-en BLEU 41.7, chr-F 0.589 (author's table) | `Xenova/opus-mt-ja-en` ONNX: encoder int8 50,532,633 bytes, decoder int8 57,801,958 bytes. No ready .NET Marian wrapper found. |
| `facebook/nllb-200-distilled-600M` | about 600M | CC-BY-NC-4.0 | NC does not block a personal project (Inferred). |
| `facebook/m2m100_418M` | 418M | MIT | PyTorch. |
| `google/translategemma-4b-it` (also 12b, 27b) | 4B | Gemma terms, gated | GGUF and ONNX community builds. The arXiv abstract reports WMT24++ "across 55 language pairs"; whether JA→EN is among them is Open. |
| `cyberagent/CAT-Translate-0.8b/1.4b/3.3b/7b` | 3.36B for 3.3b (Llama architecture) | MIT | GGUF for 0.8b and 1.4b (Q4_K_M 931,179,904 bytes); none found for 3.3b or 7b. |
| `pfnet/plamo-3-translate-0.8b` | 890,344,960 params | PLaMo community licence (not read) | Community GGUF; llama.cpp support for `plamo3` Open. |
| `tencent/HY-MT1.5-1.8B` | 2.04B | Licence "DOES NOT APPLY IN THE EUROPEAN UNION, UNITED KINGDOM AND SOUTH KOREA" | **Out for an EU lab.** |
| `sbintuitions/sarashina2.2-3b-instruct-v0.1`, `llm-jp/llm-jp-4-8b-instruct`, `Qwen/Qwen3-4B`, `google/gemma-2-2b-jpn-it` | 2.6B–8.59B | MIT, Apache-2.0, Gemma terms | General models. |

- **Fit to radio text (Inferred):** podcast cue text is ASR output of conversational Japanese, with dropped subjects, fillers and wrong kanji. An 18–35 minute episode is 5,000–9,000 characters, so a 4k-context model must work in chunks and loses the subject across chunks. At about 15–17 tokens a second, one episode takes several minutes, which is acceptable offline.
- Every route where a model writes Japanese inherits the format and grammar error rates in §5.1.

**Implication for the design:** no translation quality number exists for any lab model on news or conversational text. A translation step needs code checks (cue count, digits kept, length ratio) and an offline judge. HY-MT1.5 is out in the EU.

## 7. Corpora

### 7.1 Aligned sentence sources

| Source | Content | Licence |
|---|---|---|
| Tatoeba (`https://tatoeba.org/en/downloads`) | JA–EN sentence pairs through `links` (151 MB); weekly exports (Saturdays 06:30 UTC); Japanese–English part from the Tanaka Corpus; quality mixed. Audio subset in §4.3. G2 join (exports of 2026-12-12, Measured): 1,309 recordings under CC BY 4.0 or CC BY-NC 4.0; 1,294 with an English link; **1,253** with a Japanese length of 20 characters or less (1,238 CC BY-NC 4.0, 15 CC BY 4.0). Clip route `https://tatoeba.org/audio/download/<id>`, robots.txt `Crawl-delay` 8. 19 of 20 sampled clips passed the three listening checks (complete, clearly audible, matches its English). | Text CC BY 2.0 FR, a CC0 subset; Tanaka part public domain (Stated) |
| SNOW T15/T23 (`SNOW-NLP/snow_simplified_japanese_corpus`) | `original_ja`, **`simplified_ja`**, `original_en`; 10K–100K rows; not gated | CC BY 4.0 |
| NICT 日英対訳文対応付けデータ | `para.zip`: 118,143 line-aligned lines from 160 documents (Alice, Botchan, Dubliners, Sherlock Holmes, Wilde, Aesop, essays, news); Japanese word-segmented (ChaSen), cp932; last update 2016-08-25 | CC BY-SA 3.0 for NICT's part; originals keep their terms; derivatives inherit any ban |
| JENAAD news corpus | **No longer distributed** | — |
| JParaCrawl | Web-crawled | Research use (Stated, not opened) |

### 7.2 Literature: Aozora Bunko, Gutenberg, LibriVox

- **Aozora Bunko index** `https://www.aozora.gr.jp/index_pages/list_person_all_extended_utf8.zip` (Re-checked): 19,502 rows, 17,840 distinct works; CSV timestamp 2026-08-21; index data CC BY 4.0.
  - Columns include `原題` (original title, filled on 575 works), role flags, NDC class, copyright flags and file URLs. **No original-language column.**
  - Works with a translator: 1,101. Under NDC 93x / K93x (English literature): **292** (a lower bound). 136 are flagged public domain in Japan.
  - `原題` is not always English (a relay translation lists a German title).
  - Examples (translator death year): 宝島 / Treasure Island (1943); ジーキル博士とハイド氏の怪事件 (1943); 二都物語 (1943); 黒猫 and アッシャー家の崩壊 (1943); クリスマス・カロル (1949); 小公女 (1948); 若草物語 (1950).
  - Texts are ruby-annotated Shift_JIS zips and XHTML. Parsing needs `《》`, `｜` and `［＃…］` stripped.
  - **The Aozora GitHub organisation has 0 public repositories** (Re-checked). Aozora has no new-arrivals feed; compare `公開日` between CSV downloads. The only feed is the WordPress blog (10 items, newest 2026-08-27).
- **Japanese Wikisource** holds translations of English works (Poe titles seen). Counts and licences: Open (HTTP 429).
- **Project Gutenberg** (`pg_catalog.csv`, 79,769 rows): 22 Japanese texts. 7 are translations of English works, mostly by one modern volunteer translator; their status outside the US is unclear. Pairs: 宝島 ↔ PG #120, ジーキル ↔ #43, 二都物語 ↔ #98, クリスマス・カロル ↔ #46, 小公女 ↔ #146, 若草物語 ↔ #514, Sleepy Hollow ↔ #41.
- **LibriVox** API (`https://librivox.org/api/feed/audiobooks`, 22,564 books, no language filter; `language` is a returned field): **38 Japanese books.** 37 are Japanese originals; one (11702) is a Nietzsche translation. None is a translation of an English work. 33 of 38 cite an Aozora URL as text source. Per-book RSS `https://librivox.org/rss/<id>` with mp3 enclosures (`length="0"`). Recordings are public domain (Stated). None is graded; the nearest are children's stories (ごん狐, 6553, 15 min 42 s), which are not N5–N4.
- **Three of four parts exist** for 宝島, ジーキル and 二都物語: Aozora Japanese text, Gutenberg English text and English LibriVox audio. **Japanese human audio of a translated English work does not.**
- **Aozora Roudoku** (青空朗読): about 1,520 recordings, stream only, no feed, copying forbidden. Fails the access rule.
- **Graded readers** (NPO 多言語多読): levels 0–5, PDF with audio, CC BY-NC-ND 4.0; the page also says not to publish audio readings. No feed or bulk download.

Corrected: "All 38 LibriVox Japanese books are Japanese originals" is wrong by one (the Nietzsche translation).

### 7.3 Wikipedia and Wikimedia

| Resource | en | ja |
|---|---|---|
| Atom `api.php?action=featuredfeed&feed=…&feedformat=atom` | featured, potd, onthisday | **featured only** (10 entries; potd and onthisday return an HTML error page) |
| REST `feed/featured/YYYY/MM/DD` | tfa, mostread, image, news, onthisday, dyk | **tfa, mostread, image** |
| `onthisday` endpoint | yes | 404 "not yet supported" |
| `page/summary`, TextExtracts (`exsentences` honoured), `prop=langlinks` | yes | yes |

- JSON from summary, extract and feed endpoints is an offered machine interface, not scraping (Inferred from the Robot policy: the REST API can be used "to fetch the HTML content of the pages, or their summary"). The REST API page says RESTBase "is being deprecated"; no sunset date was found for `feed/featured`.
- **Language versions are mostly independent texts.** Real translations can be found by the change tag `contenttranslation` (ja: 41,413 tagged edits; edit summaries name the source revision) or by talk-page templates (`Translated page` on en, 114,487 pages; `翻訳告知` on ja, 1,895 pages; `section=` marks a partial translation). The examples found are niche topics, from full to lead-only. `list=contenttranslation` returned empty (Open).
- **Difficulty:** the ja featured lead (佐久間ダム) is one 63-character sentence, 65 % kanji, no furigana, far above N4. The 寿司 summary is 45 characters, 44 % kanji, about N3–N2 (Inferred). **No simplified-Japanese Wikimedia project exists.**
- **Audio:** Spoken Wikipedia on Commons: en 2,704 files, **ja 4** (whole-article reads). Lingua Libre `pronunciation-jpn`: 7,125 single-word files; licence differs per file (CC BY 4.0, CC0); read `extmetadata.LicenseShortName` per file.
- **Wikinews is closed.** The English closure article is datelined Sunday, May 3, 2026; all 31 language editions went read-only on 2026-05-04 (Stated). ja.wikiquote: 1,183 articles, 15 active users; ja.wikivoyage: 1,834 articles, 35 active.

**Implication for the design:** human-made, aligned and licensed Japanese exists only outside news: Tatoeba, SNOW and old literature. Wikipedia gives topics and links, not equivalent texts at learner level.

## 8. Licensing, terms, AI-use clauses and the EU

**Decided:** the lab is in the EU. Nikkei, Jiji, Asahi and Kyodo are excluded as sources. Registration, accounts and API keys are acceptable where an official route exists and the workflow follows its licence.

### 8.1 Publisher terms and the case "a local LLM rewrites one feed item for one listener"

| Source | Clause (quoted or summarised from the published terms) | Covers the local rewrite? |
|---|---|---|
| Kyodo | "you shall not collect, extract, analyze or accumulate data … using means including data mining with tools such as robots"; also not "in connection with the development, training **or use of generative artificial intelligence**". Deemed reproduction includes "downloading and saving onto personal computers, servers". | **Yes, both.** Even the fetch is barred. |
| Nikkei | Bans use "in conjunction with artificial intelligence … to develop, build, train, structure, **run**, or test algorithms, models"; bans systematic downloading and caching; allows personal use and a single private copy. | Yes ("run" covers inference). The feed is titles only. |
| Jiji | "Any use of this content without the prior permission of the copyright holder is prohibited." AI development or training is named as an example. | The blanket clause applies, not the AI clause. |
| NHK | NHK ONE terms 第8条 (revised 2026-10-01): the AI clause needs both an AI-development purpose **and** circumvention of technical measures (robots.txt, login). The general clause bans 「転載、複写、複製…改変…その他一切の二次利用」 except what copyright law allows. Also bans bypassing access control and analysing the mechanism. RSS page: 「個人の方の利用のためのみ」, no redistribution. Silent on scripts and scheduled fetching. | The AI clause does not cover it. Private rewriting is a copyright-law question. A script that gets an EASY token has no permission. |
| Mainichi | RSS: "Use of our RSS service for commercial purposes is prohibited." Copyright: prohibited "for all purposes other than personal or non-commercial". | The only Japanese publisher that states personal use in these words. |
| Mainichi, Japanese content (read 2026-12-28: https://www.mainichi.co.jp/database/copyright.html, https://www.mainichi.co.jp/database/usage_guide.html) | Private copies are allowed, public transmission is not. Also without need of permission: no change or summary that alters the sense of the article (「記事の趣旨を変えるような内容の改変や要約はできません」), and the source is always named. The bar on AI training data stands in the paid clipping contract for organisations. | No clause on AI use, translation, RSS or automated access. The terms of the digital service (https://mainichi.jp/info/kiyaku/digital/), read by hand 2026-12-28: private use is allowed. No agent read them (robots.txt bars agents), so no wording is quoted here. **Decided 2026-12-28:** the radio uses the feed for private listening only; the accepted error rate of the translation is said in the spoken phrase and in the documents. |
| nippon.com | No reproduction without approval "unless as otherwise provided for in the relevant laws of Japan (e.g. fair use, or printing a copy for personal use)". No automated-access clause. | Depends on the law. |
| Japan Forward | Licence "solely … for your personal, noncommercial use"; bans automated data mining. | Depends on the clause. |
| Asahi | RSS: no modifying the feed, no reposting text alone, no redistribution by program, no commercial use. AJW: no use beyond "private use allowed by the Copyright Law". | — |
| BBC | "You're not allowed to pluck metadata from our content or RSS feeds"; "for people" may add the feed to a website unchanged, with credit; business use needs permission. | Silent on a private rewritten audio bulletin. |
| kantei, JMA | PDL1.0: reuse allowed, CC BY 4.0 compatible (Digital Agency). The user must credit the source, state that the content was processed **and by whom** (「編集・加工等を行ったこと及びその主体」), and must not present processed text as government text. | Allowed, with credit and a "processed by" note on the page and arguably in the audio. |
| Cabinet Office | RSS page forbids redistribution. | — |

### 8.2 robots.txt

- Five Japanese publishers (NHK, Kyodo, Mainichi, Jiji, Nikkei) name AI crawlers with `Disallow: /`. nippon.com, Japan Forward and the BBC feed host have no AI groups.
- Several disallow **user-triggered** agents, not only training crawlers:
  - `ChatGPT-User`: NHK (both hosts), Mainichi, Kyodo, Jiji, Nikkei, Asahi, BBC
  - `Claude-User`: Kyodo, Jiji, Nikkei, Mainichi, Asahi
  - `Perplexity-User`: NHK (`news.web.nhk`), Kyodo, Jiji, Nikkei, Asahi
- A `*-User` agent means "one fetch for one user, passed to an LLM", which is the radio's pattern. This is not a contract term, but it states the publisher's intent.
- Kyodo's `rss4amazon` is not disallowed for `*`. robots.txt does not block it; the terms do.

### 8.3 Podcasts and hosts

- No feed carries a `podcast:license` tag. Most say "All rights reserved". Personal listening is the normal use (Inferred). Creator pages state no terms.
- Spotify User Guidelines forbid automated collection and "otherwise ingesting Spotify Content into a machine learning or AI model". The SRTs sit on Spotify's CDN and the feeds on `anchor.fm`. Whether this binds a feed reader with no Spotify account is unclear (Inferred). The plain words cover "send SRT cues to a local LLM".
- Keeping podcast mp3s, SRTs and their translations on lab storage is a private copy (Inferred). They belong to a personal-only licence class and must stay out of any shared repository.

**Hosts of the candidate shows (2026-12-27).** (Read, except where marked)

| Host | Terms | Clause | Result |
|---|---|---|---|
| Transistor | https://transistor.fm/terms | Bars "any automated process to extract, harvest or scrape" content from its application; listeners and feeds not named | Accepted |
| Fireside | https://fireside.fm/terms (2021-02-04) | Bars robots and other automatic devices that access or copy its site and content; listeners not named | Accepted |
| Simplecast | https://www.simplecast.com/terms-conditions/ (2026-02-09) | Bars automated means that download or extract; accepted by account holders; listeners not named (about a third read word for word, the rest as a summary) | Accepted |
| ART19 | https://art19.com/aup | Leaves the use of a feed to the terms of its owner; bars crawling that disrupts a system | Accepted |
| Buzzsprout | https://www.buzzsprout.com/tos | No clause on scraping, feeds or private copies | Accepted |
| Acast | https://acast.com/en/legal | No terms for listeners; the creator terms, which bar robots on the platform, bind podcasters (read in part) | Accepted |
| Podbean | https://www.podbean.com/podbean-general-TOU (effective 2027-01-01), https://www.podbean.com/podbean-aup (2026-03-18) | Binds listeners; personal, non-commercial use only; bars any "scraper, or offline reader" and the systematic retrieval of content to build a collection | Left out |
| RedCircle | Not read: the site answers 403 to automated clients | — | Open |

The sites of Japanese with Teppei and Noriko (which hosts its own audio), Kanami Sensei, Sumo Kaboom, New Books Network and Heritage Radio Network (Japan Eats!) show no terms for their podcasts, nor do those of Miku Real Japanese and Risu Japan (2026-12-28). **Investing in Japan is left out:** the terms of its site (https://www.yukihomes.com/terms-of-service, last updated 2026-11-24) bind everyone who uses the site, count "sound files" as content and bar every robot and "any manual process or means to monitor or copy" it; podcasts and feeds are not named. The acceptance rule is in `lab-radio.md` §3.7. It is a reading of the terms, not legal advice.

### 8.4 Open data and literature

- **Wikimedia.** Text CC BY-SA 4.0 and GFDL. Attribution is a link or an author list plus a licence notice; share-alike binds distributed modifications. Private playback for one listener is not distribution (Inferred). A credit line such as "Wikipedia: <title>, CC BY-SA 4.0" costs nothing.
- **Wikimedia client rules.** The User-Agent must carry contact information: "an email address, a website, or a wiki user". Generic agents "may be blocked". The 2026 rate table ("new in 2026 and … subject to experimentation and change"): unidentified 10 requests a minute, compliant User-Agent 200. A generic client got HTTP 429 after about 10 requests in a minute (`Retry-After` 4–7 s). Unauthenticated limits: REST API concurrency 3, under 5 req/s; Action API concurrency 1, under 5 req/s; media concurrency 2. A project URL or a wiki user name satisfies the rule; a private repository URL gives no contact (Inferred).
- **Gutenberg.** "The Project Gutenberg website is intended for human users only." Allowed: rsync mirrors, the `robot/harvest` endpoint with `wget -w 2`, and catalogue files. Outside the US: "check the laws of your country". `today.rss` lists the current day only (0 items in one fetch).
- **Aozora.** Public-domain files can be copied and redistributed freely. A translation is protected while the translator's rights live.
- **LibriVox and its audio host (terms read 2026-12-31).** Decided 2026-12-31: the two recordings of `lab-radio.md` §3.8 "Stories" may be imported once and aired on the room speaker.
  - LibriVox (https://librivox.org/pages/public-domain/): "anyone can use all our recordings however they wish"; people can "broadcast them"; "there is no need to credit LibriVox", but a credit with a link is preferred. The recordings are public domain in the USA, "but not necessarily in other countries": outside the USA the status of the work is to be checked first. It names no separate terms of use, and the Internet Archive hosts its audio files.
  - Internet Archive (https://archive.org/about/terms, terms of 31 December 2014, read in a copy archived 2024-01-01, because the live page gives no text without JavaScript): access is "granted for scholarship and research purposes only"; use is "limited to noninfringing or fair use under copyright law"; "If a Creative Commons or other license has been declared for particular material … you may use the content according to the terms and conditions of the applicable license". No clause on automated download.
  - Reading (Inferred, not legal advice): LibriVox declares its recordings public domain, so the last clause covers the use, and the clause on scholarship and research does not stop it. Before the first import the live terms page is read in a browser, and each of the two items is checked for its declared release (done, next point). The author of the stories died in 1943, so the EU term of the texts ended with 2013.
  - Before the first import (checked 2026-12-31): the live terms page has the text and the date of the archived copy. Declared release in the metadata of each item (`https://archive.org/metadata/<item>`): Public Domain Mark 1.0 for 6653 (`yonen_dowa1_um_librivox`), CC0 1.0 for 6553 (`gongitsune_um_librivox`). `robots.txt` of `archive.org` closes `/control/` and `/report/` only. A download address there answers 302 to a storage host with another name, which has no robots.txt (404); the story list therefore names the final address. ごん狐 (6553) is six files, one for each chapter (1 min 21 s to 5 min 15 s), not one recording.
- **EU term (Inferred, not legal advice).** Life plus 70 years. A translation is free in the EU only if the author and the translator both died by 1955. Of the 136 Aozora English-literature works that are public domain in Japan, **80 pass**, 1 has an anonymous author, and 1 fails (Lord Dunsany, died 1957-10-25).
- **Rule of the shorter term.** Directive 2006/116/EC Article 7(1): for a work whose country of origin is a third country and whose author is not an EU national, the EU term ends when the term in the country of origin ends. So the 53 translations with translators who died in 1956 or later, which are public domain in Japan, are probably free in the EU too (Inferred; national application not read). The radio does not use this rule: since 2026-12-31 `lab-radio.md` §3.2 asks for 70 years after the death of author and translator. Translator death years in that group: 1956 (2), 1957 (30), 1960 (4), 1962 (15), 1966 (2).
- **EU private copy and text-and-data mining.** EU national law applies to copies made in the lab, alongside site terms. An AI-agent block in robots.txt may count as a machine-readable reservation against text-and-data mining (Inferred, not researched).

Corrected: "82 pass" was the translator-only count. With the author test, 80 pass.

Corrected: "53 works are public domain in Japan but not yet in the EU" is probably wrong for most of them, because of the rule of the shorter term.

### 8.5 Voice and model licences

| Item | Licence |
|---|---|
| Kokoro-82M weights and voice files | Apache-2.0 for the whole repository `hexgrad/Kokoro-82M`, which holds the weights and the `voices/` folder (card read 2026-12-12). Training audio includes Koniwa `tnc` (CC BY 3.0) and SIWIS (CC BY 4.0); `jf_alpha` data not named. Credit names Kokoro. |
| sherpa-onnx (software) | Apache-2.0 |
| `com.github.csukuangfj.piper.phonemize` 1.6.1 (NuGet), the English G2P of sherpa-onnx 2.x in .NET | **GPL-3.0-or-later** (nuspec `license` expression, read 2026-12-12); C# bindings of piper-phonemize, which is based on espeak-ng |
| `espeak-ng-data` | **GPL-3.0**. The sherpa-onnx model archives that need it carry it inside, and (internal lab note) carry no copy of the GPL text. |
| moonshine-voice assets (`moonshine-ai/moonshine-voice-assets`, card read 2026-12-12) | `license: other` ("mixed"). English STT models MIT. The upstream `LICENSE` makes all streaming models MIT; only the legacy non-streaming Japanese Base and Tiny models stay under the non-commercial Moonshine Community Licence (a use restriction if that path is used). TTS voices and G2P data follow their upstreams (Kokoro, Piper, per-language dictionary sources). The Japanese G2P dictionary source is not read. Internal lab note: the library prints a Community Licence warning at load. |
| Supertonic 3 | OpenRAIL-M (use restrictions pass on with redistribution) |
| `ja_JP-hi_fi_captain` | CC BY-NC-SA 4.0 |
| VOICEVOX VVM, Tsukuyomi-chan | Credit required; per-voice rules; Tsukuyomi-chan bans political advocacy |
| Nitech HTS voice | CC BY 3.0 |
| moonshine-voice (library) | Code MIT; the bundled ONNX Runtime carries no licence file in the wheel |
| HY-MT1.5 | Not licensed in the EU, UK or South Korea |
| NLLB-200 | CC-BY-NC-4.0 |

**Implication for the design:** feeds from publishers that keep personal use and do not bar AI rewrite remain (Mainichi, nippon.com, NHK RSS, BBC with care); open sources (kantei, JMA, Wikimedia, Tatoeba, SNOW) need credit lines on the page. The licence stack on air (PDL1.0 note, voice credits) must be designed, not added later. **The English TTS path has GPL-3.0 parts** (the G2P package and `espeak-ng-data`); this obliges on distribution of binaries or the data, not on running them or on the audio they make (decision in the idea document, section 3).

### 8.6 Fetch etiquette (G1 terms readings, 2026-12-13)

The terms of the v1 sources are silent or vague on automated fetching and AI, and allow personal, non-commercial use (§8.1). The radio therefore fetches under rules it sets itself. This section holds the evidence for those rules and the proposed rules. The decision row is in `lab-radio.md` §3.2.

**Evidence (primary sources)**

- RFC 9309 (robots.txt), §1: the rules are "requested" of crawlers, "automated clients" that traverse links; "These rules are not a form of access authorization." §2.4: do not use a cached copy for more than 24 hours, unless the file is unreachable. §2.3.1.3: a 4xx reply means "unavailable", and the crawler may access anything. §2.3.1.4: a 5xx or network failure means "unreachable", and the crawler must assume complete disallow. No `Crawl-delay` in the RFC. (Read)
- Google crawler robots.txt specification (https://developers.google.com/crawling/docs/robots-txt/robots-txt-spec, fetched 2026-12-19): a 4xx reply other than 429 counts as no robots.txt, so no crawl restrictions; 429 counts with 5xx as a server error; on a server error Google stops crawling for 12 h while it retries robots.txt, then uses the last good copy for up to 30 days, and with no copy it stops; after about 30 days of errors it treats a host that is otherwise available as having no robots.txt; on a timeout or network error it stops crawling and generally does not use a cached copy; it follows at least 5 redirect hops for robots.txt, then treats the file as a 404; it caches robots.txt for up to 24 h, longer while a refresh fails; it processes a 2xx reply as the server sent it; it reads at most 500 KiB of robots.txt and ignores content after that; it ignores `crawl-delay`. (Read)
- RFC 9110: §10.1.5 a sender "MUST NOT generate advertising or other nonessential information within the product identifier"; `User-Agent = product *( RWS ( product / comment ) )`; §10.2.3 `Retry-After` is an HTTP-date or a non-negative number of seconds. RFC 6585 §4: 429 "MAY include a Retry-After header". (Read)
- RFC 9111 §4.2.1: `max-age` takes precedence over `Expires`. §5.2.2.4: `no-cache` means revalidate before reuse. §5.2.2.2: `must-revalidate` bars serving a stale copy without validation. (Read)
- Wikimedia User-Agent policy: `<client name>/<version> (<contact information>)`; contact may be a URL; automated agents should contain "bot"; generic strings (`curl`, `python-requests`) may be blocked. (Read)
- RSS 2.0 specification: `ttl` is "a number of minutes that indicates how long a channel can be cached before refreshing from the source"; `skipHours` (GMT) and `skipDays`: aggregators "may" skip. RSS Profile: `ttl` is a publisher's suggestion; most aggregators poll about hourly; no tested aggregator treats it as a minimum. (Read)
- RSS 1.0 syndication module: `updatePeriod` is hourly, daily, weekly, monthly or yearly (default daily); `updateFrequency` is a positive integer (default 1). (Read)
- Feed caching guide (ctrl.blog, "Best practices for syndication feed caching"): replay `ETag` and `Last-Modified`; treat 2xx and 304 as success; send `Accept-Encoding: gzip`; follow `Cache-Control: max-age` or `Expires` for the next pull; 301 and 308 mean update the stored feed URL after checking the new feed; spread refreshes to avoid bursts. Without server hints, use a fixed schedule. (Stated)

**What robots.txt means for the radio**

- Mainichi (no `*` group; named AI tokens only), NHK, nippon.com, BBC feed host and Japan Forward: the `*` group, where present, does not disallow the feed paths. (Read 2026-12-13; no host sets `Crawl-delay`.)
- Mainichi and NHK disallow `ChatGPT-User`, `Claude-User` and similar user-triggered agent tokens (§8.2). The radio is a single-user feed reader. It is not one of the listed crawlers, and it does not use any listed token. Its code, not the LLM, fetches, on a schedule, only an offered feed and its enclosures. Feed text reaches a local LLM only.
- Position taken: identify honestly with its own token; never use a browser or listed-agent string; read robots.txt daily and obey the `*` group and its own token's group; fetch nothing but feeds and enclosures; keep content private and unredistributed. Decided 2026-12-13 for a private feed reader, on five commitments (idea document §3.2, "Fetch etiquette"; §13, question 28).

**Measured on 2026-12-13** (one request per feed with `LabRadio/0.1 (research; private, non-commercial)`, `Accept-Encoding: gzip`, then one conditional request with the returned validators; headers only, no item text saved; robots.txt read once per host)

| Feed | Status; type | ETag / Last-Modified | Cache-Control | gzip | Conditional | `ttl` / `syn` | Items; span |
|---|---|---|---|---|---|---|---|
| nippon.com | 200; `text/xml` | none / none | `max-age=0, private, must-revalidate` | yes | no validators, 200 again | none | 20; 16 days, 06:00 JST |
| Mainichi | 200; `text/html` | none / none | `no-cache` | yes | no validators, 200 again | none (RSS 1.0, no `syn`) | 20; 11.5 h |
| NHK podcast | 200; `application/xml` | both | `max-age=60` | yes | **304** | none | 1; hourly |
| BBC Asia | 200; `text/xml` | none / none | `public, max-age=3`, `Expires` +3 s | yes | no validators, 200 again | `ttl` 15 | 17; 3.4 days |
| Japan Forward | 200; `application/rss+xml` | both | none | no | **304** | `syn` hourly, 1 | 12; 3.1 days |

No response carried `Retry-After`, a redirect or `Content-Encoding` other than gzip. Three of five feeds give no validators, so each poll costs a full body (12 to 14 KB, 3.4 to 3.7 KB gzipped). Mainichi serves RSS 1.0 as `text/html`: the parser must not trust the type. (Read)

**Derived rules (Inferred from the evidence above)**

- Interval floor = the largest of 30 minutes, the feed's `ttl`, and its `syn` period divided by frequency. A `Cache-Control` of 60 seconds or less is not used as an interval. Fetch for need (one programme a day), not for completeness, and never below the floor. Decided intervals: Mainichi 180 min (its cap fills in about 12 h); nippon.com 720 min (1.25 items a day); BBC Asia and Japan Forward 360 min; the NHK podcast feed once, at preparation time. (Superseded: the NHK podcast feed is a daily source feed, lab-radio.md 2.8.0.)
- Add random jitter of ±10 % to each wait and a random start offset. One request at a time per host.
- Send validators when held; accept 304, and compare a hash of the body when there are none. Always `Accept-Encoding: gzip`.
- On 429 or 503: wait the `Retry-After` value (cap 24 h). Without it: double the interval, with jitter, up to 24 h; reset after one success. On 403 or 451: stop that source and log it; restart only by a configuration change.
- Redirects (a proposal; the specification decides): 301 and 308: log the new URL, do not change configuration. 302 and 307: follow, do not store. At most 3 hops; stop on a change of host.
- A daily cap of 20 requests per host. Planned requests a day, robots.txt included: Mainichi 9, nippon.com 3, BBC Asia 5 and Japan Forward 5 (both after v1), NHK 3 (feed, robots.txt, one enclosure).
- An enclosure: HTTPS, `audio/*`, host from the feed's configuration, at most once per URL, sequential, only the episode that airs, with a size cap set in the specification (the sample episode is 5.3 MB for 11 minutes); resume with `Range` and `If-Range` only for a partial file that has an `ETag`. Redirect handling is also set in the specification. (Resume superseded: lab-radio.md §5.2, one try per URL, `.part` files deleted at start-up.)
- Tatoeba downloads: official download files only, at most weekly, conditional, one at a time. (Inferred, not measured)
- The User-Agent: `LabRadio/<version> (+<info-url>)`. The URL comes from configuration at deploy. No name, handle or e-mail address.

## 9. MAF .NET patterns for domain agents

All facts in this section were Read in `microsoft/agent-framework` at `b9385bb77` unless marked. Paths are relative to `dotnet/src/` unless they start with `dotnet/samples/` or `samples/`.

### 9.1 Packages (NuGet, Read 2026-12-12)

| Package | Version |
|---|---|
| `Microsoft.Agents.AI.Workflows` | 1.29.0 (GA) |
| `Microsoft.Agents.AI.Workflows.Declarative` | 1.29.0 (stable since 2026-06-02, #6254) |
| `Microsoft.Agents.AI.A2A` | 1.29.0-rc1 |
| `Microsoft.Agents.AI.Hosting.A2A.AspNetCore` | 1.29.0-preview.261207.1 |
| `Microsoft.Agents.AI.Mcp` | 1.29.0-alpha.261207.1 |
| `A2A` | 1.0.0-preview4 |
| `ModelContextProtocol` | 2.4.1 (MAF pins 2.4.0 and `ModelContextProtocol.Extensions.Tasks` 2.4.0, `dotnet/Directory.Packages.props:134-135`) |
| `Microsoft.Agents.AI.DurableTask`, `Microsoft.Agents.AI.Hosting.AzureFunctions` | 1.16.1, published 2026-12-05 |
| `System.Text.Json` | MAF A2A hosting pulls 11.0.0, which has two high-severity advisories (GHSA-jhxf-6qff-p2jg, GHSA-mr7c-36pq-2g89); NuGet audit (NU1903) fails the build. 11.0.1 as a central transitive pin builds clean (Measured, G4) |

### 9.2 Executors and agents

- An `Executor` is a code node with typed handlers (`Executor<TInput>`, `Executor<TInput, TOutput>`, `Microsoft.Agents.AI.Workflows/Executor.cs:415`, `:440`). Delegates bind with `BindAsExecutor(id)` (`ExecutorBindingExtensions.cs:191-416`).
- An `AIAgent` binds with `agent.BindAsExecutor(AIAgentHostOptions?)` or `BindAsExecutor(bool emitEvents)` (`ExecutorBindingExtensions.cs:424`, `:433`; shipped in 1.29.0).
- An agent executor speaks the chat protocol: `ChatMessage`, `IEnumerable<ChatMessage>`, `ChatMessage[]`, `string` (when `StringMessageChatRole` is set) and `TurnToken` (`ChatProtocolExecutor.cs:76-88`). `AIAgentHostExecutor` sets `StringMessageChatRole = ChatRole.User` by default (`Specialized/AIAgentHostExecutor.cs:37-41`). When the agent is the start executor, the run sends the `TurnToken` itself (`InProc/InProcessExecutionEnvironment.cs:158-161`).
- Corrected: "adapter executors at every agent edge" overstates the cost. An inbound adapter is needed only mid-graph, and only for the token. The outbound side still needs one: the agent emits `List<ChatMessage>` and then a `TurnToken`. The sample `dotnet/samples/03-workflows/_StartHere/06_MixedWorkflowAgentsAndExecutors` shows adapters.
- `AIAgentHostExecutor` keeps **one session for the executor's life** (`_session ??=`, `Specialized/AIAgentHostExecutor.cs:140-141`). Five per-item calls to one in-process agent grow its context five times (Inferred).
- A remote `A2AAgent` (sealed subclass of `AIAgent`, `Microsoft.Agents.AI.A2A/A2AAgent.cs:29`) can be bound as an executor on the code path: the host executor only calls `CreateSessionAsync`, `RunAsync`/`RunStreamingAsync` and `SerializeSessionAsync`. **Run in G4** (a typed executor holding the `A2AAgent`, 10 of 10 calls; §9.5). The alternative is a typed `Executor<SpeakRequest, SpeakResult>` that holds the `A2AAgent` and calls `RunAsync`; it keeps typed edges and one place for envelope, timeout, retry and idempotency key (Inferred).
- A workflow nests as an executor with `workflow.BindAsExecutor(id)` (`ExecutorBindingExtensions.cs:178`), with typed input and output, checkpointing and no chat protocol.
- A custom `AIAgent` subclass (`dotnet/samples/02-agents/AgentProviders/custom/Agent_With_CustomImplementation`) puts code in `RunCoreAsync` behind the agent contract. Measured (G4): behind A2A the MAF handler calls `RunCoreStreamingAsync` for every message, `message:send` included, so the agent's code must run behind both methods.

### 9.3 `AsAIAgent` (workflow as agent)

- `workflow.AsAIAgent(id, name, description, executionEnvironment, includeExceptionDetails, includeWorkflowOutputsInResponse)` is shipped (`WorkflowHostingExtensions.cs:31-41`). The `WorkflowAgentOptions` overload is `[Experimental]` `MAAI001` (`:50-51`). The host-builder `AddWorkflow(...).AddAsAIAgent()` is also `MAAI001` (`Microsoft.Agents.AI.Hosting/WorkflowHostBuilderExtensions.cs:26`).
- **Input rule.** `WorkflowHostAgent.RunCoreAsync` calls `ValidateWorkflowAsync`, which calls `protocol.ThrowIfNotChatProtocol(allowCatchAll: true)` (`WorkflowHostAgent.cs:124-128`, `:127`, `:170`). The start executor must accept both `IEnumerable<ChatMessage>` and `TurnToken`, or everything (`ChatProtocol.cs:27-54`). The failure is an `InvalidOperationException` on the **first run**, not at build time (the constructor only starts the describe task, `WorkflowHostAgent.cs:51`). The one shipped code-only sample puts `CountdownStartExecutor : ChatProtocolExecutor` in front and parses `int.Parse(messages.Single().Text)` (`dotnet/samples/04-hosting/FoundryHostedAgents/responses/Hosted-Workflow-Resilient-Long-Running/Program.cs:103-120`).
- **Output rule.** `WorkflowSession` forwards a `WorkflowOutputEvent` only when `output.Data` is `string`, `AIContent`, `IEnumerable<AIContent>`, `ChatMessage` or `IEnumerable<ChatMessage>`. Any other type (a `SpeakResult` record) becomes an empty observability update (`WorkflowSession.cs:729-751`). Output is forwarded only from a declared output source (`WithOutputFrom`) or when `includeWorkflowOutputsInResponse` is true (`:754-760`). A `ChatMessage` output from a terminal executor with the flag false yields nothing (`:762`).
- The A2A handler then sends "an empty message … when the agent produces no messages" (`Microsoft.Agents.AI.Hosting.A2A/A2AAgentHandler.cs`). A wrong output type is a silent empty reply over A2A (Inferred).
- `WorkflowHostAgent.RunCoreAsync` ignores `options` (`WorkflowHostAgent.cs:163-187`), so A2A metadata never reaches a workflow executor.

Corrected: V5 (workflow per domain, published as an agent) fails at run time. A typed workflow throws on its first run through `AsAIAgent`, and typed outputs are not forwarded as content (an empty update keeps the event in `RawRepresentation`; lost over A2A).

### 9.4 `AsAIFunction` (agent as tool)

- `AIAgent.AsAIFunction(AIFunctionFactoryOptions?, AgentSession?)` wraps an agent as one tool with one `string query` parameter and returns **`response.Text` only**. Without a session, each call gets a new session (`Microsoft.Agents.AI/AgentExtensions.cs:69-95`). Audio cannot come back this way (Inferred, `:83-84`).
- Samples: local agent as tool (`dotnet/samples/02-agents/Agents/Agent_Step09_AsFunctionTool`); remote A2A agent as tool (`dotnet/samples/02-agents/A2A/A2AAgent_AsFunctionTool`); one tool per A2A skill (`dotnet/samples/02-agents/A2A/A2AAgent_Skills`).
- A2A skills are card metadata, not routable operations: "All generated tools invoke the same A2A agent … they do not invoke separate skill-specific endpoints" (`A2AAgent_Skills/README.md`). A code-only host with several skills must dispatch from message content.
- Learn: agent-as-tools routing is model-driven and "can be unpredictable"; the outer agent sees only the inner agent's final text; "If your agents all live in the same process … agents as tools is simpler … A2A adds value when you cross a process, service, or organizational boundary."

### 9.5 A2A server and client

| Side | Fact | Source |
|---|---|---|
| Client | Streaming through `SendStreamingMessageAsync` | `Microsoft.Agents.AI.A2A/A2AAgent.cs:142-163` |
| Client | Background responses: `AllowBackgroundResponses = true` sets `ReturnImmediately` (needs an explicit session); a task in `Submitted`/`Working` gives a `ContinuationToken`; passing it back calls `GetTaskAsync` | `A2AAgent.cs:104-117`, `:232-234`, `:390-394`; sample `A2AAgent_PollingForTaskCompletion` |
| Client | Stream reconnection through `SubscribeToTaskAsync`, fallback to `GetTaskAsync` | `A2AAgent.cs:151-153`, `:247-293`; sample `A2AAgent_StreamReconnection` |
| Client | `input-required`: the next message links to the waiting `TaskId` | `A2AAgent.cs:358-371`; `Extensions/AgentTaskStatusExtensions.cs:29` |
| Client | No push-notification code in the client or hosting packages | `git grep -i pushnotif` |
| Client | The card's `http` interface URLs are filtered out unless `A2AAgentOptions.AllowAgentCardHostsInsecureHttp` (default false); the card fetch itself is not filtered, and bearer auth is separate; `allowedHosts` on `GetAIAgentAsync`/`AsAIAgent` | `A2AAgentOptions.cs:43` (`[Experimental]` MAAI001); the HTTPS filter is MAF's `Extensions/AgentCardExtensions.cs:208-210`, and `new A2AAgent(IA2AClient)` bypasses it; `Extensions/A2ACardResolverExtensions.cs:34,65,99` |
| Client | `AgentRunOptions.AdditionalProperties` travel as A2A metadata; the server handler passes them back into `AdditionalProperties` | `A2AAgent.cs` (`ToA2AMetadata`); `A2AAgentHandler.cs` (`CreateRunOptions`) |
| Client | Binary: A2A v1 has no `FilePart`; `Part.FromRaw(bytes, mediaType)` ↔ `DataContent`, `Part.FromUrl` ↔ `UriContent`. The SDK mapping (`ToPart`, a2aproject/a2a-dotnet `src/A2A/Extensions/AIContentExtensions.cs`) covers Text, Uri and Data only: JSON media types round-trip as `DataContent` `application/json`; **`ErrorContent` has no mapping and is dropped** (MAF drops null parts: `Hosting.A2A/Converters/MessageConverter.cs:43-46`); `ResponseFormat` is not transmitted. | `dotnet/tests/Microsoft.Agents.AI.A2A.UnitTests/Extensions/AgentTaskStatusExtensionsTests.cs:149-195` |
| Server | `MapA2AHttpJson` and `MapA2AJsonRpc` map endpoints and do **not** serve a card. Cards are hand-built and served with `MapWellKnownAgentCard` from the A2A SDK. `MapWellKnownAgentCard(card, path)` serves `{path}/.well-known/agent-card.json`, so one host can serve several agents, each with its own path and card (path overload: `a2aproject/a2a-dotnet` at `v1.0.0-preview4`, `src/A2A.AspNetCore/A2AEndpointRouteBuilderExtensions.cs:134-166`, the version MAF pins). At the tag the MAF samples call it only with one argument (`A2AServer/Program.cs:85`); `AgentWebChat` serves several agents on one host through `MapA2AHttpJson` paths only. `A2ACardResolver` takes the card path. | `Microsoft.Agents.AI.Hosting.A2A.AspNetCore/A2AEndpointRouteBuilderExtensions.cs:34-160`; `dotnet/samples/05-end-to-end/A2AClientServer/A2AServer/Program.cs:50-85` |
| Server | **Default server is message-only.** `AddA2AServer` builds `MessageOnlyA2AServer(new A2AAgentHandler(..., AgentRunMode.ReturnMessage))` with `NoopAgentSessionStore`. It rejects get, list, cancel and subscribe on tasks. | `Microsoft.Agents.AI.Hosting.A2A/A2AServerServiceCollectionExtensions.cs:31-39`, `:176-192`; `MessageOnlyA2AServer.cs` |
| Server | Tasks need a custom keyed `IAgentHandler`, then a keyed `ITaskStore` or `InMemoryTaskStore`. `A2AAgentHandler` and `AgentRunMode` are `internal`. Learn: "Task support in A2A hosting is postponed." | `:194-205`; `A2AAgentHandler.cs:21`; `AgentRunMode.cs:14` |
| Server | The server never emits `input-required` (only submit, working, complete, fail) | `A2AAgentHandler.cs:244-423` |
| Server | `A2AServerServiceCollectionExtensions` is class-level `[Experimental]`; the `IAgentHostBuilder` overload is `MAAI001`. Corrected (G4): a host that calls `AddA2AServer` with the plain overload builds with no suppression; only client code that sets `AllowAgentCardHostsInsecureHttp` needs `MAAI001`, and `new A2AAgent(IA2AClient)` needs none. | `A2AServerServiceCollectionExtensions.cs:19`, `:55` |
| Sample | A concurrent workflow of three LLM agents is hosted over A2A with `AsAIAgent`, `AddA2AServer`, `MapA2AHttpJson` | `dotnet/samples/05-end-to-end/AgentWebChat/AgentWebChat.AgentHost/Program.cs:77-109`, `:185-204` |
| Sample | **No sample binds a remote A2A agent inside a workflow**, and no sample hosts a code-only workflow over A2A | `git grep` over samples and tests |

**Measured (G4, 2026-12-13, workstation, two processes, MAF 1.29.0):** 8 of 8 cases passed, 28 of 28 tests in each of 3 runs (`docs/experiments/2026-12-13-g4-a2a-typed-calls.md`).

- Request metadata (`AdditionalProperties`) arrives; reply metadata does not.
- A JSON `DataContent` round-trips by value, not by bytes (a re-serialized form arrives), so a key that hashes content hashes a canonical typed record, never received bytes.
- `ErrorContent` is dropped, as the source reading predicted; the typed envelope `error` arrives.
- A card fetch that gets 401 surfaces as `A2AException` (InternalError).
- A client timeout surfaces as an `OperationCanceledException` while the run's token is not cancelled.
- Bearer auth over plain HTTP works off `localhost` on one machine; one trace spans the hop (W3C `traceparent`).

Corrected: "Learn contradicts the source" on the A2A hosting table is half stale. The Learn index holds two versions: one with `InMemoryAgentSessionStore` and `AgentRunMode.DisallowBackground` (wrong) and one with the internal message-only handler and `NoopAgentSessionStore` (matches the source).

Timing (Inferred): at RTF 0.48–1.27, one minute of bulletin in one call is 30–75 s of open HTTP request with no task to poll, close to the default `HttpClient` timeout of 100 s, which is configurable (pass an own `HttpClient`). Per-sentence calls are chosen for restart granularity; the English input limit is not measured.

### 9.6 Orchestrators

| Builder | Who picks the next step | Remote A2A participants | Status |
|---|---|---|---|
| `BuildSequential` | Code | Yes (Inferred from signature) | GA |
| `BuildConcurrent` | Code, aggregator function | Yes (Inferred) | GA |
| `CreateGroupChatBuilderWith` | `GroupChatManager`: `RoundRobinGroupChatManager` is code; a custom manager overrides `SelectNextAgentAsync`/`ShouldTerminateAsync` and can be code or an LLM. Default `MaximumIterationCount` 40 (`GroupChatManager.cs:16-90`). Sample with a code manager: `dotnet/samples/03-workflows/Agents/GroupChatToolApproval`. | Yes, as participants (Inferred) | GA |
| `CreateHandoffBuilderWith` | The current agent, through injected `handoff_to_<agentId>` tools passed in `ChatClientAgentRunOptions` (`Specialized/HandoffAgentExecutor.cs:245-270`), which `A2AAgent` ignores. Learn: "Handoff orchestration only supports `Agent` and the agents must support local tools execution." | A remote agent cannot hand off onward; as a target: Open | GA |
| `CreateMagenticBuilderWith` | A manager LLM that plans, writes a JSON progress ledger each round, and retries up to `MaxProgressLedgerRetryCount` then fails (`Specialized/Magentic/MagenticManager.cs:66-105`). No tool calls on the manager (`MagenticWorkflowBuilder.cs:27-28`). `RequirePlanSignoff` defaults to true (`:79-83`). | Yes, as participants (Inferred) | Builder GA; `WithResponseLanguage`, `WithPromptOverrides`, `MagenticPromptOverrides`, `MagenticDefaultPrompts` are `MAAI001` |

- `WorkflowBuilder.AddSwitch` gives code routing on a value (sample `dotnet/samples/03-workflows/ConditionalEdges/02_SwitchCase`).
- Corrected: "Magentic is the only built-in manager that only delegates" is false. `RoundRobinGroupChatManager` and code-written `GroupChatManager`s are model-free delegating orchestrators. They fit poorly here, because participants must be chat agents.
- Learn on Magentic: "it is untested how well the Magentic orchestration will perform outside of the original Magentic-One design". Azure Architecture Center: Magentic "Slow to converge. Stalls on ambiguous goals."; handoff "Infinite handoff loops. Unpredictable routing paths."
- Learn MAUI on-device page: sequential, concurrent and group chat "Supported"; handoff "Not supported. Route requests instead."; Magentic "Not recommended" (each call carries task, plan and conversation; the manager "needs strong reasoning"). Its line "Magentic is also experimental" is stale for the builder. Advice: one small task per agent; separate tool-calling agents from writing agents; "let a small classifier agent return a category with structured output, and then use `AddSwitch`".
- Foundry Local: `tool_choice` "required" is "best-effort (tool call could be ignored by smaller models)". Learn overview: "If you can write a function to handle the task, do that instead of using an AI agent." No MAF doc gives a tool-calling success rate for any small model.
- Internal lab measurement: FunctionGemma routed 44 of 46 correctly with 0 of 91 false calls. No E4B tool-call run exists on the GPU board.

### 9.7 MCP

- Consume: `McpClient.CreateAsync(new StdioClientTransport(...))`, `ListToolsAsync()`; MCP client tools are `AIFunction`s (`dotnet/samples/02-agents/ModelContextProtocol/Agent_MCP_Server`).
- Expose an agent: `McpServerTool.Create(agent.AsAIFunction())` with `AddMcpServer().WithStdioServerTransport()` (`dotnet/samples/02-agents/Agents/Agent_Step07_AsMcpTool`). Deterministic tools need no MAF (Inferred).
- Expose over the LAN: `AddMcpServer().WithHttpTransport()` and `app.MapMcp()` (Streamable HTTP). `MapMcp` returns an `IEndpointConventionBuilder`, so `.RequireAuthorization()` applies; the SDK sample `ProtectedMcpServer` uses JWT bearer. In 2.x the HTTP session mode defaults to stateless: no elicitation and no server-to-client requests (modelcontextprotocol/csharp-sdk v2.4.1, `HttpMcpServerBuilderExtensions.cs`, `McpEndpointRouteBuilderExtensions.cs`, `HttpServerSessionMode.cs`).
- `Microsoft.Agents.AI.Mcp` (alpha) adds `ListAgentToolsWithTasksAsync(McpTaskOptions?)`, which drives the MCP Tasks extension (SEP-2663, spec 2026-07-28) with `tasks/get` polling and `tasks/cancel` (`McpClientTaskExtensions.cs:39`), and an MCP skills source (`UseMcpSkills`, `Skills/AgentSkillsProviderBuilderMcpExtensions.cs:67`).
- "MCP for deterministic capabilities, A2A for agents" is the project's own split. It is consistent with Learn: MCP suits "control of the reasoning" by one orchestrator; A2A suits agents that "are or must be opaque to each other". Learn maps A2A `input-required` to MCP elicitation.

**Client and tools between two programs** (M11, `ModelContextProtocol` 2.4.0: `.AspNetCore` with stateless Streamable HTTP in the server, `McpClient` of `.Core` in the client; 2026-12-30). Measured on the workstation (Internal lab measurement), unless marked:

| Question | Result |
|---|---|
| Cost of a poll every 500 ms, both programs warm | in 60 s 172 ms of processor time in the client and 234 ms in the server; without calls 94 and 62 ms |
| Time of one call | median 0.5 ms, highest 2.9 ms in 1,000 |
| Restart of the server | calls fail with `HttpRequestException` while it is down; the same client then works again at once. A first connection to a server that is down fails, so the client tries again |
| A call that hangs | the token of the caller ends it, and the client stays usable, also after 100 of them. `HttpClient.Timeout` does not end a reply whose body never comes, so each call needs a token |
| A level of -1 or 101 with `[Range(0, 100)]` on the parameter | accepted: the package only publishes the range, so the tool checks it in code. A value of a wrong type gives a general error text of the package, but the text `"50"` counts as 50, so the tool takes the JSON value itself |
| No token, a wrong one, the token in the URL | 401 for each |
| New files in the client program | `ModelContextProtocol.Core` and `Microsoft.Extensions.AI.Abstractions` 10.11.0 (MIT) |
| Pushed changes through `subscriptions/listen` | works, but a listen request ends with the server and must be opened again, so a client also needs the poll |

- Inferred: one long-lived client that polls is enough for one button.

### 9.8 Scheduling, state, Durable and declarative

- No scheduler, timer, cron or `BackgroundService` exists in MAF .NET `dotnet/src`. The only `IHostedService` is Foundry-specific. `LoopAgent` is a loop, not a timer. Scheduling sits outside MAF (an `IHostedService`/`PeriodicTimer` or a systemd timer, Inferred).
- `AgentSession` carries `AgentSessionStateBag` and serializes; `A2AAgent` serializes context id and task id (`A2AAgent.cs:80-94`). `ChatHistoryProvider` implementations: in-memory, Cosmos, Valkey. `AIContextProvider` injects context per run; `FileMemoryProvider` and `ChatHistoryMemoryProvider` ship.
- `AgentSessionStore` is `MAAI001`; implementations: `InMemoryAgentSessionStore`, `NoopAgentSessionStore`, `AzureBlobAgentSessionStore` (and a Foundry store). **No file-based store ships.**
- Workflow state: `FileSystemJsonCheckpointStore`, resumed through `InProcessExecution`. A resumed step can run again: "Checkpoint recovery and stream replay do not undo effects already performed by downstream services." Side effects (synthesis, playout) need idempotency keys (Inferred).
- "Return existing and historic outputs" is not a MAF feature. It is the host's own store, exposed as tools (Inferred).
- **Durable** agents and workflows moved out of the repo on 2026-08-03 (#7465, commit `43309018b`) to `microsoft/agent-framework-durable-extension`. The backend is the Durable Task Scheduler, local emulator (`mcr.microsoft.com/dts/dts-emulator:latest`) or Azure. linux-arm64 for the emulator: Open.
- **Declarative workflows** are GA, but the agent provider contract is `ResponseAgentProvider` ("Using other `AIAgent` or `ChatClientAgent` patterns that are not based on the Response API is currently not supported"). The only shipped provider is `FoundryAgentProvider` (preview). Whether the lab's llama-server builds serve `/v1/responses`: Open. Foundry Local 2.5+ does.

### 9.9 Observability

- No `ActivitySource` exists in the MAF A2A, A2A hosting or MCP packages (`git grep ActivitySource`). The SDKs have their own: A2A SDK `A2A` and `A2A.AspNetCore`; MCP C# SDK `Experimental.ModelContextProtocol` (ActivitySource and Meter, trace context in JSON-RPC messages, `Diagnostics.cs`). HttpClient and ASP.NET Core propagate W3C `traceparent` by default.
- Workflows has its own source (`Microsoft.Agents.AI.Workflows/Observability/WorkflowTelemetryContext.cs`). `OpenTelemetryAgent` wraps any `AIAgent`, including a workflow agent (`dotnet/samples/03-workflows/Observability/WorkflowAsAnAgent/Program.cs:85`). Wrapping the `A2AAgent` on the client and the hosted agent on the server gives a span on each side of the hop.
- `AGUI.Server` emits an `agui.run` span with `agui.thread_id` and `agui.run.outcome` (Stated, XML docs).
- The MCP C# SDK emits its own spans (see above): resolved 2026-12-12.

### 9.10 Fan-out, fan-in, failures and deadlines (Read at tag `dotnet-1.29.0`, 2026-12-12)

- Shipped edges (`PublicAPI.Shipped.txt`): `AddFanOutEdge(source, targets[, label])` and a generic overload with a target selector; `AddFanInBarrierEdge(IEnumerable<ExecutorBinding> sources, ExecutorBinding target[, label])` (the `(target, params sources)` overload is `[Obsolete]`); `AddEdge<T>` with a condition; `AddSwitch` with `AddCase<T>` and `WithDefault`; `AddChain`. There is no `AddFanInEdge`. Base types `AggregatingExecutor<TInput, TAggregate>` and `StatefulExecutor<TState>` ship.
- The fan-in barrier holds messages until every source has sent at least one, then delivers them to the target one handler call per message in the same step (`Execution/FanInEdgeRunner.cs`). The target keeps state and counts (sample `03-workflows/Concurrent/Concurrent`).
- An unhandled handler exception emits `ExecutorFailedEvent` (`Executor.cs:280`), then `WorkflowErrorEvent` (`InProc/InProcessRunner.cs:237`); the failing superstep takes no checkpoint. In the default off-thread environment the run ends. An `OperationCanceledException` thrown inside a handler also ends the run. Lockstep mode only emits the event (Read, not run).
- No per-executor timeout, deadline, timer or `TimeProvider` exists in Workflows (`git grep`, except a Magentic retry delay). Handlers get the run's `CancellationToken` only. Cancellation of a run ends it quietly, with no output.
- `CheckpointInfo` holds `SessionId` and `CheckpointId` only; no wall-clock time crosses a resume. Staleness checks belong to the host before `ResumeAsync` (`CheckpointManager.GetLatestCheckpointAsync`), or to handlers that compare a deadline in workflow state (`QueueStateUpdateAsync` / `ReadStateAsync`) with an injected `TimeProvider` (Inferred).
- Consequence (Inferred; the timeout part Measured in G4: an `HttpClient` timeout is an `OperationCanceledException` while the run's token is not cancelled): a branch that must not end the run catches its own errors and its own timeout and always sends one result; the record is one concrete type with a status, because routing is not polymorphic and checkpointed messages serialize through `PortableValue` JSON.

**Implication for the design:** in MAF, the thing that only orchestrates is a code `Workflow`, not an agent. A domain slice behind A2A must be a hand-written `AIAgent` or a chat-protocol workflow with string or `AIContent` output. **Decided:** boundary first (each slice is a separately deployable host; code does the work; a small LLM only where judgment is needed); only other agents query the source slice in v1; a fixed workflow in M1 and an LLM planner only as an experiment (now after v1, `after-v1.md`). (Superseded for v1: the source is an in-process hosted service in the director host.)

### 9.11 Overlapping runs, sub-workflows, structured output and evaluation (Read at tag `dotnet-1.29.0`, 2026-12-27)

"Run" marks what a small program against the pinned packages showed.

- **Overlapping runs.** A run owns its `Workflow` instance until it is disposed; a second run on the same instance throws `InvalidOperationException` (Run). Runs on separate instances overlap in the default environment (Run). `InProcessExecution.Concurrent` allows one shared instance when every executor comes from a factory or is declared shareable; the state of a `StatefulExecutor` belongs to the run (Run: 20 overlapping runs kept separate state).
- **Checkpoints.** The key is session id plus checkpoint id, and the host chooses the session id. `GetLatestCheckpointAsync(sessionId)` exists; nothing lists the sessions, so the host keeps its own record of unfinished runs. A finished run has a latest checkpoint too. A changed graph throws `InvalidDataException` on resume (Run). `FileSystemJsonCheckpointStore` is documented as not thread-safe.
- **Sub-workflows** (`BindAsExecutor`). Typed input and output, and a resume from JSON checkpoints, work (Run). The parent waits for all its children before the next superstep (Run), each parent checkpoint holds the checkpoint history of the child (upstream issue #9371, open), and the state of a child goes on from one input to the next (Run).
- **Structured output.** `RunAsync<T>` is stable. The pinned adapter sends `response_format` with `json_schema` (Run, against a fake server). llama-server documents this form; on the GPU board Gemma 4 kept the schema 5 of 5 times with the line "Answer with a JSON object." in the prompt, 3 of 5 without it (Internal lab measurement, 2026-12-28). The MAF A2A packages do not carry a response format, so the call belongs in the writer host.
- **Evaluation.** `LocalEvaluator`, `FunctionEvaluator` and `EvaluateAsync` are stable and need no model and no cloud service.
- **Open upstream issues to plan for:** `StateManager` is not thread-safe, so parallel branches must not write workflow state (#8627, #10848); an event stream can go silent after a long executor turn (#7694, reported on 1.13.0, not checked on 1.29.0); a failed superstep leaves pending state, so a new run starts from the checkpoint (#9922).
- **Many runs in one process.** 6,000 disposed three-step runs with checkpoints kept managed memory flat (Run; telemetry, agents and native memory not covered).

**Overlapping runs, measured again** (M11, `Microsoft.Agents.AI.Workflows` 1.29.0, one shared `CheckpointManager` over a file store unless said otherwise, 2026-12-30; Measured, Internal lab measurement):

| Case | Result |
|---|---|
| 200 pairs of overlapping runs with one shared manager, 200 with one manager each | 0 wrong outputs, 0 checkpoint files with a foreign id |
| 2,000 runs, 32 at once, one shared manager | 0 wrong outputs, 0 faults |
| One of two runs is cancelled, disposed or throws, 6 kinds, 50 pairs each | the other run: 0 wrong outputs, the same checkpoints as alone |
| Both runs of a pair ended inside an executor by dispose or cancel and resumed at once with a new manager, 2 × 100 pairs, one process | 0 wrong, 0 foreign |
| Spans, log scopes and ambient values of 200 pairs, each run opened in its own activity | 0 in the wrong trace; with both runs opened inside one activity, 28 wrong |
| The same session id used twice at once, 50 times | never refused; 50 of 50 folders held the checkpoints of both |
| A session id with `:`, on Windows | no checkpoint was written |
| `CheckpointManager.CreateInMemory()`, 5,000 runs, 32 at once | faults and wrong outputs: not safe for runs that overlap |

- Inferred: a run keeps apart from another one, but nothing in MAF guards a session id, so the host keeps the set of running ids; tests of overlapping runs use the file store.

**Implication for the design:** one run per block, started by the host, with the block id as the session id.

## 10. Human input: AG-UI, DevUI, request ports, session stores

### 10.1 AG-UI

- Hosting: `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` (**preview**), on `AGUI.Abstractions` and `AGUI.Server` 1.0.1 (`Directory.Packages.props:68-72`). MAF's own `Microsoft.Agents.AI.AGUI` package was removed; the protocol now lives in the official AG-UI C# SDK.
- `MapAGUIServer` takes any `AIAgent`, with overloads by host builder, by name and by selector (`Func<HttpContext, AIAgent?>`). The selector puts many agents behind **one** route (for example `/agui/{agent}`), with sessions partitioned by `AIAgent.Name` and one authorization policy. Not run with `A2AAgent`.
- `MapAGUIServer` throws on an empty `AIAgent.Name`; the name keys the session store. Two agents with one name share conversations.
- One app can map AG-UI and A2A for one agent; "each route must be protected on its own" (`dotnet/samples/04-hosting/README.md:50-61`).
- Trust model: `MapAGUIServer` "does not require authorization automatically"; the thread id "is treated as a chain-resume identifier, not as an authorization token"; with no `IsolationKeyProvider`, "any caller who knows a thread ID can access that persisted session".
- AG-UI is client-initiated. `MapAGUIServerCore` is one `MapPost` that returns an SSE stream for one run. An interrupt exists only inside a run a client started. AG-UI 1.0 carries an approval as `RUN_FINISHED` with an interrupt outcome, answered by a **new run** with `resume` entries (`RunFinishedInterruptOutcome`, `AGUIResume`, `RunAgentInput.Resume`).
- `MapResultAsStateSnapshot(tool)` turns a tool result inside a client-started run into a `STATE_SNAPSHOT`. It is not a push.
- Outbound approval for a hand-written agent: the converter works on `ChatResponseUpdate` content, not on the agent type (`agent.RunStreamingAsync(...).AsChatResponseUpdatesAsync().AsAGUIEventStreamAsync(ctx)`), and `AGUI.Server` lists "tool approval requests" among its mappings. Inbound resume mapping: Open (compiled code only).
- A .NET client exists: `AGUIChatClient`, then `.AsAIAgent()`; the Step04 console client handles `ToolApprovalRequestContent`.

Added 2026-12-30: a custom agent behind `MapAGUIServer`, hosting package `1.29.0-preview.261207.1`. **Measured** is an Internal lab measurement on the workstation.

- Measured: a `STATE_SNAPSHOT` is sent only when the `StateSnapshotEvent` is the raw representation of the `ChatResponseUpdate` inside the `AgentResponseUpdate`. On the outer update, or as `DataContent` without a mapping, it is dropped with no error.
- Measured: a browser reads the stream with `fetch`, `POST` and the sign-in cookie. `EventSource` sends `GET` and gets 405.
- Measured: with no `AgentSessionStore` registered, two runs with one thread id saw nothing of each other.
- Measured: a stream stayed open 28 minutes, 169 snapshots 10.00 to 10.02 s apart. Inferred: hours; no timer was found.
- Measured: a client that does not read blocks the agent in the package's write, so ending the agent's queue frees nothing (23 s); `HttpContext.Abort` frees the place at once.
- Measured: an open stream holds a stop of the host until its time limit (6 s of 6 s) unless it watches `ApplicationStopping`, and a blocked one also then. A blocked client in quiet time is cut by Kestrel's own limit (311 s). Measured 2026-12-30: a client that vanishes is given up by a Linux host after 14 min 32 s.
- Measured: a concurrency limiter holds the place of a stream as long as it is open; the place was free 4 ms after the client left.
- Measured: messages, tools and state of the client reach the agent; thread and run id come back in the first event. When the agent fails, the package sends `RUN_ERROR` and logs nothing.
- Measured: a message or tool that the package cannot convert ends in an exception that holds the client's text. Reducing the request to thread and run id in an endpoint filter prevents it.
- Measured: an unknown `charset` in a JSON content type makes the framework fail with an exception that holds it. Dropping the parameters of the content type before the routing prevents it. The media type must stay: set to `application/json` before the routing, a request of type `model/gltf+json` got 200, not 415 (measured).
- Measured: the route takes a body of up to 30,000,000 bytes unless a limit is set. A body that does not parse gets 400; in the `Development` environment its text comes back and is logged unless `RouteHandlerOptions.ThrowOnBadRequest` is false. An unknown message role is written to a Debug line of `Microsoft.AspNetCore.Http`.
- Measured: `traceparent` and `tracestate` of the client are on the request span, and the trace id and parent id of `traceparent` on each exported log line of the request, those of the routing included. Measured: run and thread id are in the package's span only when its source is subscribed.

### 10.2 Approvals and session stores

- **Approvals need a session store.** "A session store is REQUIRED for human-in-the-loop … Without a session store that server-side record is lost between requests, and every approval decision the client sends back is rejected" (`dotnet/samples/02-agents/AGUI/Step04_HumanInLoop/Server/Program.cs:15-23`). DevUI returns HTTP 400 for a `function_approval_response` with no store (`Microsoft.Agents.AI.Hosting.OpenAI/Responses/AgentResponseExecution.cs`, `ValidateSessionRequirements`).
- The pairing authority for a `ChatClientAgent` is `ApprovalResponseBindingChatClient`. It records each request in the session `StateBag` and drops any response with no recorded request. "Any recorded request left unanswered on the next run is automatically rejected", so a new chat message cancels a pending approval.
- A hand-written `AIAgent` has no such decorator. It must emit `ToolApprovalRequestContent` and record and check its own pending request. A code-only agent in an earlier lab project does this.
- The in-memory store "keeps every session for the lifetime of the process, with no size limit, expiry or eviction" and "has no atomic consume". A restart loses every pending approval.

### 10.3 DevUI

- `Microsoft.Agents.AI.DevUI` (preview) is development only. It needs `AddOpenAIResponses`/`AddOpenAIConversations` and their `Map…` endpoints. These are inbound hosting over the registered agents; the agent's own chat client to llama-server is untouched, so llama-server needs no Responses support (Inferred).
- It **lists** every keyed and default `AIAgent` and `Workflow` (`EntitiesApiExtensions.cs`), but **runs** a workflow through `workflow.AsAIAgent(name: workflow.Name)` (`ServiceCollectionsExtensions.cs:56`). A typed orchestrator appears with its graph and throws on its first run. The entity record hard-codes workflow input as `"type": "string"`.
- `OpenAIResponsesMapOptions.RunOptionsFactory` maps no request setting by default, so A2A-style `op` and `version` metadata never arrive. A developer types the JSON envelope into the chat box.
- Loopback only by default. `DevUIOptions.AllowRemoteAccess = true` turns off the loopback, host and origin checks; `AuthToken` then guards only the UI and `/v1/entities`, not `/v1/responses` and `/v1/conversations`.
- For remote agents, the shipped route is the Aspire aggregator, which needs every agent service to map OpenAI Responses **and** Conversations (a third protocol per host).

Corrected: "DevUI runs every registered `Workflow`" is wrong. It lists them all and runs only chat-protocol ones.

### 10.4 Request ports (model-free human input)

- `RequestPort.Create<TRequest, TResponse>(id)` raises `RequestInfoEvent`; the host answers with `run.SendResponseAsync(request.CreateResponse(value))` (`dotnet/samples/03-workflows/HumanInTheLoop/HumanInTheLoopBasic/Program.cs:35-75`). With a checkpoint manager, a pending request survives restore (`dotnet/samples/03-workflows/Checkpoint/CheckpointWithHumanInTheLoop`). No LLM, chat protocol, session store or AG-UI is needed.
- Through `AsAIAgent`, a pending request surfaces as the port's own `ToolApprovalRequestContent` or `FunctionCallContent`, otherwise as a synthetic `FunctionCallContent(requestId, portId, {data})` (`Microsoft.Agents.AI.Workflows/WorkflowSession.cs:391-424`; `WorkflowHostingExtensions.cs:94-101`). A returning `ToolApprovalResponseContent` or `FunctionResultContent` becomes an `ExternalResponse` (`:279-300`, `:445-475`). How an AG-UI client answers a tool call it never declared: Open.
- No hosting package handles request ports directly; the only bridge is `WorkflowHostAgent`.
- Timeouts: "Request-level timeouts, if needed, should be implemented in the workflow definition itself (e.g., using a timer racing against an external event)" (`WorkflowSession.cs:49-51`).
- `HostedWorkflowState.RunOrResumeAsync(sessionId, input)` (`[Experimental]`, `Microsoft.Agents.AI.Hosting/HostedWorkflowState.cs`) restores the head checkpoint and applies new input.

### 10.5 The display and in-house libraries

- The in-house kiosk (Avalonia, read-only NDJSON over a Unix socket) references no A2UI or AG-UI code, and it reads only the stream by design. A Unix socket is same-host only.
- The in-house A2UI/AG-UI libraries use `AGUI.Abstractions` 1.0.1, the same version as MAF. They can parse an AG-UI SSE stream but have no HTTP client and never build a `RunAgentInput`, so they cannot start a run. The bridge drops the interrupt outcome of `RUN_FINISHED`, accepts only `render_ui`/`update_surface` tool calls as v0.9 messages, and ignores `STATE_SNAPSHOT`/`STATE_DELTA`.
- A kiosk AG-UI client therefore needs four things: a sender, interrupt and resume handling, state events, and v1.0 surfaces.
- A touch display has no keyboard. Buttons fit; chat does not.

### 10.6 What the human path needs (from the reviews)

- **Status content** is undefined. At least: build and contract version; uptime; last operation, result and time; last error; store size; last successful fetch per feed; model-host health; clock-sync state; today's bulletin state (rendered, played, muted); pending questions.
- **Timeouts:** a default answer per question, an expiry (next cycle at the latest), a typed "expired" reply, and idempotent answers. The daily cycle must never wait on a person.
- **Trust rule** for the LAN, decided once: either all routes are open and bound to the LAN interface, or one shared bearer token guards every route (A2A, AG-UI, MCP, status). Superseded by the idea document §3.5, which decides a bearer token per service and a cookie sign-in for the LAN page. (Now two secrets: a control token and a LAN page token, lab-radio.md 2.8.0.)
- **Input device:** no speech-to-text runs on the boards and the touch display has no keyboard. The first human action in v1 is mute.

**Implication for the design:** human input fits a typed `RequestPort` in the code workflow, with checkpoints, plus plain status and answer routes. **Decided (idea document):** AG-UI and A2UI stay shallow; manual mute only in v1. A per-host AG-UI endpoint conflicts with that row. (The stub of M7 kept questions in memory; removed with M10, tag `m7`.)

## 11. Adversarial review outcomes

| Claim before review | Corrected claim | What changed |
|---|---|---|
| No source gives sentence-level alignment | Kantei action pages carry one JA/EN lead pair per page. SNOW and Tatoeba give aligned sentences, not news. | Kantei leads are on article pages, so they are out under RSS only. Aligned corpora became the human-made pair source. |
| Kantei EN is the official translation; same path | Labelled "Provisional translation"; JA path = EN path with `/jp/`, for `/actions/` only | Pairing code limited to actions. |
| NHK JA descriptions are one or two sentences | 63 of 110 cut with 「…」; 35 have no complete sentence | NHK feed text is not a sentence source. |
| No Japanese radio-news podcast exists | NHKラジオニュース podcast is live | Native audio about Japan exists, with no text. |
| NHK EASY is contract-bound | Two gates; text after consent; the scripted route has no permission | EASY stays out (not RSS, gated). |
| The NHK ONE FAQ quote was not re-found | It was in the saved files | — |
| Supertonic Japanese quality is unknown | Vendor CER 4.61 for Japanese | A codepoint model with no dictionary is a reading risk. |
| Kokoro Japanese needs an untested external G2P | Open upstream PR #3766; cutlet-variant point | MisakiSharp output must be compared with `tokens.txt`. |
| AI terms are "a judgement per source" | Clause-by-clause reading (§8.1) | Kyodo, Nikkei, Jiji and Asahi excluded. |
| Kantei is the only open-licence bilingual source | JMA (PDL1.0), Global Voices (CC), SNOW and Tatoeba (CC BY) | Open sources widened. |
| VOICEVOX core 0.17.2 | Core 0.17.1; the .NET wrapper is 0.17.2 | — |
| No Japanese TTS has run in the lab | Kokoro `jf_alpha` ran through libmoonshine in an earlier lab project | Engine risk withdrawn; reuse, licence review and the process rule remain. |
| Input limit is 128 characters | About 128 model units; 192 characters work; 384 fail | Cap stays at 192 characters until bisected. |
| "82 pass" the EU term | 80 pass (author and translator dead by 1955), 1 anonymous, 1 fails | — |
| 53 works PD in Japan are not PD in the EU | Probably PD under the rule of the shorter term | More literature is usable than first thought. |
| All 38 LibriVox Japanese books are originals | 37; one Nietzsche translation | — |
| Podcast cues are 3–5 s | Median about 5 s, up to 13.5 s, 45–57 % start mid-sentence | Sentence pairs from SRTs need re-segmentation. |
| 244 of 471 episodes have an SRT | Tag off June–October; one N4 episode with an SRT since June | Supply risk for synced text. |
| Lingopie is human-voiced | No evidence; homophone error in the script | — |
| 6,332 Tatoeba sentences have audio | 1,309 recordings carry a reuse licence | — |
| moonshine-voice is MIT | Code only; voice files and runtime licences not reviewed | Licence review needed. |
| 88.2 % format reliability | Fine-tuned E2B only; stock E4B 2.7 % | Model-written Japanese is unsafe for a learner. |
| Wikinews closed 2026-05-04 | Closure article datelined 2026-05-03; read-only from 2026-05-04 | — |
| V5 is the recommended domain shape | V5 fails at run time (`WorkflowHostAgent.cs:127`); typed outputs are dropped | E-A, E-B, E-C directions written. |
| Magentic is the only delegating manager; MAF has no model-free orchestrator | Code `GroupChatManager`s and `RoundRobinGroupChatManager` delegate without a model | "MAF or a swarm?" argued from the slices, not from handoff. |
| V6 puts every domain host in one process | Conflicts with the rule that libmoonshine and sherpa-onnx never share a process | The Japanese voice is the one real process boundary. |
| The kana route drops digits and names silently | The lost-span report lists each loss; the gap is "no reading", not "no signal" | The validate step can check that no span is lost. |
| No `ActivitySource` means no traces across the hop | Workflows has its own source; `OpenTelemetryAgent` wraps both sides; `AGUI.Server` emits `agui.run` | Trace kill test added. |
| DevUI runs every workflow | Lists all; runs only chat-protocol ones | DevUI only for the wording agent (superseded: no DevUI in v1). |
| Approvals work out of the box | Need a session store | Session store is a design item. |
| The kiosk needs only `STATE_SNAPSHOT` handling | Four gaps; the kiosk is a different program | — |
| AG-UI conflicts with "only agents query the source" | The conflicting row is "AG-UI and A2UI stay shallow" | — |
| AG-UI per agent means four chat UIs | The selector overload gives one route | "Not on each host" stands; "not for each agent" is not shown. |
| Does DevUI run against llama-server? | Mis-posed; Responses hosting is inbound | — |

**Implication for the design:** each review round removed at least one design-deciding error. A claim that decides a design step must be re-read in the source before use.

## 12. Directions considered, with kill tests

Directions are not ranked. Each names its cheapest kill test.

### 12.1 Japan content (Fable round 2): E1–E3

All three need the verbatim rule changed for Japanese (now Decided: only human-made Japanese on air), the "Language: English" and "Station v1" rows widened, and pre-rendered audio.

| | E1 (briefed listening) | E2 (verbatim official Japanese) | E3 (Tatoeba pairs plus English bulletin) |
|---|---|---|---|
| Heard on day 1 | A 30–40 s English briefing by an agent (three words to listen for), then a human N4 podcast episode or its first five minutes; the display shows each cue with an English line | 3–5 pairs: a JMA overview sentence or kantei feed title unchanged, spoken from kana by `jf_alpha`, then the English | An English bulletin about Japan from feed items, then five human Tatoeba sentences: Japanese recording, English in the English voice, Japanese again (the idea document sets: Japanese recording, a pause, English) |
| What M1 teaches | Workflow, one agent, structured output (cue ID → English), validate and retry | Workflow, one translation agent; code checks digits, dates, names against the kantei EN title | Unchanged from the idea document; the Japanese block is code-only in M1 |
| Hardest part | Machine-made text, cue-level timing, thin supply | Kana for names, places, dates, full-width digits; a machine voice and its pitch accent | Isolated sentences, not news |
| What could kill it | The transcript tag stays off; the Spotify clause binds; 270 characters a minute is too fast; English lines wrong too often; the kiosk has no timed-cue view | Dropped or wrong readings; dull content; the token cap on real sentences; voice-file licence | Too few of the 1,309 have English; uneven recordings; too easy or dull; CC BY-NC read as a limit on later sharing |
| Cheapest kill test | Play episode 425.2 (N4) with its SRT in a desktop player for five minutes; then give 40 cleaned cues to E4B on the GPU board and let a capable model mark wrong lines. Stop if more than about one line in five is wrong. | On the workstation, put 20 real sentences (10 JMA, 10 kantei titles) through the in-house kana annotator and count spans with no reading; render the rest once on a board; a capable model checks the kana. Stop if more than 2 of 20 lose a word or get a wrong reading. | Join the 1,309 audio IDs to `links`, download 20 files, play them in pair order from a short script on the room speaker. Stop if fewer than about 1,000 have English, or if fewer than 16 of 20 clips are complete, clearly audible, and match their English. |

Round 1 also proposed a "text first" step and a "sentence of the day". The decision "listening first, reading second; Japanese only as text on the LAN page is not enough" removed "text first". The architecture review cites the idea document as: "M1 synthesizes English only; the Japanese is human Tatoeba audio" (Stated).

### 12.2 Architecture variations: V1–V7

| | Shape | Fits the decided answers? | Main risk, after review |
|---|---|---|---|
| V1 (domain hosts, code orchestrator) | Each slice a host; MCP tools for deterministic calls; A2A where a skill needs judgment; a code `Workflow` calls both | Yes | Two protocols per host; adapters at agent edges |
| V2 (agents-as-tools orchestrator) | One LLM agent with each domain agent as an `AIFunction` | No for M1; fits M7 | Text-only returns; E4B tool calling unproven and banned in the daily path |
| V3 (MCP everything) | Each slice an MCP server; one workflow plus the writer agent | Yes | The domain "agents" are services; A2A waits until M3 |
| V4 (handoff swarm) | Agents pass control | No | Remote agents cannot hand off; small models unsupported on device |
| V5 (workflow per domain as agent) | Code-executor workflow behind `AsAIAgent` and A2A | — | **Fails at run time** (chat-protocol check) and drops typed outputs; four conversions per typed call |
| V6 (in-process first) | V1 or V5 with all hosts in one process until M3 | No | Breaks the never-same-process speech rule |
| V7 (blackboard ledger) | Hosts react to an append-only ledger; the orchestrator only schedules | Partly | Custom eventing; but it answers the open question of which scheduler leads |

### 12.3 Architecture directions: E-A, E-B, E-C

| | E-A (typed MCP services, A2A for models) | E-B (hand-written `AIAgent` per domain behind A2A) | E-C (typed sub-workflows in one process) |
|---|---|---|---|
| Shape | Each code-only slice is an MCP server with typed tools; the one A2A hop is the wording agent | Each slice is a custom `AIAgent` subclass: code in `RunCoreAsync`, envelope in the message, operation and version in A2A metadata; called from typed executors; MCP for humans and desktop clients | Each slice is a `Workflow` with a typed protocol, nested with `BindAsExecutor(id)`; cut a seam only when a fact forces one |
| M1 teaches | Workflow, agent, MCP client and server | Workflow, agent, `AIAgent` abstraction, A2A server and client | Workflows in depth, one agent |
| First A2A / first MCP (pre-recut numbers; superseded: MCP from M4 in the current plan, idea document §8) | M3 / M1 | M1 (local to local) / M4 | M3 / M4 |
| Hardest part | Agents become plain services; audio returns as a link | Contract discipline in text; no tasks, so calls stay short and idempotent; one card path per agent; experimental server APIs | Not separately deployable until a seam is cut |
| Cheapest kill test (one session, workstation) | MCP server with `speak(text)` over a fake synthesizer returning `{id, url, seconds}` (superseded: the v1 reply is `{id, seconds}`, lab-radio.md 2.8.0); call it from an executor; kill mid-run and resume. Fail if the result needs hand parsing, if resume double-calls without a key, or if no trace joins client and server. | Echo speech agent with `AddA2AServer` and an `A2AAgent` inside an executor. Check: metadata arrives in `AdditionalProperties`; a `UriContent` and a small JSON `DataContent` come back intact; a typed error travels in the envelope (`ErrorContent` has no A2A mapping, §9.5); a 90-second call survives. Superseded by kill test 1 in the idea document §9. Fail on any dropped part or an empty reply. | Typed validate → synthesize → verify sub-workflow with a reject path through `AddSwitch`, run under `InProcessExecution` with checkpoint and resume; then call `.AsAIAgent()` unchanged and run once. The expected exception measures the adapter cost. |

The E-B kill test settles the binary-part mapping, the envelope and the empty-reply question for all three.

### 12.4 Human-input directions: E-1, E-2, E-3

| | E-1 (request port, plain routes) | E-2 (desk workflow behind one AG-UI route) | E-3 (MCP desk first) |
|---|---|---|---|
| Shape | Typed `RequestPort<Question, Answer>` in the code workflow; `GET /status` and `POST /answers/{requestId}` on the director; LAN page with buttons | A separate chat-protocol workflow: text to operation (code or FunctionGemma), typed executors for `status` and `history`, an approval request port before each action; `AsAIAgent`, `MapAGUIServer` with a keyed session store | The director is an MCP server with `status`, `history`, `pending_questions`, `answer(id, choice)`; any MCP client with a capable model is the chat; the room display is a one-way stream plus buttons |
| Built when | M1: status and mute; M2: pending request survives restart (superseded: v1 questions are in memory); M4: same as MCP tools; M6: spoken questions, defaults, expiry | M1: DevUI for the wording agent only (superseded: no DevUI in v1); M4 or M6: the desk | M1: status and mute; M4: MCP tools; M6: questions |
| Hardest part | Answer after a restart; the timeout race without holding the daily run open | A session store that holds a pending workflow request across restarts; who polls for an unasked question | Nothing interactive in the room until buttons exist; questions are pull-only |
| Cheapest kill test (one session, workstation) | `HumanInTheLoopBasic` with `FileSystemJsonCheckpointStore`: run to a pending request, kill, restart, restore, answer; expiry with a default. Correction (2026-12-13): Workflows have no timer construct (§9.10), so expiry is managed by the host: a persisted deadline per request and a sweeper that sends the default (idea document §5.3 at tag `m7`; removed with M10). Fail if the request is lost, the answer needs the old process, or the timeout blocks the run. | Two executors (chat front, approval-typed request port), `AsAIAgent`, `MapAGUIServer` with `InMemoryAgentSessionStore`, the unchanged Step04 client. Fail if no approval request appears or the decision does not reach the port. Then `MapDevUI` and approve from the browser. | MCP server over fake state with the four tools: read status, list a question, answer, answer again, answer an expired one. Fail if the repeat and expired answers are not typed errors, or the model cannot do the three steps in 5 of 5 tries. |

The E-1 kill test serves all three: the pending question must survive a restart and time out cleanly. (v1 drops restart survival; see after-v1, "Persistent pending questions".)

**Implication for the design:** the cheapest kill tests run on the workstation in one session each and need no board. Run them before a direction enters a milestone.

## 13. Open research questions

Japan sources and content:

1. Answered (G2, §7.1): 1,294 have an English link, 1,253 within 20 characters. Whether the four contributors are native speakers stays open.
2. Is the JMA forecast-overview JSON a supported interface? Do feed-linked JMA XML documents stay stable?
3. Do the NHK podcast feeds and the Spotify SRT URLs stay live over weeks?
4. Do the Let's Talk in Japanese transcripts resume, and at what level?
5. Which JLPT N5/N4 word list, under which licence, can drive a code-side level filter?
6. Is Common Voice Japanese on Mozilla Data Collective, and does CoVoST 2 need an account?
7. Answered for Mainichi and the NHK podcast (G1, read by hand 2026-12-13: personal, non-commercial use; no AI clause that applies). ITmedia and MATCHA stay open.
8. Does BBC "for people" cover a private rewritten audio bulletin?
9. Should NHK be asked in writing about scheduled personal retrieval of NEWS WEB EASY? (Low priority: EASY is not RSS.)

Speech:

10. Where between 193 and 384 characters is the Kokoro input edge, and how many units does a real news sentence use?
11. What reading coverage does the kana route give on news words (names, digits, dates, full-width digits, era years)? Do digits and unknown names land in the lost-span report?
12. What is the Japanese-only RTF on the director board?
13. What are the licences of the Japanese dictionary in `moonshine-voice` and the OpenRAIL-M attachment? (Kokoro voice files and the English G2P: answered in §8.5; naist-jdic, UniDic and SudachiDict: answered in §5.6, 2026-12-12.)
14. Does MisakiSharp output only symbols that sherpa's Kokoro v1.0 `tokens.txt` accepts?
15. Can two ONNX Runtime builds coexist in one self-contained .NET host?
16. How does Supertonic 3 handle mixed-language text inside one call?

Translation:

17. What is the JA→EN quality of E4B on news-register and conversational text?
18. Is Japanese among TranslateGemma's evaluated pairs? Does llama.cpp support `plamo3`?

MAF and hosting:

19. Answered (§9.5): JSON media types round-trip as `DataContent`; `ErrorContent` has no mapping and is dropped; `ResponseFormat` is not transmitted, so the writer host enforces it (`ChatClientAgentOptions.ChatOptions.ResponseFormat`). Moot for v1: the writer returns plain text.
20. Does `A2AAgent` stream against the message-only server?
21. Does the Durable Task Scheduler emulator ship linux-arm64?
22. Do the lab's llama-server builds serve `/v1/responses`?
23. Answered (§9.9): yes; ActivitySource and Meter in `Diagnostics.cs`.
24. How does `AGUI.Server` map an inbound resume to a hand-written agent, and how does an AG-UI client answer a tool call it never declared?

Law (not researched):

25. How does the national law of the lab's EU member state apply Directive 2006/116/EC Art. 7(1), the private-copy exception and the text-and-data-mining reservation?

Newsroom alignment (2026-12-12):

26. Answered (G1): yes, into the build output only; `dotnet publish` carries none (package 1.6.1, SDK 10.0.303).
27. Moot in v1 (playout starts one `pw-play` per entry; no raw stream). What is the constant delay from a raw-stream write to sound on the USB speakerphone (§5.8)?

Fetch etiquette (2026-12-13):

28. Under which rules does a scheduled, private feed fetch whose text reaches a local LLM run on a host with an AI-agent disallow in robots.txt (§8.6)? Answered 2026-12-13: five commitments (idea document §3.2, 'Fetch etiquette').

**Implication for the design:** questions 10 and 11 matter when a Japanese voice returns after v1 (1 and 19 are answered). Each has a kill test in §12.

## 14. Sources

Public URLs, repositories and upstream identifiers only.

### English-language feeds and terms

- NHK WORLD: https://www3.nhk.or.jp/rj/podcast/rss/english.xml, https://www3.nhk.or.jp/nhkworld/data/news/sitemap.xml, https://www3.nhk.or.jp/nhkworld/en/terms/, https://www3.nhk.or.jp/robots.txt
- The Japan Times: https://www.japantimes.co.jp/feed/
- Kyodo: https://english.kyodonews.net/robots.txt, https://english.kyodonews.net/list/info/copyright
- Mainichi: https://mainichi.jp/rss/etc/english_latest.rss, https://mainichi.jp/english/rss/, https://mainichi.jp/english/info/copyright_en.html
- Asahi: https://www.asahi.com/ajw/help/copyright.html, https://www.asahi.com/information/service/rss.html
- Nikkei Asia: https://asia.nikkei.com/rss/feed/nar, https://info.asia.nikkei.com/copyright, https://info.asia.nikkei.com/terms-of-use
- nippon.com: https://www.nippon.com/list/feed/rss_en, https://www.nippon.com/list/feed/rss_ja, https://www.nippon.com/en/copyright
- Japan Forward: https://japan-forward.com/feed/, https://japan-forward.com/ja/feed/, https://japan-forward.com/terms-of-use/
- Jiji: https://jen.jiji.com/feed/, https://jen.jiji.com/copyright/, https://www.jiji.com/rss/ranking.rdf
- BBC: https://feeds.bbci.co.uk/news/world/asia/rss.xml, https://feeds.bbci.co.uk/news/world/rss.xml, https://feeds.bbci.co.uk/japanese/rss.xml, https://www.bbc.co.uk/news/10628494, https://www.bbc.co.uk/usingthebbc/terms-of-use/#15metadataandrssfeeds

### Bilingual, Japanese-only and learner sources

- Kantei: https://www.kantei.go.jp/index-jnews.rdf, https://japan.kantei.go.jp/index-e2.rdf, https://www.kantei.go.jp/jp/terms.html
- Digital Agency PDL1.0: https://www.digital.go.jp/resources/open_data/public_data_license_v1.0
- JMA: https://www.jma.go.jp/bosai/forecast/data/overview_forecast/130000.json, https://www.data.jma.go.jp/developer/xml/feed/regular.xml
- MATCHA: https://matcha-jp.com/jp/feed, https://matcha-jp.com/en/feed, https://matcha-jp.com/easy/feed
- Global Voices Japanese: https://jp.globalvoices.org/feed/
- NHK NEWS: https://news.web.nhk/n-data/conf/na/rss/cat0.xml (cat0–cat7), https://www.nhk.or.jp/toppage/rss/index.html, https://www.nhk.or.jp/s-media/news/podcast/list/v1/all.xml
- NHK ONE and NEWS WEB EASY: https://www.nhk.or.jp/corporateinfo/nhkone/, https://www.nhk.or.jp/nhkone/how-to-use/article/J001-0001/, https://www.nhk.or.jp/rules/terms/, https://news.web.nhk/news/easy/sitemap/sitemap.xml, https://api-portal.nhk.or.jp, https://www3.nhk.or.jp/nhkworld/lesson/ja/
- Third-party EASY tool: https://github.com/yangguo/nhk-easy-fetcher
- Others: https://www.asahi.com/rss/asahi/newsheadlines.rdf, https://mainichi.jp/rss/etc/mainichi-flash.rss, https://rss.itmedia.co.jp/rss/2.0/itmedia_all.xml, https://www.cao.go.jp/rss/news.rdf, https://watanoc.com/feed

### Fetch etiquette

- https://www.rfc-editor.org/rfc/rfc9309.html, https://www.rfc-editor.org/rfc/rfc9110.html, https://www.rfc-editor.org/rfc/rfc9111.html, https://www.rfc-editor.org/rfc/rfc6585.html
- https://foundation.wikimedia.org/wiki/Policy:Wikimedia_Foundation_User-Agent_Policy
- https://www.rssboard.org/rss-specification, https://www.rssboard.org/rss-profile, https://web.resource.org/rss/1.0/modules/syndication/
- https://ctrl.blog/entry/feed-caching
- robots.txt of `www.nippon.com`, `mainichi.jp`, `www3.nhk.or.jp`, `feeds.bbci.co.uk`, `japan-forward.com`

### Podcasts and open audio

- https://anchor.fm/s/c56bd1c/podcast/rss, https://anchor.fm/s/11775e500/podcast/rss, https://feeds.castos.com/241n8, https://anchor.fm/s/81109d44/podcast/rss, https://anchor.fm/s/1380f800/podcast/rss, http://nihongoconteppei.com/feed/podcast, https://newsinslowjapanese.com/feed/podcast/, https://www3.nhk.or.jp/nhkworld/lesson/en/rss/podcast.xml, https://rss.buzzsprout.com/1344697.rss, https://feed.podbean.com/easyjapanese/feed.xml
- Spotify User Guidelines: https://www.spotify.com/us/legal/user-guidelines/
- Tatoeba: https://tatoeba.org/en/downloads, https://downloads.tatoeba.org/exports/, https://tatoeba.org/en/audio/index/jpn
- Mozilla Data Collective: https://mozilladatacollective.com/

### Japanese TTS and readings

- sherpa-onnx: https://github.com/k2-fsa/sherpa-onnx (release `tts-models`, issues #3581, #3028, #1844, PR #3766, PR #4298, #4055), https://k2-fsa.github.io/sherpa/onnx/tts/pretrained_models/index.html, https://k2-fsa.github.io/sherpa/onnx/tts/pretrained_models/kokoro.html
- Supertonic: https://github.com/supertone-inc/supertonic, https://huggingface.co/Supertone/supertonic-3
- Kokoro: https://huggingface.co/hexgrad/Kokoro-82M, https://huggingface.co/hexgrad/Kokoro-82M/raw/main/VOICES.md, https://github.com/hexgrad/misaki
- MisakiSharp and KokoroSharp: https://github.com/Lyrcaxis/MisakiSharp, https://github.com/Lyrcaxis/KokoroSharp
- Piper: https://github.com/OHF-Voice/piper1-gpl, https://huggingface.co/rhasspy/piper-voices/tree/main/ja/ja_JP/hi_fi_captain/medium
- piper-plus: https://github.com/ayutaz/piper-plus
- VOICEVOX: https://github.com/VOICEVOX/voicevox_core, https://github.com/VOICEVOX/voicevox_vvm
- Open JTalk: http://open-jtalk.sourceforge.net/
- Style-Bert-VITS2: https://github.com/litagin02/Style-Bert-VITS2, https://github.com/neodyland/sbv2-api
- moonshine-voice (PyPI): https://pypi.org/project/moonshine-voice/; assets: https://huggingface.co/moonshine-ai/moonshine-voice-assets
- English G2P for sherpa-onnx .NET: https://www.nuget.org/packages/com.github.csukuangfj.piper.phonemize, https://github.com/csukuangfj/piper-phonemize; espeak-ng: https://github.com/espeak-ng/espeak-ng
- NuGet: MisakiSharp, PiperPlus.Core, VoicevoxCoreSharp.Core, org.k2fsa.sherpa.onnx, DotNetG2P.MeCab, LibNMeCab, Kawazu, Lindera, MeCab.DotNet, Lucene.Net.Analysis.Kuromoji (https://www.nuget.org/)
- sherpa-onnx tag `v2.0.4` (`4d40f91`): `sherpa-onnx/csrc/offline-tts-kokoro-impl.h`, `offline-tts-kokoro-model-config.cc`, `text-utils.cc`, `scripts/dotnet/OfflineTtsKokoroModelConfig.cs`, `dotnet-examples/kokoro-tts-phonemize`; lexicon https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/lexicon-en-us.txt
- Analysers and dictionaries: https://github.com/ayutaz/dot-net-g2p, https://raw.githubusercontent.com/r9y9/open_jtalk/master/src/mecab-naist-jdic/COPYING, https://github.com/lindera/lindera, https://github.com/WorksApplications/SudachiDict, https://clrd.ninjal.ac.jp/unidic/en/

### Audio pipeline

- https://tech.ebu.ch/docs/r/r128.pdf, https://productionadvice.co.uk/td1008/, https://podcasters.apple.com/support/893-audio-requirements, https://wiki.hydrogenaudio.org/index.php?title=ReplayGain_2.0_specification
- https://github.com/jiixyj/libebur128, https://ffmpeg.org/legal.html, https://salsa.debian.org/multimedia-team/ffmpeg/-/raw/debian/master/debian/rules
- https://docs.pipewire.org/page_man_pw-cat_1.html, https://docs.pipewire.org/group__pw__stream.html, https://github.com/libsndfile/libsndfile/releases/tag/1.1.0, https://www.nuget.org/packages/NLayer
- https://www.gnu.org/licenses/gpl-faq.en.html#WhatCaseIsOutputGPL
- Embedding models: https://huggingface.co/BAAI/bge-small-en-v1.5, https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2

### Translation

- https://huggingface.co/google/gemma-4-E4B-it, https://huggingface.co/cyberagent/CAT-Translate-3.3b, https://huggingface.co/Helsinki-NLP/opus-mt-ja-en, https://huggingface.co/Xenova/opus-mt-ja-en, https://huggingface.co/facebook/nllb-200-distilled-600M, https://huggingface.co/google/translategemma-4b-it, https://huggingface.co/pfnet/plamo-3-translate-0.8b, https://huggingface.co/tencent/HY-MT1.5-1.8B, arXiv 2601.09012 (TranslateGemma)

### Corpora and literature

- https://huggingface.co/datasets/SNOW-NLP/snow_simplified_japanese_corpus
- NICT: https://www2.nict.go.jp/astrec-att/member/mutiyama/align/index.html
- Aozora Bunko: https://www.aozora.gr.jp/index_pages/list_person_all_extended_utf8.zip, https://www.aozora.gr.jp/guide/kijyunn.html
- Project Gutenberg: https://gutenberg.org/cache/epub/feeds/pg_catalog.csv, https://www.gutenberg.org/policy/license.html, https://www.gutenberg.org/policy/robot_access.html
- LibriVox: https://librivox.org/api/feed/audiobooks, https://librivox.org/api/info, https://librivox.org/pages/public-domain/, https://librivox.org/pages/about-librivox/; its audio host: https://archive.org/about/terms
- Tadoku: https://tadoku.org/japanese/en/free-books-en/note-en
- Directive 2006/116/EC (EUR-Lex), Article 7(1)

### Wikimedia

- https://wikitech.wikimedia.org/wiki/Robot_policy, https://www.mediawiki.org/wiki/Wikimedia_APIs/Rate_limits, https://foundation.wikimedia.org/wiki/Policy:Wikimedia_Foundation_User-Agent_Policy, https://www.mediawiki.org/wiki/API:Etiquette, https://www.mediawiki.org/wiki/Wikimedia_REST_API, https://foundation.wikimedia.org/wiki/Policy:Terms_of_Use, https://en.wikipedia.org/wiki/Wikipedia:Reusing_Wikipedia_content

### MAF, A2A, MCP and AG-UI

- https://github.com/microsoft/agent-framework at `b9385bb77` (tag `dotnet-1.29.0`, `05e5fe82a`); file and sample paths as cited in §9 and §10
- Microsoft Learn: `agent-framework/concepts/workflows/edges`, `agent-framework/workflows/checkpoints`, API pages `WorkflowBuilder.AddFanInBarrierEdge` and `ExecutorFailedEvent`, `dotnet/ai/iembeddinggenerator`
- https://github.com/microsoft/agent-framework-durable-extension
- https://github.com/a2aproject/a2a-dotnet at tag `v1.0.0-preview4` (`src/A2A.AspNetCore/A2AEndpointRouteBuilderExtensions.cs`)
- Microsoft Learn (https://learn.microsoft.com/), pages under `agent-framework/workflows/as-agents`, `agent-framework/workflows/orchestrations/handoff`, `agent-framework/workflows/orchestrations/magentic`, `agent-framework/workflows/declarative`, `agent-framework/journey/agents-as-tools`, `agent-framework/journey/agent-to-agent`, `agent-framework/integrations/by-component/agent-services/a2a`, `agent-framework/hosting/self-hosting/a2a/dotnet`, `agent-framework/migration-guide/agent-to-agent-sdk-v1`, `agent-framework/agents/tools/local-mcp-tools`, `agent-framework/hosting/durable-extension`, `agent-framework/overview`, `agents/architecture/multi-agent-patterns`, `azure/architecture/ai-ml/guide/ai-agent-design-patterns`, `dotnet/maui/ai/agents/workflows`, `azure/foundry-local/how-to/how-to-use-tool-calling-with-foundry-local`
- NuGet packages listed in §9.1, and `AGUI.Abstractions`, `AGUI.Server`, `AGUI.Client` 1.0.1
