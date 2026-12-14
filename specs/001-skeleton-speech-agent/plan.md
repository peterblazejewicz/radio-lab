# Implementation Plan: M0 skeleton and speech agent

**Branch**: `specs/001-skeleton-speech-agent` | **Date**: 2026-12-13 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/001-skeleton-speech-agent/spec.md`

## Summary

M0 builds the solution skeleton and the speech agent: a custom `AIAgent` (`labradio.speech`) in
its own GPL-3.0-or-later executable, reached only over A2A (HTTP+JSON, envelope as JSON in
`TextContent`). It phonemises English with the GPL G2P package, checks every word, synthesises
with sherpa-onnx and the Kokoro English model, checks the output, and stores the WAV under a
content-hash key. The Apache-2.0 director host calls it from an on-demand ident control route,
downloads the audio, and plays the static ident on the room speaker with `pw-play`. Both hosts
check the control token on every route, read every machine value from the environment, and
export traces and logs over OTLP. A tracked asset manifest and a C# fetch tool provide the model,
voice and `espeak-ng-data` files with pinned hashes. Exit: one A2A call on the board in a
Release build, the ident heard, and K3 (pronunciation front end) passed. Research:
[research.md](research.md).

## Technical Context

**Language/Version**: C# on .NET; SDK pinned by `global.json`; product target `net10.0`.

**Primary Dependencies**: Microsoft Agent Framework 1.29.0 and its A2A layers
(`Microsoft.Agents.AI.A2A` 1.29.0-rc1, `Microsoft.Agents.AI.Hosting.A2A(.AspNetCore)`
1.29.0-preview.261207.1, `A2A`/`A2A.AspNetCore` 1.0.0-preview4), `System.Text.Json` 11.0.1 pin;
`org.k2fsa.sherpa.onnx` 2.0.4; `com.github.csukuangfj.piper.phonemize` 1.6.1 (speech host
only); OpenTelemetry 1.21.0 (hosting, OTLP exporter); ASP.NET Core; `SharpZipLib` (fetch tool
only); `Roslynator.Analyzers` 5.0.1 (build).

**Storage**: files in each host's state root (audio by content hash; no database).

**Testing**: xUnit v3 on Microsoft.Testing.Platform (`xunit.v3.mtp-v2` 4.0.4);
`Microsoft.AspNetCore.Mvc.Testing` 10.0.16; `Microsoft.Extensions.TimeProvider.Testing`.

**Target Platform**: linux-arm64 (director board, CPU only, PipeWire, systemd user units);
win-x64 or linux-x64 workstation for development and tests.

**Project Type**: two ASP.NET Core service hosts (agent hosts), shared libraries, and C#
file-based tools.

**Performance Goals**: synthesis about real time on the board CPU (internal lab measurement, RTF
about 0.6–1.2); the call budget allows a two-sentence brief.

**Constraints**: GPL code only in the speech process (constitution I); `dotnet test` needs no
board, audio device or live model (III); `TimeProvider` for all time (IV); no `Workflow` until
M1 (V); loopback binding for both hosts in M0.

**Scale/Scope**: one listener persona, one ident, two hosts on one board; M0 budget 3 sessions
(range 3–4, lab-radio §8).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Pre-research | Post-design | Evidence |
|---|---|---|---|
| Purpose | pass | pass | M0 teaches a custom `AIAgent` behind A2A and OpenTelemetry; the ident is the audible result |
| I. Boundaries, GPL isolation, endpoint trust | pass | pass | GPL package only in `LabRadio.Speech.Host` and its tests; A2A only; GPL isolation test (R13); bearer on every route plus fallback policy (R8); loopback binding; audio by `id`; in M0 the director's `IAudioPlayer` is the only component that opens the audio sink, and it moves under playout in M1 |
| II. Code first, fail closed | pass | pass | no LLM in M0; the ident route catches every exception and returns an outcome; explicit `HttpClient.Timeout` shorter than the budget; one retry with the same key (R7) |
| III. Test-first | pass | pass | tests first for the envelope codec, word check, output check, key and store, auth matrix, retries, download checks, config validation; fakes for synthesis, speech server, player and clock (R12) |
| IV. Determinism, clocks, runtime safety | pass | pass with one exception | `TimeProvider` for budgets, watchdog and fake-clock tests; fail-closed settings (contracts/configuration.md); ICU on. Exception: `HttpClient.Timeout` (Complexity Tracking) |
| V. Simplicity, milestone discipline | pass | pass | no `Workflow`, playout service, as-run log or gain in M0; one shared project justified by L.2 (R1) |
| VI. Content compliance, licence hygiene | pass | pass | no feeds in M0; ident discloses the synthetic voice; assets fetched with pinned hashes, never committed; notices rows with each new package (R17) |

## Project Structure

### Documentation (this feature)

```text
specs/001-skeleton-speech-agent/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/           # Phase 1: a2a-speak.md, speech-http.md, configuration.md, asset-manifest.md
├── checklists/          # spec quality checklist
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
Directory.Build.props            # net10.0, Nullable, TreatWarningsAsErrors, AnalysisLevel, EnforceCodeStyleInBuild, docs file, NuGet audit, ICU on
Directory.Packages.props         # central exact versions, transitive pinning
LabRadio.slnx

src/
├── LabRadio.Contracts/          # Apache-2.0: envelope, SpeakPayload, SpeakResult, SpeechError, codec
├── LabRadio.ServiceDefaults/    # Apache-2.0: bearer auth handler, telemetry set-up (empty resource), settings validation helpers
├── LabRadio.Director.Host/      # Apache-2.0: ident control route, speech client (A2AAgent), audio download, pw-play player
└── LabRadio.Speech.Host/        # GPL-3.0-or-later: SpeechAgent, front end + word check, synthesiser, output check, store, watchdog, card, audio route, asset check

tests/
├── LabRadio.Tests/              # Apache-2.0: contracts, ServiceDefaults, director (fake A2A speech server, fake player, fake clock), GPL isolation, manifest format
├── LabRadio.Speech.Host.Tests/  # GPL-3.0-or-later: front end, word check, output check, key/store, agent without A2A, A2A replay, publish check, K3 expansion measure (Explicit)
└── fixtures/k3/                 # hand-written K3 edge-case set and expansion fixture (expansion.json)

tools/
├── fetch-assets.cs              # file-based app: download, verify, extract (FR-027)
└── k3-run.cs                    # file-based app: K3 runner over A2A (Apache-2.0)

deploy/
├── assets.json                  # asset manifest (public URLs, SHA-256)
├── labradio.env.example         # placeholders only (AGENTS.md 9.2)
├── systemd/labradio-speech.service
├── systemd/labradio-director.service
└── README.md                    # dashboard, fetch, publish, stop/rsync/start, board checks
```

**Structure Decision**: two hosts and two shared libraries split by licence (AGENTS.md L.1–L.3),
one test project per licence, file-based tools for one-off operator tasks, and a `deploy/` folder
for the tracked, placeholder-only deploy files. `LabRadio.Speech.Host` and
`LabRadio.Speech.Host.Tests` match the GPL paths of `REUSE.toml` and `.editorconfig`.

## Implementation order (for /speckit-tasks)

1. Build skeleton: `Directory.Build.props`, `Directory.Packages.props`, solution, empty projects
   with SPDX headers; `reuse lint` and the GPL isolation test first (US3).
2. Contracts and `ServiceDefaults`: envelope codec, bearer handler, settings validation,
   telemetry with an empty resource; tests first.
3. Speech host without A2A: front end and word check, output check, key and store, lock and
   watchdog, asset check; fake synthesiser in tests (US1).
4. Speech host behind A2A: `SpeechAgent`, hosting, card, audio route, auth matrix, replay test,
   publish check (US1, US3).
5. Director host: speech client with retry, download, player, ident route with busy and failure
   outcomes; fake speech server, fake player, fake clock (US2).
6. Assets and deploy: manifest, fetch tool, unit templates, sample environment, deploy README
   (FR-025, FR-027).
7. K3 runner, edge-case set and expansion fixture (rule stated, SHA-256 recorded first); K3 run
   and expansion measure (US4, R18).
8. Board: deploy, exit check, ident, sink check; experiment record.

## Risks

- `pw-play` with the speaker absent falls back to another sink (board probe T068): closed by
  the named sink with `node.dont-reconnect` (T073, T077, T078); the board re-run (T079) passed.
- Two `pw-play` processes (lead-in, then ident) may let the USB output sleep between them; if the
  first word is clipped, the lead-in and the ident are written into one temporary WAV for the
  player (playout's file is not changed).
- espeak misreads abbreviations, currency and dates; the K3 expansion measure counts it per class
  (R18); each misread class needs a decision before the M1 specification starts.
- File-based tools may not pick up central package versions (R14): pin with `#:package`.
- Cross-publish for linux-arm64 from the workstation is untested in this repository: the publish
  test is the first check.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV: `HttpClient.Timeout` is a timeout that does not take `TimeProvider` | Constitution II and lab-radio §3.5 require an explicit `HttpClient` timeout shorter than the budget; the budget itself uses a `TimeProvider` token | Only a `TimeProvider` token leaves the 100 s default in force (forbidden by II); only `HttpClient.Timeout` makes budgets untestable with a fake clock |
