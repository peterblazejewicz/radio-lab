# radio-lab

A small daily radio for the lab, planned as a hands-on way to learn **Microsoft Agent Framework (MAF) .NET**: agents, typed workflows, A2A and MCP across lab boards.

![Then vs now: five 1940s radio newsroom roles and the radio-lab components that take their place](assets/then-vs-now-overview.png)

*Then vs now: the 1940s newsroom roles and the radio-lab components that take their place (preliminary rendering only, details tbu).*

**Design stage: documents only, no product code yet.** A personal project: not for production use, no support.

## Daily programme (v1 design)

Once a day, inside configured on-air hours, the station plays one programme on a room speaker. A LAN page plays the generated speech and the sentence clips.

1. **Ident** — a fixed station phrase that states the voice is synthetic.
2. **Japan news bulletin (English)** — at most 5 items, under 1 minute. A local LLM restates feed items; a code check (`RestatementGate`) drops any item that fails, before synthesis.
3. **Japanese segment** — 5 Japanese/English sentence pairs from Tatoeba, for a JLPT N5–N4 listener: the human recording, then the English by TTS.
4. **Podcast** — one human-voiced episode, whole and unmodified, room speaker only.
5. **Sign-off** — a fixed closing phrase.

Content rules: only offered feeds, the resources they link to, official APIs and official downloads (no scraping); fetched news text is never read verbatim; only human-made Japanese goes on air. Source terms were read for private, non-commercial use.

## Architecture

- **Orchestrator** — a typed MAF `Workflow` in the director host: `Select`, news executor, pairs executor, podcast candidate, `RunningOrderExecutor`. The LLM writes only the spoken wording.
- **Writer** — a `ChatClientAgent` over a llama.cpp server on the GPU board; in process until M6, then behind A2A.
- **Speech** — a custom `AIAgent` behind A2A in its own executable (sherpa-onnx, Kokoro English voice, CPU). It isolates the native stack and the GPL-3.0-or-later G2P package.
- **Playout** — a hosted service in the director host (`pw-play`, PipeWire), the only component that opens the speaker: air clock, hard out, gain, as-run log.
- **Controls and observability** — MCP tools (`status`, `history`, `mute`) from M4, OpenTelemetry from every host, record and replay of model responses for local tests.

A 1940s radio newsroom is the role view ([role map](docs/grounding/radio-lab-role-mapping.md)); code uses modern broadcast terms.

## Status

Gates: G1 (terms and licences), G2 (Tatoeba join and playback) and G4 (typed calls over A2A) passed. G3 (writer measurement) waits for its counted run and does not block the specification; writer and gate decisions are provisional until then. Milestones M0–M7 each add one MAF concept and one thing to hear or see; M8 (touch display) is a stretch.

## Documents

- [docs/ideas/lab-radio.md](docs/ideas/lab-radio.md) — v1 decision document
- [docs/research/lab-radio-research.md](docs/research/lab-radio-research.md) — research
- [docs/ideas/after-v1.md](docs/ideas/after-v1.md) — parked features
- [docs/grounding/](docs/grounding/) — newsroom role view
- [docs/experiments/](docs/experiments/) — gate records (G1–G4)
- [AGENTS.md](AGENTS.md) — workflow, writing, licence and privacy rules

## Set-up

Nothing builds yet. `global.json` pins the .NET 10 SDK. Endpoints, tokens and state-root paths come from the environment or user-secrets, never from tracked files. Before a first commit, read `AGENTS.md` and enable the hooks:

```sh
git config core.hooksPath .githooks
```

## Licensing

Source only: no committed build outputs, containers, models, voices or `espeak-ng-data`.

- Default: Apache-2.0 ([LICENSE](LICENSE))
- Speech agent host and its in-process tests (planned `src/LabRadio.Speech.Host/`, `tests/LabRadio.Speech.Host.Tests/`): GPL-3.0-or-later
- Vendored Spec Kit files and the MAF builder skill: MIT

`REUSE.toml` maps every path; `THIRD-PARTY-NOTICES.md` lists third-party packages, assets and content.
