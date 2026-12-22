---

description: "Task list for M3 podcast and the full programme"
---

# Tasks: M3 Podcast and the full programme

**Input**: Design documents from `specs/004-podcast-full-programme/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: MANDATORY (constitution III, test-first; AGENTS.md A.5). In each phase the test tasks
come before the implementation tasks they cover; each test is written first and fails before its
code, and its red run is logged in the implement report before the implementing task starts.
The real-meter test (T058) follows the same rule; its red and green runs are done on a
linux-x64 test run with libsndfile loaded, because `libsndfile.so.1` cannot load on win-x64 and
the workstation gate `scripts/verify.sh` shows the test skipped: the workstation checks
T069 (before T070) and T071 (after it).
`dotnet test` needs no board, audio device, model server, FFmpeg, libsndfile or network (plan.md
"Constraints"). Test style follows the constitution "Test style": `public sealed` classes,
`Subject_Condition_Expected` names with the `Async` suffix where a method returns `Task` or
`ValueTask`, and `// Arrange`, `// Act`, `// Assert` comments. "Test timing": no real-time limit
decides a pass; a wait ends on its condition or a signal from the code under test (a fake
server's gate, a completed task, a written record); time inside the code under test comes from a
fake `TimeProvider`.

**Rules for every task**: `cupid:guard` runs before the first edit (`.specify/extensions.yml`);
check each MAF, A2A and .NET API against the pinned package (AGENTS.md A.3); read the vendored
`agent-framework-builder-dotnet` skill before a MAF pattern, edge or API is chosen
(`AddFanOutEdge`, `AddFanInBarrierEdge`, `Executor<TIn,TOut>`, `StatefulExecutor`) and check it
against the pinned 1.29.0 packages (A.6); SPDX headers on every source file, Apache-2.0 (L.4); no
file in the speech host or its tests and no reference to them (L.2, plan.md "Structure
Decision"); every time value through `TimeProvider` (constitution IV); "Literals and constants":
one constant per contract value, configuration key and policy constant in the type that owns it
(contracts/configuration.md "Policy constants, not keys": the podcast interval of 24 h, the
30-minute floor, jitter ±10 %, 20 requests a day per host, the 24 h caps, the media type
`audio/mpeg`, the 8,192-frame decode chunk, the number words one to five, the 30-minute backoff
start of an enclosure-only host, the library name `libsndfile.so.1`; the skip checks
`no_enclosure`, `not_https`, `type_not_mpeg`, `host_not_configured`), literals in contract tests,
production constants in test support code, exact integer expected values; "Comments": behaviour
in own words, no planning or rule identifiers; no lab value in a tracked file (AGENTS.md 3, 4,
9); no real feed item or episode in a fixture, test, log sample or document: invented text on
`example` hosts and generated audio (FR-034; AGENTS.md L.5, L.6, 10.5); `dotnet format
LabRadio.slnx` before staging (A.7).

**Refactor rule (Phase 2)**: `FetchEtiquette` becomes the per-host provider with no behaviour
change for one feed, under the M1 and M2 fetch tests, before any new fetch behaviour; the suite
passes before (T001) and after (T036); in a moved test only construction,
namespaces and `using` lines change (research.md R10).

**Citations**: `data-model.md` `Entity.field` names the data-model.md heading in PascalCase:
`EpisodeRecord`, `FeedDefinition` ("Feed configuration"), `HostFetchState` ("Per-host fetch
state"), `Slots`, `SegmentResult`, `SegmentEntry` (the `SegmentEntry` paragraph under
`SegmentResult`), `SelectedItems`, `RunningOrder`, `AsRunEntry`, `GateResult`; "Episode store",
"Item store", "Podcast candidate states", "Episode states" and "Programme lifecycle" are cited by
their quoted names.

**Counted cases**: each counted case of SC-002 (7), SC-004 (3), SC-005 (10), SC-006 (6), SC-007
(13), SC-008 (14), SC-009 (11), SC-010 (5), SC-011 (7), SC-012 (51), SC-013 (4), SC-017 (4),
SC-018 (19) and SC-019 (10) has its own test (a test method or a Theory row) and is named in
exactly one test task as "SC-0nn case n (label)"; one task may hold several cases of one
criterion. A counted case that pins behaviour built in an earlier phase passes when written; its
behaviour had its own failing test in that phase (K4 is such a gate: it pins US1).

**Board and workstation checks**: a task whose description starts with "Board check (stop)"
needs the director board or the GPU board; one that starts with "Workstation check (stop)" needs
the workstation, the network or the operator. `/speckit-implement` stops at it until its result
is in the M3 exit record `docs/experiments/<date>-m3-exit.md`. Neither is part of `dotnet test`
(constitution III).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an open task)
- **[Story]**: US1 (full programme), US2 (podcast feed and episode store), US3 (choose and fetch),
  US4 (always emit, segment fallback), US5 (nippon.com fallback), US6 (as-run join, exit checks)

## Path Conventions

- Projects: `src/LabRadio.Contracts/`, `src/LabRadio.Shared/`, `src/LabRadio.Director.Host/`
  (no new project, research.md R1); tests in `tests/LabRadio.Tests/`

---

## Phase 1: Setup (feed list and new settings)

**Purpose**: the indexed feed list, the new keys, the budget sum and the cross checks (SC-018;
plan.md "Implementation order" step 1). The M1 keys `LabRadio:Feed:Url` and
`LabRadio:Feed:MaxItemAge` stay until the provider takes the feed definition (T031); T035 removes them. No
commit of its own: Setup is committed with Foundational (constitution "Delivery cadence").

- [X] T001 Baseline of the refactor: on the branch head before any M3 code edit run `dotnet build LabRadio.slnx` and `dotnet test LabRadio.slnx`; record the passed-test count in the implement report; T036 compares against it (research.md R10)

### Tests for configuration (write first, must fail) ⚠️

- [X] T002 [P] Feed list tests in `tests/LabRadio.Tests/Source/FeedListSettingsTests.cs` through `DirectorTestHost.RunStartupAsync`: each invalid value stops start-up with exit 78 and one line that names the key (literal), never the value: `Id` not `[a-z0-9-]{1,32}`, 33 characters, repeated; `Url` `http`, relative, or a host equal to another feed's; `Role` other than `news` or `podcast`; `MaxItemAge` 00:59:59 and 7.00:00:01; a news `Interval` 00:29:59 and 1.00:00:01; `WireDrop` not a boolean; `OwnCredit` missing with `WireDrop` true; `Enabled` set on feed 0 or on the podcast feed; `FetchLead` 00:04:59, 02:00:01 and a value not above 3 × `Feed:RequestTimeout`; an `EnclosureHosts:<m>` with a scheme, a port, a path or upper case; `PublisherLink` `http`; `TermsCheckedOn` not an ISO 8601 date or after today (UTC); no news feed; two podcast feeds; a podcast feed with no enclosure host; indices 0 and 2 with no 1; the bounds and an enclosure host equal to the podcast feed host are accepted (FR-006, FR-031; contracts/configuration.md "Feed list", "Cross checks at start-up")
- [X] T003 [P] SC-018 cases 1–16 (each new setting missing) in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs`: one Theory row per row of contracts/configuration.md "The 16 settings of FR-031"; each missing key stops start-up with exit 78 and one line that names it (literal) (FR-031)
- [X] T004 SC-018 case 17 (positive podcast gain) in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs`: `LabRadio:Playback:Gain:Podcast` = `1` stops start-up and names the key; range rows in `tests/LabRadio.Tests/Director/PlayoutSettingsTests.cs`: `-40.1` stops, `0` and `-40` are accepted (FR-020)
- [X] T005 SC-018 case 18 (budget sum) in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs`: with `NewsBudget` 00:10:00, `PairsBudget` 00:02:00, `PodcastBudget` 00:03:00 and `RunningOrderBudget` 00:05:00, a `PreparationLead` of 00:15:00 and one of 00:18:00 (equal to the sum) each stop start-up and name `LabRadio:Programme:PreparationLead` (literal); 00:18:01 starts; with `PairsBudget` 00:04:00, 00:19:00 stops and 00:19:01 starts, so the larger branch budget counts (FR-031; contracts/configuration.md "Cross checks at start-up")
- [X] T006 SC-018 case 19 (interval on the podcast feed) in `tests/LabRadio.Tests/Startup/SettingsStartupTests.cs`: `LabRadio:Feeds:2:Interval` set stops start-up and names the key (FR-006)
- [X] T007 [P] Range tests of the other new keys (contracts/configuration.md "Other new keys"): `MaxEnclosureBytes` 1048575 and 67108865, `EnclosureRedirectLimit` -1 and 11, `FitAllowance` 00:00:29 and 00:30:01 in a new `tests/LabRadio.Tests/Director/PodcastSettingsTests.cs`; `PodcastBudget` 00:00:29, 00:30:01 and a value not above `Feed:RequestTimeout` in `tests/LabRadio.Tests/Director/ProgrammeSettingsTests.cs`; `JoinWindow` 6.23:59:59 and 60.00:00:01 in `tests/LabRadio.Tests/Director/FeedSettingsTests.cs`; each stops start-up and names the key; the bounds are accepted (FR-031)

### Implementation for configuration

- [X] T008 [P] `src/LabRadio.Director.Host/Source/FeedDefinition.cs`: an immutable record of one feed list entry with the role `news` or `podcast` and the policy constant of the podcast feed's interval (one programme day, 24 h, for the floors and the doubled backoff) (data-model.md `FeedDefinition.id`, `FeedDefinition.url`, `FeedDefinition.source_name`, `FeedDefinition.role`, `FeedDefinition.max_item_age`, `FeedDefinition.interval`, `FeedDefinition.wire_drop`, `FeedDefinition.own_credit`, `FeedDefinition.enabled`, `FeedDefinition.fetch_lead`, `FeedDefinition.enclosure_hosts`, `FeedDefinition.show_title`, `FeedDefinition.publisher`, `FeedDefinition.credit`, `FeedDefinition.publisher_link`, `FeedDefinition.terms_checked_on`) (FR-006)
- [X] T009 `src/LabRadio.Director.Host/Configuration/FeedListSettings.cs`: the key constants of `LabRadio:Feeds:<n>:*`, `Populate` in the style of the existing settings (a failure names the key, never the value), the per-role rules and the cross checks of contracts/configuration.md, `TermsCheckedOn` against today on `TimeProvider`; the feeds in list order; the runtime fallback news feed is the news feed after the first (data-model.md `FeedDefinition.id`, `FeedDefinition.url`, `FeedDefinition.role`, `FeedDefinition.max_item_age`, `FeedDefinition.interval`, `FeedDefinition.own_credit`, `FeedDefinition.enabled`, `FeedDefinition.fetch_lead`, `FeedDefinition.enclosure_hosts`, `FeedDefinition.publisher_link`, `FeedDefinition.terms_checked_on`; research.md R9) so T002, rows 1, 2, 7 and 9 to 15 of T003 and T006 pass (depends on T008) (FR-006, FR-031)
- [X] T010 [P] `src/LabRadio.Director.Host/Configuration/PodcastSettings.cs`: key constants `LabRadio:Podcast:MaxEnclosureBytes`, `LabRadio:Podcast:EnclosureRedirectLimit`, `LabRadio:Podcast:FitAllowance`, properties, ranges, `Populate` so rows 3, 4 and 8 of T003 and the `PodcastSettingsTests.cs` rows of T007 pass (FR-031)
- [X] T011 [P] `src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs`: key constant `LabRadio:Programme:PodcastBudget`, its range and `PodcastBudget` > `Feed:RequestTimeout`; the budget sum becomes `PreparationLead` > `NewsBudget` + max(`PairsBudget`, `PodcastBudget`) + `RunningOrderBudget` (research.md R22) so row 5 of T003, T005 and its rows of T007 pass (FR-031)
- [X] T012 [P] `src/LabRadio.Director.Host/Configuration/PlayoutSettings.cs`: key constant `LabRadio:Playback:Gain:Podcast`, −40 to 0 dB (the rule of `Gain:Speech`) so row 6 of T003 and T004 pass (FR-020, FR-031)
- [X] T013 [P] `src/LabRadio.Director.Host/Configuration/FeedSettings.cs`: key constant `LabRadio:Feed:JoinWindow` (7 to 60 days) so row 16 of T003 and its rows of T007 pass; `Url` and `MaxItemAge` stay until T035 (FR-030, FR-031)
- [X] T014 Register `FeedListSettings` and `PodcastSettings` with `AddSettings<T>` and `ValidateOnStart` in `src/LabRadio.Director.Host/DirectorApp.cs` (depends on T009, T010)
- [X] T015 Test configuration in `tests/LabRadio.Tests/Support/DirectorTestHost.cs` (`ValidConfig`), through the production constants: three feed entries on `example` hosts (feed 0 the Mainichi-shaped news feed with id `mainichi-en`, feed 1 the nippon.com-shaped news feed with `Enabled` `true`, feed 2 the podcast feed with an `example` enclosure host and placeholder show fields) and the new keys; `PodcastBudget` 00:01:00, so the budget sum 10 + max(1, 1) + 3 = 14 minutes stays under the test host's 15-minute `PreparationLead` and `PodcastBudget` is above its 30 s `RequestTimeout`; search the key constants under `tests/` (`TestSettings.cs`, `HostTestConfig.cs`, the settings tests) for any other configuration that must hold the new rules; a test that starts the source service configures only the feeds it serves (one news feed is a valid list), each on its own fake-server host, so no test sends a request off the loopback host; the M1 and M2 suite stays green (depends on T009 to T014)

**Checkpoint**: `dotnet build` 0 warnings; the settings tests pass

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: the compatibility guards and the contract additions (SC-013), the sender changes, the
per-host provider as a refactor under the M1 and M2 tests, then `backoff_until`, the removal of
the M1 feed keys and the Mainichi constants, the state-root paths, the episode store's core and
the `.part` sweep, and the deploy sample (plan.md "Implementation order" step 1; research.md R9,
R10, R12, R16, R19).

**⚠️ CRITICAL**: no user story work can begin until this phase is complete

### Guards (write first) ⚠️

- [X] T016 [P] SC-013 case 1 (M2 running order) in `tests/LabRadio.Tests/Playout/M2RunningOrderTests.cs` with `PlayoutRig` and `ScriptedAudioPlayer`: a literal running order in the M2 form (ident, date line, attribution, news item, a pairs unit of `pair_japanese` and `pair_english` entries, sign-off) written to `running-orders/<programme_id>.json` is read and aired as M2 airs it: the same plays, volumes and gaps and one `ended` `played` record per entry; it passes on the M2 code when written and stays green through T079 and T142 (FR-024; contracts/running-order.md "Compatibility")
- [X] T017 [P] SC-013 case 2 (M2 as-run log) in `tests/LabRadio.Tests/Contracts/CompatibilityTests.cs`: a literal M2 `as-run/as-run.jsonl` (`news_item`, `pair_japanese`, `pair_english` and programme-level `content_omitted` and `news_omitted` lines) reads through `AsRunReader` with every record, and `PlayedItemIds`, `AiredItemIds` and `PairAirings` give the M2 values (literals) (FR-024)
- [X] T018 SC-013 case 3 (M1 item store) in `tests/LabRadio.Tests/Contracts/CompatibilityTests.cs`: a literal `source/mainichi-en/items.json` in the M1 form reads through `ItemStore` with every field; it stays green through T162 (FR-024)
- [X] T019 SC-013 case 4 (M1 fetch state) in `tests/LabRadio.Tests/Contracts/CompatibilityTests.cs`: a literal `source/hosts/<feed-host>.json` in the M1 form (no M2 field, no `backoff_until`) reads through `FetchStateStore` with every M1 field and `backoff_until` null, and a stored `stop_reason` `http_403` gives 0 feed requests (FR-024; contracts/state-root.md "Compatibility")
- [X] T020 Mirror test in `tests/LabRadio.Tests/Playout/M2RunningOrderTests.cs`: a running order with an entry kind the build does not know ends `running_order_unreadable` and plays nothing (contracts/running-order.md "Compatibility"; spec edge case "rolled back to M2") (FR-024)

### Tests for contracts and fetch state (write first, must fail) ⚠️

- [X] T021 [P] Enum texts in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs`: Theory rows with literals `podcast` (`SegmentKind`), `link`, `episode` (`EntryKind`), `no_episode`, `episode_too_long`, `source_stopped`, `download_failed`, `episode_unreadable` (`SegmentReason`); each new member is the last of its enum; the M1 and M2 rows stay (FR-015, FR-023)
- [X] T022 [P] `EpisodeRecord` round trip in `tests/LabRadio.Tests/Contracts/EpisodeRecordTests.cs`: the literal record of contracts/state-root.md "`source/<feed-id>/episodes.json`" round-trips through `RecordJson.Options` and reads through `StateJson.Options`; a record with `feed_seconds`, `published_at`, `requested_at`, `sha256` and `seconds` null reads; a record without `episode_id`, `show`, `title`, `enclosure_url`, `fetched_at`, `credit`, `publisher_link` or `terms_checked_on` throws `JsonException` (one row each) (FR-023, FR-024)
- [X] T023 Podcast results and `publisher_link` in `tests/LabRadio.Tests/Contracts/HandoffRecordTests.cs`: the two podcast `SegmentResult`s of contracts/running-order.md "Podcast `SegmentResult`" and the four entries of "`running-orders/<programme_id>.json` (link and episode entries)" inside a `RunningOrder` round-trip with literal JSON; a `SegmentEntry` and a `RunningOrderEntry` without `publisher_link` read it as null (FR-014, FR-023, FR-024)
- [X] T024 [P] `backoff_until` in `tests/LabRadio.Tests/Source/FetchStateStoreTests.cs`: the literal host file of contracts/state-root.md "`source/hosts/<host>.json` (addition)" round-trips with `backoff_until`; the same file without the field reads it as null (FR-024)

### Implementation for contracts and fetch state

- [X] T025 [P] Contract members appended last: `Podcast` in `SegmentKind` and `NoEpisode`, `EpisodeTooLong`, `SourceStopped`, `DownloadFailed`, `EpisodeUnreadable` in `SegmentReason` (`src/LabRadio.Contracts/SegmentResult.cs`); `Link` and `Episode` in `EntryKind` (`src/LabRadio.Contracts/RunningOrder.cs`); XML docs that say news-only are corrected, also in `src/LabRadio.Contracts/AsRunEntry.cs`; no new `AsRunReason` (data-model.md `SegmentResult.kind`, `SegmentResult.status`, `SegmentResult.reason`, `RunningOrder.kind`, `AsRunEntry.kind`) so T021 passes (FR-015, FR-023)
- [X] T026 [P] `src/LabRadio.Contracts/EpisodeRecord.cs`: positional record with XML docs; the optional fields are nullable parameters with default null (data-model.md `EpisodeRecord.episode_id`, `EpisodeRecord.show`, `EpisodeRecord.title`, `EpisodeRecord.enclosure_url`, `EpisodeRecord.feed_seconds`, `EpisodeRecord.published_at`, `EpisodeRecord.fetched_at`, `EpisodeRecord.credit`, `EpisodeRecord.publisher_link`, `EpisodeRecord.terms_checked_on`, `EpisodeRecord.requested_at`, `EpisodeRecord.sha256`, `EpisodeRecord.seconds`) so T022 passes (FR-023)
- [X] T027 `PublisherLink` (`string? = null`, wire `publisher_link`) on `SegmentEntry` in `src/LabRadio.Contracts/SegmentResult.cs` and on `RunningOrderEntry` in `src/LabRadio.Contracts/RunningOrder.cs` (data-model.md `SegmentEntry.publisher_link`, `RunningOrder.publisher_link`) so T023 passes (depends on T025) (FR-014, FR-024)
- [X] T028 [P] `backoff_until` as an optional `FetchState` parameter with default null in `src/LabRadio.Director.Host/Source/FetchStateStore.cs` (data-model.md `HostFetchState.backoff_until`) so T024 and T019 pass (FR-024)

### Sender changes

- [X] T029 [P] Sender tests in `tests/LabRadio.Tests/Shared/Fetch/EtiquetteSenderTests.cs` with `FakeClipServer` and `FakeTimeProvider`: with no predicate a hop to another host is refused as today; a `hopAllowed` predicate admits a hop from the loopback IP to `localhost` (two hosts on one fake server) and refuses any other, before any request to it; the before-request hook receives the URI about to be sent, each hop included; a stream sink receives the body bytes; a header check that refuses the content type stops before the body (0 bytes in the sink); a `Content-Length` over the cap is refused before the body and a body without it is cut at cap + 1, with the sink (research.md R10 "Sender changes") (FR-012)
- [X] T030 Sender changes in `src/LabRadio.Shared/Fetch/EtiquetteSender.cs` and `src/LabRadio.Shared/Fetch/FetchExchange.cs`: the `hopAllowed` predicate (default: same host), the URI argument of the before-request hook, the optional stream sink with a content-type check on the headers; the existing `Content-Length` pre-check and running byte count kept; the import's `src/LabRadio.Pairs.Import/Fetch/ClipFetchPolicy.cs` and the director's callers keep their behaviour so T029 passes and the import and feed tests stay green (depends on T029) (FR-012)

### Per-host provider (refactor, no behaviour change)

- [X] T031 Provider refactor: `src/LabRadio.Director.Host/Source/FetchEtiquette.cs` becomes the per-host provider, one instance per lower-case host from a registry in a new `src/LabRadio.Director.Host/Source/FetchEtiquetteRegistry.cs`; the entry point `FetchFeedAsync(FeedDefinition feed, DateTimeOffset endBy, CancellationToken)` applies every M1 and M2 rule with the feed's values passed in (interval, floors, validators per feed URL, the feed parse with the feed's id and source name); a news feed's loop passes no end bound; `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`, `FetchEtiquetteRobotsTests.cs`, `FetchLimitsTests.cs`, `FeedSourceServiceTests.cs` and `tests/LabRadio.Tests/Support/FeedRig.cs` change only in construction (the Mainichi `FeedDefinition`) and keep every expected value (research.md R10) (depends on T009, T028, T030) (FR-007)
- [X] T032 `backoff_until` on the feed path in `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs`: a `Retry-After` and a doubled backoff each set `backoff_until`; `next_fetch_at` is never earlier than it; a 200 clears it; exact instants (data-model.md `HostFetchState.backoff_until`; contracts/state-root.md "`source/hosts/<host>.json` (addition)") (depends on T031) (FR-007)
- [X] T033 `backoff_until` written by every `Retry-After` and backoff hold of the feed path in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs`; the persisted instant is counted in the allow-list of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` (`FetchEtiquette.cs`, 6 today) (constitution IV; data-model.md `HostFetchState.backoff_until`) so T032 passes (FR-007)
- [X] T034 Old keys in `tests/LabRadio.Tests/Director/FeedSettingsTests.cs`: `LabRadio:Feed:Url` set stops start-up with exit 78 and a line that names `LabRadio:Feeds:0:Url`; `LabRadio:Feed:MaxItemAge` set stops it and names `LabRadio:Feeds:<n>:MaxItemAge` (literals); the M1 rows of both keys are removed (contracts/configuration.md "Changed keys"; FR-006)
- [X] T035 Remove the M1 feed keys and the Mainichi constants: `Url` and `MaxItemAge` leave `src/LabRadio.Director.Host/Configuration/FeedSettings.cs`, and a set old key stops start-up naming the new key; `src/LabRadio.Director.Host/Source/MainichiFeed.cs` is deleted and its values come from the feed list: `src/LabRadio.Director.Host/Source/FeedSourceService.cs` runs one interval loop per news feed through the registry; `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs` reads the first news feed's id, `MaxItemAge`, wire drop and own credit; `src/LabRadio.Director.Host/News/DateLine.cs` and `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs` build "From <source name>." from that feed (per chosen feed in T154); `tests/LabRadio.Tests/Source/FeedSourceServiceTests.cs` configures only the feeds it serves; every use found by a search for `MainichiFeed`, `FeedSettings.UrlKey` and `FeedSettings.MaxItemAgeKey` under `src/` and `tests/` changes by name only; the allow-list counts of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` change with the moved code (constitution IV) so T034 passes (depends on T031, T034) (FR-006)
- [X] T036 Refactor gate: `dotnet build LabRadio.slnx` 0 warnings; `dotnet test` passes with the T001 count plus the new tests of this phase and Setup; the moved fetch tests differ only in construction, namespaces and `using` lines (depends on T031 to T035)

### State root and the episode store core

- [X] T037 [P] Path rows in `tests/LabRadio.Tests/Storage/StateRootPathsTests.cs`: the literal relative paths `episodes/<sha256>.mp3`, `episodes/<url-hash>.part` and `source/<feed-id>/episodes.json` (contracts/state-root.md "Layout additions") (FR-012, FR-013)
- [X] T038 [P] Episode store core tests in `tests/LabRadio.Tests/Source/EpisodeStoreTests.cs`: a missing file reads as an empty store; the literal file of contracts/state-root.md reads; a truncated file, a record without a required field and a record with `sha256` set and `seconds` null each read as unreadable, and the file is left unchanged (no rename aside); setting `requested_at` writes the whole file before the call returns; setting `sha256` and `seconds` writes both; the `.part` sink is `episodes/<SHA-256 of the URL>.part`; a commit renames it to `episodes/<sha256>.mp3`, and when that target exists with the same content the part is deleted; a discard deletes the part; a delete removes the named file; every write is atomic (`*.tmp`, then rename) under one lock (data-model.md "Episode store", `EpisodeRecord.requested_at`, `EpisodeRecord.sha256`, `EpisodeRecord.seconds`; contracts/state-root.md "Write and read rules") (FR-009, FR-012, FR-013)
- [X] T039 [P] Start-up sweep in `tests/LabRadio.Tests/Storage/TempFileCleanupTests.cs`: every `episodes/*.part` is deleted at start-up through `EpisodeStore`; `episodes/*.mp3` files leave only through the retention sweep (FR-016; contracts/state-root.md "Write and read rules") (FR-012)
- [X] T040 `src/LabRadio.Director.Host/Storage/StateRootPaths.cs`: `Episodes`, `EpisodeFile(sha256)`, `EpisodePart(urlHash)` and the store path `source/<feed-id>/episodes.json`, folder and extension names declared once so T037 passes (FR-012, FR-013)
- [X] T041 `src/LabRadio.Director.Host/Source/EpisodeStore.cs` core: a singleton; `{"episodes":[...]}` read through `StateJson` and written through `AtomicFile` under one lock; the readable rule of data-model.md `EpisodeRecord` (`EpisodeRecord.sha256` and `EpisodeRecord.seconds` both set or both null); an unreadable file reported and kept; the only writer of `episodes/`: the `.part` sink, the commit by rename, the discard, the delete and the start-up sweep (data-model.md "Episode store", "Episode states") so T038 passes (depends on T026, T040) (FR-009, FR-012, FR-013)
- [X] T042 `src/LabRadio.Director.Host/Storage/TempFileCleanup.cs` calls the store's part sweep at start-up; `EpisodeStore` registered as a singleton in `src/LabRadio.Director.Host/DirectorApp.cs` so T039 passes (depends on T041) (FR-012)

### Deploy sample

- [X] T043 [P] `deploy/labradio.env.example`: the feed list entries 0 to 2 with the keys of contracts/configuration.md "Feed list" and placeholders only (`<feed-url>`, `<enclosure-host>`, `<show title>`, `<publisher>`, `<credit line>`, `<publisher-link>`), the new keys of "Other new keys" with one-line range comments; `LabRadio__Feed__Url` and `LabRadio__Feed__MaxItemAge` removed; the budget-sum comment becomes "Greater than NewsBudget + max(PairsBudget, PodcastBudget) + RunningOrderBudget."; `RunningOrderBudget` commented as five minutes for four `speak` calls; it lands in the same commit as the key migration of T035 (research.md R9) (AGENTS.md 9.2; FR-031)
- [X] T044 [P] `deploy/README.md` migration steps: before the first M3 start keep a copy of the board's M2 environment file for a rollback; rewrite the board's untracked environment file to the feed list with both old keys removed (a set old key stops start-up, also on a cold boot, with exit status 78, and the unit stays stopped); a rollback restores the M2 file with the M2 build; it lands in the same commit as the key migration of T035 (research.md R9 "Deploy and rollback"; plan.md "Risks"; FR-006, FR-024)
- [X] T045 Delivery gate of Setup and Foundational: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T046 Review gate of Setup and Foundational: the `phase-reviewer` agent reviews the Setup and Foundational diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T045 runs again (constitution "Review gate for a phase")
- [X] T047 Commit of Setup and Foundational: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: the contracts know the podcast; the provider serves every feed by its definition;
the episode store reads, writes and sweeps; M1 and M2 records still read

---

## Phase 3: User Story 1 - Hear the full programme with spoken links (Priority: P1) 🎯 MVP

**Goal**: the news executor fans out to the pairs executor and the podcast candidate; the fan-in
barrier releases both results to `RunningOrderExecutor`, which keeps three slots and writes one
`RunningOrder` with the pairs link, the podcast link and the episode; playout airs the episode
file with the podcast gain (FR-001 to FR-003, FR-010, FR-013, FR-014, FR-017 to FR-020, FR-023,
FR-025; plan.md step 2). The candidate here has the always-emit shell and the ready path; the
choice rules, the fit checks and the download guards follow in US3. The segment fallback
matrix of the running order (SC-009 cases 1–8, with US4 scenarios 2 and 3) is written here with
the build that it pins (T061, T062); US4 part b keeps the fallback on air.

**Independent Test**: on the workstation, with a hand-written item store, pair pool and episode
store, a generated MP3 served by the fake enclosure server, the fake episode meter, a replayed or
fake writer and the fake A2A speech server; no board, real feed or audio device. Check the
`RunningOrder` file, the three `SegmentResult`s and the as-run log of the scripted player.

### Fakes and support (first) ⚠️

- [X] T048 [P] [US1] Generated MP3 in `tests/LabRadio.Tests/Fakes/GeneratedMp3.cs`: N copies of one silent MPEG-2 Layer III frame, 22.05 kHz, 64 kbps, mono (header `FF F3 80 C0`, 208 bytes, 576 samples per frame), byte length `208 * frames` and sample count `576 * frames` exact by construction; an optional short ID3v2 header for distinct SHA-256s; the lower-hex SHA-256; unreadable forms: random bytes and a truncated body; no committed binary (research.md R24; AGENTS.md L.5)
- [X] T049 [P] [US1] Fake episode meter in `tests/LabRadio.Tests/Fakes/FakeEpisodeMeter.cs`: implements `IEpisodeMeter`; scripted seconds per file, null for an unreadable file, an unavailable form; records each call (research.md R15 "Tests")
- [X] T050 [P] [US1] Enclosure options in `tests/LabRadio.Tests/Fakes/FakeClipServer.cs`: byte-body answers with a given content type (`audio/mpeg`), a configurable path prefix for enclosure paths, a parameterised client name for the pin helper, a default `/robots.txt` without `Crawl-delay`, a body that stalls until the test opens its gate, and a reply hold on a gate (research.md R3 "Order test", R14 "Tests")
- [X] T051 [P] [US1] Episode store seed in `tests/LabRadio.Tests/Support/EpisodeStoreSeed.cs`: writes hand-written `EpisodeRecord`s (invented ids on `https://podcast.example/episodes/<n>`, enclosure URLs on the fake server's origin, placeholder show fields) to `source/<podcast feed id>/episodes.json` with `RecordJson.Options`, optionally a stored file from T048 at `episodes/<sha256>.mp3` with `sha256` and `seconds` set, and `episode` as-run lines under a given `programme_id`
- [X] T052 [US1] Podcast support in `tests/LabRadio.Tests/Support/ProgrammeRig.cs`: starts the fake enclosure server, pins the enclosure client, puts its host into the podcast feed's `EnclosureHosts`, registers `FakeEpisodeMeter` in place of the production meter, seeds through T051; `RunningOrderAsync(news, pairs, podcast)` sends three results through one `FakeWorkflowContext` (depends on T048 to T051)

### Tests for User Story 1 (write first, must fail) ⚠️

- [X] T053 [US1] Move the M2 cases of `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` and `tests/LabRadio.Tests/Workflow/RunningOrderSlotsTests.cs` to the three-message form: each case also sends a podcast result (`omitted`, `no_episode`, unless the case needs the podcast); every expected value stays except that a pairs unit now starts with its link (depends on T052)
- [X] T054 [US1] Expected-value change in the M1 and M2 host-level tests whose runs now hold the pairs link and the podcast branch: search under `tests/` for pairs-unit entry counts, `speak` call counts and span counts (`tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs`, `tests/LabRadio.Tests/Programme/PairsFailureCaseTests.cs`, `tests/LabRadio.Tests/Programme/PairsSpeechTextTests.cs`, `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`, `tests/LabRadio.Tests/EndToEnd/FirstBulletinEndToEndTests.cs`); each change is the added link entry or its `speak` call; red until the registration T080
- [X] T055 [US1] Slot tests in `tests/LabRadio.Tests/Workflow/RunningOrderSlotsTests.cs` with T052: a podcast result fills the podcast slot, not the news slot; after the news and one branch result no output and no file under `running-orders/`; after the third exactly one `RunningOrder` and one `ProgrammeOutcome`; the 6 orders of the three results give the same file; a second result of a filled kind is logged and ignored and the build runs once; a result of a kind with no slot is logged and ignored (FR-003; data-model.md `Slots`) (depends on T053)
- [X] T056 [US1] Candidate ready path in `tests/LabRadio.Tests/Workflow/PodcastCandidateExecutorTests.cs` with T052: a store with one fresh, unrequested episode gives exactly one `SegmentResult`, kind `podcast`, status `ready`, no reason, one `episode` entry: `audio_key` the SHA-256 of the served bytes, `seconds` the meter's value, `display_text` "<show>: <title>", `credit` and `publisher_link` from the record, `ref_ids` [`episode_id`]; the file is at `episodes/<sha256>.mp3` and the record holds `sha256` and `seconds`; `requested_at` is in the store file when the fake server sees the request; one enclosure request; a stored file is reused with 0 requests; a news result of each status and a pairs result each start the run; the window is read from the scope `programme`; 0 `speak` and 0 writer calls; literals (US1 scenario 1; FR-001, FR-010, FR-013, FR-014; data-model.md "Podcast candidate states")
- [X] T057 [US1] Candidate always-emit tests in `tests/LabRadio.Tests/Workflow/PodcastCandidateExecutorTests.cs`: an exception from the store read and an `OperationCanceledException` with the run token not cancelled (through `FakeWorkflowContext.ReadFailure`) each give `omitted`, `executor_failed`; an unreadable store gives `omitted`, `no_episode`; a body that stalls past `Programme:PodcastBudget` on the fake clock gives `omitted`, `budget_exhausted`, and the `.part` file is gone; a cancelled run token propagates with no result; one log line per result; reasons as literals (FR-002, FR-015; research.md R4)
- [X] T058 [P] [US1] Real meter in `tests/LabRadio.Tests/Podcast/SndfileEpisodeMeterTests.cs`, which calls `Assert.Skip` when `libsndfile.so.1` cannot be loaded: a generated MP3 of N frames gives sample rate 22050 and 1 channel (literals) and exactly `576 * frames` decoded frames (integer arithmetic from named parts; the generated MP3 has no Xing or LAME header, so nothing is trimmed), with seconds = decoded frames / rate; random bytes and a truncated body give null; its red and green runs are the workstation checks T069 and T071 (research.md R15; FR-013)
- [X] T059 [P] [US1] SC-009 case 11 (pairs link names the count) and the link tests in `tests/LabRadio.Tests/Workflow/RunningOrderLinkTests.cs`: Theory rows of 1 to 5 pairs give "Now, one sentence in Japanese.", "Now, two sentences in Japanese." … "Now, five sentences in Japanese." (literals); the podcast link is "And now, <show title>, from <publisher>." from the feed configuration; the `speak` calls go one at a time in the order ident, pairs link, podcast link, sign-off; each link is stored by content hash and in the phrase index; with speech down a link comes from the phrase index (FR-017; contracts/running-order.md)
- [X] T060 [US1] SC-009 case 9 (missing pairs link) and case 10 (missing podcast link) in `tests/LabRadio.Tests/Workflow/RunningOrderLinkTests.cs`: a link whose `speak` fails and that is not in the phrase index is left out, and its unit starts with its content; pairs in Japanese only with speech down and no pairs link in the index give the unit without the link (FR-017; spec edge cases)
- [X] T061 [US1] SC-009 cases 1–7 (segment combinations) in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: one Theory row per combination of news, pairs and podcast with at least one not omitted; each gives the units of FR-018 in order: unit 0 the ident, the news units, the pairs unit (link, pairs), the podcast unit (link, episode), the sign-off last; an omitted segment has no unit and no link; unit numbers as literals (FR-018, FR-019; data-model.md `RunningOrder.unit`; US4 scenario 2)
- [X] T062 [US1] SC-009 case 8 (all omitted) in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs` and `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`: news, pairs and podcast omitted give no `RunningOrder` and outcome `skipped`, `content_omitted`, decided before any ident work (0 `speak` calls), and through `PreparationRunner` one programme-level as-run record `content_omitted` (FR-019; US4 scenario 3)
- [X] T063 [US1] Entry tests in `tests/LabRadio.Tests/Workflow/RunningOrderExecutorTests.cs`: the episode entry has kind `episode`, the SHA-256 as `audio_key`, the measured `seconds`, `gain_db` = `Playback:Gain:Podcast`, `display_text`, `credit`, `publisher_link` and `ref_ids` [`episode_id`]; a link entry has kind `link`, the speech gain, `gap_after` = `Programme:EntryGap`, empty `ref_ids` and no credit; a link is the first entry of its unit; a podcast unit holds at most one link and exactly one episode; with the podcast ready and no ident (speech down, not in the phrase index) the outcome is `ident_unavailable`; literals (FR-014, FR-018, FR-019; contracts/running-order.md)
- [X] T064 [P] [US1] Graph tests in `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs`: the distinct edges are Direct select → news, FanOut news → [pairs, podcast], Direct news → running-order and FanIn [pairs, podcast] → running-order, read from the built workflow (edge types checked against 1.29.0, AGENTS.md A.3); no edge news → pairs or pairs → running-order; the executor id `podcast` (literal); the podcast candidate's only input is the fan-out from news; one `Workflow` object runs twice and each run yields one `ProgrammeOutcome` (FR-001; research.md R2, R6 "Graph test")
- [X] T065 [US1] Order runs in `tests/LabRadio.Tests/Workflow/ProgrammeWorkflowTests.cs` (US1 scenario 3): the fake enclosure server holds its reply until the test sees `ExecutorCompletedEvent` of `pairs` on the stream; one `RunningOrder`, and `running-order` is invoked with News, Pairs, Podcast in that order, the last two in one superstep; the reverse order holds the speech fake until the podcast completes (FR-003; research.md R3 "Order test")
- [X] T066 [P] [US1] Playout of the full programme in `tests/LabRadio.Tests/Playout/PodcastPlayoutTests.cs` with `PlayoutRig`, `ScriptedAudioPlayer` and the fake clock: every entry ends `played` before `hard_out_at`; the episode plays from `episodes/<audio_key>.mp3` with the volume of the podcast gain (`10^(dB/20)`, exact) and a link from `audio/<audio_key>.wav` with the speech volume; the episode's as-run record has kind `episode` and `ref_ids` [`episode_id`], a link's kind `link`; the episode file's SHA-256 is unchanged after air (US1 scenario 2; FR-020, FR-025; contracts/running-order.md "`as-run/as-run.jsonl` (additions)")

### Implementation for User Story 1

- [X] T067 [P] [US1] `src/LabRadio.Director.Host/Workflow/Slots.cs`: `Slots(SegmentResult? News, SegmentResult? Pairs, SegmentResult? Podcast)`; `Fill` switches on the kind with one arm per kind, returns null for a filled slot and for a kind with no slot (data-model.md `Slots.news`, `Slots.pairs`, `Slots.podcast`) (FR-003)
- [X] T068 [P] [US1] `src/LabRadio.Director.Host/Podcast/IEpisodeMeter.cs`: `MeasureAsync(path, cancellationToken)` returns the sample rate, channels and seconds, or null when the file is unreadable; `IsAvailable` (research.md R15) (FR-013)
- [X] T069 [US1] Workstation check (stop): red run of T058 on a linux-x64 test run with libsndfile loaded, before T070: `dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Podcast.SndfileEpisodeMeterTests" --artifacts-path .experiments/<dir>` from the repository root (quickstart.md §2 form), so the linux-x64 build output stays in the ignored state root; pass: every case of T058 fails and none is skipped; record the result in the implement report and in `docs/experiments/<date>-m3-exit.md` (constitution III; research.md R15; FR-013)
- [X] T070 [US1] `src/LabRadio.Director.Host/Podcast/SndfileEpisodeMeter.cs`: `LibraryImport` against the policy constant `libsndfile.so.1` (`sf_open` in read mode, `sf_readf_short`, `sf_close`; `SF_INFO` as int64 frames and int sample rate, channels, format, sections, seekable), a `SafeHandle` for the `SNDFILE*`; decodes the whole file in chunks of 8,192 frames and counts decoded frames; seconds = frames / rate; `SF_INFO.frames` logged beside it; a failed open, rate or channels ≤ 0, 0 frames or an exception give null; `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` in `src/LabRadio.Director.Host/LabRadio.Director.Host.csproj` only; the `LibraryImport` rules checked on Microsoft Learn (AGENTS.md A.3) so T058 passes where the library loads; its green run is T071; a decoded count other than `576 * frames` is recorded as a bug under `.specify/bugs/`, not answered by a looser bound; the board's libsndfile is proved by T170 (depends on T068) (FR-013)
- [X] T071 [US1] Workstation check (stop): green run of T058 on a linux-x64 test run with libsndfile loaded, after T070, with the command of T069; pass: every case of T058 passes, none skipped, with exactly `576 * frames` decoded frames; a fail blocks T081, T082 and T083 and goes to the bug record of T070 under `.specify/bugs/`, not to a looser bound; record the result in the implement report and in `docs/experiments/<date>-m3-exit.md` (constitution III; research.md R15; FR-013)
- [X] T072 [P] [US1] `THIRD-PARTY-NOTICES.md`: the `pw-play` and libsndfile row changes from "not linked" to "libsndfile loaded at run time from the system by the director; not shipped" in this phase's commit (AGENTS.md L.5, L.7; research.md R15) (FR-013)
- [X] T073 [P] [US1] `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs`: a pure static choice over the store's records: eligible when the file is stored (`sha256` set and `episodes/<sha256>.mp3` present) or `requested_at` is null; the newest by `published_at`, else `fetched_at`, then `episode_id` ordinal; none gives null (the age limit, the aired check and the development rule in T129) (data-model.md `EpisodeRecord.published_at`, `EpisodeRecord.fetched_at`, `EpisodeRecord.requested_at`, `EpisodeRecord.sha256`) (FR-010)
- [X] T074 [US1] Enclosure path of the provider in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs`: `DownloadEnclosureAsync(url, sink, markRequested, cancellationToken)` on a separate named client (no automatic decompression, infinite transport timeout, registered in `src/LabRadio.Director.Host/DirectorApp.cs`): the host's one-request gate, the request counted in the host's `request_day` and `request_count`, `markRequested` before the GET, the radio's User-Agent, no `Accept-Encoding` and no validators; robots.txt, `Crawl-delay`, the cap, `Retry-After`, backoff and the stop follow in T113 (FR-007, FR-012; research.md R10) (depends on T031)
- [X] T075 [US1] `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs` (ready path): through T074 with `markRequested` setting `requested_at` by an atomic store write; status 200 and media type `audio/mpeg` on the headers, else `download_failed` with no body read; the body streams into the store's `.part` sink through `IncrementalHash` with a byte count and `Flush(true)`; the `.part` is discarded in `finally` on any failure; the headers and body bounded by the podcast budget token on `TimeProvider`, the GET's only time bound: no separate download timeout and no `Feed:RequestTimeout` (plan.md Complexity Tracking, II); only its own outcomes (status, type, size, its own token) map to `download_failed`, and any other exception, an `OperationCanceledException` of no known token included, passes to the executor's catch, as the K4 cases T086 need (research.md R6, R14); the guards follow in T130 (FR-012, FR-013; research.md R14) (depends on T041, T074) (FR-012, FR-013)
- [X] T076 [US1] `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs`: `Executor<SegmentResult, SegmentResult>`, id `podcast`, factory-bound, not in `WithOutputFrom`; the input is a trigger of any kind and status; the window read is its first statement and no state call follows (the code comment of the pairs executor); one handler under `CancellationTokenSource(Programme:PodcastBudget, TimeProvider)` linked to the handler token; an `OperationCanceledException` of the run token rethrows; the budget gives `budget_exhausted`; every other exception, an internal `OperationCanceledException` included, gives `executor_failed`; steps: store read (unreadable → `no_episode`), T073 (none → `no_episode`), stored file → ready with no request, T075, measure through `IEpisodeMeter` (null → `episode_unreadable`, part discarded), commit, `sha256` and `seconds` written, ready; one log line per result with the reason; entries per data-model.md `SegmentEntry.audio_key`, `SegmentEntry.seconds`, `SegmentEntry.display_text`, `SegmentEntry.credit`, `SegmentEntry.publisher_link`, `SegmentEntry.ref_ids` and the result per `SegmentResult.kind`, `SegmentResult.status`, `SegmentResult.reason`, `SegmentResult.entries` (research.md R4) so T056 and T057 pass (depends on T068, T073, T075) (FR-002, FR-010, FR-014, FR-015)
- [X] T077 [US1] `src/LabRadio.Director.Host/Workflow/RunningOrderExecutor.cs`: `BuildAsync(news, pairs, podcast)` when the third slot fills; all three omitted → `skipped`, `content_omitted` before any ident work; the links by the existing `ContinuityAsync` in the order ident, pairs link, podcast link, sign-off, one `speak` at a time under `Programme:RunningOrderBudget`; the pairs link from the count of `pair_japanese` entries with the number words one to five (policy constant) and the singular form for one; the podcast link from the podcast feed's `ShowTitle` and `Publisher` (data-model.md `FeedDefinition.show_title`, `FeedDefinition.publisher`); units, kinds, gains, gaps and the episode entry per data-model.md `RunningOrder.unit`, `RunningOrder.kind`, `RunningOrder.audio_key`, `RunningOrder.seconds`, `RunningOrder.gain_db`, `RunningOrder.publisher_link`, `RunningOrder.ref_ids` (research.md R17) so T053, T055, T059, T060, T061, T062 and T063 pass (depends on T067) (FR-017, FR-018, FR-019)
- [X] T078 [US1] `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs`: the id constant `podcast`, the candidate bound by a factory, `AddEdge(select, news)`, `AddFanOutEdge(news, [pairs, podcast])`, `AddEdge(news, runningOrder)`, `AddFanInBarrierEdge([pairs, podcast], runningOrder)` (the overload that is not obsolete), `WithOutputFrom(runningOrder)`, `WithName` and `WithOpenTelemetry` unchanged; the M2 edges news → pairs and pairs → running-order removed; every member checked against 1.29.0 and the vendored skill (AGENTS.md A.3, A.6; research.md R2) so T064 and T065 pass (depends on T076, T077) (FR-001)
- [X] T079 [US1] Playout files: `src/LabRadio.Director.Host/Playout/PlayoutService.cs` resolves an `episode` entry through `StateRootPaths.EpisodeFile` and every other kind through `AudioFile`; the parameter of `src/LabRadio.Director.Host/Playout/IAudioPlayer.cs` becomes `audioPath` (WAV or MP3; the lead-in stays WAV) in `PwPlayPlayer.cs`, `NoAudioPlayer.cs`, `tests/LabRadio.Tests/Fakes/FakeAudioPlayer.cs` and `tests/LabRadio.Tests/Fakes/ScriptedAudioPlayer.cs`; the gain as linear volume as today (research.md R18) so T066 passes and T016 stays green (FR-020, FR-025)
- [X] T080 [US1] Register the candidate's dependencies (`EpisodeChoice` users, `EnclosureDownload`, `SndfileEpisodeMeter` as `IEpisodeMeter`) in `src/LabRadio.Director.Host/DirectorApp.cs`, so a host preparation runs the M3 graph and T054 and the host-level parts of T062 pass (depends on T070, T078, T079) (FR-001, FR-013)
- [X] T081 [US1] Delivery gate of User Story 1, after T071 passes: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T082 [US1] Review gate of User Story 1: the `phase-reviewer` agent reviews the User Story 1 diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T081 runs again (constitution "Review gate for a phase")
- [X] T083 [US1] Commit of User Story 1: `THIRD-PARTY-NOTICES.md` is complete with the libsndfile row of T072 (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: a workflow run on the workstation writes one `RunningOrder` with the pairs link,
the podcast link and the episode from a hand-written store; playout airs it; SC-009 11 of 11

---

## Phase 4: User Story 4 part a - K4, the M3 entry gate (Priority: P4)

**Goal**: K4 by fault injection at each branch's dependency boundary: every branch emits one
`SegmentResult`, the barrier releases, and no workflow error event is raised (FR-002, SC-002;
plan.md step 3; research.md R6). It runs before the rest of M3 because the barrier has no
timeout. The cases pin US1 behaviour and are expected to pass when written; a fail stops the
run here and applies FR-004 (T089) before any later phase. US4 is two committed phases
because K4 is the M3 entry gate (plan.md step 3): its result is committed before US2 starts,
and the playout part (Phase 7) follows US3.

**Independent Test**: the K4 runs on the workstation with fault-injecting fakes and a fake
`TimeProvider`.

### Tests for User Story 4 part a (write first) ⚠️

- [X] T084 [P] [US4] Fault support in `tests/LabRadio.Tests/Support/ProgrammeRig.cs`: a `DelegatingHandler` on the enclosure client that throws a given exception (`InvalidOperationException`, or `OperationCanceledException` with no token cancelled), the enclosure body stall of T050, speech `Hang`, and a logger of the pairs executor's category that throws `OperationCanceledException` (the failing-logger pattern of `tests/LabRadio.Tests/Workflow/PairsExecutorTests.cs`) (research.md R6)
- [X] T085 [US4] SC-002 cases 1–3 (pairs: exception, timeout, internal cancellation) in `tests/LabRadio.Tests/Programme/BranchFaultTests.cs` on `ProgrammeRig` and a fake clock: each run of `InProcessExecution.RunStreamingAsync(workflow, window, sessionId: programmeId, ct)` with the fault of research.md R6 counts `ExecutorInvokedEvent` of `running-order` by result kind (1 News, 1 Pairs, 1 Podcast), 0 `WorkflowErrorEvent`, 0 `ExecutorFailedEvent` and 1 `WorkflowOutputEvent`; the pairs result is `executor_failed`, `budget_exhausted` (speech `Hang`, fake clock past `PairsBudget`) and `executor_failed`; the news and podcast run normally (FR-002) (depends on T084)
- [X] T086 [US4] SC-002 cases 4–6 (podcast: exception, timeout, internal cancellation) in `tests/LabRadio.Tests/Programme/BranchFaultTests.cs`: the same counts; the podcast result is `executor_failed` (handler `InvalidOperationException`), `budget_exhausted` (body stall, fake clock past `PodcastBudget`) and `executor_failed` (handler `OperationCanceledException`, the form of an `HttpClient` timeout, which the download step passes on to the executor's catch) (FR-002)
- [X] T087 [US4] SC-002 case 7 (own token) in `tests/LabRadio.Tests/Programme/BranchFaultTests.cs`: both branches stalled (speech `Hang`, enclosure stall, each waited on its fake's signal), then the watch token cancelled and `CancelRunAsync` called: no branch `ExecutorCompletedEvent` with a `SegmentResult`, no `running-order` call with a branch result, no output, no file under `running-orders/`, no branch result log line (FR-002; spec edge case "the run's own token is cancelled")
- [X] T088 [US4] K4 result: run `dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Programme.BranchFaultTests"` (quickstart.md §3); pass: 6 of 6 fault runs and 1 of 1 own-token run (SC-002); record the counts in the implement report for the M3 exit record (T174)
- [X] T089 [US4] FR-004 sequential chain, only when T088 fails: in `src/LabRadio.Director.Host/Workflow/ProgrammeWorkflow.cs` the edges select → news, news → pairs, pairs → podcast, news → running-order, pairs → running-order, podcast → running-order; in `src/LabRadio.Director.Host/Configuration/ProgrammeSettings.cs` the budget sum becomes `PreparationLead` > news + pairs + podcast + running order; the graph test of T064 and the budget-sum test of T005 change with it, test first; the decision is recorded for the M3 exit record (research.md R7); when T088 passes, this task is marked not needed in the implement report
- [X] T090 [US4] Delivery gate of User Story 4 part a: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T091 [US4] Review gate of User Story 4 part a: the `phase-reviewer` agent reviews the part a diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T090 runs again (constitution "Review gate for a phase")
- [X] T092 [US4] Commit of User Story 4 part a: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: K4 7 of 7, or the FR-004 chain in place and recorded

---

## Phase 5: User Story 2 - Read the podcast feed into an episode store (Priority: P2)

**Goal**: one reader for RSS 1.0 and RSS 2.0, the episode store's merge, the per-host provider's
rules for the three feeds and the enclosure host, and the podcast feed's programme-day schedule
(FR-005 to FR-009; plan.md step 4).

**Independent Test**: hand-written RSS 2.0 and RSS 1.0 feeds served by the fake feed server, the
fake clip server as the enclosure host, and a fake `TimeProvider`; check the stored
`EpisodeRecord`s and `FeedItem`s, the fetch state and the request logs.

### Fixtures and fakes (first) ⚠️

- [X] T093 [P] [US2] Hand-written feeds in `tests/LabRadio.Tests/Fixtures/feeds/`: `podcast.xml` (RSS 2.0 shaped like the NHK podcast feed: one item, an `audio/mpeg` enclosure on an `example` enclosure host with a length, `itunes:duration`, `guid`, `pubDate`) and `nippon.xml` (RSS 2.0 shaped like nippon.com: several items with titles, descriptions, links, `guid`s and `pubDate`s, no `ttl`), invented text on `example` hosts; `tests/LabRadio.Tests/Fixtures/feeds/README.md` states that every file is invented and names the shape it follows; copied to output by `tests/LabRadio.Tests/LabRadio.Tests.csproj` (FR-034; AGENTS.md L.6, 10.5; research.md R24)
- [X] T094 [P] [US2] In `tests/LabRadio.Tests/Fakes/FakeFeedServer.cs`: a content type per answer (`application/xml`, `text/xml`, `text/html`) and a default body per feed path for the three fixtures; `tests/LabRadio.Tests/Support/FeedRig.cs` builds a provider for any of the three test feed definitions (research.md R24)

### Tests for User Story 2 (write first, must fail) ⚠️

- [X] T095 [P] [US2] SC-005 cases 1–3 (content types) in `tests/LabRadio.Tests/Source/FeedReaderTests.cs`: (1) RSS 2.0 served as `application/xml` and (2) as `text/xml` give the items of the fixture; (3) the Mainichi-shaped RSS 1.0 served as `text/html` gives the M1 expected items of `Fixtures/feeds/feed.rdf` (FR-005; US2 scenario 3)
- [X] T096 [US2] SC-005 cases 4–6 (ids and skips) in `tests/LabRadio.Tests/Source/FeedReaderTests.cs` and `tests/LabRadio.Tests/Source/ItemIdsTests.cs`: (4) the trimmed `guid` is the `item_id`, an absolute http(s) value with scheme and host in lower case and the fragment removed, a `guid` that is not a URL kept trimmed; (5) no `guid` gives the link, and a link that is not an absolute http(s) URL gives no id; (6) no title skips the item, and an item with no id too, each logged with the failed check and no item text; the M1 `ItemIds.Canonical` rows stay (FR-005; research.md R8)
- [X] T097 [US2] SC-005 cases 7–9 (duration and date) in `tests/LabRadio.Tests/Source/FeedReaderTests.cs`: (7) `itunes:duration` as `ss`, `mm:ss` and `hh:mm:ss` give exact seconds; (8) zero, a fraction, minutes or seconds over 59, more than three parts and more than 24 h each leave it empty and keep the item; (9) a named zone (`EST`, `JST`) and a weekday that does not match the date leave `pubDate` empty and keep the item, while `Sat, 12 Dec 2026 09:00:00 +0900`, `... GMT` and a form with no weekday or seconds are read; the first `enclosure` gives its URL, type and length as `long?` (FR-005; research.md R8)
- [X] T098 [US2] SC-005 case 10 (`ttl` floor) in `tests/LabRadio.Tests/Source/FeedReaderTests.cs`: a channel `ttl` above the interval raises the floor on an RSS 2.0 body, as the M1 floor test does; a channel `syn` period does too, and the floor is the larger of the two: `sy:updatePeriod` divided by `sy:updateFrequency`, a missing frequency read as 1, a missing period as daily, and 0 when both are absent or the period is unknown, as the M1 RSS 1.0 reader (FR-005, FR-007)
- [X] T099 [P] [US2] SC-006 cases 1–6 (episode store merge) in `tests/LabRadio.Tests/Source/EpisodeStoreTests.cs`: (1) a valid enclosure is stored as an `EpisodeRecord` keyed by `item_id`, with `feed_seconds` from `itunes:duration`; (2) a non-HTTPS, (3) a non-`audio/mpeg` (type compared case-insensitively, parameters ignored) and (4) an unconfigured-host enclosure is skipped and logged with `not_https`, `type_not_mpeg` or `host_not_configured` and the enclosure host, never the query string; an item with no enclosure logs `no_enclosure`; (5) `show`, `credit`, `publisher_link` and `terms_checked_on` come from the feed configuration, not from feed text; (6) a later read refreshes only `feed_seconds` and `title`, and `requested_at`, `sha256` and `seconds` stay; an unreadable store stops the merge with one log line and keeps the file (FR-009; US2 scenarios 1 and 2; data-model.md "Episode store")
- [X] T100 [P] [US2] SC-012 cases 1–5 for the three feeds in `tests/LabRadio.Tests/Source/HostFetchFeedTests.cs` with `FeedRig`, `FakeFeedServer` and `FakeTimeProvider`, one Theory per case with the rows Mainichi (RDF), nippon.com (RSS 2.0) and the podcast feed (RSS 2.0 on its programme-day schedule): (1) the radio's User-Agent on every request; (2) the 30-minute floor; (3) a `ttl` floor; (4) a `syn` period floor; (5) jitter within ±10 % of the interval, of the fetch lead for the podcast feed; the podcast rows of cases 2–4 use its 24 h interval; the Mainichi-only cases of `tests/LabRadio.Tests/Source/FetchEtiquetteTests.cs` that the family covers move into it (FR-006, FR-007, FR-008; research.md R10)
- [X] T101 [US2] SC-012 cases 6–8 for the three feeds in `tests/LabRadio.Tests/Source/HostFetchFeedTests.cs`: (6) at most 1 request in flight per host; (7) `Accept-Encoding: gzip` sent and a gzip body read; (8) `If-None-Match` and `If-Modified-Since` sent when validators were offered, and a 304 keeps the store (FR-007)
- [X] T102 [US2] SC-012 cases 9–11 for the three feeds in `tests/LabRadio.Tests/Source/HostFetchFeedTests.cs`: (9) `Retry-After` as delta and as HTTP date honoured, a 2-day value capped at 24 h; (10) a 500 without `Retry-After` doubles the backoff up to 24 h (the podcast row on its 24 h interval stays at the cap); (11) a 403 and a 451 store `stop_reason` and send 0 requests after; exact instants (FR-007; data-model.md `HostFetchState.backoff_until`)
- [X] T103 [US2] SC-012 cases 12–14 for the three feeds in `tests/LabRadio.Tests/Source/HostFetchFeedTests.cs`: (12) at most 20 requests a day per host by UTC date, robots.txt and each hop counted; (13) the robots.txt `*` group and the `LabRadio` group obeyed: a disallowed feed path gets 0 requests; (14) `Crawl-delay` waited between requests on the fake clock, a 2-day value capped at 24 h; the Mainichi-only cases of `tests/LabRadio.Tests/Source/FetchEtiquetteRobotsTests.cs` and `tests/LabRadio.Tests/Source/FetchLimitsTests.cs` that the family covers move into it (FR-007)
- [X] T104 [P] [US2] SC-012 enclosure cases 1–4 in `tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs` with `FakeClipServer` and `FakeTimeProvider`, through `DownloadEnclosureAsync`: (1) the radio's User-Agent on every request, robots.txt included; (2) one request at a time per host; (3) the daily cap shared with a feed on the same host: feed and enclosure requests count in one `request_count`, and a download at the cap sends 0 requests and does not call `markRequested`; (4) a robots.txt rule that disallows the enclosure path gives 0 requests and no `markRequested` call (FR-007, FR-012)
- [X] T105 [US2] SC-012 enclosure cases 5–8 in `tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs`: (5) `Crawl-delay` waited on the fake clock before the GET; (6) a `Retry-After` sets `backoff_until`, and a download inside it sends 0 requests; (7) a failure without `Retry-After` doubles the backoff from 30 min on an enclosure-only host: 1 h, 2 h … 24 h; a 200 resets it; (8) a 403 and a 451 stop the host, and a later download sends 0 requests; exact instants (FR-007; data-model.md "Per-host fetch state")
- [X] T106 [US2] SC-012 case 51 (no feed-schedule rule on an enclosure) in `tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs`: a download sent within 30 minutes of a feed fetch on the same host, with no `Crawl-delay`, is not delayed on the fake clock; it carries no `Accept-Encoding`, `If-None-Match` or `If-Modified-Since`, and `next_fetch_at` and `validators` of the host file are unchanged (FR-007; contracts/state-root.md "`source/hosts/<host>.json` (addition)")
- [X] T107 [P] [US2] SC-017 cases 1–4 (podcast fetch timing) in `tests/LabRadio.Tests/Source/PodcastFetchScheduleTests.cs` with `FeedSourceService` (`AddFeedSourceService`), the test programme clock, `FixedRandom` and `FakeTimeProvider`: (1) the fetch runs at `prepStart − FetchLead` with no jitter; (2) with the random draw at its two ends the fetch runs at `prepStart − FetchLead ± FetchLead / 10`, exact instants from named parts; (3) a fetch held past `prepStart` by `Retry-After`, and a send whose earliest time plus `Feed:RequestTimeout` is not before `prepStart`, send 0 requests that day; (4) one fetch per programme day, also after a host restart (`next_fetch_at` reads not due); a start inside [`fetchAt`, `prepStart`) with no attempt that day fetches at once; a start after `prepStart` fetches nothing that day (FR-008; research.md R11)
- [X] T108 [US2] Source routing in `tests/LabRadio.Tests/Source/FeedSourceServiceTests.cs`: a podcast feed read merges into the episode store and not the item store; a news read of each news feed merges into `source/<feed-id>/items.json`; nippon.com is fetched on its own interval whatever `Enabled` says; each feed on its own fake-server host (FR-006, FR-009, FR-026; research.md R20)

### Implementation for User Story 2

- [X] T109 [P] [US2] RSS 2.0 in `src/LabRadio.Director.Host/Source/FeedReader.cs`: dispatch on the root element (`rdf:RDF` to the M1 code unchanged, `rss` to a new branch), the content type never read; the branch reads title and `description` with white space collapsed, `link`, `guid`, `pubDate` through the M1 date helper (a weekday that does not match the date makes the date unreadable; no weekday removal), the first `enclosure` (`url`, `type`, `length`), `itunes:duration` by local name and the iTunes namespace, the channel `ttl` and the `syn` period (`sy:updatePeriod`, default daily, divided by `sy:updateFrequency`, default 1; 0 when both are absent or the period is unknown, through the M1 helpers unchanged), `Floor` the larger of the two, as M1; `FeedDocument(Items, Floor, Enclosures)` with the enclosures keyed by `item_id`; `FeedItem` unchanged (research.md R8) so T095, T097 and T098 pass (FR-005)
- [X] T110 [P] [US2] RSS 2.0 id in `src/LabRadio.Director.Host/Source/ItemIds.cs` (the M1 `Canonical` unchanged) so T096 passes with T109 (FR-005)
- [X] T111 [US2] Merge in `src/LabRadio.Director.Host/Source/EpisodeStore.cs`: an item whose enclosure is HTTPS, on a configured enclosure host (exact lower-case match) and of type `audio/mpeg` is added; a known `episode_id` gets only `title` and `feed_seconds`; skips logged with the closed check names and the host; an unreadable file stops the merge (data-model.md "Episode store", `EpisodeRecord.episode_id`, `EpisodeRecord.show`, `EpisodeRecord.title`, `EpisodeRecord.enclosure_url`, `EpisodeRecord.feed_seconds`, `EpisodeRecord.published_at`, `EpisodeRecord.fetched_at`, `EpisodeRecord.credit`, `EpisodeRecord.publisher_link`, `EpisodeRecord.terms_checked_on`; `FeedDefinition.enclosure_hosts`) so T099 passes (depends on T109) (FR-009)
- [X] T112 [US2] Feed path for every feed definition in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs`: the interval from the feed, or the 24 h policy constant on the podcast feed (its `current_interval` starts and resets at 24 h); jitter of the interval, or of the fetch lead on the podcast feed; each request sent only when its earliest send time (now, `next_fetch_at`, `backoff_until`, `next_request_at`) plus `Feed:RequestTimeout` is before `endBy`; on the podcast feed `next_fetch_at` becomes the next programme day's fetch time after every outcome, never earlier than `backoff_until` or the floor; the new instants (earliest send plus `Feed:RequestTimeout` against `endBy`, the next day's fetch time) make the `FetchEtiquette.cs` count 11 in the allow-list of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` (constitution IV) (data-model.md `FeedDefinition.interval`, `FeedDefinition.fetch_lead`, `HostFetchState.backoff_until`; research.md R10, R11) so T100 to T103 pass (FR-007, FR-008)
- [X] T113 [US2] Enclosure path rules in `src/LabRadio.Director.Host/Source/FetchEtiquette.cs`, in the order of research.md R10 "Enclosure path order": a stop → the stopped outcome, no request; `backoff_until` in the future → no request; robots.txt read when due, under `Feed:RequestTimeout`; a disallow → no request and no `markRequested`; the cap reached → no request and no `markRequested`; `Crawl-delay` waited on `TimeProvider` under the caller's token; `markRequested`; the GET; a 403 or 451 stops the host, a `Retry-After` sets `backoff_until`, another failure doubles the backoff (start 30 min on an enclosure-only host), a 200 resets it; `next_fetch_at` and `validators` never read or written; the enclosure path's persisted instants (`backoff_until`, `next_request_at`) change the `FetchEtiquette.cs` count in the allow-list of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` (constitution IV) (data-model.md "Per-host fetch state") so T104, T105 and T106 pass (depends on T074) (FR-007, FR-012)
- [X] T114 [US2] Podcast loop in `src/LabRadio.Director.Host/Source/FeedSourceService.cs`: one loop per configured feed; the news feeds keep the interval loop; the podcast loop per programme day: `prepStart` = the day's `start_at` − `Programme:PreparationLead`; the loop waits for the stored `next_fetch_at` when it is not before the day's earliest window start, otherwise it draws `fetchAt` = `prepStart` − `FetchLead` + `FetchLead` × 0.1 × u with u in [−1, 1] from the injected `Random`; a wait on `TimeProvider` in steps of at most 24 h, one `FetchFeedAsync(feed, endBy: prepStart)` whatever its outcome, then the next day; a feed read goes to the episode store by role; the schedule instants are counted in the allow-list of `tests/LabRadio.Tests/Conventions/WallClockDeadlineScanTests.cs` (constitution IV; research.md R11) so T107 and T108 pass (depends on T111, T112) (FR-008, FR-026)
- [X] T115 [US2] Delivery gate of User Story 2: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T116 [US2] Review gate of User Story 2: the `phase-reviewer` agent reviews the User Story 2 diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T115 runs again (constitution "Review gate for a phase")
- [X] T117 [US2] Commit of User Story 2: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected; only the hand-written fixtures under `tests/LabRadio.Tests/Fixtures/feeds/`); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-005 10 of 10, SC-006 6 of 6, SC-012 51 of 51 and SC-017 4 of 4 in `dotnet test`

---

## Phase 6: User Story 3 - Choose and fetch one episode (Priority: P3)

**Goal**: the full choice (age limit, aired check, development runs, once per URL), the fit check
before and after the download, the enclosure guards, the meter's availability and the retention
of episode files (FR-010 to FR-013, FR-015, FR-016; plan.md step 5).

**Independent Test**: a hand-written episode store and as-run log, the fake enclosure server, the
fake meter and a fake `TimeProvider`; check the `SegmentResult`, the stored file, its SHA-256
and measured seconds, and the request log.

### Tests for User Story 3 (write first, must fail) ⚠️

- [X] T118 [P] [US3] Aired episodes in `tests/LabRadio.Tests/Playout/AsRunLogTests.cs`: `AiredEpisodeIds` holds the `ref_ids` of `ended`, `played`, `episode` records under scheduled `programme_id`s only; a development `<day>.1` record, a `skipped` or `failed` record, a `link` record and a `news_item` record are not in it; ids as literals (FR-010, FR-025; data-model.md `AsRunEntry.kind`, `AsRunEntry.ref_ids`)
- [X] T119 [P] [US3] SC-007 cases 1–5 (choice) in `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs`: (1) an aired episode is not chosen for a scheduled programme (US3 scenario 1); (2) a development airing does not count: a scheduled programme after a development run that aired the newest episode chooses it, and a development run ignores the aired check; (3) the newest fresh episode is chosen (by `published_at`, else `fetched_at`, then `episode_id` ordinal); (4) an episode older than the podcast feed's `MaxItemAge` is not chosen; (5) a requested URL with no stored file is not chosen, also in a development run (a file deleted after air gives `no_episode`) (FR-010, FR-016)
- [X] T120 [US3] SC-007 cases 6–8 (fit) in `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs` with `ProgrammeRig`: (6) a `feed_seconds` with `start_at` + `Podcast:FitAllowance` + seconds over `hard_out_at` gives `omitted`, `episode_too_long` and 0 enclosure requests, and an equal sum fits (US3 scenario 2); (7) an empty `feed_seconds` downloads and checks the measured seconds; (8) the measured seconds replace a wrong `feed_seconds`: a fitting `feed_seconds` with unfitting measured seconds gives `episode_too_long` with the file kept and `sha256` and `seconds` stored, and a ready result carries the measured seconds (FR-011, FR-013)
- [X] T121 [US3] SC-007 cases 9, 10, 12 and 13 in `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs`, case 11 in `tests/LabRadio.Tests/Workflow/PodcastCandidateExecutorTests.cs` (the budget test of T057): (9) a restart run of the same `programme_id` reuses the stored file with 0 requests; (10) an empty store, a store of stale episodes and an unreadable store each give `no_episode`; (11) an exhausted podcast budget gives `budget_exhausted`; (12) an unavailable meter gives `episode_unreadable` with 0 requests and `requested_at` null; (13) a stored file whose measured `seconds` do not fit (`start_at` + `Podcast:FitAllowance` + `seconds` over `hard_out_at`) gives `omitted`, `episode_too_long` and 0 requests in the fake enclosure server's log, with a fitting `feed_seconds` on the same record so only the stored `seconds` decide; it fails before T132 (FR-011, FR-013, FR-015, FR-016; data-model.md `EpisodeRecord.seconds`)
- [X] T122 [P] [US3] SC-008 cases 1–3 (URL and redirects) in `tests/LabRadio.Tests/Podcast/EnclosureDownloadTests.cs` with `FakeClipServer` and its request log: (1) an `http` URL, a URL with user info, one with a non-default port and one on an unconfigured host each get 0 requests and `download_failed`; (2) a redirect to an unconfigured host is not followed; (3) a redirect chain longer than `Podcast:EnclosureRedirectLimit` is rejected; every hop counts against the host's cap (FR-012)
- [X] T123 [US3] SC-008 cases 4–7 (body) in `tests/LabRadio.Tests/Podcast/EnclosureDownloadTests.cs`: (4) a `Content-Length` over `Podcast:MaxEnclosureBytes` is rejected before the body (0 bytes in the sink); (5) a body that grows past the cap with no `Content-Length` is cut at cap + 1 and rejected; (6) a content type other than `audio/mpeg` (`audio/mp4`, `text/html`) and a status other than 200 are rejected before the body; (7) a body shorter than its `Content-Length` is rejected; each gives `download_failed` and no file (FR-012; US3 scenario 3)
- [X] T124 [US3] SC-008 cases 8–11 in `tests/LabRadio.Tests/Podcast/EnclosureDownloadTests.cs`: (8) a failed URL, a 404 and a 410 included, gets 0 requests on the next run, its `requested_at` set; (9) a stopped enclosure host gives `source_stopped` with 0 requests; (10) every request, robots.txt and each hop included, carries the radio's User-Agent; (11) no `.part` file is left after each failure of cases 1–8 and after a host restart (FR-012; spec edge cases "404 or 410", "host stops")
- [X] T125 [US3] SC-008 cases 12–14 in `tests/LabRadio.Tests/Podcast/EnclosureDownloadTests.cs`: (12) a file the meter cannot measure gives `episode_unreadable`, the file deleted and the URL requested; (13) a URL that robots.txt disallows gets 0 requests, `requested_at` stays null, `download_failed`; (14) an enclosure host at its daily cap (seeded in the host file) gets 0 requests, `requested_at` stays null, `download_failed` (FR-012, FR-013)
- [X] T126 [P] [US3] SC-019 cases 1–4 and 10 (retention) in `tests/LabRadio.Tests/Podcast/EpisodeRetentionTests.cs`: (1) an episode file is deleted after it ends `played` in a scheduled programme; (2) it is kept after a development run plays it; (3) it is kept when it has not aired and no newer episode has a stored file that has not aired; (4) it is deleted when it has not aired and a newer episode has a stored file that has not aired; (10) an episode file that no record names is deleted at start-up and kept at a candidate start; the sweep runs at each candidate start before the store read and at start-up, and the files leave through `EpisodeStore` (FR-016; research.md R16)
- [X] T127 [P] [US3] SC-019 case 9 (missing libsndfile at start-up) in `tests/LabRadio.Tests/Startup/StartupChecksTests.cs`: with an unavailable meter (the fake of T049) start-up writes one log line that names the meter as unavailable and the host starts (FR-013)

### Implementation for User Story 3

- [X] T128 [P] [US3] `AiredEpisodeIds()` in `src/LabRadio.Director.Host/Playout/AsRunReader.cs`, the run kind from `ProgrammeIds.IsDevelopment` (data-model.md `AsRunEntry.kind`, `AsRunEntry.ref_ids`) so T118 passes (FR-010, FR-025)
- [X] T129 [US3] Full choice in `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs`: age by `published_at`, else `fetched_at`, within the podcast feed's `MaxItemAge`; for a scheduled programme not in `AiredEpisodeIds()`; a development run skips only the aired check (data-model.md `FeedDefinition.max_item_age`, `EpisodeRecord.published_at`, `EpisodeRecord.fetched_at`, `EpisodeRecord.requested_at`; research.md R13) so T119 passes (depends on T128) (FR-010)
- [X] T130 [US3] Guards in `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs`: pre-checks with no request (`https`, no user info, default port, host in the enclosure hosts); `hopAllowed` = `https` and host in the enclosure hosts; `Podcast:EnclosureRedirectLimit`; `Content-Length` over `Podcast:MaxEnclosureBytes` before the body; cut at cap + 1; bytes equal to `Content-Length` when one was sent; the provider's stopped outcome → `source_stopped`; its hold, disallow and cap outcomes → `download_failed` with no `requested_at`; no retry; each guard outcome maps to `download_failed` under the rule of T075 (data-model.md `EpisodeRecord.enclosure_url`, `EpisodeRecord.requested_at`; research.md R14) so T122 to T124 and cases 13 and 14 of T125 pass (depends on T113) (FR-012)
- [X] T131 [US3] `src/LabRadio.Director.Host/Podcast/EpisodeRetention.cs`: decides from `AiredEpisodeIds()` and the store which file stays (the newest episode, in choice order, whose file is stored and that has not aired in a scheduled programme) and asks `EpisodeStore` to delete every other file, at start-up also a file that no record names; called at each candidate start and in a start-up step of `src/LabRadio.Director.Host/Storage/TempFileCleanup.cs` (research.md R16) so T126 passes (depends on T128) (FR-016)
- [X] T132 [US3] Candidate steps in `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs` in the order of data-model.md "Podcast candidate states": retention sweep; store read; choice; fit pre-check (`start_at` + `Podcast:FitAllowance` + seconds ≤ `hard_out_at`) on the measured `seconds` when the file is stored (FR-011), else on `feed_seconds` when set (no fit → `episode_too_long`, no request); stored file → ready; meter unavailable → `episode_unreadable`, no request; host stopped → `source_stopped`; download; measure (null → `episode_unreadable`, file deleted); fit on the measured seconds (no fit → `episode_too_long`, file kept); ready with the measured seconds; the fit arithmetic is on schedule instants (data-model.md `EpisodeRecord.feed_seconds`, `EpisodeRecord.seconds`, `SegmentResult.reason`; research.md R13) so T120, T121 (case 13 included) and case 12 of T125 pass (depends on T129, T130, T131) (FR-011, FR-013, FR-016)
- [X] T133 [P] [US3] Meter probe in `src/LabRadio.Director.Host/Startup/StartupChecks.cs`: `IEpisodeMeter.IsAvailable` checked once and logged; start-up does not stop (research.md R15) so T127 passes (FR-013)
- [X] T134 [US3] Delivery gate of User Story 3: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T135 [US3] Review gate of User Story 3: the `phase-reviewer` agent reviews the User Story 3 diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T134 runs again (constitution "Review gate for a phase")
- [X] T136 [US3] Commit of User Story 3: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-007 13 of 13, SC-008 14 of 14 and SC-019 cases 1–4, 9 and 10 in `dotnet test`

---

## Phase 7: User Story 4 part b - Segment fallback on air (Priority: P4)

**Goal**: the podcast unit is a content unit of its own kind in playout; the K5 M3 cases; a failed
link does not skip its unit; the two edge forms of a branch that does not emit (FR-019, FR-021,
FR-022; plan.md step 6; research.md R6, R18).

**Independent Test**: `PlayoutRig`, `ScriptedAudioPlayer` and the fake clock for the playout
cases; fake branches for the edge forms.

### Tests for User Story 4 part b (write first, must fail) ⚠️

- [X] T137 [P] [US4] SC-004 cases 1–3 (K5, M3) in `tests/LabRadio.Tests/Playout/HardOutTests.cs` on the fake clock: (1) an episode that does not fit (a late air start) skips the whole podcast unit, link included, with `hard_out`; (2) the sign-off then plays when it fits; (3) with only the ident and an unfitting podcast unit left, the programme is skipped `hard_out` with one programme-level record and nothing plays; 0 entries end after `hard_out_at`; the M1 and M2 K5 theories still pass (FR-021; spec edge cases "air start is late", "pairs unit is skipped")
- [X] T138 [P] [US4] SC-010 cases 1–3 in `tests/LabRadio.Tests/Playout/PodcastPlayoutTests.cs`: (1) the podcast unit plays after a broken first news unit; (2) it plays after a skipped pairs unit; (3) the episode plays with the volume of the podcast gain and the link with the speech volume, exact values (FR-020, FR-021, FR-022)
- [X] T139 [US4] SC-010 cases 4–5 in `tests/LabRadio.Tests/Playout/PodcastPlayoutTests.cs`: (4) a failed episode gives `failed`, `player_failed`, and the sign-off plays when it fits; (5) a failed link records `failed`, `player_failed` and its episode still plays, with no `unit_incomplete` (FR-022)
- [X] T140 [P] [US4] Restart after a failed link in `tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs`: a restart inside a podcast unit whose link failed and whose episode played does not give `unit_incomplete` for the unit and plays no ended entry again (research.md R18) (FR-022)
- [X] T141 [P] [US4] Edge forms in `tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs`, outside the K4 count: a hand-built workflow with the edges of `ProgrammeWorkflow` and a test podcast executor that hangs ends at the preparation backstop, `preparation_timeout`; one that returns without sending ends the run idle at once, `workflow_failed`; both write 0 `RunningOrder`s (FR-003; spec edge cases; research.md R6 "Edge case forms")

### Implementation for User Story 4 part b

- [X] T142 [US4] `ProgrammeAir` in `src/LabRadio.Director.Host/Playout/PlayoutService.cs`: `IsPodcast(unit)` = holds an `episode` entry; `IsNews` = content and not pairs and not podcast; a link never decides a unit's kind; the first-news-unit rule uses `IsNews` only; `SomeUnitFits` counts the podcast unit (before the ident: ident plus the podcast unit; after it: as pairs); a failed `link` records `failed`, `player_failed` and the unit continues; the restart reason ignores a failed link when another entry of the unit played; a failed episode keeps the M1 path (data-model.md "Programme lifecycle"; research.md R18) so T137 to T140 pass and T016 stays green (FR-021, FR-022)
- [X] T143 [US4] Delivery gate of User Story 4 part b: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T144 [US4] Review gate of User Story 4 part b: the `phase-reviewer` agent reviews the part b diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T143 runs again (constitution "Review gate for a phase")
- [X] T145 [US4] Commit of User Story 4 part b: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-004 3 of 3 with the M1 and M2 K5 cases, SC-010 5 of 5

---

## Phase 8: User Story 5 - nippon.com as the runtime news fallback (Priority: P5)

**Goal**: `Select` chooses one news feed per run, nippon.com only when Mainichi gives no usable
own item or is stopped and, for a scheduled programme, its `Enabled` flag is on; the news
executor takes that feed's attribution and gate (FR-026 to FR-029; plan.md step 7; research.md
R20).

**Independent Test**: hand-written item stores for both feeds and host files with and without a
stop; check the selected list, the writer input form, the attribution phrase and the gate rows.

### Tests for User Story 5 (write first, must fail) ⚠️

- [X] T146 [P] [US5] SC-011 cases 1–5 (feed choice) in `tests/LabRadio.Tests/Workflow/SelectFeedChoiceTests.cs`: (1) Mainichi with usable own items is chosen; (2) Mainichi with only wire copy gives nippon.com; (3) Mainichi stopped (`http_403`, `http_451` rows) gives nippon.com; (4) both empty, both stopped, and Mainichi empty with nippon.com stopped give an empty list with `feed_id` null; (5) over every store combination of these tests no list holds items of both feeds; each feed's own filters apply (repeats, its `MaxItemAge`, aired items, its wire drop and own credit) (FR-027; US5 scenarios 1–3)
- [X] T147 [US5] SC-016 flag case and the log in `tests/LabRadio.Tests/Workflow/SelectFeedChoiceTests.cs`: with nippon.com `Enabled` false and Mainichi empty, a scheduled programme gets an empty list (0 nippon.com items) and a development `<day>.1` run gets nippon.com; one log line names the chosen feed id, the per-feed counts and the skip causes (FR-027, FR-028; US5 scenario 4)
- [X] T148 [P] [US5] SC-011 cases 6–7 in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs`: (6) nippon.com items reach the writer as their titles only, through the frozen T prompt; (7) a nippon.com bulletin's attribution entry is "From nippon.com." and its date line is built for that feed (literals) (FR-026, FR-028)
- [X] T149 [US5] Fallback in `tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs` and `tests/LabRadio.Tests/News/LastGoodBulletinTests.cs`: when every nippon.com brief drops at the gate, the news executor takes the last good bulletin and `Select` is not run again; a last good bulletin from nippon.com keeps its own date line and attribution (FR-029; spec edge case "every brief drops")
- [X] T150 [P] [US5] Gate per feed in `tests/LabRadio.Tests/Gate/RestatementGateTests.cs`: a gate built for nippon.com forbids its source name and host in a brief, and one built for Mainichi forbids Mainichi's (FR-026; research.md R20)
- [X] T151 [P] [US5] SC-019 case 5 (gate rows) in `tests/LabRadio.Tests/Gate/GateResultLogTests.cs`: over a Mainichi run and a nippon.com run every `GateResult` row carries `feed_id` and `programme_id` with the run's values (literals) (FR-029; data-model.md `GateResult.feed_id`, `GateResult.programme_id`)

### Implementation for User Story 5

- [X] T152 [P] [US5] `FeedId` (`string?`, null for an empty list) in `src/LabRadio.Director.Host/Workflow/SelectedItems.cs` (data-model.md `SelectedItems.feed_id`) (FR-027)
- [X] T153 [US5] `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs`: walk the news feeds in list order; skip the fallback feed when its `Enabled` is false in a scheduled programme; skip a feed whose host has a `stop_reason`; the usable list with the feed's own filters; the first feed with an item wins; none → an empty list; the one log line (data-model.md `FeedDefinition.enabled`, `FeedDefinition.wire_drop`, `FeedDefinition.own_credit`, `FeedDefinition.max_item_age`, `SelectedItems.feed_id`) so T146 and T147 pass (depends on T152) (FR-027, FR-028)
- [X] T154 [US5] Per chosen feed: `src/LabRadio.Director.Host/Workflow/NewsExecutor.cs` takes the attribution "From <source name>." and the gate of the feed named by `SelectedItems.FeedId`; the gate is built per feed with its source name and host; `src/LabRadio.Director.Host/News/DateLine.cs` and `src/LabRadio.Director.Host/Gate/RestatementGate.cs` are unchanged by this task and already source-agnostic; the writer form stays T (data-model.md `FeedDefinition.source_name`, `GateResult.feed_id`, `GateResult.programme_id`; research.md R9 "Writer form", R20) so T148, T149, T150 and T151 pass (depends on T152) (FR-026, FR-028, FR-029)
- [X] T155 [US5] Delivery gate of User Story 5: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T156 [US5] Review gate of User Story 5: the `phase-reviewer` agent reviews the User Story 5 diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T155 runs again (constitution "Review gate for a phase")
- [X] T157 [US5] Commit of User Story 5: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: SC-011 7 of 7, the SC-016 flag case and SC-019 case 5 in `dotnet test`

---

## Phase 9: User Story 6 part a - As-run join and workstation checks (Priority: P6)

**Goal**: item pruning by the join window and the per-feed lookup, K6 over 7 simulated days, the
branch spans and the candidate's logs, the rest of the deploy README and the workstation replay
run, committed before any board check (FR-030, FR-032; plan.md step 8).

**Independent Test**: a 7-day simulation on a fake `TimeProvider` with fakes for the writer,
speech, feeds and enclosure; then quickstart.md §5 on the workstation.

### Tests for User Story 6 part a (write first, must fail) ⚠️

- [X] T158 [P] [US6] Item store in `tests/LabRadio.Tests/Source/ItemStoreTests.cs`: a merge keeps a stored item that the fetched feed still lists, with its stored `fetched_at`, drops every other stored item whose `fetched_at` is older than `Feed:JoinWindow` plus the feed's `MaxItemAge`, and keeps one at the limit; the lookup takes the feed id and finds a nippon.com item in `source/<nippon feed id>/items.json`; exact instants (FR-030; data-model.md "Item store")
- [X] T159 [P] [US6] SC-003 (K6) in `tests/LabRadio.Tests/EndToEnd/AsRunJoinTests.cs`: 7 programme days on a fake clock with fakes for the writer, speech, feeds and enclosure, with at least 1 skipped day; part 1: each day has one `ended` record per running-order entry, or one programme-level record on a skipped day, 7 of 7; part 2: 10 sampled `news_item` records each join by `ref_ids` to a stored `FeedItem`, 10 of 10 (FR-025, FR-030; US6 scenarios 1 and 2)
- [X] T160 [P] [US6] SC-019 case 6 (branch spans) in `tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs`: one run has exactly one span with `executor.id` `podcast` and one with `pairs` (literals) under the run, and the branch log lines carry the run's `programme_id` (FR-032; research.md R23)
- [X] T161 [US6] SC-019 cases 7–8 (candidate logs) in `tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs` with `ListLoggerProvider`: (7) the candidate logs the chosen `episode_id`, the fit numbers (`start_at`, the allowance, the seconds and their source `feed` or `measured`, `hard_out_at`, the verdict) and the download outcome (status, bytes, reason, measured against `feed_seconds`), with the enclosure host and never the query string; (8) over a candidate run with failures 0 log lines hold a full `Authorization` header (FR-032; AGENTS.md 7.4)

### Implementation for User Story 6 part a

- [X] T162 [US6] `src/LabRadio.Director.Host/Source/ItemStore.cs`: `MergeAsync` prunes inside the lock before the atomic write; `GetItemAsync(feedId, itemId)`, its callers updated (data-model.md "Item store"; research.md R21) so T158 and T159 pass and T018 stays green (FR-030)
- [X] T163 [US6] Candidate log fields in `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs` and `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs`: the fields of T161, the enclosure host only, no header value (research.md R23) so T160 and T161 pass (FR-032)
- [X] T164 [P] [US6] `deploy/README.md`: `RunningOrderBudget` 00:05:00 in the board's untracked environment file; the enclosure host set after the first feed read names it (quickstart.md §6 step 1); libsndfile present on the director (the `pw-play` dependency) and the start-up log line of the meter; the repair of an unreadable `episodes.json` (the podcast stops until the file is repaired; no rename aside); the podcast gain step of quickstart.md §7; the nippon.com `Enabled` value changes only by a deploy value after a pass of the wording check (research.md R12, R15, R22, R25) (FR-012, FR-013, FR-020, FR-028, FR-031)
- [X] T165 [US6] Workstation check (stop): quickstart.md §5, a replay run with the three feeds of the feed list fetched under the etiquette and a development run inside the episode age limit: pass: `running-orders/<day>.1.json` holds the ident, the news units, the pairs unit led by "Now, five sentences in Japanese.", the podcast unit led by the podcast link with one `episode` entry (`gain_db` the podcast gain, `ref_ids` [`episode_id`], `publisher_link` set) and the sign-off; `episodes/<sha256>.mp3` exists; the dashboard shows `executor.process pairs`, `executor.process podcast` and an `edge_group.process` span of the fan-in edge under one run; a second development run sends 0 enclosure requests; without libsndfile the podcast is omitted `episode_unreadable` with no enclosure request and that part moves to the board check; record in `docs/experiments/<date>-m3-exit.md` (FR-001, FR-016, FR-017)
- [X] T166 [US6] Delivery gate of User Story 6 part a: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T167 [US6] Review gate of User Story 6 part a: the `phase-reviewer` agent reviews the part a diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T166 runs again (constitution "Review gate for a phase")
- [X] T168 [US6] Commit of User Story 6 part a: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected; nothing from the state root, no episode, episode store or item store); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: K6 7 of 7 days and 10 of 10 joins; SC-019 cases 6–8; the committed build is ready
for the board

---

## Phase 10: User Story 6 part b - M3 exit checks on the board (Priority: P6)

**Goal**: the deploy of the committed build, the first real podcast read, the gain measure, three
full programmes and the nippon.com wording check, each recorded in the M3 exit record (plan.md
"Exit checks of M3", step 9; quickstart.md §6–§9).

**Independent Test**: on the director board, after the deploy; the gain measure and the wording
check on the workstation and the GPU board.

**Record rules**: the exit record names machines by role or class only (AGENTS.md 3.1, 3.5, 3.6),
marks each measured value "Internal lab measurement" (5.3), writes times in UTC (2.3), and holds
no address, hostname, account, path, feed item text, episode title or private project name (rules
3, 4, 5, 6).

### Board checks (stop at each)

- [X] T169 [US6] Board check (stop): by `deploy/README.md`, keep a copy of the director's M2 environment file; rewrite the untracked environment file to the feed list with `LabRadio__Feed__Url` and `LabRadio__Feed__MaxItemAge` removed, `RunningOrderBudget` 00:05:00, nippon.com `Enabled` `false` and the podcast gain -9; deploy the M3 build with libsndfile present; pass: start-up passes the budget-sum check and logs the meter as available, with no start-up error; record in `docs/experiments/<date>-m3-exit.md` (quickstart.md §6; FR-031)
- [X] T170 [US6] Board check (stop): SC-014, the first real podcast feed read at the fetch lead before the preparation start (quickstart.md §6 steps 1–5): if the item is skipped `host_not_configured`, set `EnclosureHosts:0` to the logged host and restart, and the next programme day's fetch stores it; then a development run inside the episode age limit; pass: (1) `episodes.json` holds at least 1 `EpisodeRecord`, (2) its enclosure host is a configured enclosure host, (3) the download is `audio/mpeg` and under `MaxEnclosureBytes`, (4) it is measurable and the record holds `sha256` and `seconds`: 4 of 4; record the host class (same as the feed host or not, no name), the hop count, the bytes, `feed_seconds` and measured seconds, the sample rate and channels, the `SF_INFO.frames` cross-check and the decode time in `docs/experiments/<date>-m3-exit.md` (FR-009, FR-012, FR-013)
- [X] T171 [US6] Workstation check (stop): quickstart.md §7, before the counted programmes: copy the downloaded episode into `<workstation-state-root>` before its next retention sweep, measure it with FFmpeg `ebur128=peak=true`, set the podcast gain to round(−24.9 − I) dB capped at 0 in the board's untracked environment file and restart; record the integrated loudness I, the true peak and the chosen gain as an Internal lab measurement in `docs/experiments/<date>-m3-exit.md`; delete the copy (FR-020)
- [X] T172 [US6] Board check (stop): SC-001, 3 programmes on the room speaker, scheduled or inside the on-air hours (quickstart.md §8): pass: each plays the ident, the news, the pairs link and 5 pairs, the podcast link and one whole episode, and the sign-off, with every as-run `ended` record at or before `hard_out_at`: 3 of 3; also record that the episode plays at its own sample rate, the podcast level against the speech level, the clarity of the two link texts, and that the episode file is deleted at the next preparation after it aired; record in `docs/experiments/<date>-m3-exit.md` (US6; FR-016, FR-020)
- [X] T173 [US6] Board check (stop): SC-016, the nippon.com wording check (quickstart.md §9; does not block M3 exit): 20 nippon.com items fetched by the radio's fetch tool under the etiquette (at least 720 min between fetches, robots.txt checked), none in the G3 development set of 2026-12-13 and none hand-written or synthetic, collected across fetches with the count of new items per fetch; each through the frozen T prompt (SHA-256 checked against `src/LabRadio.Director.Host/Writer/writer-v2-title.txt`) on the GPU board's writer and the gate built for nippon.com; the review sheet in the state root (verdict and rule, brief, and for a passing brief the marks wrong subject, invented actor, changed tense); pass: at least 14 of 20 pass the gate and at most 1 passing brief has a mark; the spike files pinned by SHA-256 in the record (AGENTS.md 8.10); on a pass set nippon.com `Enabled` to `true` in the board's untracked environment file; record the counts and the result, or the count so far, in `docs/experiments/<date>-m3-exit.md`, no item text (FR-033, FR-034)
- [X] T174 [US6] M3 exit record `docs/experiments/<date>-m3-exit.md` (redacted, AGENTS.md 5.8): K4 (quickstart.md §3; T088), K6 (§4; T159), the K5 M3 cases (§1; T137), SC-014, the gain measure, SC-001, the wording check result or count so far, and the FR-004 decision when K4 failed, each with its pass threshold (plan.md "Exit checks of M3")
- [X] T175 [US6] Delivery gate of User Story 6 part b: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T176 [US6] Review gate of User Story 6 part b: the `phase-reviewer` agent reviews the part b diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T175 runs again (constitution "Review gate for a phase")
- [X] T177 [US6] Commit of User Story 6 part b: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected; no review sheet, feed body or episode); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

**Checkpoint**: every board check of M3 is recorded; the wording check has its result or its
count so far

---

## Phase 11: Polish and cross-cutting concerns

**Purpose**: document drift, notices and licences, the full validation of quickstart.md §1, scan
coverage of the new folders, the leak check and the process table (SC-015)

- [X] T178 [P] Compare `specs/004-podcast-full-programme/contracts/*.md` and `specs/004-podcast-full-programme/data-model.md` with the code constants (keys, reasons, entry kinds, skip checks, file layout, log fields) and the test class names with the filters of quickstart.md §2 (classes that no filter row names, such as `PodcastCandidateExecutorTests` and `PlayoutRestartTests`, are listed); list any drift in the implement report for a Spec Kit amendment (AGENTS.md A.1); edit no specification file
- [X] T179 [P] Licences and notices: `THIRD-PARTY-NOTICES.md` lists every package, asset and content source that M3 uses (no new package; the nippon.com and NHK podcast rows and the libsndfile row of T072; AGENTS.md L.7); `tests/LabRadio.Tests/Fixtures/feeds/README.md` states that the fixtures are invented (L.6); `REUSE.toml` covers the new fixtures or gains a row in this commit
- [X] T180 Full validation, quickstart.md §1: `bash scripts/verify.sh` passes on the workstation with no board, audio device, model server, FFmpeg, libsndfile or network, the real-meter test reported skipped where the library is absent, and the counted totals hold: SC-002 7, SC-004 3, SC-005 10, SC-006 6, SC-007 13, SC-008 14, SC-009 11, SC-010 5, SC-011 7, SC-012 51, SC-013 4, SC-017 4, SC-018 19, SC-019 10; `git ls-files | grep -E "\.mp3$|episodes\.json$|items\.json$"` prints nothing (FR-034)
- [X] T181 Scan coverage: one planted-violation Theory row per source scan in `tests/LabRadio.Tests/Conventions/` (test style, test timing, literals, comment references, system clock, wall-clock deadline, sink access) with a path under `src/LabRadio.Director.Host/Podcast/` (or `tests/LabRadio.Tests/Podcast/` for the test scans) is reported, so the scans cover the new folders
- [X] T182 Run the leak check of `.githooks/pre-commit` on the staged diff and the pre-commit checklist of AGENTS.md rule 11; stage by explicit path only
- [X] T183 SC-015: fill the M3 row of the process table in `docs/process-improvements.md`: the sessions used against the plan of 2 (range 2–3), the late-task share and the escaped defects; pass: 3 of 3 fields (quickstart.md §10) (depends on T174)
- [X] T184 Delivery gate of the Polish phase: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T185 Review gate of the Polish phase: the `phase-reviewer` agent reviews the Polish phase diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T184 runs again (constitution "Review gate for a phase")
- [X] T186 Commit of the Polish phase: `THIRD-PARTY-NOTICES.md` is complete (AGENTS.md L.7); stage by explicit path (`git status --short` shows nothing unexpected); message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)

---

## Dependencies & Execution Order

### Phase dependencies

- Setup (Phase 1) → Foundational (Phase 2): one commit (T047). Phase 2 blocks every
  story. Inside Phase 2 the guards and the provider refactor (T016 to T036)
  come before any new fetch behaviour.
- US1 (Phase 3) needs Phase 2.
- US4 part a (Phase 4, K4) needs US1; it is the M3 entry gate: a fail stops the run until
  T089 is done.
- US2 (Phase 5) needs Phase 2 and T074 (the enclosure entry point).
- US3 (Phase 6) needs US1 (the candidate) and US2 (T113: the stopped, disallow and cap
  outcomes).
- US4 part b (Phase 7) needs US1 (playout of the podcast unit).
- US5 (Phase 8) needs Phase 2 and US2 (the RSS 2.0 reader that fills the nippon.com store).
- US6 part a (Phase 9) needs US1 to US5; T165 needs the network and the operator.
- US6 part b (Phase 10) needs the commit T168 and a deploy.
- Polish (Phase 11) needs Phase 10 for T183; the other Polish tasks need Phase 9.
- Convergence (Phase 12) needs Phase 11 and the FR-030 amendment of Session 2026-12-22.

### Within each story

- Fakes and fixtures before the tests that use them; tests first and red.
- Records and settings before stores; stores before the provider's callers; the candidate and
  `RunningOrderExecutor` before the workflow builder; the workflow before the registration.
- Delivery gate → review gate → delivery gate again → commit, once per phase.

### Parallel opportunities

- Phase 1: T002, T003 and T007 together; then
  T008, T010, T011, T012 and T013
  together.
- Phase 2: T016, T017, T021, T022, T024 and
  T029 together; then T025, T026 and T028; later
  T037, T038, T039, T043 and T044.
- US1: T048 to T051 together; T058, T059, T064 and
  T066 together; then T067, T068, T072 and
  T073 together.
- US2: T093 and T094; then T095, T099, T100,
  T104 and T107 together (five files); T109 and T110 together.
- US3: T118, T119, T122, T126 and T127
  together; T128 and T133 together.
- US4 part b: T137, T138, T140 and T141 together.
- US5: T146, T148, T150 and T151 together.
- US6 part a: T158, T159, T160 and T164 together.

---

## Parallel Example: User Story 1

```text
Task: "Generated MP3 in tests/LabRadio.Tests/Fakes/GeneratedMp3.cs"
Task: "Fake episode meter in tests/LabRadio.Tests/Fakes/FakeEpisodeMeter.cs"
Task: "Enclosure options in tests/LabRadio.Tests/Fakes/FakeClipServer.cs"
Task: "Episode store seed in tests/LabRadio.Tests/Support/EpisodeStoreSeed.cs"
```

## Parallel Example: User Story 2

```text
Task: "SC-005 cases 1-3 in tests/LabRadio.Tests/Source/FeedReaderTests.cs"
Task: "SC-006 cases 1-6 in tests/LabRadio.Tests/Source/EpisodeStoreTests.cs"
Task: "SC-012 cases 1-5 in tests/LabRadio.Tests/Source/HostFetchFeedTests.cs"
Task: "SC-012 enclosure cases 1-4 in tests/LabRadio.Tests/Source/HostFetchEnclosureTests.cs"
Task: "SC-017 cases 1-4 in tests/LabRadio.Tests/Source/PodcastFetchScheduleTests.cs"
```

## Parallel Example: User Story 3

```text
Task: "Aired episodes in tests/LabRadio.Tests/Playout/AsRunLogTests.cs"
Task: "SC-007 cases 1-5 in tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs"
Task: "SC-008 cases 1-3 in tests/LabRadio.Tests/Podcast/EnclosureDownloadTests.cs"
Task: "SC-019 cases 1-4 in tests/LabRadio.Tests/Podcast/EpisodeRetentionTests.cs"
```

## Parallel Example: User Story 4

```text
Task: "SC-004 cases 1-3 in tests/LabRadio.Tests/Playout/HardOutTests.cs"
Task: "SC-010 cases 1-3 in tests/LabRadio.Tests/Playout/PodcastPlayoutTests.cs"
Task: "Restart after a failed link in tests/LabRadio.Tests/Playout/PlayoutRestartTests.cs"
Task: "Edge forms in tests/LabRadio.Tests/Programme/PreparationRunnerTests.cs"
```

## Parallel Example: User Story 5

```text
Task: "SC-011 cases 1-5 in tests/LabRadio.Tests/Workflow/SelectFeedChoiceTests.cs"
Task: "SC-011 cases 6-7 in tests/LabRadio.Tests/Workflow/NewsExecutorTests.cs"
Task: "Gate per feed in tests/LabRadio.Tests/Gate/RestatementGateTests.cs"
Task: "SC-019 case 5 in tests/LabRadio.Tests/Gate/GateResultLogTests.cs"
```

## Parallel Example: User Story 6

```text
Task: "Item store pruning in tests/LabRadio.Tests/Source/ItemStoreTests.cs"
Task: "SC-003 in tests/LabRadio.Tests/EndToEnd/AsRunJoinTests.cs"
Task: "SC-019 case 6 in tests/LabRadio.Tests/Telemetry/ProgrammeTraceTests.cs"
Task: "Deploy steps in deploy/README.md"
```

---

## Implementation Strategy

### MVP first (US1, then K4)

US1 alone airs the full programme from a hand-written episode store and carries the M3 MAF
lesson (fan-out, fan-in barrier, three slots). It needs no feed read: the store, the MP3 and the
enclosure server of its tests are hand-written or generated.

1. Phases 1 and 2 → the feed list, the contracts, the per-host provider and the episode store
   core under green M1 and M2 tests.
2. US1 → a workflow run writes one `RunningOrder` with both links and the episode; playout airs
   it.
3. US4 part a → K4 7 of 7, the M3 entry gate.
   **Stop and validate**: `dotnet test` only (K4 7 of 7). No run against a real enclosure host
   before US3: robots.txt, `Crawl-delay`, backoff, the cap (T113) and the host
   pre-check (T130) arrive later (constitution VI). The first real-host run is
   T165.

### Incremental delivery

1. US2: the podcast feed read and the provider rules for every feed and the enclosure host.
2. US3: the full choice, the fit checks, the download guards and retention.
3. US4 part b: the podcast unit on air, the K5 M3 cases, the failed link.
4. US5: nippon.com as the runtime news fallback behind its flag.
5. US6 part a: K6, spans and logs, the deploy README, the workstation replay run.
6. US6 part b: the deploy and the board checks, the exit record.
7. Polish: drift, notices, full validation, scans, leak check, the process table.

---

## Traceability

| Requirement | Tasks |
|---|---|
| FR-001 | T056, T064, T078, T080, T165 |
| FR-002 | T057, T076, T085, T086, T087 |
| FR-003 | T055, T065, T067, T141 |
| FR-004 | T089, T174 |
| FR-005 | T095, T096, T097, T098, T109, T110 |
| FR-006 | T002, T006, T008, T009, T034, T035, T044, T100, T108 |
| FR-007 | T031, T032, T033, T074, T098, T100, T101, T102, T103, T104, T105, T106, T112, T113 |
| FR-008 | T100, T107, T112, T114 |
| FR-009 | T038, T041, T099, T108, T111, T170 |
| FR-010 | T056, T073, T076, T118, T119, T128, T129 |
| FR-011 | T120, T121, T132 |
| FR-012 | T029, T030, T037, T038, T039, T040, T041, T042, T074, T075, T104, T113, T122, T123, T124, T125, T130, T164, T170 |
| FR-013 | T037, T038, T040, T041, T056, T058, T068, T069, T070, T071, T072, T075, T080, T120, T121, T125, T127, T132, T133, T164, T170 |
| FR-014 | T023, T027, T056, T063, T076 |
| FR-015 | T021, T025, T057, T076, T121 |
| FR-016 | T119, T121, T126, T131, T132, T165, T172 |
| FR-017 | T059, T060, T077, T165 |
| FR-018 | T061, T063, T077 |
| FR-019 | T061, T062, T063, T077 |
| FR-020 | T004, T012, T066, T079, T138, T164, T171, T172 |
| FR-021 | T137, T138, T142 |
| FR-022 | T138, T139, T140, T142 |
| FR-023 | T021, T022, T023, T025, T026 |
| FR-024 | T016, T017, T018, T019, T020, T022, T023, T024, T027, T028, T044 |
| FR-025 | T066, T079, T118, T128, T159 |
| FR-026 | T108, T114, T148, T150, T154 |
| FR-027 | T146, T147, T152, T153 |
| FR-028 | T147, T148, T153, T154, T164 |
| FR-029 | T149, T151, T154 |
| FR-030 | T013, T158, T159, T162, T187 |
| FR-031 | T002, T003, T005, T007, T009, T010, T011, T012, T013, T043, T164, T169 |
| FR-032 | T160, T161, T163 |
| FR-033 | T173 |
| FR-034 | T093, T173, T180 |
| SC-001 | T172, T174 |
| SC-002 | T085, T086, T087, T088, T180 |
| SC-003 | T159, T187 (outside the counted cases) |
| SC-004 | T137, T180 |
| SC-005 | T095, T096, T097, T098, T180 |
| SC-006 | T099, T180 |
| SC-007 | T119, T120, T121, T180 |
| SC-008 | T122, T123, T124, T125, T180 |
| SC-009 | T059, T060, T061, T062, T180 |
| SC-010 | T138, T139, T180 |
| SC-011 | T146, T148, T180 |
| SC-012 | T100, T101, T102, T103, T104, T105, T106, T180 |
| SC-013 | T016, T017, T018, T019, T180 |
| SC-014 | T170, T174 |
| SC-015 | T183 |
| SC-016 | T147, T173 |
| SC-017 | T107, T180 |
| SC-018 | T003, T004, T005, T006, T180 |
| SC-019 | T126, T127, T151, T160, T161, T180 |

Each counted case of an SC row has its own test, named in exactly one test task ("SC-0nn case n").

---

## Notes

- `cupid:guard` runs before the first edit and `cupid:review` after implement
  (`.specify/extensions.yml`).
- One commit per phase that stands alone, made by its commit task (AGENTS.md A.1, rule 8): staged
  by explicit path, hooks run, never pushed; Setup is committed with Foundational; no commit when
  the plan, the tasks or the implement input says so.
- A shared file (`src/LabRadio.Director.Host/DirectorApp.cs`,
  `tests/LabRadio.Tests/LabRadio.Tests.csproj`, `THIRD-PARTY-NOTICES.md`) goes into the first
  phase commit that needs it.
- Nothing from the state root (episodes, episode store, item stores, review sheet, feed bodies) is
  ever staged (FR-034, AGENTS.md L.5, L.6, 5.8); the hand-written fixtures under
  `tests/LabRadio.Tests/Fixtures/feeds/` are the only feed files tracked.
- Board and workstation checks are not part of `dotnet test` (constitution III); their record
  follows AGENTS.md rules 3, 5.3 and 6.
- Stop at any checkpoint to validate a story on its own.

## Phase 12: Convergence

- [X] T187 [US6] Widen the item-store drop rule in `src/LabRadio.Director.Host/Source/ItemStore.cs` to `JoinWindow` + the feed's `MaxItemAge` + `LastGoodBulletinStore.MaxAge` + `Programme:PreparationLead`, test first: in `tests/LabRadio.Tests/Source/ItemStoreTests.cs` an unlisted item is kept at that sum and dropped past it; in `tests/LabRadio.Tests/EndToEnd/AsRunJoinTests.cs` a run outside the counted 7 days and 10 joins re-airs a bulletin by the news fallback 48 h after its build and joins each of its `ref_ids` at the re-air's preparation + `JoinWindow` per FR-030 (contradicts)
- [X] T188 Delivery gate of the Convergence phase: `scripts/verify.sh` passes (Release build with the format verify and 0 warnings, `dotnet test`, `reuse lint`; AGENTS.md A.4, A.7)
- [X] T189 Review gate of the Convergence phase: the `phase-reviewer` agent reviews the Convergence phase diff once, against its tasks in `specs/004-podcast-full-programme/tasks.md`, the spec and contract sections they cite and the constitution; each finding is fixed, recorded as a task, or rejected with a one-line reason in the implement report; then T188 runs again (constitution "Review gate for a phase")
- [X] T190 Commit of the Convergence phase: stage by explicit path (`git status --short` shows nothing unexpected), the spec, plan, research, data-model, state-root and tasks amendments of Session 2026-12-22 included; message by AGENTS.md 8.7; the hook `.githooks/pre-commit` runs; never push (constitution "Delivery cadence", AGENTS.md A.1, rule 8)
