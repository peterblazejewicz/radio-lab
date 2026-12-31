# radio-lab

A small radio for the lab that plays all day, planned as a hands-on way to learn **Microsoft Agent Framework (MAF) .NET**: agents, typed workflows, A2A and MCP across lab boards.

![How The Newsroom Works](assets/how-the-newsroom-works.png)

*Then vs now: the 1940s newsroom roles and the radio-lab components that take their place (preliminary rendering only, details tbu).*

A personal project: not for production use, no support.

## Broadcast day

Inside configured on-air hours the station plays a timetable of blocks on a room speaker, one after the other, and fills what would be silent. The first half of the day airs different material; the second half repeats its episodes with fresh news. A LAN page plays the generated speech and the sentence clips. What can be on air:

1. **Ident** — a fixed station phrase that states the voice is synthetic.
2. **Japan news bulletin (English)** — at most 5 items, under 1 minute. A local LLM restates feed items; a code check (`RestatementGate`) drops any item that fails, before synthesis. After the English items, headlines of the Japanese feed can follow: two local models translate each one, code checks both texts, and a phrase says that a language model translated them. With no fresh news, the last good bulletin (at most 48 hours old) airs, if there is one.
3. **Japanese segment** — up to 5 Japanese/English sentence pairs from Tatoeba, for a JLPT N5–N4 listener: the human recording, then the English by TTS.
4. **Podcasts** — human-voiced episodes, whole and unmodified, room speaker only. The timetable names the shows of each block; they take turns, with new and archived episodes.
5. **Fill** — what is left of a block, or a block that fails or is late, gets an archived episode, a recorded Japanese story or sentence pairs.
6. **Sign-off** — a fixed closing phrase at the end of the day.

Content rules: only offered feeds, the resources they link to, official APIs and official downloads (no scraping); fetched news text is never read verbatim; only human-made Japanese goes on air. Source terms were read for private, non-commercial use: run the radio only for private listening in your own home, and check the terms of each source yourself.

## Architecture

- **Orchestrator** — a typed MAF `Workflow` in the director host: `Select`, news executor, a switch on the news result (with `LastGoodBulletinExecutor` when there is no fresh news), pairs executor, podcast candidate, `RunningOrderExecutor`; checkpointed and resumed after a crash. One run prepares each block while the block before it plays. The LLM writes only the spoken wording.
- **Writer** — a `ChatClientAgent` over a llama.cpp server, behind A2A in its own host on the GPU board. The director sends the title and checks the text; without the writer, only the fresh news is missing. A second instance on the director board, with a model of its own on the NPU, gives the first translation of a Japanese headline.
- **Speech** — a custom `AIAgent` behind A2A in its own executable (sherpa-onnx, Kokoro English voice, CPU). It isolates the native stack and the GPL-3.0-or-later G2P package.
- **Playout** — a hosted service in the director host (`pw-play`, PipeWire), the only component that plays to the speaker: air clock, hard out, fill, gain, as-run log.
- **Audio output agent** — a program of its own beside the radio, with four MCP tools: `mute`, `unmute`, `set_level` and `state` of the room speaker. The touch display calls it; the radio plays on without it.
- **Controls and observability** — loopback routes of the director for the status, the pause of the broadcast and development runs; OpenTelemetry from every host; record and replay of model responses for local tests.
- **Newsroom status** — a card for each of the 16 personas (responsibility, skills, limits) and the present state and block of each, as a page beside the LAN page; the states also as an AG-UI stream that a read-only token opens. It changes nothing and carries no fetched text.

The project recreates the personas of a 1940s BBC newsroom as agents ([role map](docs/grounding/radio-lab-role-mapping.md)); code uses modern broadcast terms.

## Status

Milestones M0–M10 are built and checked on the boards. M11, the all-day broadcast with the audio output agent, is built; its checks on the boards are open. The director board prepares and airs the blocks, with a LAN page; a killed director resumes with no content played twice; the writer runs in its own host on the GPU board, behind A2A; a touch display shows the entry on air, with readings above the kanji, and mutes the room speaker. Several podcast shows take turns, with an episode archive, a stock and repeats; on days with few English items, Japanese headlines in English fill the bulletin. The gate of that last part was missed, and the measured error rate (28 % of the aired texts, Internal lab measurement) is accepted, and so are 7 shows with 840 stated hours for a target of 8 and 1,000. A page shows what each of the 16 personas does now, with its card. Open: the nippon.com wording check; until it passes, no scheduled programme uses that feed. Next: M12 (music) and M13 (languages).

## Documents

- [docs/ideas/lab-radio.md](docs/ideas/lab-radio.md) — decision document
- [docs/research/lab-radio-research.md](docs/research/lab-radio-research.md) — research
- [docs/ideas/after-v1.md](docs/ideas/after-v1.md) — parked features
- [docs/grounding/](docs/grounding/) — newsroom personas and their agents
- [docs/experiments/](docs/experiments/) — gate records (G1–G4) and milestone exit records (M0–M10)
- [AGENTS.md](AGENTS.md) — workflow, writing, licence and privacy rules

## Set-up

Build and test with `scripts/verify.sh`: it needs the .NET SDK pinned in `global.json` (11), the ASP.NET Core 10 runtime (the projects target `net10.0`) and `uv`. Boards: [deploy/README.md](deploy/README.md). Endpoints, tokens and state-root paths come from the environment or user-secrets, never from tracked files. Before a first commit, read `AGENTS.md` and enable the hooks:

```sh
git config core.hooksPath .githooks
```

## Licensing

Source only: no committed build outputs, containers, models, voices or `espeak-ng-data`.

- Default: Apache-2.0 ([LICENSE](LICENSE))
- Speech agent host and its in-process tests (`src/LabRadio.Speech.Host/`, `tests/LabRadio.Speech.Host.Tests/`) and the two site listings of roles 07 and 09: GPL-3.0-or-later
- Vendored Spec Kit files and the MAF builder skill: MIT
- The font of the display tests (`tests/LabRadio.Tests/Fixtures/fonts/`): OFL-1.1
- The list of common English words (`src/LabRadio.Director.Host/Gate/Data/common-words.txt`): the notices of SCOWL (`LICENSES/LicenseRef-SCOWL.txt`)

`REUSE.toml` maps every path; `THIRD-PARTY-NOTICES.md` lists third-party packages, assets and content.
