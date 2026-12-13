# Third-party notices

The licence of each path is in `REUSE.toml`. This file lists third-party code, assets and content. It is not legal advice.

## 1. Build-time packages (NuGet references, not vendored)

| Package | Version | Licence | Used by |
|---|---|---|---|
| `Microsoft.Agents.AI`, `Microsoft.Agents.AI.Workflows` | 1.29.0 | MIT | all agents |
| `Microsoft.Agents.AI.A2A`, `Microsoft.Agents.AI.Hosting.A2A.AspNetCore` | 1.29.0 (preview or rc) | MIT | all agents |
| `A2A`, `A2A.AspNetCore` | 1.0.0-preview4 | Apache-2.0 | all agents |
| `ModelContextProtocol`, `.Core`, `.AspNetCore` | 2.4.1 | Apache-2.0 (parts MIT) | all agents |
| `org.k2fsa.sherpa.onnx` | 2.0.4 | Apache-2.0 | speech host |
| **`com.github.csukuangfj.piper.phonemize`** | 1.6.1 | **GPL-3.0-or-later** | **speech host only** |
| `LibNMeCab` (if used) | 0.10.2 | GPL-2.0-or-later OR LGPL-2.1-or-later; **LGPL-2.1-or-later elected** | to be decided |

The GPL-3.0-or-later package makes the built speech host a GPL-3.0-or-later combined work. This repository publishes source only.

## 2. Deploy-time assets (fetched with pinned hashes, never committed)

| Asset | Licence | Credit |
|---|---|---|
| `espeak-ng-data` | GPL-3.0 | espeak-ng (https://github.com/espeak-ng/espeak-ng) |
| Kokoro-82M weights and voices | Apache-2.0 | "Kokoro" (https://huggingface.co/hexgrad/Kokoro-82M) |
| IPADIC (if LibNMeCab is used) | not verified; its `COPYING` must ship with it | — |

## 3. Runtime content (fetched, never committed; credited on the LAN page and display)

| Source | Licence or terms | Credit line |
|---|---|---|
| Tatoeba sentences and audio | CC BY 2.0 FR (sentences); per-recording licence (audio) | "Tatoeba", with the public sentence URL |
| JMdict | CC BY-SA 4.0 | "JMdict, EDRDG" |
| JMA data | PDL1.0 | "Source: Japan Meteorological Agency" |
| Feed items and podcasts | publisher terms (see `docs/research/lab-radio-research.md` §8) | source name and link |

## 4. Tools outside the radio's processes

| Tool | Licence | Use |
|---|---|---|
| Spec Kit 1.5.0 (github/spec-kit), with its `assess` and `bug` extensions | MIT | specification workflow of the coding agents; vendored in `.specify/` and `.claude/skills/speckit-*/`; not shipped |

Licence texts of these sources were not read in full here; check them before a fixture uses them.
