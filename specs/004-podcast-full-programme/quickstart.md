# Quickstart: validate M3 (podcast and the full programme)

Runnable checks for [spec.md](spec.md). Contracts: [contracts/](contracts/). Placeholders:
`<state-root>`, `<workstation-state-root>` (under `.experiments/`), `PORT`, `<token>`,
`<feed-url>`, `<enclosure-host>`; real values live only in untracked files or the shell
environment (AGENTS.md 9.1–9.3). Commands run from the repository root.

## Prerequisites

- The M1 and M2 prerequisites ([../003-japanese-pairs/quickstart.md](../003-japanese-pairs/quickstart.md)).
- The keys of [contracts/configuration.md](contracts/configuration.md) in the director's untracked
  environment file: the feed list replaces `LabRadio__Feed__Url` and `LabRadio__Feed__MaxItemAge`
  (both now stop start-up when set); `RunningOrderBudget` 00:05:00; nippon.com `Enabled` `false`.
- On the workstation: FFmpeg with the `ebur128` filter (for §7 only).

## 1. Delivery gate (all SC with a test)

```text
bash scripts/verify.sh
```

Expected: the Release build with 0 warnings (format verify included), every test passing with no
board, audio device, model server, FFmpeg, libsndfile or network, and `reuse lint` clean. The
real-meter test reports skipped on a machine without libsndfile. Then:

```text
git ls-files | grep -E "\.mp3$|episodes\.json$|items\.json$"
```

prints nothing: no episode, episode store or item store is tracked (FR-034).

## 2. Test filters per user story

Run one story's tests with the xUnit v3 filters of Microsoft.Testing.Platform, for example:

```text
dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Programme.BranchFaultTests"
```

| Story | Classes (`--filter-class`, wildcards allowed) | Counted |
|---|---|---|
| US1 full programme | `*.Workflow.ProgrammeWorkflowTests`, `*.Workflow.RunningOrderExecutorTests`, `*.Workflow.RunningOrderSlotsTests`, `*.Workflow.RunningOrderLinkTests`, `*.EndToEnd.FirstBulletinEndToEndTests`, `*.EndToEnd.ReplaySeedTests`, `*.Writer.ReplayChatClientTests` | SC-009 11 of 11; US1 scenario 3 order runs |
| US2 feed and episode store | `*.Source.FeedReaderTests`, `*.Source.EpisodeStoreTests`, `*.Source.FeedListSettingsTests`, `*.Source.HostFetch*`, `*.Source.PodcastFetchScheduleTests`, `*.Source.FeedSourceServiceTests`, `*.Source.FetchEtiquetteTests`, `*.Source.FetchEtiquetteRobotsTests`, `*.Source.FetchLimitsTests`, `*.Source.FetchStateStoreTests`, `*.Source.ItemIdsTests`, `*.Shared.Fetch.EtiquetteSenderTests` | SC-005 10, SC-006 6, SC-012 51, SC-017 4 |
| US3 choose and fetch | `*.Podcast.EpisodeChoiceTests`, `*.Podcast.EnclosureDownloadTests`, `*.Podcast.EpisodeRetentionTests`, `*.Podcast.SndfileEpisodeMeterTests`, `*.Workflow.PodcastCandidateExecutorTests`, `*.Storage.StateRootPathsTests`, `*.Storage.TempFileCleanupTests`, `*.Fakes.GeneratedMp3Tests` | SC-007 13, SC-008 14, SC-019 cases 1–4 and 10 |
| US4 always emit, fallback | `*.Programme.BranchFaultTests`, `*.Playout.PodcastPlayoutTests`, `*.Playout.HardOutTests`, `*.Workflow.PairsExecutorTests`, `*.Playout.PlayoutRestartTests`, `*.Playout.AsRunLogTests`, `*.Playout.PairsPlayoutTests`, `*.Programme.PairsFailureCaseTests`, `*.Programme.PairsSpeechTextTests`, `*.Programme.PreparationRunnerTests` | SC-002 7, SC-004 3 + M1/M2 K5, SC-010 5 |
| US5 nippon.com | `*.Workflow.SelectFeedChoiceTests`, `*.Workflow.NewsExecutorTests`, `*.Workflow.SelectExecutorTests`, `*.Workflow.SelectFilterTests`, `*.News.DateLineTests`, `*.News.LastGoodBulletinTests` | SC-011 7; SC-016 flag-off case |
| US6 as-run join | `*.EndToEnd.AsRunJoinTests`, `*.Source.ItemStoreTests` | SC-003 |
| Cross-cutting | `*.Contracts.*`, `*.Startup.*`, `*.Telemetry.ProgrammeTraceTests`, `*.Gate.*`, `*.Playout.M2RunningOrderTests`, `*.Director.PodcastSettingsTests`, `*.Director.FeedSettingsTests`, `*.Director.PlayoutSettingsTests`, `*.Director.ProgrammeSettingsTests`, `*.Director.SpeechClientTests`, `*.Conventions.WallClockDeadlineScanTests` | SC-013 4, SC-018 19, SC-019 cases 5–9 |

Class names are those the tasks create or change.

## 3. K4: fan-in barrier and always-emit (SC-002, M3 entry gate)

```text
dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Programme.BranchFaultTests"
```

Expected: 6 of 6 fault runs (exception, timeout, internal `OperationCanceledException`, each in
pairs and in the podcast candidate) deliver one News, one Pairs and one Podcast result to
`running-order` with 0 `WorkflowErrorEvent` and 0 `ExecutorFailedEvent`; 1 of 1 own-token run
ends with no `RunningOrder` and no branch result. Record the result in the M3 exit record. On a
fail: the sequential chain of FR-004 (research.md R7), recorded in the exit record.

## 4. K6: as-run join over 7 simulated days (SC-003)

```text
dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.EndToEnd.AsRunJoinTests"
```

Expected: 7 of 7 days with one `ended` record per running-order entry, or one programme-level
record on the skipped day (at least 1); 10 of 10 sampled `news_item` records join by `ref_ids` to
a stored `FeedItem`.

## 5. Replay run with the podcast on the workstation (US1, US3)

Run the director in replay mode as in M1 quickstart §2 with the three feeds of the feed list
(real feeds, fetched under the etiquette) and `Programme:SlotTime` set so that the podcast fetch
window falls within the next hour. After the podcast fetch, and within the episode age limit,
trigger a development run:

```text
curl -s -X POST -H "Authorization: Bearer <token>" http://localhost:PORT/control/prepare
```

Expected: `running-orders/<day>.1.json` holds the ident, the news units, the pairs unit led by
"Now, five sentences in Japanese.", the podcast unit led by "And now, <show title>, from
<publisher>." with one `episode` entry (`gain_db` = the podcast gain, `ref_ids` =
[`episode_id`], `publisher_link` set), and the sign-off; `episodes/<sha256>.mp3` exists; the
dashboard shows `executor.process pairs` and `executor.process podcast` under one run, and an
`edge_group.process` span of the fan-in edge. A second development run reuses the stored file
with 0 enclosure requests. On a workstation without libsndfile the podcast is omitted
`episode_unreadable` with no enclosure request, and the running order has no podcast unit; the
podcast part of this check then runs on the board (§6).

## 6. Board check: first real podcast feed read (SC-014)

Before the first M3 start, by `deploy/README.md`: keep a copy of the board's M2 environment file
for a rollback; rewrite the board's untracked environment file to the feed list and remove
`LabRadio__Feed__Url` and `LabRadio__Feed__MaxItemAge`. A set old key stops start-up, also on a
cold boot, with exit status 78, and the unit stays stopped. A rollback to M2 restores the M2 file
with the M2 build.

Deploy the M3 build to the director board with the feed list, `<enclosure-host>` set to the feed
host, and libsndfile present (the `pw-play` dependency). The start-up log names the meter as
available. At the first podcast fetch (the fetch lead before the preparation start):

1. The source log shows the feed read; if the item is skipped `host_not_configured`, set
   `EnclosureHosts:0` to the logged host and restart; the next programme day's fetch stores it.
2. Check 1: `source/<podcast feed id>/episodes.json` holds at least 1 `EpisodeRecord`.
3. Check 2: its enclosure host is a configured enclosure host.
4. Trigger a development run within the episode age limit of the fetch. Checks 3 and 4: the
   download log line shows status 200 and bytes under `MaxEnclosureBytes`, the candidate log
   shows a measured duration, and the record has `sha256` and `seconds`. The log line has no
   media type: a stored file shows that the answer was `audio/mpeg`, because the download stores
   a file only for a 200 answer of that type. As a second media-type check, read the MPEG audio
   header of the stored file on the board.
5. Record in the M3 exit record: the enclosure host class (same as the feed host or not, no
   name), the hop count, the bytes, `feed_seconds` and measured seconds, the sample rate and
   channels, the `SF_INFO.frames` cross-check and the decode time. 4 of 4 checks pass.

## 7. Gain measurement (FR-020, before the counted programmes)

Copy the downloaded episode from the board's `<state-root>/episodes/` into
`<workstation-state-root>` before its next retention sweep (after it airs in a scheduled programme, the
next retention sweep deletes it: the next preparation's podcast step or a director restart). Measure it:

```text
ffmpeg -hide_banner -nostats -i <workstation-state-root>/<sha256>.mp3 -af ebur128=peak=true -f null -
```

Take the integrated loudness `I` (LUFS). The podcast gain = round(−24.9 − I) dB (the speech level,
Internal lab measurement), capped at 0 dB when the file is already quieter. Set
`LabRadio__Playback__Gain__Podcast` in the board's untracked environment file and restart. Record
`I`, the true peak and the chosen gain in the M3 exit record as an Internal lab measurement; the
file stays untracked and is deleted after the measure.

## 8. Board check: three full programmes (SC-001, US6)

Let 3 scheduled programmes air (or 3 inside the on-air hours) at the room speaker. Expected per
programme: ident, news, the pairs link and 5 pairs, the podcast link and one whole NHK episode,
the sign-off; every as-run `ended` record at or before `hard_out_at` (3 of 3). Also record: the
episode plays at its own sample rate through `pw-play`; the podcast level sits near the speech
level; the link texts are spoken clearly (the show and publisher names); the episode file is
deleted at the next preparation after it aired.

## 9. nippon.com wording check (FR-033, SC-016; does not block M3 exit)

1. Collect: fetch nippon.com with the radio's fetch tool (the G3 fetch spike under `spikes/`,
   untracked; at least 720 min between fetches; robots.txt checked), keeping the bodies in
   `<workstation-state-root>`. Drop every item whose `item_id` is in the G3 development set of
   2026-12-13 and every hand-written or synthetic item. Repeat fetches until 20 new items exist;
   the first fetch near 2026-12-29 is expected to hold 20 (research.md R25). Record the count of
   new items per fetch.
2. Run: each of the 20 items through the frozen T prompt (SHA-256 checked against
   `src/LabRadio.Director.Host/Writer/writer-v2-title.txt`) on the GPU board's writer, then the
   gate built with nippon.com's source name and host, with the G3 measurement spike. Pin the spike
   files by SHA-256 in the gate record (rule 8.10).
3. Review sheet (state root, never committed): one row per item: `item_id`, gate verdict and
   rule, brief text, and for a passing brief three marks against the title: wrong subject,
   invented actor, changed tense.
4. Count: pass when at least 14 of 20 pass the gate and at most 1 passing brief has a mark.
   Record the counts and the result in the M3 exit record (no item text). On a pass, set the
   nippon.com `Enabled` to `true` in the board's untracked environment file; on a fail or
   fewer than 20 items, it stays `false` and the record states the count so far.

## 10. M3 exit record and process table (SC-015)

Write the M3 exit record under `docs/experiments/` (redacted, AGENTS.md 5.8): K4 (§3), K6 (§4),
the K5 M3 cases (§1), SC-014 (§6), the gain measurement (§7), SC-001 (§8), the wording check
result or count (§9), and the FR-004 decision when K4 failed. Fill the M3 row of the process table
in `docs/process-improvements.md`: sessions used against the plan of 2 (range 2–3), the late-task
share, and the escaped defects (3 of 3 fields; the session count sets no pass limit).
