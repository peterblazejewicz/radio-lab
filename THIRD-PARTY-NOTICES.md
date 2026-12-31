# Third-party notices

The licence of each path is in `REUSE.toml`. This file lists third-party code, assets and content. It is not legal advice.

## 1. Build-time packages (NuGet references, not vendored)

| Package | Version | Licence | Used by |
|---|---|---|---|
| `Microsoft.Agents.AI`, `Microsoft.Agents.AI.Workflows` | 1.29.0 | MIT | director, writer and speech hosts; audio output agent (`Microsoft.Agents.AI` only) |
| `Microsoft.Agents.AI.A2A`, `Microsoft.Agents.AI.Hosting.A2A`, `Microsoft.Agents.AI.Hosting.A2A.AspNetCore` | 1.29.0-rc1; 1.29.0-preview.261207.1 (as in lab-radio.md §7.1) | MIT | director host (`Microsoft.Agents.AI.A2A`); writer and speech hosts (the `Hosting` packages) |
| `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` | 1.29.0-preview.261207.1 | MIT | director host (AG-UI route) |
| `AGUI.Server`, `AGUI.Abstractions` | 1.0.1 (transitive, through `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore`) | MIT | director host |
| `Microsoft.Agents.AI.Hosting` | 1.29.0-preview.261207.1 (transitive, through the `Microsoft.Agents.AI.Hosting.*` packages) | MIT | director, writer and speech hosts |
| `Microsoft.Agents.AI.Hosting.AspNetCore` | 1.29.0-preview.261207.1 (transitive, through `Microsoft.Agents.AI.Hosting.A2A.AspNetCore`) | MIT | writer and speech hosts |
| `Microsoft.Extensions.*` (configuration, dependency injection, diagnostics, file providers, hosting, logging, options), `System.Diagnostics.EventLog` | 11.0.0 (transitive, through `Microsoft.Agents.AI.Hosting`) | MIT | director, writer and speech hosts; audio output agent (the abstractions of dependency injection and logging) |
| `Microsoft.Extensions.Primitives` | 11.0.0 (transitive, through `Microsoft.Extensions.Caching.Abstractions` and the configuration, file provider, logging and options packages) | MIT | director, writer and speech hosts, audio output agent |
| `Microsoft.Extensions.AI.OpenAI` | 11.0.1 (the version MAF pins) | MIT | writer host (`IChatClient` of the model server) |
| `Microsoft.Extensions.AI` | 11.0.1 (transitive, through `Microsoft.Agents.AI`) | MIT | all agents |
| `Microsoft.Extensions.AI.Abstractions` | 11.0.1 (transitive, through `Microsoft.Agents.AI.Abstractions`); 10.11.0 in the display program (transitive, through `ModelContextProtocol.Core`) | MIT | director, writer and speech hosts, audio output agent, display program |
| `Microsoft.Extensions.AI.Evaluation`, `Microsoft.Extensions.Compliance.Abstractions`, `Microsoft.Extensions.VectorData.Abstractions` | 11.0.1 (transitive, through `Microsoft.Agents.AI`) | MIT | director, writer and speech hosts, audio output agent |
| `Microsoft.Extensions.FileSystemGlobbing`, `System.Diagnostics.DiagnosticSource` | 11.0.0 (transitive, through `Microsoft.Agents.AI`) | MIT | director, writer and speech hosts, audio output agent |
| `Microsoft.Extensions.Caching.Abstractions`, `System.Numerics.Tensors` | 11.0.0 (transitive, through `Microsoft.Extensions.AI`) | MIT | director, writer and speech hosts, audio output agent |
| `Microsoft.ML.Tokenizers` | 2.0.0 (transitive, through `Microsoft.Agents.AI`) | MIT; the tokenizers and data that it includes keep the licences in the package's `THIRD-PARTY-NOTICES.TXT` | director, writer and speech hosts, audio output agent |
| `Google.Protobuf` | 3.30.2 (transitive, through `Microsoft.ML.Tokenizers`) | BSD-3-Clause | director, writer and speech hosts, audio output agent |
| `OpenAI` | 2.15.0 (transitive, through `Microsoft.Extensions.AI.OpenAI`) | MIT | writer host (model client, in its publish folder) |
| `System.ClientModel` | 1.16.0 (transitive, through `OpenAI`) | MIT | writer host (in its publish folder) |
| `System.Memory.Data` | 10.0.10 (transitive, through `System.ClientModel`) | MIT | writer host (in its publish folder) |
| `A2A`, `A2A.AspNetCore` | 1.0.0-preview4 | Apache-2.0 | director host (`A2A` only), writer and speech hosts |
| `ModelContextProtocol`, `ModelContextProtocol.Core`, `ModelContextProtocol.AspNetCore` | 2.4.0 (the version MAF pins) | Apache-2.0 | audio output agent (MCP server); display program (MCP client, `ModelContextProtocol.Core` only) |
| `org.k2fsa.sherpa.onnx`, `org.k2fsa.sherpa.onnx.runtime.*` | 2.0.4 | Apache-2.0 | speech host |
| ONNX Runtime native library (`libonnxruntime`, inside the `org.k2fsa.sherpa.onnx.runtime.*` packages) | as bundled by sherpa-onnx 2.0.4 | MIT | speech host (published with it) |
| **`com.github.csukuangfj.piper.phonemize`, `com.github.csukuangfj.piper.phonemize.runtime.*`** | 1.6.1 | **GPL-3.0-or-later** | **speech host only** |
| `Microsoft.Agents.AI.Abstractions` | 1.29.0 | MIT | all agents |
| `OpenTelemetry`, `.Extensions.Hosting`, `.Exporter.OpenTelemetryProtocol` | 1.21.0 | Apache-2.0 | all hosts (shared service defaults) |
| `OpenTelemetry.Api.ProviderBuilderExtensions` | 1.21.0 (transitive, through `OpenTelemetry`) | Apache-2.0 | director, writer and speech hosts, audio output agent |
| `OpenTelemetry.Api` | 1.21.0 (transitive, through `OpenTelemetry.Api.ProviderBuilderExtensions` and `Microsoft.Agents.AI.Workflows`) | Apache-2.0 | director, writer and speech hosts, audio output agent |
| `System.Text.Json` | 11.0.1 (transitive pin, the version MAF needs) | MIT | all projects |
| `System.IO.Pipelines`, `System.Text.Encodings.Web` | 11.0.1 (transitive, through `System.Text.Json`) | MIT | director, writer and speech hosts, audio output agent, display program; pairs import (workstation, not shipped) |
| `Microsoft.NETCore.App.Runtime.linux-arm64`, `Microsoft.AspNetCore.App.Runtime.linux-arm64`, `Microsoft.NETCore.App.Host.linux-arm64` | 10.0.16 (the .NET runtime and program starter that a self-contained publish adds) | MIT; the parts that the runtime includes keep the licences in the packages' `THIRD-PARTY-NOTICES.TXT` | director, writer and speech hosts, audio output agent, display program (in their publish folders) |
| `Roslynator.Analyzers` | 5.0.1 | Apache-2.0 | build (analyser, not shipped) |
| `xunit.v3.mtp-v2` | 4.0.4 | Apache-2.0 | test projects |
| `Microsoft.AspNetCore.Mvc.Testing` | 10.0.16 | MIT | test projects |
| `Microsoft.Extensions.TimeProvider.Testing` | 10.0.0 | MIT | test projects |
| `OpenTelemetry.Exporter.InMemory` | 1.21.0 | Apache-2.0 | test projects |
| `SharpZipLib` | 1.4.2 | MIT | fetch tool only (`tools/fetch-assets.cs`, not shipped) |
| `Avalonia.LinuxFramebuffer`, `Avalonia.HarfBuzz` | 12.2.2 | MIT | display program |
| `Avalonia`, `Avalonia.Skia`, `Avalonia.Remote.Protocol` | 12.2.2 (transitive, through `Avalonia.LinuxFramebuffer`) | MIT | display program (published with it) |
| `Avalonia.BuildServices` | 12.0.0 (transitive, through `Avalonia`) | MIT | build only, not shipped; its telemetry target is replaced by an empty one in `Directory.Build.targets` |
| `MicroCom.Runtime` | 0.11.7 (transitive, through `Avalonia`) | MIT | display program (published with it) |
| `SkiaSharp`, `SkiaSharp.NativeAssets.*` | 3.119.4 (transitive, through `Avalonia.Skia`) | MIT | display program (published with it) |
| Skia native library (`libSkiaSharp`, inside the `SkiaSharp.NativeAssets.*` packages) | as bundled by SkiaSharp 3.119.4 | BSD-3-Clause; the parts it bundles (FreeType, libpng, expat and others) keep the licences in the package's `THIRD-PARTY-NOTICES.txt` | display program (published with it) |
| `HarfBuzzSharp`, `HarfBuzzSharp.NativeAssets.*` | 8.3.1.3 (transitive, through `Avalonia.HarfBuzz`) | MIT | display program (published with it) |
| HarfBuzz native library (`libHarfBuzzSharp`, inside the `HarfBuzzSharp.NativeAssets.*` packages) | as bundled by HarfBuzzSharp 8.3.1.3 | MIT-Modern-Variant ("Old MIT"), in the package's `THIRD-PARTY-NOTICES.txt` | display program (published with it) |
| `Avalonia.Headless` | 12.2.2 | MIT | test project |
| `Avalonia.Fonts.Inter` | 12.2.2 (transitive, through `Avalonia.Headless`) | MIT | test project |
| Inter font (embedded in `Avalonia.Fonts.Inter`; https://github.com/rsms/inter) | 3.019, as bundled by `Avalonia.Fonts.Inter` 12.2.2 | OFL-1.1 | test project, not shipped |
| `Jint` | 4.19.0 | BSD-2-Clause | test project (runs the scripts of the newsroom page), not shipped |
| `Acornima` | 1.9.3 (transitive, through `Jint`) | BSD-3-Clause | test project, not shipped |
| `DotNetG2P.MeCab` | 1.10.0 | Apache-2.0; implements the MeCab format (BSD-3-Clause notice in the package) | pairs import only (workstation, not shipped) |
| `DotNetG2P` | 1.10.0 (transitive, through `DotNetG2P.MeCab`) | Apache-2.0; its data and algorithms keep the licences in the package's `NOTICE` | pairs import only (workstation, not shipped) |

Several of these packages hold a `THIRD-PARTY-NOTICES.TXT` with the terms of parts that they include; those terms stay with those parts.

The GPL-3.0-or-later package makes the built speech host a GPL-3.0-or-later combined work. This repository publishes source only.

## 2. Deploy-time assets (fetched with pinned hashes, never committed)

| Asset | Licence | Credit |
|---|---|---|
| `espeak-ng-data` | GPL-3.0-or-later | espeak-ng (https://github.com/espeak-ng/espeak-ng) |
| Kokoro-82M weights and voices | Apache-2.0 | "Kokoro" (https://huggingface.co/hexgrad/Kokoro-82M) |
| Gemma 4 E4B weights (`gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf`) | Apache-2.0 | Gemma 4 (https://huggingface.co/google/gemma-4-E4B-it) |
| CAT-Translate 3.3B, the first translation model of the Japanese headlines: weights as a community 4-bit GGUF (`cat-translate-3.3b-Q4_K_M.gguf`, https://huggingface.co/Sundowner123/cat-translate-3.3b-gguf) and `tokenizer.json` of the publisher, read by the writer host; hashes in `deploy/README.md` section 15 | MIT | CAT-Translate, Copyright (c) 2026 CyberAgent AI Lab (https://huggingface.co/cyberagent/CAT-Translate-3.3b) |
| naist-jdic dictionary for `DotNetG2P.MeCab` (`open_jtalk_dic_utf_8-1.11`, https://github.com/r9y9/open_jtalk/releases/tag/v1.11.1) | BSD-3-Clause, three notices in its `COPYING`, which stays with it | Nara Institute of Science and Technology; The UniDic Consortium; Nagoya Institute of Technology |

## 3. Runtime content (fetched, never committed; credited on the LAN page and display)

| Source | Licence or terms | Credit line |
|---|---|---|
| Tatoeba sentences and audio | CC BY 2.0 FR or CC0 (sentences); CC BY 4.0 or CC BY-NC 4.0 per recording (audio) | "Tatoeba", the contributor, the audio licence, the sentence-text licence and the public sentence URL; the audio is marked as loudness-normalised |
| LibriVox recordings of Japanese stories (`https://librivox.org`; the Internet Archive hosts the audio) | public domain recordings of texts whose author died in 1943 (terms read 2026-12-31; `docs/research/lab-radio-research.md` §8.4); imported once on the workstation, never committed | title, collection credit and link; played on the room speaker only; the audio is loudness-normalised |
| The Mainichi, English feed (`https://mainichi.jp/rss/etc/english_latest.rss`) | personal or non-commercial use; no AI clause that applies (read by hand 2026-12-13; `docs/research/lab-radio-research.md` §8.1 and §13) | source name and link; items are restated, never reproduced |
| The Mainichi, Japanese feed (`https://mainichi.jp/rss/etc/mainichi-flash.rss`) | personal or non-commercial use; no change that alters the sense of the article; the terms of the digital service allow private use (read by hand 2026-12-28; `docs/research/lab-radio-research.md` §8.1) | "From Japanese headlines of The Mainichi, translated by a language model." and link; only titles are read, and they are translated, never reproduced |
| nippon.com English feed (`https://www.nippon.com/list/feed/rss_en`) | reproduction needs approval except as the law allows; restatement is not reproduction; no AI clause | source name and link; items are restated, never reproduced |
| NHK WORLD RADIO JAPAN English podcast (`https://www3.nhk.or.jp/rj/podcast/rss/english.xml`) | played as-is, unmodified, for private playback (copyright-law private use); the AI clause does not apply; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Japanese with Teppei and Noriko podcast (`https://teppeinorikojapanese.com/feed/podcast/`) | no terms found; the show hosts its own audio; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Kanami Sensei, JLPT N5 podcast (`https://feeds.transistor.fm/kanami-sensei-nihongo-jlpt-n5`) | no terms of the show found; the terms of its host, Transistor, do not name listeners or feeds; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Sumo Kaboom podcast (`https://feeds.fireside.fm/sumokaboom/rss`) | no terms of the show found; the terms of its host, Fireside, do not name listeners; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| New Books in Japanese Studies podcast (`https://feeds.simplecast.com/mGaZ_JzH`) | no terms of the show found; the terms of its host, Simplecast, bind account holders and do not name listeners; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Kanami Sensei, before N5 podcast (`https://feeds.transistor.fm/kanami-sensei-nihongo-beginners`) | as Kanami Sensei, JLPT N5; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Miku Real Japanese podcast (`https://rss.buzzsprout.com/1739827.rss`) | no terms of the show found; the terms of its host, Buzzsprout, have no clause on feeds or private copies; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Risu Japan podcast (`https://feeds.transistor.fm/risu-japan`) | all rights reserved, no terms page; the site offers the feed; the terms of its host, Transistor, do not name listeners or feeds; played as-is, unmodified, for private playback; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Feed items and podcasts | publisher terms (see `docs/research/lab-radio-research.md` §8) | source name and link |

## 4. Tools outside the radio's processes

| Tool | Licence | Use |
|---|---|---|
| llama.cpp (`llama-server`) | MIT | serves the writer model on the GPU board; a public build with the Hexagon backend, fetched at deploy time, serves the first translation model on the director board (its release and hash are recorded outside the repository); separate processes, not linked |
| FFmpeg | LGPL-2.1+ or GPL (by build) | loudness normalisation of the Tatoeba clips and the stories and the podcast loudness measure, all on the workstation; a separate process; nothing ships |
| PipeWire `pw-play` | MIT | playback child process on the director board; not shipped |
| libsndfile (`libsndfile.so.1`) | LGPL-2.1+ | decodes the podcast episode to count its frames (its length); loaded at run time from the system by the director through P/Invoke; not linked at build time, not shipped |
| Mesa (`libEGL.so.1`, `libgbm.so.1`) | MIT; some components have their own licences (`docs/license.rst` upstream) | draws for the display program; loaded at run time from the system; not shipped |
| libdrm (`libdrm.so.2`) | MIT | output of the display program; loaded at run time from the system; not shipped |
| libevdev (`libevdev.so.2`) | MIT | touch input of the display program; loaded at run time from the system; not shipped |
| Fontconfig (`libfontconfig.so.1`) | HPND-sell-variant and other permissive terms (its `COPYING`) | finds the font of the display program; loaded at run time from the system; not shipped |
| a system font with Japanese (for example Noto Sans CJK) | the licence of the installed font (Noto Sans CJK: OFL-1.1) | text of the display program; read from the system; not shipped |
| Aspire dashboard container `mcr.microsoft.com/dotnet/aspire-dashboard` (dotnet/aspire) | MIT | OTLP trace and log viewer on the workstation (developer tool, `deploy/README.md`); not shipped |
| reuse-tool 6.3.0 (fsfe/reuse-tool), with its `charset-normalizer` extra (MIT) | GPL-3.0-or-later | `reuse lint` licence check in `scripts/verify.sh`, run with `uvx` on the workstation (developer tool); not shipped |
| uv and uvx (astral-sh/uv) | MIT OR Apache-2.0 | runs reuse-tool in `scripts/verify.sh` and installs the Spec Kit CLI on the workstation (developer tool); not shipped |
| Spec Kit 1.5.0 (github/spec-kit), with its `bug` extension | MIT | specification workflow of the coding agents; vendored in `.specify/` and `.claude/skills/speckit-*/`; not shipped |
| MAF builder skill `agent-framework-builder-dotnet` (microsoft/agent-framework, tag `dotnet-1.29.0`, commit `05e5fe82a5`) | MIT | MAF pattern guidance for the coding agents; vendored in `.claude/skills/agent-framework-builder-dotnet/`, pinned in `.claude/skills/vendored-skills.json`; not shipped |
| MAF .NET code style `dotnet/.editorconfig` (microsoft/agent-framework, tag `dotnet-1.29.0`, commit `05e5fe82a5`) | MIT | code style and analyzer severities for the C# sources; adapted in the root `.editorconfig` (local changes marked `radio-lab:`); not shipped |

Licence texts of these sources were not read in full here; check them before a fixture uses them.

## 5. Web site (npm packages, not vendored)

| Package | Version | Licence | Use |
|---|---|---|---|
| `astro` | 7.5.3 | MIT | builds the static site (`site/`) |
| `shiki` | 4.8.2 | MIT | highlights the code listings at build time |
| `@astrojs/check` | 0.9.12 | MIT | checks only |
| `typescript` | 6.0.3 | Apache-2.0 | checks only |
| `@types/node` | 24.19.5 | MIT | checks only |
| `@fontsource/playfair-display` (Playfair Display) | 5.3.1 | OFL-1.1 | font, shipped in the built site |
| `@fontsource-variable/jost` (Jost) | 5.3.1 | OFL-1.1 | font, shipped in the built site |
| `@fontsource/league-gothic` (League Gothic) | 5.3.1 | OFL-1.1 | font, shipped in the built site |
| `@fontsource/old-standard-tt` (Old Standard TT) | 5.3.1 | OFL-1.1 | font, shipped in the built site |
| `@fontsource/courier-prime` (Courier Prime) | 5.3.1 | OFL-1.1 | font, shipped in the built site |

## 6. Generated pictures

| Files | Licence | Origin |
|---|---|---|
| `site/src/assets/roles/*.webp`, `site/src/assets/then-now/*.webp` | Apache-2.0 | generated for this project with Gemini in Google Antigravity; shown on the site |

## 7. Test fixtures from third parties

| Files | Licence | Origin |
|---|---|---|
| `tests/LabRadio.Tests/Fixtures/fonts/labradio-test-glyphs.otf` ("LabRadio Test Glyphs") | OFL-1.1 | subset of Noto Sans CJK SC 2.004 (https://github.com/notofonts/noto-cjk), renamed; © 2014-2021 Adobe; changes and command in the README beside it; used by the tests only |

## 8. Data from third parties

| Files | Licence | Origin |
|---|---|---|
| `src/LabRadio.Director.Host/Gate/Data/common-words.txt` | the notices in `LICENSES/LicenseRef-SCOWL.txt` (permissive) | SCOWL 2020.12.07 (http://wordlist.aspell.net/), sizes 10 to 35; changes in the README beside it; read by the director at start-up, a file beside the program |
