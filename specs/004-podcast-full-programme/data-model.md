# Data model: M3 Podcast and the full programme

Adds to the M1 and M2 data models ([../002-first-bulletin/data-model.md](../002-first-bulletin/data-model.md),
[../003-japanese-pairs/data-model.md](../003-japanese-pairs/data-model.md)), which stay in force.
Records marked **contracts** live in `LabRadio.Contracts` (Apache-2.0, FR-023); the others are
internal to `LabRadio.Director.Host`. File layouts and JSON forms are in
[contracts/state-root.md](contracts/state-root.md) and
[contracts/running-order.md](contracts/running-order.md). JSON rules are M1's: snake_case names,
string enums in snake_case, unknown fields ignored, a missing required field or a disallowed null
makes a record unreadable. Every value in a closed list below is one constant in the type that
owns it. No M1 or M2 field is removed, renamed or given a new meaning (FR-024).

## EpisodeRecord (contracts, new)

| Field | Type | Rules |
|---|---|---|
| `episode_id` | string | the item's `item_id` (FR-005); unique in the store |
| `show` | string | the podcast feed's `ShowTitle`, from configuration (FR-009) |
| `title` | string | the item title, white space collapsed; refreshed by a later read |
| `enclosure_url` | string | absolute `https`; host in the feed's enclosure hosts; never changed |
| `feed_seconds` | int? | from `itunes:duration`; null when missing or unreadable; refreshed by a later read |
| `published_at` | time? | from `pubDate`; null when unreadable |
| `fetched_at` | time | the first read that stored the record |
| `credit` | string | the feed's `Credit`, from configuration |
| `publisher_link` | string | the feed's `PublisherLink` (https), from configuration |
| `terms_checked_on` | date | the feed's `TermsCheckedOn`, from configuration |
| `requested_at` | time? | null until the enclosure request; set before the GET and never cleared |
| `sha256` | string? | 64 lower hex of the stored file; null until a measurable download |
| `seconds` | double? | the measured seconds from the decoded audio; null until then; > 0 |

Readable: every required field present and of its type; `sha256` and `seconds` both set or both
null. An unreadable store file stops the podcast (no merge, `no_episode`) and is kept for repair.

## Episode store (director, `Source/`)

- `source/<feed-id>/episodes.json`, `{"episodes":[EpisodeRecord...]}`; atomic whole-file
  writes; one lock; a singleton shared by the source service and the candidate.
- Episode files: the store is the only writer of `episodes/`: it gives the `.part` sink to the
  download, commits it by rename to `<sha256>.mp3`, discards a failed `.part`, deletes the files
  that retention names, and deletes leftover `.part` files at start-up.
- Merge (source service, FR-009): the merge reads the item's first enclosure only; an item whose
  first enclosure is HTTPS `audio/mpeg` on a configured host is added; a known `episode_id` gets
  only `title` and `feed_seconds` refreshed; skips are logged with the failed check
  (`no_enclosure`, `not_https`, `type_not_mpeg`, `host_not_configured`) and the enclosure host,
  except `no_enclosure`, which has no host.
- Candidate writes: `requested_at`, then `sha256` and `seconds`. No pruning in M3.

Episode states: stored → requested (`requested_at` set) → stored file (`sha256`, `seconds`) |
spent (requested, no file: a failed, unreadable or deleted download; never chosen again). The
retention sweep (at each candidate start and at start-up, FR-016) keeps only the file of the
newest episode, in choice order, whose file is stored and that has not aired in a scheduled
programme (a development run's plays do not count); every other file leaves `episodes/`. The
start-up sweep also deletes a file that no record names.

## Feed configuration (director, `Configuration/`, new)

`FeedDefinition`, one per configured list entry `LabRadio:Feeds:<n>`
([contracts/configuration.md](contracts/configuration.md)):

| Field | Roles | Rules |
|---|---|---|
| `id` | all | `[a-z0-9-]{1,32}`; unique; the folder name under `source/`; Mainichi stays `mainichi-en` |
| `url` | all | absolute `https`; its host unique among feeds |
| `source_name` | all | the attribution "From <source_name>." and the gate's forbidden name |
| `role` | all | `news` or `podcast`; at least one news feed, at most one podcast feed |
| `max_item_age` | all | 01:00:00–7.00:00:00 (contracts/configuration.md); the item age limit; for the podcast feed the episode age limit |
| `interval` | news | 00:30:00–1.00:00:00 (contracts/configuration.md); absent on the podcast feed (a set value stops start-up), whose interval for the floors and the doubled backoff is the programme day, 24 h |
| `wire_drop`, `own_credit` | news | `own_credit` required when `wire_drop` is true |
| `enabled` | nippon.com only (the news feed after the first) | false bars it from a scheduled programme's `Select`; fetching is unchanged; absent on Mainichi and the podcast feed |
| `fetch_lead` | podcast | the programme-day fetch lead (FR-008) |
| `enclosure_hosts` | podcast | ≥ 1 bare lower-case host name; exact match |
| `show_title`, `publisher`, `credit`, `publisher_link`, `terms_checked_on` | podcast | copied into each `EpisodeRecord`; the podcast link text |

## Per-host fetch state (director, M1 and M2; addition)

`source/hosts/<host>.json` keeps every M1 and M2 field with its meaning, and gains one optional
field:

| Field | Type | M3 rule |
|---|---|---|
| `backoff_until` | time? | new, optional (absent = null): the end of the current `Retry-After` or backoff hold, feed or enclosure; null when none; a 200 or a 304 clears it |

- Feed path: `next_fetch_at` stays the feed schedule and is never earlier than `backoff_until`.
  For the podcast feed it is the next programme day's fetch time after every outcome (research.md R11).
- Enclosure path: reads `stop_reason`, `backoff_until`, `next_request_at`, `request_day`,
  `request_count` and the robots.txt fields; never `next_fetch_at`. A host that serves a feed and
  enclosures has one file, one cap and one gate.

Enclosure request transitions: stop → `source_stopped`; hold → `download_failed`; robots.txt due →
read; disallowed or cap reached → `download_failed`, not requested; `Crawl-delay` waited; mark
requested → GET → stored | `download_failed`.

## Slots (director workflow state, M2; addition)

| Field | Type | Rules |
|---|---|---|
| `news` | `SegmentResult?` | M2 |
| `pairs` | `SegmentResult?` | M2 |
| `podcast` | `SegmentResult?` | new; the podcast result; null until it arrives |

Routing by `kind`, one arm per kind; first wins; a second result of a filled kind is logged and
ignored; an unknown kind is logged and ignored. Transitions: empty → news (superstep 3, no output)
→ one branch (superstep 4, no output) → all three (build once, one `ProgrammeOutcome`). A run that
ends with a slot empty has no output: `workflow_failed`.

## SegmentResult (contracts, M1; additions)

| Field | M3 change |
|---|---|
| `kind` | gains `podcast` |
| `status` | the podcast uses `ready` or `omitted` only |
| `reason` | gains `no_episode`, `episode_too_long`, `source_stopped`, `download_failed`, `episode_unreadable`; the podcast also uses `budget_exhausted`, `executor_failed` |
| `entries` | podcast ready: one `episode` entry; omitted: empty |

`SegmentEntry` gains `publisher_link` (string?, optional, absent = null). Podcast `episode` entry:
`audio_key` = `sha256`, `seconds` = measured, `display_text` = "<show>: <title>", `credit`,
`publisher_link`, `ref_ids` = [`episode_id`].

Podcast candidate states: started → window read → retention sweep → store read (unreadable →
`no_episode`) → choice (none → `no_episode`) → fit pre-check on the measured `seconds` when the
file is stored, else on `feed_seconds` when set (no fit → `episode_too_long`, no request) → file
stored? (yes → ready, no request) → meter unavailable → `episode_unreadable`, no request → host
stopped → `source_stopped` → download (`download_failed`) → measure (`episode_unreadable`, file deleted) → fit on measured seconds (no fit →
`episode_too_long`, file kept) → ready. The budget ending at any step → `budget_exhausted`; any
other caught exception → `executor_failed`; only a cancelled run token ends the candidate without
a result.

## SelectedItems (director, M1; addition)

Gains `feed_id` (string?): the chosen feed, null for an empty list. The news executor takes the
feed's attribution and gate from it.

## RunningOrder (contracts, M1; additions)

| Field | M3 rule |
|---|---|
| `unit` | 0 ident; 1..k news units; k+1 pairs unit (link, pairs); k+2 podcast unit (link, episode); last sign-off; omitted segments have no unit |
| `kind` | gains `link`, `episode` |
| `audio_key` | names `episodes/<audio_key>.mp3` on an `episode` entry; `audio/<audio_key>.wav` on every other kind |
| `seconds` | the measured seconds on an `episode` entry |
| `gain_db` | `Playback:Gain:Podcast` on `episode`; `Playback:Gain:Speech` on `link` |
| `publisher_link` | new, optional: set on `episode` entries only |
| `ref_ids` | [`episode_id`] on `episode`; empty on `link` |

Invariants: a link is the first entry of its unit; a podcast unit holds at most one link and
exactly one episode; a pairs unit holds at most one link and 1–5 pairs.

## AsRunEntry (contracts, M1; additions)

- `kind` gains `link`, `episode`; `ref_ids` of an `episode` record is [`episode_id`].
- "Aired" for episodes reads only `ended`, `played`, `episode` records under a scheduled
  `programme_id` (`AsRunReader.AiredEpisodeIds`). No new reason.

## GateResult (contracts, M1)

Unchanged fields; every row carries `feed_id` and `programme_id` (FR-029).

## Item store (director, M1; changed rule)

`source/<feed-id>/items.json` keeps its form. A merge keeps a stored item that the fetched feed
still lists, with its stored `fetched_at`; it drops every other stored item whose `fetched_at` is
older than `Feed:JoinWindow` plus the feed's `max_item_age` plus the last good bulletin's maximum
age (48 h, M1) plus `Programme:PreparationLead` (FR-030). The nippon.com store is
`source/<nippon feed id>/items.json`.

## Programme lifecycle (M1, M2; changed transitions)

preparing → skipped `content_omitted` now needs news, pairs and podcast all omitted; preparing →
running order written when any of the three is not omitted. Air: the podcast unit is checked and
played as its own content unit (research.md R18); a programme with only the ident and an unfitting podcast
unit left is skipped `hard_out`.
