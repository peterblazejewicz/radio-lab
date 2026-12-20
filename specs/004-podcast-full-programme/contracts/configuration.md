# Contract: configuration (M3)

Adds to the M1 and M2 contracts ([../../002-first-bulletin/contracts/configuration.md](../../002-first-bulletin/contracts/configuration.md),
[../../003-japanese-pairs/contracts/configuration.md](../../003-japanese-pairs/contracts/configuration.md)),
which stay in force except where this file changes a key. Values come from environment variables
or untracked environment files (AGENTS.md 9.1); as environment variables `:` becomes `__`
(`LabRadio__Feeds__0__Id`). Durations are `[d.]hh:mm:ss[.fff]` (invariant culture). A missing
key or an invalid value stops the director at start-up with a log line that names the key, never
the value (FR-031). The "Start" column is the proposed value for the untracked files
(research.md R22); `deploy/labradio.env.example` lists each key with a placeholder only
(AGENTS.md 9.2). A start value is never a code default. Each key is one constant in its settings
type.

## Feed list: `LabRadio:Feeds:<n>:*` (new, FR-006)

`<n>` = 0, 1, 2, … with no gap. Start: 0 = The Mainichi, 1 = nippon.com, 2 = the NHK WORLD RADIO
JAPAN English podcast.

| Key | Roles | Required | Valid values | Start (0 / 1 / 2) |
|---|---|---|---|---|
| `Id` | all | yes | `[a-z0-9-]{1,32}`; unique | `mainichi-en` / `nippon-en` / `nhk-radio-japan-en` |
| `Url` | all | yes | absolute `https`; host unique among feeds | `<feed-url>` |
| `SourceName` | all | yes | not empty | `The Mainichi` / `nippon.com` / `NHK WORLD RADIO JAPAN` |
| `Role` | all | yes | `news` or `podcast`; ≥ 1 news feed, ≤ 1 podcast feed | `news` / `news` / `podcast` |
| `MaxItemAge` | all | yes | 01:00:00–7.00:00:00; on the podcast feed the episode age limit | 1.12:00:00 / 7.00:00:00 / 06:00:00 |
| `Interval` | news | yes (news); a set value on the podcast feed stops start-up (its interval for the floors and the doubled backoff is the programme day, 24 h, a policy constant) | 00:30:00–1.00:00:00 | 03:00:00 / 12:00:00 / — |
| `WireDrop` | news | yes | `true` or `false` | `true` / `false` / — |
| `OwnCredit` | news | when `WireDrop` is `true` | not empty | `Mainichi` / — / — |
| `Enabled` | the runtime fallback news feed (nippon.com) | yes on that feed; a set value on any other feed stops start-up | `true` or `false` | — / `false` / — |
| `FetchLead` | podcast | yes | 00:05:00–02:00:00; greater than 3 × `Feed:RequestTimeout` | — / — / 00:30:00 |
| `EnclosureHosts:<m>` | podcast | ≥ 1 | a bare lower-case host name (no scheme, port, path) | — / — / `<enclosure-host>` |
| `ShowTitle` | podcast | yes | not empty | — / — / `<show title>` |
| `Publisher` | podcast | yes | not empty | — / — / `<publisher>` |
| `Credit` | podcast | yes | not empty | — / — / `<credit line>` |
| `PublisherLink` | podcast | yes | absolute `https` | — / — / `<publisher-link>` |
| `TermsCheckedOn` | podcast | yes | ISO 8601 date, not after today (UTC) | — / — / 2026-12-13 |

`<enclosure-host>` is set at deploy after the first feed read names it (quickstart §6).
`<show title>` and `<publisher>` are the names the publisher uses for the show, checked against
the first read; the podcast link speaks them (FR-017).

## Other new keys

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Podcast:MaxEnclosureBytes` | yes | 1048576–67108864 | 16777216 |
| `LabRadio:Podcast:EnclosureRedirectLimit` | yes | 0–10 | 3 |
| `LabRadio:Podcast:FitAllowance` | yes | 00:00:30–00:30:00 | 00:03:00 |
| `LabRadio:Programme:PodcastBudget` | yes | 00:00:30–00:30:00; greater than `Feed:RequestTimeout`; the only time bound of the enclosure download | 00:03:00 |
| `LabRadio:Playback:Gain:Podcast` | yes | −40 to 0 (dB); a positive value stops start-up (FR-020) | -9 (an assumption until quickstart §7) |
| `LabRadio:Feed:JoinWindow` | yes | 7.00:00:00–60.00:00:00 | 14.00:00:00 |

## Changed keys

| Key | M3 rule | Start |
|---|---|---|
| `LabRadio:Feed:Url` | removed; a set value stops start-up and names `LabRadio:Feeds:0:Url` | — |
| `LabRadio:Feed:MaxItemAge` | removed; a set value stops start-up and names `LabRadio:Feeds:<n>:MaxItemAge` | — |
| `LabRadio:Programme:PreparationLead` | greater than `NewsBudget` + max(`PairsBudget`, `PodcastBudget`) + `RunningOrderBudget` (FR-031) | 00:20:00 (unchanged) |
| `LabRadio:Programme:RunningOrderBudget` | M1 rule | 00:05:00 (M2: 00:03:00; four `speak` calls) |

`LabRadio:Feed:InfoUrl`, `RequestTimeout`, `RedirectLimit` and `MaxBodyBytes` stay and apply to
every feed and every robots.txt read.

## The 16 settings of FR-031 (SC-018)

Each is one missing-value case of SC-018; a list entry counts as missing when its key is absent
from the entry that needs it.

| # | FR-031 setting | Key |
|---|---|---|
| 1 | the feed list | `LabRadio:Feeds` (no entry `0`) |
| 2 | the enclosure hosts | `LabRadio:Feeds:<podcast>:EnclosureHosts` |
| 3 | the enclosure size cap | `LabRadio:Podcast:MaxEnclosureBytes` |
| 4 | the redirect limit | `LabRadio:Podcast:EnclosureRedirectLimit` |
| 5 | the podcast budget | `LabRadio:Programme:PodcastBudget` |
| 6 | the podcast `gain_db` | `LabRadio:Playback:Gain:Podcast` |
| 7 | the episode age limit | `LabRadio:Feeds:<podcast>:MaxItemAge` |
| 8 | the fit allowance | `LabRadio:Podcast:FitAllowance` |
| 9 | the podcast fetch lead | `LabRadio:Feeds:<podcast>:FetchLead` |
| 10 | the nippon.com enabled flag | `LabRadio:Feeds:<nippon.com>:Enabled` |
| 11 | the show title | `LabRadio:Feeds:<podcast>:ShowTitle` |
| 12 | the publisher | `LabRadio:Feeds:<podcast>:Publisher` |
| 13 | the credit | `LabRadio:Feeds:<podcast>:Credit` |
| 14 | the publisher link | `LabRadio:Feeds:<podcast>:PublisherLink` |
| 15 | `terms_checked_on` | `LabRadio:Feeds:<podcast>:TermsCheckedOn` |
| 16 | the join window | `LabRadio:Feed:JoinWindow` |

The three other SC-018 cases: `Playback:Gain:Podcast` = 1; `PreparationLead` = 00:15:00 with
the start values (10 + 3 + 5 = 18 min); an `Interval` set on the podcast feed: 19 of 19.

## Cross checks at start-up

- Unique feed ids; unique feed hosts (an enclosure host may equal a feed host).
- At least one news feed; at most one podcast feed; each podcast feed has at least one enclosure
  host.
- No `Interval` on the podcast feed; `Enabled` only on the news feed after the first in list
  order (nippon.com).
- Budget sum (start values): 20 min > 10 + max(2, 3) + 5 = 18 min.
- `PodcastBudget` 3 min > `Feed:RequestTimeout` 30 s.
- `FetchLead` 30 min > 3 × `Feed:RequestTimeout` (1 min 30 s).

## Policy constants, not keys

- Fixed by lab-radio §3.2 and FR-006: the podcast feed's interval of one programme day, 24 h (for
  the floors and the doubled backoff). Fixed by lab-radio §3.2: the 30-minute floor, jitter ±10 % (of the interval, or of the fetch
  lead for the podcast feed), 20 requests a day per host, the `Retry-After`, backoff and
  `Crawl-delay` caps of 24 h, the media type `audio/mpeg` (FR-012).
- Fixed by this plan: the decode chunk of 8,192 frames (meter); the English number words one to
  five (pairs link); the backoff start of 30 min on an enclosure-only host; the native library
  name `libsndfile.so.1` (a platform library name, not a board value).
