# Research: M0 skeleton and speech agent

Plan research for [spec.md](spec.md). Sources, in the order AGENTS.md A.5 and A.6 require: the
local knowledge base (facts given here only as "Internal lab note" or "Internal lab measurement",
rule 5.6), the pinned packages (XML docs, nuspecs and decompiled assemblies of the exact
versions), the upstream repositories at the pinned tags, Microsoft Learn, and the vendored
`agent-framework-builder-dotnet` skill. Evidence marks: **Read** (source read), **Stated**
(documentation says), **Inferred**.

## R1. Solution layout

- **Decision**: four product projects and two test projects, split by licence:
  `LabRadio.Contracts`, `LabRadio.ServiceDefaults`, `LabRadio.Director.Host` (Apache-2.0),
  `LabRadio.Speech.Host` (GPL-3.0-or-later); `LabRadio.Tests` (Apache-2.0) and
  `LabRadio.Speech.Host.Tests` (GPL-3.0-or-later). Two C# file-based tools under `tools/`.
- **Rationale**: AGENTS.md L.1–L.3 fix the licence split. Both hosts need the same bearer
  handler, telemetry set-up and settings validation; L.2 lists telemetry as a shared project, so
  one shared project (`ServiceDefaults`, the established .NET name) avoids two copies.
- **Alternatives**: one test project per product project (more projects, no gain in M0);
  duplicating auth and telemetry in each host (two copies of security code).

## R2. Speech agent and hosting (MAF 1.29.0, A2A 1.0.0-preview4)

- **Decision**: a custom `AIAgent` named `labradio.speech`. It implements the five abstract
  members (`RunCoreAsync`, `RunCoreStreamingAsync`, `CreateSessionCoreAsync`,
  `SerializeSessionCoreAsync`, `DeserializeSessionCoreAsync`); both run methods call one shared
  method; the session is empty (the agent is stateless per call). Hosting:
  `AddA2AServer(IHostApplicationBuilder, AIAgent, options)`, `MapA2AHttpJson(agent, "/speech")`,
  and a hand-built `AgentCard` served by `MapWellKnownAgentCard(card, "/speech")`. Both return
  route groups, so `.RequireAuthorization()` covers every A2A route; a fallback authorization
  policy (authenticated user) backs up any route that misses it.
- **Evidence**: Read (decompiled 1.29.0): the A2A handler calls `RunStreamingAsync` for every new
  message and aggregates the updates; the message-only server rejects task routes; `Name` must be
  non-blank. Read: the `IHostApplicationBuilder` and `IServiceCollection` overloads build with no
  `[Experimental]` suppression under SDK 11.0.101 Release (0 warnings); only the
  `IAgentHostBuilder` overload, used by the Learn sample, needs `MAAI001`. Read: `AgentCard` at
  preview4 marks `Name`, `Description`, `Version`, `SupportedInterfaces`, `Capabilities`,
  `Skills`, `DefaultInputModes`, `DefaultOutputModes` as `[JsonRequired]`; `AgentInterface`
  defaults `ProtocolBinding` to JSON-RPC, so the card sets HTTP+JSON explicitly. G4 measured
  the whole path.
- **Skill deviation**: the vendored skill prefers singleton agents only for session-scoped state.
  The speech agent is a singleton on purpose: it holds the synthesis lock and the store (FR-007).
- **Alternatives**: `IAgentHostBuilder.AddA2AServer()` (needs `MAAI001`); JSON-RPC binding (no
  gain; G4 proved HTTP+JSON).

## R3. Envelope

- **Decision**: JSON in one `TextContent` (lab-radio §3.5); `op` and `version` also in
  `AgentRunOptions.AdditionalProperties` (arrive as `JsonElement`). The reply carries `op`,
  `version` and `result` or `error` in the envelope; reply metadata is not used. The idempotency
  key and the audio key are computed from typed values, never from received bytes.
- **Evidence**: G4 cases 1, 3 and 4 (Read, measured). Reply metadata does not arrive (G4); the
  likely cause is that the aggregated response keeps update properties on the message, not the
  response (Inferred).

## R4. Pronunciation front end (piper-phonemize 1.6.1)

- **Decision**: call `PiperPhonemizeApi.Initialize(espeakDataDir)` once at start-up; a result
  of 0 or less stops the host. Per request, `PiperPhonemizeApi.Text(text, "en-us")` gives one
  IPA string per sentence; each string becomes an `int[]` of Unicode scalar values
  (`EnumerateRunes`), giving the `int[][]` that sherpa-onnx takes. Empty sentences are removed.
- **Word check (FR-003)**: espeak always produces phonemes for Latin text and speaks other
  scripts as names ("Chinese letter", "grinning face"), so "a word without phonemes" is detected
  by three rules, each giving the typed error `no_phonemes` with the word:
  1. a character outside an allow-list (Latin letters with diacritics, ASCII digits, a fixed
     punctuation set, white space);
  2. the word alone phonemises to nothing but punctuation, space or stress marks;
  3. a phoneme codepoint (after the same `c` + U+0327 → `ç` merge that sherpa-onnx does) is not
     in the model's `tokens.txt`, which the host loads at start-up.
- **Evidence**: Read (decompiled package, upstream at tag v1.6.1, a throwaway probe):
  `Initialize` returns 22050 and runs once per process (a second call returns 0); `Text` is
  serialised by a native mutex; there is no `int[]` accessor. Probe outputs: kanji and emoji are
  spoken as names; digits are expanded; "$1,250" is misordered; "Dec." becomes a new sentence.
  Read (sherpa-onnx): a codepoint not in `tokens.txt` is skipped and logged only in debug mode.
- **Known K3 risk**: abbreviations, currency and dates can be misread; the speech agent expands five written forms before G2P (lab-radio §3.3).
  The K3 expansion measure (lab-radio §9.2) counts it per class; see R18.
- **Alternatives**: trust espeak output (passes kanji and symbols silently: rejected, rule 3.3
  "Pronunciation"); lexicon-only path (drops unknown words: excluded by lab-radio §10).

## R5. Synthesis (sherpa-onnx 2.0.4, `kokoro-en-v0_19`)

- **Decision**: `OfflineTtsConfig` with `Model.Kokoro.Model`, `.Voices`, `.Tokens`,
  `LengthScale` 1.0, `Model.NumThreads` from configuration, provider `cpu`.
  `GenerateWithConfig("", genConfig, null)` with `PhonemeCodepoints`, configured `Sid` (validated
  against 0–10 at start-up) and `Speed` (> 0). The output check (FR-005) runs on the float
  samples; the WAV is written with `SaveToWaveFile` to `<id>.part` and renamed.
- **Evidence**: Read (upstream v2.0.4 C# API, nuspec): 24 kHz float samples; a failure gives 0
  samples; an empty sentence rejects the whole call; an out-of-range `Sid` is silently replaced by
  0; `Speed` ≤ 0 gives empty audio; `SaveToWaveFile` writes in place (not atomic); no mutex
  (Inferred: not thread-safe); `DataDir`, `DictDir`, `Lang` are ignored in 2.x.
- **Voices**: sid 0–10 (`af` … `bm_lewis`), default 0 at speed 1.0 (Stated). The voice is chosen
  by a listening check at M0 and recorded in the deploy environment.
- **Speed**: Internal lab measurement: Kokoro English on an NPU-class ARM board CPU (another ONNX
  Runtime host) ran at RTF about 0.6–0.75 idle and 0.9–1.2 under NPU load, best with 4 threads.
  A two-sentence brief therefore takes about as long to synthesise as to play; the hard limit and
  the call timeouts allow for that.
- **Output check values** (Inferred, calibrated on the first workstation runs, then fixed as
  constants): silent if the peak is below 0.05 or fewer than 30 % of 20 ms frames are above
  -40 dBFS; duration expected about characters / 14 s plus 0.3 s per sentence, accepted from 0.5×
  to 2×.

## R6. Serialisation, watchdog and store

- **Decision**: one `SemaphoreSlim(1)` around synthesis; the store is checked for the key after
  the lock is taken. Synthesis runs on a dedicated thread; a watchdog timer on `TimeProvider`
  logs and exits the process (non-zero) when a call outlives the configured hard limit; the
  service manager restarts it.
- **Evidence**: Read: `Generate` has no cancellation; the progress callback can stop only between
  chunks. Internal lab note: a stuck native call cannot be aborted; exit and restart is the
  pattern.
- **Audio key**: SHA-256 (lower-case hex, 64 characters) of the UTF-8 spoken text (the request text after expansion) and the synthesis
  profile hash (model, voices and tokens file hashes, `espeak-ng-data` tree hash, front-end
  package version, sid, speed). The audio route accepts only `^[0-9a-f]{64}$`.

## R7. Director host in M0

- **Decision**: no `Workflow` in M0 (it arrives in M1, lab-radio §8). The ident control route
  calls the `A2AAgent` directly. The client is `new A2AAgent(new A2AHttpJsonClient(baseUrl,
  httpClient))`, wrapped with `UseOpenTelemetry`; no card fetch.
- **Timeouts (constitution II and IV)**: the call budget is a `CancellationTokenSource` created
  with the injected `TimeProvider`; `HttpClient.Timeout` is set explicitly from configuration,
  shorter than the budget, as the transport backstop. This is recorded in Complexity Tracking,
  because `HttpClient.Timeout` does not use `TimeProvider`.
- **Retry (FR-014)**: once, for `HttpRequestException` or an `OperationCanceledException` that
  does not come from the caller's token, with the same idempotency key. `A2AException` is not
  retried (it covers 401 and server errors alike; Read: no status-code property).
- **Download (FR-015)**: GET `<speech base URL>/audio/<id>` with the control token and its
  own timeout; write `<id>.part`; accept only status 200, size equal to `Content-Length`, and RIFF
  size equal to the file size; rename; skip when the final file exists; delete `*.part` at
  start-up (lab-radio §5.2).
- **Playback (FR-016)**: `pw-play` as a child process with a cleared environment that keeps only
  `XDG_RUNTIME_DIR` (and `PIPEWIRE_RUNTIME_DIR` when set); first a silent lead-in WAV of the
  configured length, then the ident, both on the named sink of `LabRadio:Playback:Sink`
  (`--target <sink>` with `node.dont-reconnect`). A non-zero exit gives `sink_unavailable`.
  Read (PipeWire 1.0 `pw-cat.c`): without `--target` the stream autoconnects. Board probe (T068):
  an absent `--target` name falls back to the default sink, `node.dont-fallback` does not stop
  it, and `node.dont-reconnect` makes `pw-play` exit 1 without playing; the re-run (T079) passed
  the sink check of lab-radio §3.5. On an OS without PipeWire the director registers a no-player
  provider that reports `sink_unavailable`.
- **Busy**: a second ident call while one runs gets HTTP 409.

## R8. Bearer authentication

- **Decision**: a small custom `AuthenticationHandler` in `ServiceDefaults`: compares SHA-256 of
  the presented and configured tokens with `CryptographicOperations.FixedTimeEquals`; logs the
  credential name and "present" or "missing", never the value.
- **Evidence**: Stated (Learn): no built-in scheme for a static shared token; `JwtBearer` and
  Identity bearer tokens do not fit. G4 used the same pattern.

## R9. Configuration

- **Decision**: options classes bound from configuration (environment variables and the
  untracked environment file), validated with `ValidateOnStart`; a failure names the key only.
  Required and optional keys are in [contracts/configuration.md](contracts/configuration.md).
  The bind address is the only optional key (unset = loopback); in M0 both hosts refuse a
  non-loopback address (FR-012, FR-018), each with a start-up test (`TestServer` ignores the bind
  address). The director's rule is lifted in M4 for the LAN page.
- **Rationale**: constitution IV; AGENTS.md 9.1, 9.4.

## R10. Telemetry

- **Decision**: OpenTelemetry 1.21.0 (`OpenTelemetry.Extensions.Hosting`,
  `OpenTelemetry.Exporter.OpenTelemetryProtocol`); traces and logs over OTLP to the standalone
  Aspire dashboard on the workstation. Resource built with `ResourceBuilder.CreateEmpty()
  .AddService(...)`, so no host, process or OS detector runs and the environment cannot inject
  attributes; a test asserts the exported resource keys. Sources: the hosts' own sources,
  `Experimental.Microsoft.Agents.AI` (`UseOpenTelemetry`), `A2A`, `A2A.AspNetCore`,
  `Microsoft.AspNetCore`, `System.Net.Http`. Endpoint and API-key header come from the standard
  `OTEL_EXPORTER_OTLP_ENDPOINT` and `OTEL_EXPORTER_OTLP_HEADERS` variables (required).
- **Evidence**: Read: MAF hosting already depends on `OpenTelemetry.Api` 1.21.0; all five
  packages have 1.21.0 with net10.0 assets. Read: the MAF A2A packages have no `ActivitySource`.
  Stated: `host.name`, `process.owner`, `os.description` come only from opt-in detectors; the
  batch exporter drops on failure, retries are off by default, start-up does not block.
  Inferred: .NET 10 ASP.NET Core and `HttpClient` emit activities natively, so the
  instrumentation packages are not needed (G4 joined the trace with `AddSource` only).
- **Dashboard**: `mcr.microsoft.com/dotnet/aspire-dashboard` (tag pinned in `deploy/README.md`), OTLP/gRPC
  on container port 18889, `DASHBOARD__OTLP__AUTHMODE=ApiKey`, header `x-otlp-api-key`
  (Stated). Learn calls it a developer tool, which is its role here.

## R11. Build properties and analysers

- **Decision**: `Directory.Build.props`: `net10.0`, `Nullable` enable, `TreatWarningsAsErrors`,
  `AnalysisLevel` latest-recommended, `EnforceCodeStyleInBuild`, `GenerateDocumentationFile`
  (IDE0005 needs it on build), `NuGetAudit` with mode `all`, `InvariantGlobalization` false.
  `Directory.Packages.props`: central management with exact versions and transitive pinning
  (`System.Text.Json` 11.0.1). `Roslynator.Analyzers` 5.0.1 (the upstream pin) as a private
  analyser reference, so the RCS rules of `.editorconfig` take effect.
- **CS1591**: no suppression. Host types are `internal` (tests use `InternalsVisibleTo`);
  the public contract records carry XML docs.
- **Evidence**: Stated (Learn): `EnforceCodeStyleInBuild` runs IDE rules at `.editorconfig`
  severities; IDE0005 needs the documentation file. Read: upstream `microsoft/agent-framework`
  at tag `dotnet-1.29.0` pins Roslynator 5.0.1 and runs `dotnet format` on Release builds
  instead of `EnforceCodeStyleInBuild`.
- **Alternatives**: no Roslynator (RCS lines inert); `Roslynator.Formatting.Analyzers` (covered
  by code style in build).

## R12. Tests

- **Decision**: xUnit v3 on Microsoft.Testing.Platform (`xunit.v3.mtp-v2` 4.0.4);
  `Microsoft.AspNetCore.Mvc.Testing` 10.0.16 (11.x targets net11.0 only, Read);
  `Microsoft.Extensions.TimeProvider.Testing` for the fake clock (exact 10.0.x version pinned at
  implement, A.3). Apache tests host a fake speech `AIAgent` behind `MapA2AHttpJson` in a test
  server. Speech host tests: front end, word check, output check, key and store without A2A
  (fake synthesiser), plus a replay test through A2A with hand-written recorded envelopes.
  `TestServer` ignores the bind address, so FR-012 has its own start-up test.
- **Front end in tests**: the package's build target copies `espeak-ng-data` into the build output
  of a project that references it directly; build assets do not flow through a project
  reference, so the speech test project references the package itself (allowed by L.1).
- **`tokens.txt` in tests**: a hand-written subset fixture, never a copy of the model file (L.6).

## R13. Licence checks

- **GPL isolation (FR-023)**: a test in `LabRadio.Tests` reads `obj/project.assets.json` of every
  project except the speech host and its tests and fails if `libraries` contains the G2P package;
  it also asserts that it scanned projects and that the speech host's own assets file does
  contain the package, so it cannot pass with nothing scanned. A missing assets file fails with
  "project not restored: run `dotnet restore` on the solution", so a standalone run of the test
  project never passes by accident. Inferred: faster and simpler than `dotnet list package` or an
  MSBuild target.
- **Publish (FR-024)**: a test in `LabRadio.Speech.Host.Tests` publishes the speech host
  self-contained for linux-arm64 into a temporary folder and asserts no `espeak-ng-data` path and
  the presence of the host assembly and at least one `.so`. Stated: cross-publish from win-x64
  works with native runtime packages selected by RID; G1 measured that publish carries no data.
  Trait `Category=Publish` (slow, part of the commit gate).
- **`reuse lint`**: reuse-tool 6.3.0, installed as a developer tool (`pipx` or `uv tool`), not
  product code; the `fsfe/reuse` container is the fallback. `REUSE.toml` precedence needs
  reuse-tool 5.0 or later (Stated).

## R14. Assets (FR-013, FR-027)

- **Decision**: a tracked manifest `deploy/assets.json` and a C# file-based tool
  `tools/fetch-assets.cs` (`dotnet run`), run on the workstation only. Deploy copies the verified
  asset folder to the board with the host folders; the speech host's start-up hash check (FR-013)
  verifies the copy there, so the board needs no .NET SDK. It downloads
  each archive, checks the archive SHA-256, extracts the listed files (bzip2 through
  `SharpZipLib`, then `System.Formats.Tar`; the `.nupkg` through `ZipFile`), checks each
  extracted file's SHA-256 and the `espeak-ng-data` tree hash, and writes to the configured
  asset folder. The model tarball's own `espeak-ng-data` is excluded at extract; the data comes
  from the hash-pinned G2P package, whose native library was built from the same espeak-ng
  commit (G1 recommendation; Read: piper-phonemize v1.6.1 builds `csukuangfj/espeak-ng` at
  `ed530aa`).
- **Speech host check**: the manifest is linked into the speech host as an embedded resource, so
  the start-up check (FR-013) and the fetch tool use one source of hashes.
- **Model asset** (Read, GitHub release asset API): `k2-fsa/sherpa-onnx` release `tts-models`,
  `kokoro-en-v0_19.tar.bz2`, 319,625,534 bytes, SHA-256
  `912804855a04745fa77a30be545b3f9a5d15c4d66db00b88cbcd4921df605ac7` (digest computed by GitHub;
  the maintainer publishes none). Contents: `model.onnx`, `voices.bin`, `tokens.txt`, `LICENSE`,
  `README.md`, `espeak-ng-data/` (Stated).
- **Alternatives**: PowerShell or bash scripts (two languages; Git Bash on Windows); system `tar`
  (flags differ by platform); taking the tarball's `espeak-ng-data` (espeak commit unknown).
- **Open at implement**: whether a file-based app picks up `Directory.Build.props` and central
  package versions (verify, A.3); if not, the tool pins its packages with `#:package` versions
  equal to `Directory.Packages.props`.

## R15. K3 runner

- **Decision**: a C# file-based tool `tools/k3-run.cs` (Apache-2.0) that calls a running speech
  host over A2A, as any other client does (L.2: only the speech host references the GPL
  package). It reads the K3 input from the state root (development briefs) and the hand-written
  edge-case set from `tests/fixtures/k3/`, and writes counts, per-item errors, seconds and words
  per minute to the state root. It runs against the workstation speech host; the front end and
  the model are the same on the board.

- **Why two K3 tools**: the runner measures what crosses A2A (typed errors, seconds, words per
  minute). The expansion measure compares phonemes, which never cross A2A (L.3), so it lives in
  the GPL speech-host tests (R18).

## R16. Deploy

- **Decision**: tracked templates `deploy/systemd/labradio-speech.service` and
  `labradio-director.service` with placeholders only (`%h`, `<install-root>`, `<env-file>`);
  user units in the manager of the PipeWire session user (linger on); director
  `After=pipewire.service wireplumber.service labradio-speech.service` and
  `Wants=labradio-speech.service`; `Restart=on-failure`; `EnvironmentFile=` from the untracked
  file. Steps: publish both hosts, stop director then speech, `rsync --delete`,
  `daemon-reload`, start speech then director. Sample environment file with placeholders only
  (AGENTS.md 9.2).
- **Evidence**: Internal lab note: a system unit cannot order after a user unit;
  `EnvironmentFile=` sets the process environment only.

## R18. K3 expansion measure

- **Decision**: a hand-written fixture `tests/fixtures/k3/expansion.json`: 7 classes (month
  abbreviation with day, dollar amounts, yen amounts, percentages, ordinals, clock times, decimals
  and years), 3 items each; each item sits mid-sentence in one carrier sentence and has every
  common AP read-aloud form as an expected form. Comparison: phonemise the item sentence and each
  expected sentence; remove punctuation, stress and length marks; equal phoneme sequence and equal
  sentence count = expanded correctly. One test marked `Explicit` in `LabRadio.Speech.Host.Tests`
  loads the fixture, asserts 21 items in 7 classes, and writes the per-class counts and misread
  items to the state root; it passes whenever the report is written, so known misreads never turn
  the gate red (AGENTS.md A.4). Default-run unit tests cover the comparison function with stubbed
  phonemes. The K3 runner counts how many input briefs contain each class (a regular expression
  per class, text only). The fixture's SHA-256 goes into the experiment record before the first
  run; a form added later is reported as amended.
- **Rationale**: adversarial review of 2026-12-13. Phoneme equality checks token expansion only:
  both sides share espeak's pronunciation, so it says nothing about pronunciation, which the
  listening checks cover. A per-class result replaces an aggregate threshold because the remedy is
  per class. No ASR check of the Kokoro audio: a new dependency for little gain at M0
  (constitution V); the `tokens.txt` check already covers the phoneme-to-model step.
- **Alternatives**: a listening check per item (not repeatable); pass and fail of theory cases as
  the count (red tests in the gate); a 16-of-20 aggregate (hides a class at 0 of 3); a rewrite
  table now (amends "G2P readings only" before evidence).

## R17. Third-party notices (L.7)

Rows to add with the packages that M0 introduces: the sherpa-onnx runtime packages
(Apache-2.0; bundled ONNX Runtime MIT), the piper-phonemize runtime packages (GPL-3.0-or-later),
OpenTelemetry packages (Apache-2.0), `xunit.v3.mtp-v2` (Apache-2.0),
`Microsoft.AspNetCore.Mvc.Testing` and `Microsoft.Extensions.TimeProvider.Testing` (MIT),
`Roslynator.Analyzers` (Apache-2.0), `SharpZipLib` (MIT), the Aspire dashboard image (MIT,
tool), reuse-tool (tool). Each licence is checked on nuget.org when its row is written.
