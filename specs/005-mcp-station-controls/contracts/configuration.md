# Contract: configuration (M4)

Adds to the M1 to M3 contracts ([../../004-podcast-full-programme/contracts/configuration.md](../../004-podcast-full-programme/contracts/configuration.md)
and the earlier ones), which stay in force. Same rules: values from environment variables or
untracked files (AGENTS.md 9.1), `:` becomes `__` in the environment, durations
`[d.]hh:mm:ss[.fff]`, a missing required key or an invalid value stops the director with exit 78
and a log line that names the key, never the value (FR-027). "Start" is the recommended value for
the untracked file; `deploy/labradio.env.example` lists each key with a placeholder only
(AGENTS.md 9.2). No start value is a code default. Each key is one constant in its settings type.

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:LanPage:Token` | yes; user-secrets or environment only | at least 32 characters; not equal to `LabRadio:ControlToken` (hashes compared in fixed time) | a new random secret |
| `LabRadio:LanPage:CookieLifetime` | yes | `1.00:00:00`–`400.00:00:00` | `90.00:00:00` |
| `LabRadio:LanPage:SignInAttempts` | yes | integer 1–100 | `5` |
| `LabRadio:LanPage:SignInWindow` | yes | `00:01:00`–`1.00:00:00` | `00:15:00` |
| `LabRadio:Mcp:HistoryMaxPageSize` | yes | integer 1–1000 | `100` |
| `LabRadio:Playback:SinkControlTimeout` | yes | `00:00:01`–`00:00:30` | `00:00:05` |
| `LabRadio:Director:BindAddresses:<n>` | no (unset = loopback only) | `<n>` = 0, 1, … with no gap; each an IP literal, not loopback, not `0.0.0.0` or `::`, not multicast, not repeated | the director board's LAN address (placeholder `192.0.2.x` in the sample) |

Unchanged: `LabRadio:BindAddress` stays loopback only for both hosts; the speech host takes no
bind list. The director listens on `LabRadio:BindAddress` and each listed address, on
`LabRadio:Port`.

SC-010 cases: each of the first five keys missing (5), an invalid bind address (1), a LAN page
token equal to the control token (1), no bind list → loopback only (1), and
`LabRadio:Playback:SinkControlTimeout` (the timeout of one sink-mute command, FR-010) missing
(case 9): 9. Its range rows are tested outside the SC-010 count (research.md R13).

Environment sample lines (placeholders):

```text
LabRadio__LanPage__Token=<token>
LabRadio__LanPage__CookieLifetime=<duration>
LabRadio__LanPage__SignInAttempts=<count>
LabRadio__LanPage__SignInWindow=<duration>
LabRadio__Mcp__HistoryMaxPageSize=<count>
LabRadio__Playback__SinkControlTimeout=<duration>
# Optional; unset = loopback only. Each an IP literal of the director board, not loopback.
# LabRadio__Director__BindAddresses__0=192.0.2.10
```
