# Contract: configuration (M1)

Adds to the M0 contract ([../../001-skeleton-speech-agent/contracts/configuration.md](../../001-skeleton-speech-agent/contracts/configuration.md)),
which stays in force. Values come from environment variables or the untracked environment file of
the director host (AGENTS.md 9.1); as environment variables `:` becomes `__`. Every key is
required except `LabRadio:Feed:InfoUrl`; a missing key or an invalid value stops start-up with
exit 78 and a log line that names the key, never the value (FR-036, FR-039). Durations of both
hosts, the M0 keys included, are `[d.]hh:mm:ss[.fff]` (invariant culture; a bare number or `hh:mm`
is refused). The "Start" column is the proposed value for
the first board deploy's untracked environment file (research.md R28); `deploy/labradio.env.example`
lists each key with a placeholder only (AGENTS.md 9.2). A start value is never a code default.
Each key is one constant in its settings type.

## Director host: programme and clocks

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Programme:TimeZone` | yes | an IANA zone id that `TimeZoneInfo` resolves (ICU); a Windows id is refused | `<iana-time-zone>` |
| `LabRadio:Programme:OnAirStart` | yes | local `HH:mm` | `<HH:mm>` |
| `LabRadio:Programme:OnAirEnd` | yes | local `HH:mm`, later than `OnAirStart` on the same local day | `<HH:mm>` |
| `LabRadio:Programme:SlotTime` | yes | local `HH:mm`; `OnAirStart` ≤ slot and slot + `MinimumLength` ≤ `OnAirEnd` | `<HH:mm>` |
| `LabRadio:Programme:PreparationLead` | yes | 00:01:00–02:00:00; greater than `NewsBudget` + `RunningOrderBudget` (budget-sum invariant) | 00:15:00 |
| `LabRadio:Programme:NewsBudget` | yes | 00:00:30–01:00:00; greater than `Writer:HealthWait` and `Writer:ItemBudget` | 00:10:00 |
| `LabRadio:Programme:RunningOrderBudget` | yes | 00:00:10–00:30:00; greater than `Speech:CallBudget` | 00:03:00 |
| `LabRadio:Programme:MinimumLength` | yes | 00:00:10–00:30:00 | 00:02:00 |
| `LabRadio:Programme:EntryGap` | yes | 00:00:00–00:00:05 | 00:00:00.5 |
| `LabRadio:Clock:SyncWait` | yes | 00:00:01–00:30:00 | 00:05:00 |
| `LabRadio:Clock:SyncPollInterval` | yes | 1 s–1 min; less than `SyncWait` | 00:00:05 |

The on-air window does not cross local midnight. A slot, `OnAirEnd` or `OnAirStart` in a
daylight-saving gap moves forward by the gap; in an overlap it takes the first occurrence
(FR-034).

## Director host: feed and fetch

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Feed:Url` | yes | absolute `https` URL of the Mainichi English feed (lab-radio §4.1) | `<feed-url>` |
| `LabRadio:Feed:InfoUrl` | no | absolute `https` URL; unset = the User-Agent has no comment (FR-039) | unset |
| `LabRadio:Feed:RequestTimeout` | yes | 1 s–120 s | 00:00:30 |
| `LabRadio:Feed:RedirectLimit` | yes | 0–10 | 5 |
| `LabRadio:Feed:MaxBodyBytes` | yes | 524288–16777216 (decompressed bytes; robots.txt and feed) | 1048576 |
| `LabRadio:Feed:MaxItemAge` | yes | 01:00:00–7.00:00:00 | 1.12:00:00 |

Policy constants, not keys (FR-002, FR-039): each is one constant in the type that owns it.
Fetch etiquette (the etiquette provider): interval 180 min, floor 30 min, jitter ±10 %,
`Retry-After` cap 24 h, backoff cap 24 h, 20 requests per UTC day per host, robots.txt cache
24 h, product token `LabRadio`. Elsewhere: fallback age 48 h (last good bulletin), 5 items,
60 s cap, 8 items from `Select`, 8-word overlap (gate), 20 alias rows, 4096 characters of a
child process's captured standard output (`ProcessRunner`). The 180 min interval is
one constant, owned by the etiquette type; the feed definition references it and declares no
interval of its own. The fetch interval is base × uniform(0.9, 1.1), then clamped to at least
the floor, the feed's `ttl` and its `syn` period; the floors always hold. Every next-fetch
wait (jittered interval, backoff or `Retry-After`) is raised to the largest of the 30 min floor,
the feed's `ttl` and its `syn` period; the 24 h caps apply before the floors (Decided
2026-12-15).

## Director host: writer

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Writer:Mode` | yes | `live` or `replay` | `live` on the board; `replay` for workstation replays |
| `LabRadio:Writer:BaseUrl` | yes | absolute `http` or `https` URL of the model server root (`/v1` and `/health` are appended) | `http://gpu-board.example:PORT` |
| `LabRadio:Writer:ApiKey` | yes | 16–512 characters, no white space; secret, logged as present or missing only | `<writer-api-key>` |
| `LabRadio:Writer:ModelFile` | yes | a file name ending `.gguf`, no path separator | `gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf` |
| `LabRadio:Writer:ItemBudget` | yes | 1 s–20 s | 00:00:20 |
| `LabRadio:Writer:CallTimeout` | yes | 1 s–20 s; less than `ItemBudget` | 00:00:08 |
| `LabRadio:Writer:RetryDelay` | yes | 00:00:00–00:00:05 | 00:00:01 |
| `LabRadio:Writer:MaxOutputTokens` | yes | 16–512; equal to the model server's `--n-predict` (deploy) | 128 |
| `LabRadio:Writer:HealthWait` | yes | 00:00:00–00:10:00 | 00:01:00 |
| `LabRadio:Writer:HealthPollInterval` | yes | 0.5 s–30 s; at most `HealthWait` when that is not 00:00:00 | 00:00:02 |

`BaseUrl` and `ApiKey` are required in `replay` mode too, so one validator serves both modes;
`replay` builds no model-server client.

## Director host: playout

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Playback:ProbeInterval` | yes | 1 s–10 min | 00:00:30 |
| `LabRadio:Playback:IdleGapLimit` | yes | 00:00:00–00:01:00; 00:00:00 = lead-in before every entry | 00:00:02 |
| `LabRadio:Playback:Gain:Speech` | yes | −40 to 0 (dB); a positive value stops start-up (FR-030) | 0 |

## Director host: speech segment limit

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Speech:SegmentLimit` | yes | 00:00:01–00:10:00; a `speak` reply with `seconds` ≤ 0 or above it is a failed `speak` (FR-018) | 00:01:00 |

The sample in `deploy/labradio.env.example` holds the placeholder `<duration>`, as for every
key (AGENTS.md 9.2); 00:01:00 is the recommended value in `deploy/README.md`.

## M0 keys used by M1 (unchanged rules except one range)

| Key | Start for M1 |
|---|---|
| `LabRadio:Speech:CallTimeout` | 00:00:30 |
| `LabRadio:Speech:CallBudget` | 00:01:05 |
| `LabRadio:Speech:DownloadTimeout` | 00:00:10 |
| `LabRadio:Playback:LeadIn` | 00:00:00.7 |
| `LabRadio:Playback:Margin` | 00:00:05 |

M1 raises the lower bound of `LabRadio:Playback:LeadIn` from 0 to 0.1 s (valid values 0.1–3 s;
M0: 0–3 s): the readiness probe is the lead-in played alone, so it is never empty. A lower
value stops start-up and names the key.

`LabRadio:Playback:Margin` keeps its M0 meaning: one play of an entry is ended when it has not
finished by the lead-in (when played before it) + the entry's seconds + the margin, and counts as
failed. The lead-in and the entry are one player call, `PlayAsync(path, seconds, volume,
leadIn)` with `leadIn` zero when not due, so the margin is counted once (research.md R21 step 8).
The readiness probe (the lead-in alone) is ended at lead-in + margin.

## Checks with the starting values

- Budget sum: 15 min > 10 min + 3 min.
- Writer: 2 × 8 s + 1 s = 17 s ≤ 20 s; 128 tokens at about 20 tokens/s (Internal lab
  measurement) = 6.4 s < 8 s.
- `HealthWait` 1 min < `NewsBudget` 10 min; `CallBudget` 65 s < `RunningOrderBudget` 3 min.

## Model server start flags (GPU board, deploy)

Not radio settings; `deploy/README.md` lists them with placeholders: `--reasoning off`,
`--reasoning-format deepseek`, `--n-predict <MaxOutputTokens>` (the server-side output cap; the request field
`ChatOptions.MaxOutputTokens` is the second layer), `-np 1`, the API key from the
server's environment, the model file of `LabRadio:Writer:ModelFile`. Each flag is confirmed with
`--help` on the board's build (plan.md "Board checks").
