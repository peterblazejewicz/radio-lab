---

description: "Task list for M0 skeleton and speech agent"
---

# Tasks: M0 skeleton and speech agent

**Input**: Design documents from `specs/001-skeleton-speech-agent/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first). Each story's tests are written first and fail
before its implementation. `dotnet test` needs no board, audio device or live model; board checks
are named tasks in the last phase.

**Rules for every task**: check each MAF, A2A and .NET API against the pinned package
(AGENTS.md A.3); consult the vendored `agent-framework-builder-dotnet` skill before a MAF pattern
is chosen (A.6); SPDX headers on every source file (L.4; GPL-3.0-or-later under
`src/LabRadio.Speech.Host/` and `tests/LabRadio.Speech.Host.Tests/`); every time value through
`TimeProvider` (constitution IV); a new package, asset or content source adds its
`THIRD-PARTY-NOTICES.md` row in the same change (L.7); no lab value in any tracked file (AGENTS.md
3, 4, 9).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an open task)
- **[Story]**: US1 (speak), US2 (ident), US3 (skeleton, boundaries, deploy), US4 (K3)

---

## Phase 1: Setup (build skeleton)

**Purpose**: an empty solution that builds in Release with 0 warnings (plan "Implementation
order" step 1)

- [X] T001 Create `Directory.Build.props` per research.md R11: `net10.0`, `Nullable` enable, `TreatWarningsAsErrors`, `AnalysisLevel` latest-recommended, `EnforceCodeStyleInBuild`, `GenerateDocumentationFile`, `NuGetAudit` with mode `all`, `InvariantGlobalization` false, and `Roslynator.Analyzers` as a private analyser reference
- [X] T002 Create `Directory.Packages.props` with central management, transitive pinning and the exact versions of plan.md "Technical Context" (MAF 1.29.0 and its three A2A layers in lock-step, `System.Text.Json` 11.0.1, OpenTelemetry 1.21.0, `xunit.v3.mtp-v2` 4.0.4, `Microsoft.AspNetCore.Mvc.Testing` 10.0.16, `Microsoft.Extensions.TimeProvider.Testing` 10.0.x, `Roslynator.Analyzers` 5.0.1); verify each version against the package source (A.3)
- [X] T003 Create the six projects with SPDX headers and add them to `LabRadio.slnx`: `src/LabRadio.Contracts/LabRadio.Contracts.csproj`, `src/LabRadio.ServiceDefaults/LabRadio.ServiceDefaults.csproj` (classlibs), `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj`, `src/LabRadio.Speech.Host/LabRadio.Speech.Host.csproj` (`Microsoft.NET.Sdk.Web`), `tests/LabRadio.Tests/LabRadio.Tests.csproj`, `tests/LabRadio.Speech.Host.Tests/LabRadio.Speech.Host.Tests.csproj` (xUnit v3 on Microsoft.Testing.Platform); project references follow AGENTS.md L.2 (no project references the speech host except its tests); hosts declare `InternalsVisibleTo` for their test project
- [X] T004 Add `THIRD-PARTY-NOTICES.md` rows for `Roslynator.Analyzers`, `xunit.v3.mtp-v2`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Extensions.TimeProvider.Testing` and OpenTelemetry (research.md R17; licence checked on nuget.org)
- [X] T005 Gate the skeleton: `dotnet build -c Release` has 0 warnings, `dotnet test -c Release` runs, `reuse lint` (reuse-tool 6.x via `uv tool`) passes, and `git check-ignore` confirms `.env`, `deploy/*.env`, `appsettings.*.local.json` and `launchSettings.json` are ignored (AGENTS.md 9.3); extend `.gitignore` only if a check fails

**Checkpoint**: empty solution builds and tests in Release with 0 warnings

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: the contracts project, the shared host services and the GPL boundary guard (plan
step 2). No user story starts before this phase ends.

### Tests (write first, must fail) ⚠️

- [X] T006 [P] GPL isolation test in `tests/LabRadio.Tests/Licensing/GplIsolationTests.cs` (FR-023, research.md R13): reads `obj/project.assets.json` of every project except the speech host and its tests and fails if `libraries` holds `com.github.csukuangfj.piper.phonemize`; asserts it scanned at least the four Apache-2.0 projects and that the speech host's own assets file holds the package; a missing assets file fails with "project not restored: run `dotnet restore` on the solution"
- [X] T007 [P] Envelope codec tests in `tests/LabRadio.Tests/Contracts/SpeechEnvelopeCodecTests.cs`: snake_case round trip, unknown fields ignored, exactly one of `result` and `error` (data-model.md `Envelope.result`, `Envelope.error`), `idempotency_key` length and pattern (`Envelope.idempotency_key`), `SpeakResult.id` 64 lower-case hex and `SpeakResult.seconds` > 0 with three decimals, closed error-code list (`SpeechError.code`, contracts/a2a-speak.md)
- [X] T008 [P] Control-token authentication tests in `tests/LabRadio.Tests/ServiceDefaults/ControlTokenAuthenticationTests.cs` (FR-019, research.md R8): missing and wrong token give 401 before the endpoint runs; the correct token passes; a route mapped without a policy is refused by the fallback policy; the log holds the credential name and "present" or "missing", never the value
- [X] T009 [P] Shared settings tests in `tests/LabRadio.Tests/ServiceDefaults/HostSettingsTests.cs` (FR-020, contracts/configuration.md "Both hosts"): each required key missing or invalid in turn stops start-up and the log names the key, never the value; token ≥ 32 characters; port 1024–65535; `BindAddress` unset means loopback and a non-loopback address is refused (FR-012, FR-018); `StateRoot` an existing, writable absolute folder; OTLP endpoint `http` or `https`; OTLP headers present
- [X] T010 [P] Telemetry resource test in `tests/LabRadio.Tests/ServiceDefaults/TelemetryResourceTests.cs` (FR-021, AGENTS.md 10.4): with an in-memory exporter, the exported resource holds only `service.*` and `telemetry.sdk.*` keys, also when `OTEL_RESOURCE_ATTRIBUTES` sets `host.name`; start-up does not block on an unreachable endpoint

### Implementation

- [X] T011 [P] Contract records with XML docs in `src/LabRadio.Contracts/`: `SpeechEnvelope.cs`, `SpeakPayload.cs`, `SpeakResult.cs`, `SpeechError.cs`, `SpeechErrorCode.cs` (data-model.md `Envelope.op`, `Envelope.version`, `Envelope.idempotency_key`, `Envelope.payload`, `Envelope.result`, `Envelope.error`, `SpeakPayload.text`, `SpeakResult.id`, `SpeakResult.seconds`, `SpeechError.code`, `SpeechError.message`, `SpeechError.detail`); no speech-internal type (FR-022)
- [X] T012 Envelope codec in `src/LabRadio.Contracts/SpeechEnvelopeCodec.cs` (`System.Text.Json`, snake_case, validation that returns the typed error of contracts/a2a-speak.md) so T007 passes (depends on T011)
- [X] T013 [P] Control-token authentication handler and registration (scheme, default and fallback policy) in `src/LabRadio.ServiceDefaults/Authentication/ControlTokenAuthenticationHandler.cs` and `src/LabRadio.ServiceDefaults/Authentication/ControlTokenAuthenticationExtensions.cs` (SHA-256 then `CryptographicOperations.FixedTimeEquals`) so T008 passes
- [X] T014 [P] Shared settings and loopback binding in `src/LabRadio.ServiceDefaults/Configuration/HostSettings.cs` and `src/LabRadio.ServiceDefaults/Configuration/HostSettingsExtensions.cs`: options bound from configuration, validated with `ValidateOnStart`, failure message names the key only, Kestrel listens on the loopback address and `LabRadio:Port` so T009 passes
- [X] T015 [P] Telemetry set-up in `src/LabRadio.ServiceDefaults/Telemetry/TelemetryExtensions.cs` (research.md R10): `ResourceBuilder.CreateEmpty().AddService(...)`, traces and logs over OTLP, sources `Experimental.Microsoft.Agents.AI`, `A2A`, `A2A.AspNetCore`, `Microsoft.AspNetCore`, `System.Net.Http` plus the host's own, so T010 passes
- [X] T016 Add `org.k2fsa.sherpa.onnx` and `com.github.csukuangfj.piper.phonemize` to `Directory.Packages.props`, reference both from `src/LabRadio.Speech.Host/LabRadio.Speech.Host.csproj` and the piper package directly from `tests/LabRadio.Speech.Host.Tests/LabRadio.Speech.Host.Tests.csproj` (research.md R12), so T006 passes; confirm the existing notices rows match the versions

**Checkpoint**: contracts, auth, settings, telemetry and the GPL guard are green

---

## Phase 3: User Story 1 - Render a phrase through the speech agent (Priority: P1) 🎯 MVP

**Goal**: the speech host serves `speak` over A2A, returns an audio `id` and `seconds`, and
serves the stored WAV by `id` (FR-001 to FR-013, FR-027).

**Independent Test**: start the speech host on loopback on the workstation with the fetched
assets and call it from a test client with the control token; no board, no audio device.

### Tests for User Story 1 (write first, must fail) ⚠️

- [X] T017 [P] [US1] Hand-written `tokens.txt` subset fixture in `tests/LabRadio.Speech.Host.Tests/Fixtures/tokens-subset.txt` with a README beside it stating it is hand-written, not a copy of the model file (research.md R12, AGENTS.md L.6)
- [X] T018 [P] [US1] Word-check tests in `tests/LabRadio.Speech.Host.Tests/FrontEnd/WordCheckTests.cs` against the real piper front end and the `espeak-ng-data` of the build output: the three rules and their order of data-model.md "Front-end word check"; kanji, emoji and a word outside the allow-list give `no_phonemes` naming the first failing word; a codepoint missing from the token map (after the `c` + U+0327 → `ç` merge) gives `no_phonemes`; empty sentences are removed
- [X] T019 [P] [US1] Output-check tests in `tests/LabRadio.Speech.Host.Tests/Synthesis/OutputCheckTests.cs` with generated sample buffers: the silence and duration rules of data-model.md "Output check" each give `verify_failed` with `silent` or `duration`
- [X] T020 [P] [US1] Key and store tests in `tests/LabRadio.Speech.Host.Tests/Storage/AudioStoreTests.cs`: `profile_hash` over the canonical JSON of data-model.md "Synthesis profile" changes with each field; `id` per data-model.md "Audio key and stored audio" (`SpeakResult.id`); write to `<id>.part` then rename; `*.part` deleted at start-up; `seconds` read from the WAV header (`SpeakResult.seconds`)
- [X] T021 [P] [US1] Speech service tests without A2A in `tests/LabRadio.Speech.Host.Tests/Synthesis/SpeechServiceTests.cs` with a fake synthesiser and `FakeTimeProvider`: 10 repeated requests give the same `id` with 0 new syntheses (SC-003); two concurrent calls synthesise once (FR-007); empty and over-cap text give `invalid_text` with `length=<n>` (FR-009); 0 samples give `synthesis_failed`; a call past `HardLimit` triggers the exit callback (FR-010); no audio is stored on any error
- [X] T022 [P] [US1] Asset check tests in `tests/LabRadio.Speech.Host.Tests/Assets/AssetCheckTests.cs` with a temporary folder and a test manifest: a missing file and a file changed by one byte each stop the check and name the file; the tree hash follows contracts/asset-manifest.md (FR-013)
- [X] T023 [P] [US1] Speech settings tests in `tests/LabRadio.Speech.Host.Tests/Configuration/SpeechSettingsTests.cs`: each key of contracts/configuration.md "Speech host" missing or out of range in turn stops start-up and logs the key name only (SC-010)
- [X] T024 [P] [US1] HTTP tests in `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostHttpTests.cs` with `WebApplicationFactory` and the fake synthesiser: card, `speak` and audio routes each with a missing and a wrong token give 401 and the agent does not run (6 of 6, SC-004); the card holds the fields of contracts/a2a-speak.md "Agent card"; `/audio/{id}` gives 400 for a non-matching `id`, 404 when not stored, 200 `audio/wav` with `Content-Length` (contracts/speech-http.md)
- [X] T025 [P] [US1] A2A replay test in `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechA2AReplayTests.cs` with hand-written recorded envelopes in `tests/LabRadio.Speech.Host.Tests/Fixtures/replay/`: one success and one case per error code of contracts/a2a-speak.md, metadata that disagrees with the envelope (`invalid_envelope`, `detail` = `metadata`), and the key-echo rule (FR-026)
- [X] T026 [P] [US1] Start-up test in `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostBindingTests.cs`: a non-loopback `BindAddress` stops the real host builder before it serves (FR-012; `TestServer` ignores binding, research.md R9)

### Implementation for User Story 1

- [X] T027 [P] [US1] Speech settings in `src/LabRadio.Speech.Host/Configuration/SpeechSettings.cs` (contracts/configuration.md "Speech host"; `Sid` 0–10 because sherpa-onnx replaces an out-of-range id silently, research.md R5) so T023 passes
- [X] T028 [P] [US1] Asset manifest reader and start-up check in `src/LabRadio.Speech.Host/Assets/AssetManifest.cs` and `src/LabRadio.Speech.Host/Assets/AssetCheck.cs`; link `deploy/assets.json` as an embedded resource in the speech host project (research.md R14) so T022 passes
- [X] T029 [P] [US1] Front end in `src/LabRadio.Speech.Host/FrontEnd/PiperFrontEnd.cs`, `src/LabRadio.Speech.Host/FrontEnd/WordCheck.cs` and `src/LabRadio.Speech.Host/FrontEnd/TokenMap.cs` (research.md R4; data-model.md "Front-end word check"; `Initialize` once, a result ≤ 0 stops the host) so T018 passes
- [X] T030 [P] [US1] Output check in `src/LabRadio.Speech.Host/Synthesis/OutputCheck.cs` (data-model.md "Output check") so T019 passes
- [X] T031 [P] [US1] Synthesis profile and store in `src/LabRadio.Speech.Host/Storage/SynthesisProfile.cs` and `src/LabRadio.Speech.Host/Storage/AudioStore.cs` (data-model.md "Synthesis profile", "Audio key and stored audio") so T020 passes
- [X] T032 [US1] Synthesiser interface and Kokoro implementation in `src/LabRadio.Speech.Host/Synthesis/ISynthesiser.cs` and `src/LabRadio.Speech.Host/Synthesis/KokoroSynthesiser.cs` (research.md R5: `OfflineTtsConfig`, `GenerateWithConfig` with `PhonemeCodepoints`, `Sid`, `Speed`, `NumThreads`, provider `cpu`)
- [X] T033 [US1] Speech service in `src/LabRadio.Speech.Host/Synthesis/SpeechService.cs`: text cap, front end, `SemaphoreSlim(1)` with the store check after the lock, synthesis on a dedicated thread, watchdog on `TimeProvider` that logs and exits non-zero past `HardLimit`, output check, store (research.md R6) so T021 passes (depends on T029–T032)
- [X] T034 [US1] Custom `AIAgent` `labradio.speech` in `src/LabRadio.Speech.Host/Agent/SpeechAgent.cs` (research.md R2: the five abstract members, both run methods call one method, empty session; envelope from the one `TextContent` and `op`/`version` metadata via the codec; reply envelope as one `TextContent`) (depends on T012, T033)
- [X] T035 [US1] Host wiring in `src/LabRadio.Speech.Host/Program.cs` and `src/LabRadio.Speech.Host/Hosting/AgentCardFactory.cs`: settings, asset check and `*.part` clean-up before serving, `AddA2AServer` (`IHostApplicationBuilder` overload), `MapA2AHttpJson(agent, "/speech")`, hand-built card via `MapWellKnownAgentCard` with HTTP+JSON binding, `GET /audio/{id}`, `.RequireAuthorization()` on every group plus the fallback policy, telemetry; so T024–T026 pass
- [X] T036 [P] [US1] Manifest format test in `tests/LabRadio.Tests/Deploy/AssetManifestFormatTests.cs`: `deploy/assets.json` parses, every `sha256` is 64 lower-case hex, no placeholder value, every URL is `https` on a public host, no lab value (contracts/asset-manifest.md)
- [X] T037 [US1] Fetch tool `tools/fetch-assets.cs` (C# file-based app, Apache-2.0; research.md R14; contracts/asset-manifest.md): download to a cache, archive hash before extraction, extract only the listed files and the tree (bzip2 via `SharpZipLib` then `System.Formats.Tar`; `.nupkg` via `ZipFile`), file and tree hashes after, any mismatch exits non-zero with nothing extracted; packages pinned with `#:package` equal to `Directory.Packages.props` if central versions do not apply (verify, R14); add the `SharpZipLib` notices row
- [X] T038 [US1] Pin the `<pinned at implement>` values of `deploy/assets.json` from one verified download (archive hashes known; file and tree hashes computed), then run the fetch into an untracked `<asset-root>`: exit 0, and an archive changed by one byte is rejected (SC-011 workstation half)
- [X] T039 [US1] Workstation check of US1: start the speech host from an untracked environment file with the fetched assets, call `speak` and `/audio/{id}` from a test client, confirm non-silent audio, a repeated `id`, and calibrate the constants of `src/LabRadio.Speech.Host/Synthesis/OutputCheck.cs` once on these first runs (research.md R5); keep the counts for the M0 experiment record

**Checkpoint**: US1 works alone on the workstation; the MVP

---

## Phase 4: User Story 2 - The static ident on the room speaker (Priority: P2)

**Goal**: the director host's `POST /control/ident` renders the ident through the speech agent,
downloads it, plays it after a silent lead-in and reports the outcome (FR-014 to FR-018).

**Independent Test**: on the workstation with a fake speech server and a fake player; on the
board, call the route and listen (Phase 7).

### Tests for User Story 2 (write first, must fail) ⚠️

- [X] T040 [P] [US2] Fake A2A speech server in `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs`: a fake `AIAgent` behind `MapA2AHttpJson` and an `/audio/{id}` route in a test server, with scripted behaviours (success, typed error, delay past the timeout, connection refused, short or mis-sized download), plus a fake player in `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs` (FR-026, constitution I)
- [X] T041 [P] [US2] Speech client tests in `tests/LabRadio.Tests/Director/SpeechClientTests.cs` with `FakeTimeProvider`: one retry on a transport error or timeout with the same idempotency key (data-model.md `Envelope.idempotency_key`); no retry on `A2AException` or a typed error; the budget comes from the `TimeProvider` token; `HttpClient.Timeout` is the configured value (FR-014, research.md R7)
- [X] T042 [P] [US2] Download tests in `tests/LabRadio.Tests/Director/AudioDownloaderTests.cs`: accepted only per data-model.md "Director audio copy"; a short or mis-sized file is deleted, retried once, then `download_failed`; an existing final file skips the download; `*.part` files are deleted at start-up (FR-015)
- [X] T043 [P] [US2] Player tests in `tests/LabRadio.Tests/Director/PwPlayPlayerTests.cs` with a fake process runner: the child environment holds only `XDG_RUNTIME_DIR` and, when set, `PIPEWIRE_RUNTIME_DIR`; the lead-in WAV has the configured length; a non-zero exit gives `sink_unavailable` (FR-016, research.md R7)
- [X] T044 [P] [US2] Ident route tests in `tests/LabRadio.Tests/Director/IdentRouteTests.cs`: `played`; `failed` with each reason of contracts/speech-http.md (`speech_unavailable`, `speech_error`, `download_failed`, `sink_unavailable`), each in 3 of 3 runs with the host still serving and one log line with outcome and reason (SC-005); 409 `busy` during a run; 401 without the token (data-model.md "Ident run")
- [X] T045 [P] [US2] Director settings tests in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs`: each key of contracts/configuration.md "Director host" missing or invalid in turn stops start-up and logs the key only; `CallTimeout` < `CallBudget` ≤ 300 s; `DownloadTimeout` ≤ 60 s and < `CallBudget`; `LeadIn` 0–3 s; a non-loopback `BindAddress` stops the real host builder (FR-018)

### Implementation for User Story 2

- [X] T046 [P] [US2] Director settings in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs` so T045 passes
- [X] T047 [P] [US2] Speech client in `src/LabRadio.Director.Host/Speech/SpeechClient.cs`: `new A2AAgent(new A2AHttpJsonClient(baseUrl, httpClient))` with `UseOpenTelemetry`, control token header, explicit `HttpClient.Timeout`, `TimeProvider` budget, one retry with the same key (research.md R7) so T041 passes
- [X] T048 [P] [US2] Audio downloader in `src/LabRadio.Director.Host/Speech/AudioDownloader.cs` (data-model.md "Director audio copy") so T042 passes
- [X] T049 [P] [US2] Player in `src/LabRadio.Director.Host/Playback/IProcessRunner.cs`, `src/LabRadio.Director.Host/Playback/PwPlayPlayer.cs` and `src/LabRadio.Director.Host/Playback/SilenceWav.cs`: lead-in then ident on the default sink (FR-016) so T043 passes (superseded by T073 and T077: named sink, FR-016 as clarified 2026-12-13)
- [X] T050 [US2] Ident service in `src/LabRadio.Director.Host/Ident/IdentService.cs`: states and outcomes of data-model.md "Ident run", busy guard, catches every exception, one activity and one log line per run (depends on T047–T049)
- [X] T051 [US2] Host wiring in `src/LabRadio.Director.Host/Program.cs`: settings, `*.part` clean-up, auth with fallback policy, telemetry, `POST /control/ident` returning the bodies of contracts/speech-http.md, so T044 passes

**Checkpoint**: US1 and US2 pass on the workstation; the ident route reaches the player step and
reports `sink_unavailable` on a machine without PipeWire

---

## Phase 5: User Story 3 - Skeleton, boundaries and minimal deploy (Priority: P3)

**Goal**: licence checks, one trace across both hosts, publish for linux-arm64, and deploy files
for two user units (FR-021, FR-023 to FR-025).

**Independent Test**: build, test and publish on the workstation; the board run is in Phase 7.

### Tests for User Story 3 (write first, must fail) ⚠️

- [X] T052 [P] [US3] Publish check in `tests/LabRadio.Speech.Host.Tests/Publish/PublishCheckTests.cs`, trait `Category=Publish`: publishes the speech host self-contained for linux-arm64 to a temporary folder and asserts no `espeak-ng-data` path, the host assembly present and at least one `.so` (FR-024, research.md R13)
- [X] T053 [P] [US3] Trace propagation test in `tests/LabRadio.Tests/Telemetry/TracePropagationTests.cs`: an ident call from the director test host to the fake speech server produces one trace id across both servers, captured with an in-memory exporter (FR-021, SC-009 workstation half)

### Implementation for User Story 3

- [X] T054 [P] [US3] Service unit templates `deploy/systemd/labradio-speech.service` and `deploy/systemd/labradio-director.service` (research.md R16: user units, placeholders only, director `After=` and `Wants=` the speech unit and PipeWire, `Restart=on-failure`, `EnvironmentFile=` of the untracked file) (FR-025)
- [X] T055 [P] [US3] Sample environment `deploy/labradio.env.example` with every key of contracts/configuration.md and placeholders only (AGENTS.md 9.2)
- [X] T056 [US3] `deploy/README.md`: pinned Aspire dashboard tag and OTLP API-key start, asset fetch, linux-arm64 self-contained publish of both hosts, stop director then speech, `rsync --delete` of hosts and the asset folder, `daemon-reload`, start speech then director, and the board checks of quickstart.md §6 (depends on T054, T055); add the Aspire dashboard and reuse-tool rows to `THIRD-PARTY-NOTICES.md` §4
- [X] T057 [US3] Run `specs/001-skeleton-speech-agent/quickstart.md` §2–§4 on the workstation: Release build 0 warnings, all tests pass including `Category=Publish`, `reuse lint` 0 errors (SC-007, SC-008), both hosts start from untracked environment files, removing each required key in turn stops the host and logs the key name (SC-010), and 3 of 3 ident calls show one trace in the dashboard with only `service.*` and `telemetry.sdk.*` resource keys (SC-009)

**Checkpoint**: the solution is ready to deploy

---

## Phase 6: User Story 4 - Pronunciation front end measured (K3) (Priority: P4)

**Goal**: the K3 runner and the expansion measure report the pass counts of SC-006.

**Independent Test**: run the K3 input set through a running speech host on the workstation and
the expansion measure as an explicit test.

### Tests for User Story 4 (write first, must fail) ⚠️

- [X] T058 [P] [US4] Expansion comparison tests in `tests/LabRadio.Speech.Host.Tests/K3/ExpansionComparisonTests.cs` with stubbed phonemes: punctuation, stress and length marks removed; equal phoneme sequence and sentence count = `expanded`, otherwise `misread` with the closest expected form; the fixture parses with 21 items in 7 classes (research.md R18; data-model.md "K3 expansion fixture")

### Implementation for User Story 4

- [X] T059 [P] [US4] Hand-written expansion fixture `tests/fixtures/k3/expansion.json` and its README (data-model.md "K3 expansion fixture": 7 classes × 3 items, carrier sentences, every common AP read-aloud form; no feed text, AGENTS.md L.6)
- [X] T060 [P] [US4] Hand-written K3 edge-case set `tests/fixtures/k3/edge-cases.json` and its README: digits, dates, abbreviations and 20 Japanese names in English sentences (spec US4 scenario 2), no feed text
- [X] T061 [US4] Comparison function in `tests/LabRadio.Speech.Host.Tests/K3/ExpansionComparison.cs` so T058 passes, and the `Explicit` measure in `tests/LabRadio.Speech.Host.Tests/K3/ExpansionMeasureTests.cs` that phonemises with the real front end and writes per-class counts and misread items under `<state-root>/k3/` (passes whenever the report is written)
- [X] T062 [US4] K3 runner `tools/k3-run.cs` (C# file-based app, Apache-2.0, A2A client only; research.md R15): reads the development briefs from the state root and the edge-case set, calls `speak` per item, writes counts, per-item errors, `seconds`, words per minute, and per-class brief counts (one regular expression per class) to the `--out` folder
- [X] T063 [US4] K3 run on the workstation (`specs/001-skeleton-speech-agent/quickstart.md` §5) with `tools/k3-run.cs`: check the allow-list against the G3 development briefs first (data-model.md "Front-end word check"), record the fixture SHA-256, then run the runner and the explicit measure; pass rule of SC-006 (0 items with a word without phonemes, 20 of 20 longest briefs whole, 21 of 21 fixture items reported); list each misread class for a decision before the M1 specification

**Checkpoint**: K3 results exist for the M0 experiment record

---

## Phase 7: Polish and M0 exit

**Purpose**: board checks, records and cross-cutting checks

- [X] T064 Deploy both hosts and the asset folder to the director board per `deploy/README.md` and run the board checks of quickstart.md §6: exit check 10 of 10 `speak` calls (SC-002), ident 10 of 10 with the first word audible and the voice chosen (SC-001), sink check with the speaker absent (`sink_unavailable`, no other sink; record a fallback if seen), publish folder without `espeak-ng-data`, asset check with one copied file changed by one byte (SC-011 board half), 3 of 3 traces across hosts (SC-009)
- [X] T065 M0 experiment record `docs/experiments/<date>-m0-exit.md` (redacted, AGENTS.md 5.8): counts for SC-001 to SC-011, K3 results, expansion fixture SHA-256, calibrated output-check constants, chosen voice, any `pw-play` fallback
- [X] T066 [P] `THIRD-PARTY-NOTICES.md` lists every package, asset and tool added in M0 with its checked licence (L.7, research.md R17); `reuse lint` passes
- [X] T067 Run the leak check of `.githooks/pre-commit` on the staged diff (AGENTS.md rule 11) and the pre-commit checklist; stage by explicit path only


---

## Phase 8: Board findings (T064 follow-ups)

**Purpose**: close the three findings of the board run (`docs/experiments/2026-12-13-m0-exit.md` §6):
the player falls back to another sink, a failed start-up check crash-loops under systemd, and stack
traces carry absolute build paths. M0 exits after this phase and the re-run board check (T079).

**Independent test**: on the board, the ident with the speaker unplugged reports `failed`,
`sink_unavailable` with no sound on another sink; a copied asset changed by one byte stops the
speech host once, with exit code 78 and no restart.

### Probe first

- [X] T068 Board probe (not part of `dotnet test`): on the director board, read the node name of the speaker sink (`wpctl inspect`), then run `pw-play --target <sink-node-name>` on a short WAV with the speaker present and with a name that does not exist, and with the speaker unplugged; record per case the exit code and the sink that played (`wpctl status` during playback) in `docs/experiments/2026-12-13-m0-exit.md` §6. Outcome A: an absent target fails with a non-zero exit. Outcome B: it falls back; then the player checks that the named sink exists before each play (T073)

### Tests for the board findings (write first, must fail)

- [X] T069 [P] Settings tests in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs`: `LabRadio:Playback:Sink` missing stops start-up and names the key; empty or with characters outside the node-name pattern is invalid and only the key is named (contracts/configuration.md "Director host")
- [X] T070 [P] Player tests in `tests/LabRadio.Tests/Director/PwPlayPlayerTests.cs`: the lead-in and the ident are started with `--target` and the configured sink name; for outcome B of T068, an absent sink gives `false` and no `pw-play` start; the ident route then reports `failed`, `sink_unavailable` (contracts/speech-http.md)
- [X] T071 [P] Start-up exit tests in `tests/LabRadio.Tests/ServiceDefaults/StartupExitTests.cs`: a start-up check failure (missing or invalid setting, failed asset check) gives exit code 78 and one error log line that names the key or the file and holds no exception stack; any other exception is not caught
- [X] T072 [P] Path check in `tests/LabRadio.Speech.Host.Tests/Publish/PublishCheckTests.cs`: the linux-arm64 publish folder holds no file whose bytes contain the absolute repository root path (assemblies and `.pdb` files)

### Implementation for the board findings

- [X] T073 Named sink: `Sink` in `src/LabRadio.Director.Host/Configuration/DirectorSettings.cs` (required, node-name pattern) and `--target <sink>` for both `pw-play` starts in `src/LabRadio.Director.Host/Playback/PwPlayPlayer.cs`; for outcome B of T068, the existence check before each play, through `IProcessRunner`. Update contracts/configuration.md (director table) and `deploy/labradio.env.example` (placeholder only, AGENTS.md 9.2) so T069 and T070 pass
- [X] T074 Start-up exit: a start-up guard in `src/LabRadio.ServiceDefaults/Hosting/StartupExit.cs` used by `src/LabRadio.Speech.Host/Program.cs` and `src/LabRadio.Director.Host/Program.cs`: it runs build and start, catches only the start-up check failures (options validation, asset check), logs the key or file name, and returns exit code 78; the hard-limit `FailFast` path is unchanged. State the exit code in contracts/configuration.md so T071 passes
- [X] T075 [P] Units: `RestartPreventExitStatus=78` in `deploy/systemd/labradio-speech.service` and `deploy/systemd/labradio-director.service`; `deploy/README.md` names the exit code and the reset step (`systemctl --user reset-failed`)
- [X] T076 [P] Source paths: Release builds map the repository root to a neutral path (`PathMap`, or `ContinuousIntegrationBuild` with deterministic source paths) in `Directory.Build.props`, so T072 passes and stack traces hold relative paths only

### Player provider per OS (decided 2026-12-13)

- [X] T077 Player selection tests in `tests/LabRadio.Tests/Director/PlayerSelectionTests.cs` (write first, must fail): with the OS seam set to Linux the registered `IAudioPlayer` is the PipeWire player; with any other OS it is the no-player provider, which returns `false` at once, starts no process (fake `IProcessRunner` sees 0 starts) and logs one line naming the OS; through the ident route that gives `failed`, `sink_unavailable` (contracts/speech-http.md); `IdentService` takes `IAudioPlayer`
- [X] T078 Player provider: `IAudioPlayer` in `src/LabRadio.Director.Host/Playback/IAudioPlayer.cs`; `PwPlayPlayer` implements it (Linux, PipeWire); `NoAudioPlayer` in `src/LabRadio.Director.Host/Playback/NoAudioPlayer.cs` for every other OS; registration in `src/LabRadio.Director.Host/DirectorApp.cs` chosen by `OperatingSystem.IsLinux()` through a seam the tests drive; `IdentService` depends on the interface. `LabRadio:Playback:Sink` stays required on every OS; contracts/configuration.md states it is the output device name of the active provider (PipeWire: the sink `node.name`; no-player provider: ignored), so T077 passes

### Board re-run

- [X] T079 Redeploy to the director board per `deploy/README.md` with the new sink setting in the untracked env file, then: ident 3 of 3 `played` with the speaker present; sink check with the speaker unplugged: `failed`, `sink_unavailable`, no sound on another sink; asset check with one copied byte changed: the speech host exits once with code 78, no core dump, no restart, and its log holds no absolute build path; restore and start both hosts
- [X] T080 Record T068 and T079 in `docs/experiments/2026-12-13-m0-exit.md` (redacted, AGENTS.md 5.8; the sink by role, not by product name) and set the M0 result
- [X] T081 Delivery gate and commit of Phase 8: Release build 0 warnings (format check included, AGENTS.md A.7), `dotnet test`, `reuse lint`, notices complete; stage by explicit path; commit (the leak hook runs; constitution "Delivery cadence")

**Checkpoint**: M0 exits when T079 passes

---

## Dependencies & Execution Order

### Phase dependencies

- Setup (Phase 1) → Foundational (Phase 2) → user stories.
- US1 (Phase 3) needs Phase 2. T038 needs T037; T039 needs T035 and T038.
- US2 (Phase 4) needs Phase 2 only (fake speech server); its board half needs US1.
- US3 (Phase 5): T052 needs T035; T053 needs T051; T057 needs US1 and US2.
- US4 (Phase 6): T058–T061 need Phase 2 and T029; T062–T063 need a running speech host (T039).
- Phase 7 needs US1 to US4.
- Phase 8 needs Phase 7. T073 needs T068 (its outcome picks the sink check); T069–T072 are red before T073–T076, T077 before T078; T078 needs T077 and T073; T079 needs T073–T078.
- Phase 9 needs Phase 8. Phase 10 needs Phase 9; T093 and T094 are red before their code change; T095 needs T094; T096–T100 are independent.
- Phase 11 needs Phase 10. T103 is red before T104–T106; T104–T106 are independent.
- Phase 12 needs Phase 11. T107 is red before T108–T109; T108–T111 are independent.
- Phase 13 needs Phase 12.
- Phase 15 needs Phase 14.
- Phase 16 needs Phase 15.
- Phase 17 needs Phase 16.
- Phase 18 needs Phase 17.
- Phase 19 needs Phase 18.

### Within each story

Tests first and red; settings and models before services; services before host wiring; host
wiring before the workstation check.

### Parallel opportunities

- Phase 2: T006–T010 together; then T011, T013, T014, T015 together.
- US1: T017–T026 together; then T027–T031 and T036 together.
- US2 can run beside US1 after Phase 2: T040–T045 together; then T046–T049 together.
- US4 fixtures T059 and T060 can be written any time after Phase 1.

## Parallel Example: User Story 1

```text
Task: "Word-check tests in tests/LabRadio.Speech.Host.Tests/FrontEnd/WordCheckTests.cs"
Task: "Output-check tests in tests/LabRadio.Speech.Host.Tests/Synthesis/OutputCheckTests.cs"
Task: "Key and store tests in tests/LabRadio.Speech.Host.Tests/Storage/AudioStoreTests.cs"
```

## Implementation Strategy

### MVP first

Phase 1 → Phase 2 → US1; stop and validate with T039 (one `speak` call on the workstation).

### Incremental delivery

1. US1: speech agent behind A2A (main MAF lesson of M0).
2. US2: director ident route with fakes; the ident reaches the player.
3. US3: licence checks, trace, publish and deploy files.
4. US4: K3 runner and expansion measure.
5. Phase 7: board run and M0 experiment record.
6. Phase 8: board findings fixed and re-checked on the board; M0 exits.

## Notes

- `cupid:guard` runs before the first edit and `cupid:review` after implement
  (`.specify/extensions.yml`).
- Stage by explicit path. From Phase 8 on, each phase ends with a delivery-gate and commit task
  (AGENTS.md A.1, constitution "Delivery cadence"); never push (AGENTS.md rule 8).
- Board checks (T064) are not part of `dotnet test` (constitution III).

## Phase 9: Convergence

- [X] T082 CRITICAL: move the fixed 5 s playback margin of `src/LabRadio.Director.Host/Playback/PwPlayPlayer.cs` (kill limit = lead-in + audio length + margin) into a required director setting in contracts/configuration.md and `DirectorSettings`, tests first in `tests/LabRadio.Tests/Director/`, or record it as a principle IV exception in plan.md Complexity Tracking if so decided, per Constitution IV (unrequested)
- [X] T083 Amend FR-016 in spec.md (via `/speckit-specify`) and research R7 and the plan Risks entry (via `/speckit-plan`) from "default sink" to the named-sink rule of contracts/configuration.md, with the fallback risk closed by T068 and T079, per FR-016 (contradicts)
- [X] T084 Run the listening check of the 20 `name` items of K3 and record n of 20 in `docs/experiments/2026-12-13-m0-exit.md`; until then record SC-006 there as not passed (the name count is not reported), per SC-006 and US4/AC2 (partial)
- [X] T085 Add the ONNX Runtime native library bundled by the sherpa-onnx runtime package (MIT) to `THIRD-PARTY-NOTICES.md` and correct the `espeak-ng-data` licence to `GPL-3.0-or-later`, per AGENTS.md L.7 and research R17 (partial)
- [X] T086 Re-run 10 ident triggers on the board with the current build and record in `docs/experiments/2026-12-13-m0-exit.md` whether each plays whole with the first word audible, per SC-001 and US2/AC1 (partial)
- [X] T087 Cover the word-check path where no single word yields the missing phoneme (`src/LabRadio.Speech.Host/FrontEnd/WordCheck.cs`, `detail` = `U+XXXX`) with a stub-phonemiser test in `tests/LabRadio.Speech.Host.Tests/FrontEnd/WordCheckTests.cs`, and either name a word in `detail` or record the codepoint form in data-model.md "Front-end word check" and contracts/a2a-speak.md, per FR-003 and US1/AC5 (partial)
- [X] T088 Add an `invalid_text` typed-error case to the ident failure tests in `tests/LabRadio.Tests/Director/IdentRouteTests.cs` and assert that the outcome line holds the error code (`detail=`), per SC-005 and contracts/speech-http.md (partial)
- [X] T089 State in contracts/configuration.md "Both hosts" that a set `Kestrel:Endpoints` stops start-up (`src/LabRadio.ServiceDefaults/Configuration/HostSettings.cs`), per FR-012 and FR-018 (unrequested)
- [X] T090 Extend `tests/LabRadio.Tests/Licensing/GplIsolationTests.cs` to the `#:package` and `#:project` directives of `tools/*.cs`, or state the exclusion in research R13, per FR-023 and AGENTS.md L.2 (partial)
- [X] T091 Save `tools/fetch-assets.cs` and `tools/k3-run.cs` as UTF-8 with BOM, or state in AGENTS.md A.7 that `tools/` is outside the Release format check, per AGENTS.md A.7 (partial)
- [X] T092 Add to plan.md Constitution Check row I (via `/speckit-plan`) that in M0 the `IAudioPlayer` is the only component that opens the audio sink and moves under playout in M1, per Constitution I (contradicts)

## Phase 10: Review findings (Phase 9 review, 2026-12-14)

Decided 2026-12-14: apply all eight findings of the code and document review of the Phase 9 range.

- [X] T093 Tests first: add a test in `tests/LabRadio.Tests/Director/` (DirectorTestHost or `PwPlayPlayer` level) that asserts the lead-in silence length equals the configured `LabRadio:Playback:LeadIn`, so a swap of the lead-in and margin arguments fails; then pass `leadIn:` and `margin:` as named arguments where `src/LabRadio.Director.Host/DirectorApp.cs` builds `PwPlayPlayer`, per FR-016 and Constitution IV
- [X] T094 Tests first: move the GPL directive line check of `tests/LabRadio.Tests/Licensing/GplIsolationTests.cs` into a helper and add a Theory over sample lines (a `#:package` line of the GPL G2P package: violation; a `#:project` line naming the speech host: violation; a clean `#:package` line: no violation), per AGENTS.md L.2
- [X] T095 Make the directive check in `tests/LabRadio.Tests/Licensing/GplIsolationTests.cs` also match directives with leading white space (the scan read column-0 directives only), with Theory rows for it, per AGENTS.md L.2
- [X] T096 [P] Use `DirectorSettings.MarginKey` instead of the literal key in `tests/LabRadio.Tests/Director/SpeechClientTests.cs`
- [X] T097 [P] Mark completed task T049 in `specs/001-skeleton-speech-agent/tasks.md` as superseded by T073 and T077 (named sink), keeping its mark, per FR-016
- [X] T098 [P] Rewrap the long line of "Front-end word check" rule 3 in `specs/001-skeleton-speech-agent/data-model.md` to the file's width of about 100 characters, no content change
- [X] T099 [P] Add the T084 result (names 20 of 20) and the T086 result (ident re-run 10 of 10, 2026-12-14) to the Result line of `docs/experiments/2026-12-13-m0-exit.md`
- [X] T100 [P] Point the boot note of the T086 section of `docs/experiments/2026-12-13-m0-exit.md` to the deploy fix (units enabled at boot; bug report `.specify/bugs/units-not-enabled-at-boot/`)

**Checkpoint**: delivery gate: Release build 0 warnings (format check included, AGENTS.md A.7), `dotnet test`, `reuse lint`; stage by explicit path; one commit for Phase 10 (the leak hook runs; constitution "Delivery cadence").

## Phase 11: Literals and constants (decided 2026-12-14)

Constitution 1.2.0 "Literals and constants" (AGENTS.md 1.10.0 A.5) and the `cupid:review` of Phase 10.

- [X] T101 Record: constitution amended to 1.2.0 (bullet "Literals and constants" in ".NET and MAF Technical Standards", `.specify/memory/constitution.md`) and `AGENTS.md` A.5 points to it (1.10.0)
- [X] T102 Record: `src/LabRadio.Director.Host/DirectorApp.cs` reads `DirectorSettings` once in the `PwPlayPlayer` factory (block lambda like the `AudioDownloader` registration), per the `cupid:review` of Phase 10
- [X] T103 Tests first: extend the source-scan tests in `tests/LabRadio.Tests/Conventions/` (beside `TestStyleTests.cs`) with three checks, each with Theory rows over planted sample text (violation and clean) before the repository scan: (a) a cast of a floating-point expression in a test file (for example `(int)(0.7 * x)`); (b) a configuration key literal `"LabRadio:…` in test support code (`tests/*/Support/` and `tests/LabRadio.Tests/Fakes/`); (c) a `"LabRadio:…` key literal that occurs more than once across `src/` (without `obj/` and `bin/`); the repository scan is red until T104–T106 are done, per constitution "Literals and constants"
- [X] T104 [P] Write the expected lead-in length in `tests/LabRadio.Tests/Director/PlayerSelectionTests.cs` in integer arithmetic from named whole parts (0.7 s at 48000 bytes/s = 7 * 4800), per constitution "Literals and constants"
- [X] T105 [P] Use the production key constants (`DirectorSettings.*Key`, `HostSettings.*Key`, `SpeechSettings.*Key`) instead of key literals in test support code: `tests/LabRadio.Tests/Support/DirectorTestHost.cs`, `tests/LabRadio.Tests/Support/HostTestConfig.cs`, `tests/LabRadio.Tests/Fakes/FakeSpeechServer.cs`, `tests/LabRadio.Speech.Host.Tests/Support/SpeechHostFactory.cs`, per constitution "Literals and constants"
- [X] T106 Convert the other test files with key literals under `tests/LabRadio.Tests/` and `tests/LabRadio.Speech.Host.Tests/`: a test that asserts a key (contract test: `DirectorSettingsTests`, `SpeechSettingsTests`, `HostSettingsTests`, `StartupExitTests` and any test that checks a key in a message) keeps the literal, declared once per test class as a private const when used more than once; a test that only feeds configuration (`SpeechClientTests`, `IdentRouteTests`, `ControlTokenAuthenticationTests`, `SpeechHostBindingTests`, unless it asserts the key) uses the production constant, per constitution "Literals and constants"

**Checkpoint**: delivery gate: Release build 0 warnings (format check included, AGENTS.md A.7), `dotnet test`, `reuse lint`; stage by explicit path; one commit for Phase 11, with the constitution and `AGENTS.md` amendment and the `DirectorApp` change (the leak hook runs; constitution "Delivery cadence").

## Phase 12: Literal rule for every configuration key (cupid:review of Phase 11, 2026-12-14)

The scan and the Phase 11 sweep covered only `LabRadio:` keys; the constitution rule covers every configuration key.

- [X] T107 Tests first: widen the key pattern of `LiteralRulesScanner` in `tests/LabRadio.Tests/Conventions/LiteralRulesTests.cs` to the configuration key families in use (`LabRadio:`, `OTEL_`, `Kestrel:`), with Theory rows for an OTEL and a Kestrel key (violation) and a non-key string (clean); the repository scan is red until T108–T109, per constitution "Literals and constants"
- [X] T108 [P] Use `HostSettings.OtlpEndpointKey` and `HostSettings.OtlpHeadersKey` instead of literals in test support code: `tests/LabRadio.Tests/Support/HostTestConfig.cs` and `tests/LabRadio.Speech.Host.Tests/Support/SpeechHostFactory.cs`, per constitution "Literals and constants"
- [X] T109 [P] Convert OTEL and Kestrel key literals in `tests/LabRadio.Tests/ServiceDefaults/HostSettingsTests.cs`, `TelemetryResourceTests.cs` and `StartupExitTests.cs`: a test that asserts the key keeps a literal, declared once per test class as a private const; a test that only feeds configuration uses the production constant, per constitution "Literals and constants"
- [X] T110 [P] Rename the test-local constant `BaseUrlKey` to `SpeechBaseUrlKey` in `tests/LabRadio.Tests/Director/DirectorSettingsTests.cs` (one name per key, as in `StartupExitTests` and production)
- [X] T111 [P] Add to the `LiteralRulesScanner` "Known limits" summary in `tests/LabRadio.Tests/Conventions/LiteralRulesTests.cs` that the floating-point cast pattern also matches a dotted number, such as an IP address, on the same line as an integer cast

**Checkpoint**: delivery gate: Release build 0 warnings (format check included, AGENTS.md A.7), `dotnet test`, `reuse lint`; stage by explicit path; one commit for Phase 12 (the leak hook runs; constitution "Delivery cadence").

## Phase 13: Phase 12 review follow-up (2026-12-14)

- [X] T112 In `tests/LabRadio.Tests/ServiceDefaults/HostSettingsTests.cs` build the Kestrel endpoint URL key from the test-local constant (`$"{KestrelEndpointsKey}:Lan:Url"`) instead of the literal `"Kestrel:Endpoints:Lan:Url"`, so the key text has one home in the class, per constitution "Literals and constants" (`cupid:review` of Phase 12, finding 1; the fixed prefix list and review-only coverage of configuration-feeding tests stay as they are, decided 2026-12-14)

**Checkpoint**: delivery gate (Release build 0 warnings with the format check, `dotnet test`, `reuse lint`); stage by explicit path; one commit for Phase 13.

## Phase 14: Convergence

- [X] T113 Declare each repeated production contract value once as a constant in the type that owns it and reference it everywhere: the ident reasons in `src/LabRadio.Director.Host/Ident/IdentService.cs`, the envelope field names (`idempotency_key`, `payload`, `envelope`) in `src/LabRadio.Contracts/SpeechEnvelopeCodec.cs` and `src/LabRadio.Speech.Host/` (`SpeechAgent.cs`), the audio route shared by `src/LabRadio.Speech.Host/Program.cs` and `src/LabRadio.Director.Host/Speech/AudioDownloader.cs` (in `src/LabRadio.Contracts/`, like `SpeechEnvelope.AgentPath`), the asset file names in `KokoroSynthesiser.cs`, `SynthesisProfile.cs` and `Program.cs`, and the activity source name in `src/LabRadio.Director.Host/DirectorApp.cs`; contract tests keep their literals, per Constitution "Literals and constants" (contradicts)
- [X] T114 Declare each contract literal used more than once in a test class once as a test-local constant: `tests/LabRadio.Tests/Director/IdentRouteTests.cs`, `tests/LabRadio.Tests/Contracts/SpeechEnvelopeCodecTests.cs`, `tests/LabRadio.Speech.Host.Tests/Synthesis/OutputCheckTests.cs`, `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechA2AReplayTests.cs`, `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostHttpTests.cs` (locate each file by name), per Constitution "Literals and constants" (contradicts)
- [X] T115 Tests first: make the name check in `tests/LabRadio.Tests/Conventions/TestStyleTests.cs` require three segments (`Subject_Condition_Expected`) and the `Async` suffix exactly on methods that return `Task` or `ValueTask`, with planted rows; rename `Recordings_CoverEveryErrorCodeAndSuccess` in `tests/LabRadio.Speech.Host.Tests/Hosting/SpeechA2AReplayTests.cs` to the pattern, per Constitution "Test style" (partial)
- [X] T116 Make the rule text and the scanner agree on floating-point casts that build test inputs (for example `(int)Math.Round(seconds * AudioStore.SampleRate)` in `OutputCheckTests.cs` and `tests/LabRadio.Speech.Host.Tests/Support/FakeSynthesiser.cs`): either narrow the constitution sentence to expected values or widen `LiteralRulesScanner` in `tests/LabRadio.Tests/Conventions/LiteralRulesTests.cs` and convert the casts, per Constitution "Literals and constants" (partial)
- [X] T117 Add a test of the real `ProcessRunner` (`src/LabRadio.Director.Host/Playback/IProcessRunner.cs`) in `tests/LabRadio.Tests/Director/` that runs a short-lived real process: cleared environment, exit code, kill on cancel, failure on an unknown program, per plan Constitution Check III and FR-016 (partial)

## Phase 15: Phase 14 review follow-up (2026-12-14)

- [X] T118 [P] Declare the director's telemetry service name once as `DirectorApp.ServiceName` (`"labradio.director"`) in `src/LabRadio.Director.Host/DirectorApp.cs` and pass it as the first argument of `AddLabRadioTelemetry`; `IdentService.ActivitySourceName` stays the activity source, so renaming one no longer changes the other, per constitution "Literals and constants" (`cupid:review` of Phase 14, item 1)
- [X] T119 [P] Declare `SpeechEnvelope.AudioRoutePrefix` (`"/audio/"`) in `src/LabRadio.Contracts/SpeechEnvelope.cs` and build `AudioRoute` from it as a constant expression; in `src/LabRadio.Director.Host/Speech/AudioDownloader.cs` build the relative download path from the prefix and the id instead of replacing `{id}` in the route; the speech host route and the request path stay the same (`cupid:review` of Phase 14, item 2)
- [X] T120 [P] Add a one-line doc note to `IdempotencyKeyField` and `PayloadField` in `src/LabRadio.Contracts/SpeechEnvelopeCodec.cs`: the value must match the JSON name the snake-case naming policy derives from the record property (`cupid:review` of Phase 14, item 3)
- [X] T121 [P] Tests first: in `tests/LabRadio.Tests/Conventions/TestStyleTests.cs` make the signature match accept nested generic return types such as `Task<IReadOnlyList<string>>`, with planted rows (such a method without `Async` is reported, with `Async` is clean) shown failing first (`cupid:review` of Phase 14, open question 1). The cast-rule scope and the `PATH` probe on a Linux runner stay as they are, decided 2026-12-14.

**Checkpoint**: delivery gate (Release build 0 warnings with the format check, `dotnet test`, `reuse lint`); stage by explicit path; one commit for Phase 15.

## Phase 16: Phase 15 review follow-up (2026-12-14)

- [X] T122 [P] Constitution 1.2.2 (clarification): in `.specify/memory/constitution.md`, bullet "Literals and constants", state that distinct contract values with equal text stay separate constants (for example the director's telemetry service name and its activity source name) (`cupid:review` of Phase 15, item 1)
- [X] T123 [P] Tests first: add a director test that the exported telemetry resource has `service.name` `labradio.director`, written as a literal, like the speech host's `Start_Telemetry_ServiceNameIsAgentName`; show it failing with a changed `DirectorApp.ServiceName`, then restore (`cupid:review` of Phase 15, open question 1). The per-download slash trim stays, decided 2026-12-14.

**Checkpoint**: delivery gate (Release build 0 warnings with the format check, `dotnet test`, `reuse lint`); stage by explicit path; one commit for Phase 16.

## Phase 17: Phase 16 review follow-up (2026-12-14)

- [X] T124 [P] Tests first: in `tests/LabRadio.Tests/Telemetry/TracePropagationTests.cs` match the ident run's activity source by the literal `labradio.director` (a test-local constant) instead of the production constant, the existing test that already checks the ident span, so a renamed `IdentService.ActivitySourceName` fails it; show it failing with a changed constant, then restore (`cupid:review` of Phase 16, open question 1). The service-name test stays in `IdentRouteTests` until a director host-level test class exists, decided 2026-12-14.
- [X] T125 [P] Rewrap the long line of the "Literals and constants" bullet in `.specify/memory/constitution.md` left by Phase 16; no wording change, no version change

**Checkpoint**: delivery gate (Release build 0 warnings with the format check, `dotnet test`, `reuse lint`); stage by explicit path; one commit for Phase 17.

## Phase 18: Phase 17 review follow-up (2026-12-14)

- [X] T126 [P] Rename the test-local constant `DirectorSource` to `ActivitySourceName` in `tests/LabRadio.Tests/Telemetry/TracePropagationTests.cs`, so it names the contract it pins (`cupid:review` of Phase 17, item 1)
- [X] T127 [P] Constitution 1.2.3 (clarification): in `.specify/memory/constitution.md`, bullet "Literals and constants", state that the rule covers this project's own contract values; names that belong to a library (for example an upstream telemetry source name) are outside it (`cupid:review` of Phase 17, item 2 and open question 2; no sweep of upstream names, decided 2026-12-14)

**Checkpoint**: delivery gate (Release build 0 warnings with the format check, `dotnet test`, `reuse lint`); stage by explicit path; one commit for Phase 18.

## Phase 19: Phase 18 review follow-up (2026-12-14)

- [X] T128 Constitution 1.2.4 (clarification): in `.specify/memory/constitution.md`, bullet "Literals and constants", say that the bullet covers this project's own contract values in production code and in tests, and that a name that belongs to a library is outside it; no other wording change (`cupid:review` of Phase 18, item 1)

**Checkpoint**: delivery gate (Release build 0 warnings with the format check, `dotnet test`, `reuse lint`); stage by explicit path; one commit for Phase 19.
