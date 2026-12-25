# Third-party notices

The licence of each path is in `REUSE.toml`. This file lists third-party code, assets and content. It is not legal advice.

## 1. Build-time packages (NuGet references, not vendored)

| Package | Version | Licence | Used by |
|---|---|---|---|
| `Microsoft.Agents.AI`, `Microsoft.Agents.AI.Workflows` | 1.29.0 | MIT | all agents |
| `Microsoft.Agents.AI.A2A`, `Microsoft.Agents.AI.Hosting.A2A`, `Microsoft.Agents.AI.Hosting.A2A.AspNetCore` | 1.29.0-rc1; 1.29.0-preview.261207.1 (as in lab-radio.md §7.1) | MIT | all agents |
| `Microsoft.Extensions.AI.OpenAI` | 11.0.1 (the version MAF pins) | MIT | director host (writer `IChatClient`) |
| `Microsoft.Extensions.AI` | 11.0.1 (transitive, through `Microsoft.Agents.AI`) | MIT | all agents |
| `OpenAI` | 2.15.0 (transitive, through `Microsoft.Extensions.AI.OpenAI`) | MIT | director host (writer client, in its publish folder) |
| `System.ClientModel` | 1.16.0 (transitive, through `OpenAI`) | MIT | director host (in its publish folder) |
| `System.Memory.Data` | 10.0.10 (transitive, through `System.ClientModel`) | MIT | director host (in its publish folder) |
| `A2A`, `A2A.AspNetCore` | 1.0.0-preview4 | Apache-2.0 | all agents |
| `ModelContextProtocol`, `ModelContextProtocol.Core`, `ModelContextProtocol.AspNetCore` | 2.4.0 (the version MAF pins) | Apache-2.0 | director host (MCP server) |
| `org.k2fsa.sherpa.onnx` | 2.0.4 | Apache-2.0 | speech host |
| ONNX Runtime native library (`libonnxruntime`, inside the `org.k2fsa.sherpa.onnx.runtime.*` packages) | as bundled by sherpa-onnx 2.0.4 | MIT | speech host (published with it) |
| **`com.github.csukuangfj.piper.phonemize`** | 1.6.1 | **GPL-3.0-or-later** | **speech host only** |
| `Microsoft.Agents.AI.Abstractions` | 1.29.0 | MIT | all agents |
| `OpenTelemetry`, `.Extensions.Hosting`, `.Exporter.OpenTelemetryProtocol` | 1.21.0 | Apache-2.0 | both hosts and the pairs import tool (shared service defaults) |
| `System.Text.Json` | 11.0.1 (transitive pin, the version MAF needs) | MIT | all projects |
| `Roslynator.Analyzers` | 5.0.1 | Apache-2.0 | build (analyser, not shipped) |
| `xunit.v3.mtp-v2` | 4.0.4 | Apache-2.0 | test projects |
| `Microsoft.AspNetCore.Mvc.Testing` | 10.0.16 | MIT | test projects |
| `Microsoft.Extensions.TimeProvider.Testing` | 10.0.0 | MIT | test projects |
| `OpenTelemetry.Exporter.InMemory` | 1.21.0 | Apache-2.0 | test projects |
| `SharpZipLib` | 1.4.2 | MIT | fetch tool only (`tools/fetch-assets.cs`, not shipped) |
| `DotNetG2P.MeCab` (M8 stretch candidate, if used) | not pinned | to be checked before use | pairs readings (M8) |

The GPL-3.0-or-later package makes the built speech host a GPL-3.0-or-later combined work. This repository publishes source only.

## 2. Deploy-time assets (fetched with pinned hashes, never committed)

| Asset | Licence | Credit |
|---|---|---|
| `espeak-ng-data` | GPL-3.0-or-later | espeak-ng (https://github.com/espeak-ng/espeak-ng) |
| Kokoro-82M weights and voices | Apache-2.0 | "Kokoro" (https://huggingface.co/hexgrad/Kokoro-82M) |
| Gemma 4 E4B weights (`gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf`) | Apache-2.0 | Gemma 4 (https://huggingface.co/google/gemma-4-E4B-it) |
| naist-jdic (M8 stretch, if `DotNetG2P.MeCab` is used) | not verified; its licence file must ship with it | — |

## 3. Runtime content (fetched, never committed; credited on the LAN page and display)

| Source | Licence or terms | Credit line |
|---|---|---|
| Tatoeba sentences and audio | CC BY 2.0 FR or CC0 (sentences); CC BY 4.0 or CC BY-NC 4.0 per recording (audio) | "Tatoeba", the contributor, the audio licence, the sentence-text licence and the public sentence URL; the audio is marked as loudness-normalised |
| nippon.com English feed (`https://www.nippon.com/list/feed/rss_en`) | reproduction needs approval except as the law allows; restatement is not reproduction; no AI clause | source name and link; items are restated, never reproduced |
| NHK WORLD RADIO JAPAN English podcast (`https://www3.nhk.or.jp/rj/podcast/rss/english.xml`) | played as-is, unmodified, for private playback (copyright-law private use); the AI clause does not apply; the enclosure is fetched, never re-hosted | show title, credit and the publisher's link on the LAN page |
| Feed items and podcasts | publisher terms (see `docs/research/lab-radio-research.md` §8) | source name and link |

## 4. Tools outside the radio's processes

| Tool | Licence | Use |
|---|---|---|
| llama.cpp (`llama-server`) | MIT | serves the writer model on the GPU board; a separate process, not linked |
| FFmpeg | LGPL-2.1+ or GPL (by build) | Tatoeba loudness normalisation and the podcast loudness measure, both on the workstation; a separate process; nothing ships |
| PipeWire `pw-play` | MIT | playback child process on the director board; not shipped |
| libsndfile (`libsndfile.so.1`) | LGPL-2.1+ | decodes the podcast episode to count its frames (its length); loaded at run time from the system by the director through P/Invoke; not linked at build time, not shipped |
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
