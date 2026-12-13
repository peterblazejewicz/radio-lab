# Contract: configuration (M0)

Values come from environment variables or the untracked environment file of each host
(AGENTS.md 9.1). Keys use the .NET configuration form; as environment variables `:` becomes
`__` (`LabRadio__ControlToken`). A missing required key or any invalid value stops start-up;
the log names the key, never the value (constitution IV, FR-020). Samples use placeholders only
(AGENTS.md 9.2).

## Both hosts

| Key | Required | Valid values |
|---|---|---|
| `LabRadio:ControlToken` | yes | at least 32 characters; secret |
| `LabRadio:Port` | yes | 1024–65535 |
| `LabRadio:BindAddress` | no | a loopback IP address in M0; unset = loopback |
| `LabRadio:StateRoot` | yes | an existing, writable absolute folder |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | yes | an `http` or `https` URL |
| `OTEL_EXPORTER_OTLP_HEADERS` | yes | `x-otlp-api-key=<key>`; secret |

## Speech host

| Key | Required | Valid values |
|---|---|---|
| `LabRadio:PublicBaseUrl` | yes | the URL written into the agent card |
| `LabRadio:Assets:ModelDir` | yes | folder with every file of the model asset in the manifest (`model.onnx`, `voices.bin`, `tokens.txt`, `LICENSE`), each matching its hash |
| `LabRadio:Assets:EspeakDataDir` | yes | `espeak-ng-data` folder matching the manifest tree hash |
| `LabRadio:Synthesis:Sid` | yes | 0–10 |
| `LabRadio:Synthesis:Speed` | yes | 0.5–2.0 |
| `LabRadio:Synthesis:NumThreads` | yes | 1–16 |
| `LabRadio:Synthesis:HardLimit` | yes | a duration, 5 s–300 s |
| `LabRadio:Synthesis:MaxCharacters` | yes | 50–2000 |

Both hosts refuse a `BindAddress` that is not a loopback address in M0 (FR-012, FR-018). For the
director host this rule is lifted in M4, when the LAN page arrives; the speech host keeps it in v1.

## Director host

| Key | Required | Valid values |
|---|---|---|
| `LabRadio:Speech:BaseUrl` | yes | `http` URL of the speech host (sample `http://localhost:PORT`) |
| `LabRadio:Speech:CallTimeout` | yes | a duration greater than 0; less than `CallBudget` |
| `LabRadio:Speech:CallBudget` | yes | a duration greater than 0, at most 300 s |
| `LabRadio:Speech:DownloadTimeout` | yes | a duration greater than 0, at most 60 s; less than `CallBudget` |
| `LabRadio:Playback:LeadIn` | yes | a duration, 0–3 s (G2 used 0.7 s) |

Values for timeouts and limits are set in the deploy environment after the first workstation
runs; the board sample file lists every key with a placeholder.

## Process environment of the player

The director starts `pw-play` with a cleared environment that keeps only `XDG_RUNTIME_DIR` and,
when set, `PIPEWIRE_RUNTIME_DIR` (lab-radio §12). Neither is a radio setting.
