# Contract: configuration (M9)

Adds to the contracts of M1 to M8, which stay in force except where this file changes a key. Form, durations and start-up
failure as in [M3](../../004-podcast-full-programme/contracts/configuration.md): a missing or invalid value ends start-up with
exit code 78 (`ExitCodes.ConfigurationError`) and names the key, never the value. "Start" is the value for the untracked file, not a code default.
`deploy/labradio.env.example` has placeholders only.

## Feed list entry of role `podcast`

| Key `LabRadio:Feeds:<n>:` | Required | Valid values | Start |
|---|---|---|---|
| `Kind` (new) | yes | `dated`, `lasting`; must be absent on other roles | NHK `dated`; all others `lasting` |
| `Gain` (new) | yes | −40 to 0 (dB); must be absent on other roles | 0, then by ear at the first play |
| `MaxItemAge` (changed) | on `dated`; a set value on `lasting` stops start-up | 01:00:00–7.00:00:00 | NHK as before |
| `Url` (changed) | yes | an absolute `https` URL, once in the list, its host in ASCII (`xn--` form) with no final dot; on every role | from the show check |
| `EnclosureHosts:<m>` (changed) | ≥ 1 | a bare lower-case host name, or `*.` and a domain with at least two labels; in ASCII (`xn--` form) with no final dot | from the show check |
| `ShowTitle`, `Publisher` (changed) | yes | not empty, no Japanese character | from the show check |

`Role` can be `podcast` on any number of entries. The entry of NHK is the first `dated` show of the list: as-run records of
older builds count for it.

## Other keys

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Archive:MaxBytes` (new) | yes | whole number, at least 2 × `Podcast:MaxEnclosureBytes`, at most 4398046511104 | 10737418240 |
| `LabRadio:Archive:StockHours` (new) | yes | 0–500; 0 turns the stock off | 24 |
| `LabRadio:Archive:StockDownloadsPerDay` (new) | yes | 0–10; 0 turns the stock off | 4 |
| `LabRadio:Podcast:MaxEpisodesPerShow` (new) | yes | 1–5000 | 1000 |
| `LabRadio:Podcast:MaxEnclosureBytes` (changed) | yes | 1048576–268435456 | 134217728 |
| `LabRadio:Feed:MaxBodyBytes` | yes | unchanged, `FeedSettings` (524288–16777216) | 16777216 |
| `LabRadio:Programme:PodcastBudget` | yes | unchanged, `ProgrammeSettings` (00:00:30–00:30:00) | 00:15:00 |
| `LabRadio:Programme:PreparationLead` | yes | unchanged, `ProgrammeSettings`; the sum rule of M5 | 00:40:00 |

## Checks across entries

| Check | From |
|---|---|
| each feed URL once | Story 1 |
| each feed host once (rule of M3) | until Story 3 removes it |
| per feed host: 1 + podcast feeds + Σ ceil(24 h / (0.9 × `Interval`)) of the feeds with an interval ≤ 20; a news feed alone on its host: `Interval` at least 01:24:13 | Story 3 |

## Role `news_japanese` (Story 4)

At most one entry, on the host of the first news feed. Required: `Id`, `Url`, `SourceName`, `Role`, `MaxItemAge`, `Interval`. Any
other key of the entry must be absent. Start: `MaxItemAge` 1.00:00:00, `Interval` 04:00:00. Without the entry the
director builds the bulletin as before.

## Director: the first translation model (Story 4)

| Key | Rules | Value |
|---|---|---|
| `LabRadio:Translator:BaseUrl` (new) | as `LabRadio:Writer:BaseUrl`; required with a `news_japanese` entry, else it must be absent | the writer host of role `translator`, on loopback |

The other limits are those of `LabRadio:Writer:*`, the control token is `LabRadio:ControlToken` as for the other host. The preparation
does not wait for this host: without it only the items from Japanese are missing, and `status` shows it (contracts/records.md).

## Writer host: roles (Story 4)

The role decides everything that differs: ops, prompts and the form of the model call (contracts/translate.md). Each instance reads the
same keys for its one model.

| Key `LabRadio:Model:` | Rules | GPU board | Director board |
|---|---|---|---|
| `Role` (new) | required: `writer` or `translator` | `writer` | `translator` |
| `TokenizerFile` (new) | with `translator` required, the absolute path of a readable file with the SHA-256 that the code pins (gate record, section 5); with `writer` it must be absent | absent | the `tokenizer.json` of the model's publisher |
| `File` | unchanged | unchanged | the GGUF named in `THIRD-PARTY-NOTICES.md` |
| `MaxOutputTokens` | unchanged (16–512) | 128 | 200 |
| `BaseUrl`, `ApiKey`, `Mode`, `CallTimeout`, `ProbeTimeout` | unchanged | unchanged | its own model server on loopback, with a key of its own; the same limits |

`LabRadio:WriterHost:BindAddresses` stays unset on the director board: loopback only. The health route of an instance gives the state of its
own model server, as before.

## The cases of SC-009

| Setting | Missing | Invalid |
|---|---|---|
| `Gain` | 1 | 1 (positive) |
| `Kind` | 1 | 1 |
| `MaxItemAge` of a dated show | 1 | 1 |
| `Archive:MaxBytes` | 1 | 1 (less than twice the episode limit) |
| `Archive:StockHours` | 1 | 1 |
| `Archive:StockDownloadsPerDay` | 1 | 1 |
| `Podcast:MaxEpisodesPerShow` | 1 | 1 |

And: Japanese in `ShowTitle`; Japanese in `Publisher`; `MaxItemAge` on a lasting show; one URL twice; more than 20 requests on one
host; a family with one label. 14 + 6 = 20.

## Constants, not keys

| Value | Reason |
|---|---|
| a download has a third of `PodcastBudget` | research.md R3 |
| 2 downloads for one preparation | FR-007 |
| 2 scheduled programmes with a failed play | FR-006 |
| 48 h of the same-story rule | FR-035 |
| the stop text of the first translation model | contracts/translate.md |
| the stock service looks once a minute | research.md R6 |
| 20 requests a day per host, jitter ±10 % (`FetchEtiquette.DailyRequestCap`, `FetchEtiquette.Jitter`) | lab-radio §3.2 |
