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

A set `Kestrel:Endpoints` section stops start-up on both hosts: a host listens only on
`BindAddress` and `Port` (FR-012, FR-018).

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
| `LabRadio:Playback:Margin` | yes | a duration, 1–30 s: the time a play may take beyond the lead-in and the audio length; a player that has not exited by then is killed and the ident reports `sink_unavailable` |
| `LabRadio:Playback:Sink` | yes, on every OS | the output device name of the active player provider: for the PipeWire player (Linux) the sink `node.name` (1–256 letters, digits, `.`, `_`, `-`, `:`; not starting with `-`; sample `<sink-node-name>`); the no-player provider (every other OS) ignores it |

Values for timeouts and limits are set in the deploy environment after the first workstation
runs; the board sample file lists every key with a placeholder.

The player provider is chosen by OS at start-up: on Linux the PipeWire player, on every other OS
a no-player provider that plays nothing, starts no process and logs one line naming the OS; the
ident then reports `failed`, `sink_unavailable`.

## Process environment of the player

The director starts `pw-play` with a cleared environment that keeps only `XDG_RUNTIME_DIR` and,
when set, `PIPEWIRE_RUNTIME_DIR` (lab-radio §12). Neither is a radio setting.

Each start is `pw-play --target <Sink> -P "{ node.dont-reconnect = true }" <file>`: with the property, an absent target exits 1 and plays nothing, instead of falling back to the default sink. The player maps a non-zero exit to `sink_unavailable`; there is no existence check before the play.

## Start-up exit

A failed start-up check ends the host process once with exit code 78 (sysexits `EX_CONFIG`):
a missing or invalid setting of this contract, or the speech host's asset check (FR-013). The
host writes one error log line that names the keys or the file, never a value or a path, and no
stack trace; it does not serve. Any other start-up failure is not a check failure and keeps the
runtime's behaviour. The systemd units set `RestartPreventExitStatus=78`, so 78 is not restarted.
