# Contract: configuration (M6)

Adds to the M1 to M5 contracts, which stay in force with their rules: values from the environment or untracked files, no
code default, and exit 78 with a log line that names the key and never the value.

## Writer host

Shared with the other hosts: `LabRadio:ControlToken`, `LabRadio:Port`, `LabRadio:BindAddress` (optional; which
loopback address the host listens on, unset is IPv4 loopback; it takes no other address),
`LabRadio:StateRoot`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_EXPORTER_OTLP_HEADERS`, and with the speech host
`LabRadio:PublicBaseUrl`.

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:WriterHost:BindAddresses:<i>` | no | rules of `LabRadio:Director:BindAddresses` | the board's LAN address; the host listens there and on loopback |
| `LabRadio:Model:Mode` | yes | `live`, `replay` | `live` |
| `LabRadio:Model:BaseUrl` | yes | http or https URL, a path allowed | the model server |
| `LabRadio:Model:ApiKey` | yes, also in `replay` | 16 to 512 characters, no white space; secret | |
| `LabRadio:Model:File` | yes | file name ending `.gguf` | as the model server |
| `LabRadio:Model:MaxOutputTokens` | yes | 16 to 512 | `128` |
| `LabRadio:Model:CallTimeout` | yes | `00:00:01`–`00:00:20` | `00:00:07` |
| `LabRadio:Model:ProbeTimeout` | yes | `00:00:00.5`–`00:00:10` | `00:00:03` |

The ranges of the API key, the model file and the output limit are those of the M5 `WriterSettings`; the bind list is read by
the reader of `DirectorSettings`.

## Director

| Key | Change |
|---|---|
| `LabRadio:Writer:BaseUrl` | now the writer host: http or https, no path |
| `LabRadio:Writer:ItemBudget`, `CallTimeout`, `RetryDelay`, `HealthWait`, `HealthPollInterval` | unchanged |
| `LabRadio:Writer:Mode`, `ApiKey`, `ModelFile`, `MaxOutputTokens` | refused when set: they are settings of the writer host |

Relations of the limits (deploy guide). The director checks the last one of the first line; no host can check the two with
`LabRadio:Model:*`, because they are across two boards:

```text
LabRadio:Model:CallTimeout  < LabRadio:Writer:CallTimeout  < LabRadio:Writer:ItemBudget
LabRadio:Model:ProbeTimeout < LabRadio:Writer:CallTimeout
```

## Base URLs

A query, a fragment (also an empty one) and user information are refused in five settings: the speech base URL and the
writer base URL of the director; the public base URL of the speech host and of the writer host; the model base URL.

## Counted cases (SC-007)

| Case | Count |
|---|---|
| writer host, required setting missing: token, port, state root, 2 of OTLP, public base URL, 7 of `LabRadio:Model` | 13 |
| director, moved key set | 4 |
| base URL with a query, a fragment, user information: 5 settings | 15 |
| total | 32 |
