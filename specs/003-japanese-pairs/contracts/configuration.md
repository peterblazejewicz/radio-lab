# Contract: configuration (M2)

Adds to the M1 contract ([../../002-first-bulletin/contracts/configuration.md](../../002-first-bulletin/contracts/configuration.md)),
which stays in force. Values come from environment variables or untracked environment files
(AGENTS.md 9.1); as environment variables `:` becomes `__`. Durations are `[d.]hh:mm:ss[.fff]`
(invariant culture), as in M1. A missing key or an invalid value stops the director at start-up,
or the import before its first request, with exit 78 and a log line that names the key, never
the value (FR-023). The "Start" column is the proposed value for the untracked files
(research.md R16); `deploy/labradio.env.example` lists each key with a placeholder only (AGENTS.md
9.2). A start value is never a code default. Each key is one constant in its settings type.

## Director host: new keys

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Programme:PairsBudget` | yes | 00:00:30–00:30:00; greater than `Speech:CallBudget` | 00:02:00 |
| `LabRadio:Programme:PairPause` | yes | 00:00:00–00:00:10 | 00:00:03 |
| `LabRadio:Playback:Gain:Tatoeba` | yes | −40 to 0 (dB); a positive value stops start-up (FR-019) | -9 |

## Director host: changed rule and start value

| Key | M2 rule | Start |
|---|---|---|
| `LabRadio:Programme:PreparationLead` | 00:01:00–02:00:00; greater than `NewsBudget` + `PairsBudget` + `RunningOrderBudget` (budget-sum invariant, FR-023) | 00:20:00 (M1: 00:15:00; Decided 2026-12-17) |

The new start value is a deploy change: the board's untracked environment file sets 00:20:00
before the M2 build starts; with 00:15:00 and the start values above the M2 build stops at
start-up and names `LabRadio:Programme:PreparationLead`.

## Import (workstation only): keys

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Import:ClipHost` | yes | an absolute `https` URL with no path, query or fragment (scheme, host, optional port): the origin of the audio route and of robots.txt | `https://tatoeba.example` |
| `LabRadio:Import:RedirectLimit` | yes | 0–10 | 5 |
| `LabRadio:Import:MaxClipBytes` | yes | 524288–16777216 (bytes of a clip body and of the robots.txt body) | 1048576 |
| `LabRadio:Import:LoudnessFloor` | yes | −30 to −16 (LUFS, after normalisation) | -22 |
| `LabRadio:Import:RequestTimeout` | yes | 00:00:01–00:02:00 | 00:00:30 |
| `LabRadio:Import:FfmpegPath` | yes | an absolute path to an existing file; `ffmpeg -version` exits 0 | `<ffmpeg-path>` |
| `LabRadio:Import:StateRoot` | yes | an absolute path to an existing folder | `<import-state-root>` |
| `LabRadio:Import:InfoUrl` | no | absolute `https` URL; unset = the User-Agent has no comment | unset |

The seven required keys are those of FR-023 (Decided 2026-12-17). `ClipHost` is configuration,
not a code default (AGENTS.md 9.4); the audio route path `/audio/download/<audio_id>`, the
sentence URL path `/en/sentences/show/<pair_id>` and `/robots.txt` are constants. On the
workstation the import state root lies under the repository's `.experiments/` (AGENTS.md 5.8).

## Policy constants, not keys (FR-023)

Each is one constant in the type that owns it.

- Fixed by lab-radio: 5 pairs (selection); the level filter of 20 code points (join and
  candidates); -16 LUFS target and -1.5 dBTP limit (normalisation).
- Fixed by this plan: the gain cap of -1.6 dBTP (a 0.1 dB guard below the limit); the decode input format `mp3`, the protocol list `file` and the decode limit of 60 s; the trim threshold of -50 dB with 50 ms kept at each edge; a measure output bound
  of 262,144 characters and a standard-error bound of 4,096 characters (FFmpeg runs; the capture
  keeps the last characters); a logged standard-error tail of 512 characters (`clip.stderr_tail`:
  the whole capture is redacted first, then its last 512 characters are logged); the
  absolute-gate value -70 LUFS below which a clip counts as not measurable.
- Reused from the shared library (M1 values): the `Retry-After` cap 24 h, the backoff cap 24 h,
  the robots.txt read age 24 h, the product token `LabRadio`.
- Fixed by lab-radio 2.9.13 §3.2 (FR-027), in the shared library for the feeds and the import: the
  robots.txt server-error pause of 12 h and the 30-day age limit of the last good read; with
  them the crawl-delay cap of 24 h (moved from the import). Fixed by lab-radio 2.9.13 §3.2, in the
  import only: the crawl-delay floor of 8 s. No key is added:
  the M1 feed keys and the import keys above are unchanged.

## Checks with the start values

- Budget sum: 20 min > 10 min + 2 min + 3 min = 15 min.
- `Speech:CallBudget` 65 s < `PairsBudget` 2 min.
- Crawl delay: max(robots.txt `Crawl-delay` 8 s, floor 8 s) = 8 s; `RequestTimeout` 30 s.
