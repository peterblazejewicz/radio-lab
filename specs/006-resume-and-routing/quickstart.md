# Quickstart: validate M5 (resume and routing)

Runnable checks for [spec.md](spec.md). Contracts: [contracts/](contracts/). Placeholders:
`<state-root>`, `<programme_id>`, `<sample-file>`, `<kill time>`, `<spec-commit>`; real values live
only in untracked files or the shell environment (AGENTS.md 9.1–9.3). Lab times are UTC. Commands
run from the repository root, those of §4 and §5 on the director board.

## Prerequisites

- The M1 to M4 prerequisites
  ([../005-mcp-station-controls/quickstart.md](../005-mcp-station-controls/quickstart.md)).
- The new key of [contracts/configuration.md](contracts/configuration.md) in the director's
  untracked environment file, and the lead rule checked with its value (not when US3, news routing,
  is cut).

## 1. Delivery gate

```text
bash scripts/verify.sh
```

Expected: the Release build with 0 warnings (format verify included), every test passing with no
board, audio device, model server or network, and `reuse lint` clean. Counted: SC-001 (K5, hard out
and as-run) 16, SC-002 (record cases) 12, SC-003 (K4, kill and resume) 5, SC-004 (resume cases) 22,
SC-005 (steps run twice) 5, SC-006 (routing) 7, SC-007 (episode store) 9, SC-008 (podcast candidate)
15, SC-010 (rules and exceptions) 9.

SC-009 (refactors): each changed expectation of an M0 to M4 test belongs to a requirement that names
it. The list to compare with the diff is in [plan.md](plan.md) ("Changed expectations"):

```text
git diff <spec-commit>..HEAD --stat -- tests/
```

## 2. Test filters per user story

```text
dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Playout.CrashRestartTests"
```

| Story | Classes (`--filter-class`, wildcards allowed) | Counted |
|---|---|---|
| Foundational | `LabRadio.Tests.Playout.ProgrammeEndTests`, `LabRadio.Tests.Playout.Mute*`, `LabRadio.Tests.Station.*` | SC-002 cases 4–6 |
| US1 crash on air | `LabRadio.Tests.Playout.CrashRestartTests` | SC-001 (case 1 from US2 on) |
| US1 records | `LabRadio.Tests.Playout.StartedRecordTests`, `LabRadio.Tests.Playout.Mute*`, `LabRadio.Tests.Mcp.*`, `LabRadio.Tests.LanPage.PageStateTests`, `LabRadio.Tests.Contracts.CompatibilityTests` | SC-002 cases 1–3, 7–12 |
| US2 kill and resume | `LabRadio.Tests.Programme.KillAndResumeTests`, `LabRadio.Tests.Programme.CheckpointStoreTests` | SC-003, SC-004 case 21, the process kill |
| US2 resume | `LabRadio.Tests.Programme.ResumeTests`, `LabRadio.Tests.Programme.PreparationRunnerTests`, `LabRadio.Tests.Programme.PreparationCounterTests` | SC-004, SC-005, SC-010 cases of FR-023 (exception, host stop) |
| US3 news routing | `LabRadio.Tests.Workflow.NewsRoutingTests`, `LabRadio.Tests.Director.ProgrammeSettingsTests` | SC-006 |
| Podcast wording | `LabRadio.Tests.Source.EpisodeStoreTests`, `LabRadio.Tests.Podcast.EpisodeChoiceTests`, `LabRadio.Tests.Workflow.PodcastCandidateExecutorTests` | SC-007, SC-008 |
| Rules | the test files of [refactor-map.md](refactor-map.md) ("Tests of SC-010") | SC-010 |

## 3. Workstation run (optional, replays only)

Start the director against a workstation state root with the speech host and the replay settings of
M3 and a slot time inside the preparation lead. End its process while `<state-root>/checkpoints/`
holds a file of the programme and `<state-root>/running-orders/` does not, then start it again.
Expected: one log line of the resume, one `RunningOrder`, no checkpoint folder left, and in the
trace view a second `prepare_programme` with the same `programme_id` and no `Select` step.

## 4. Board: kill during a preparation (SC-011 part 1, M5 exit)

Only a scheduled programme resumes, so this check needs the day's slot. The kill must leave the lead
and the minimum length before the hard out.

1. Start the player sample of §5 step 1 and keep it running until the sign-off.
2. When the preparation has written its first checkpoint, kill the main process of the unit:

```text
until ls <state-root>/checkpoints/<programme_id>/*.json >/dev/null 2>&1; do sleep 1; done
date -u +%FT%TZ
kill -KILL "$(systemctl --user show -p MainPID --value labradio-director)"
```

3. Let systemd restart the unit; start nothing by hand.

| Measure | Command | Pass |
|---|---|---|
| Restarted by the unit | `systemctl --user show -p NRestarts,MainPID labradio-director` | `NRestarts` one higher, another process id |
| Resumed once | `journalctl --user -u labradio-director --since <kill time>`, the resume line | 1 line with `<programme_id>` |
| Counter | `cat <state-root>/programmes/<programme_id>.preparation.json` | `starts` 2 |
| Checkpoints gone | `ls <state-root>/checkpoints/` | no folder `<programme_id>` |
| Programme aired | as §5: per-entry counts and players | the passes of §5, with 0 `interrupted` |

## 5. Board: kill during a content entry and during the ident (SC-011 parts 2 and 3, M5 exit)

A scheduled programme or a development run (trigger:
[../004-podcast-full-programme/quickstart.md](../004-podcast-full-programme/quickstart.md)).

1. Before the start, sample the player processes each second in a second shell, into a file outside
   the state root:

```text
while sleep 1; do
  now=$(date -u +%FT%TZ)
  for p in $(pgrep -x pw-play); do
    echo "$now $p $(tr '\0' '\n' < /proc/$p/cmdline | tail -n 1 | xargs -r basename)"
  done
done >> <sample-file>
```

2. Part 2: when a news item, a pair sentence or the episode has its `started` record, note the entry
   index and the time, and kill the main process as in §4 step 2. Part 3, in another programme: kill
   it when the ident has its `started` record, before its `ended` record.
3. Let systemd restart the unit; wait for the sign-off.

Counts from the as-run log:

```text
run() { grep '"programme_id":"<programme_id>"' <state-root>/as-run/as-run.jsonl; }
content_starts() {
  grep -oE '"entry_index":[0-9]+,"event":"started","kind":"(news_item|pair_japanese|pair_english|episode)"'
}
```

| Measure | Command | Pass |
|---|---|---|
| `started` records per content entry | `run \| content_starts \| sort \| uniq -d` | no output: at most 1 per content entry; without `uniq -d` at least one line |
| `ended` records per entry | `run \| grep -o '"entry_index":[0-9]*,"event":"ended"' \| sort \| uniq -d` | no output, and one line per entry of the running order without `uniq -d` |
| The cut entry, part 2 | `run \| grep -c '"outcome":"interrupted"'` | 1, the noted index |
| The ident, part 3 | `run \| grep '"kind":"ident"'` | 2 `started` lines, then one `ended` line with `played`; 0 `interrupted` in the programme |
| Restart delay | `systemctl --user show -p RestartUSec -p StartLimitIntervalUSec -p StartLimitBurst labradio-director labradio-speech` | `RestartUSec=5s` twice; a start limit that 5 s between two starts does not reach |
| To the sign-off | `run \| grep '"kind":"sign_off"'` | an `ended` line with `played` |
| Skipped entries | the indexes with `"outcome":"skipped"` | none of them has a `started` line |
| Player starts per content entry | the player sample: process ids per audio file, `lead-in-*` files left out | at most 1 process id per file; in part 3 the file of the ident has at most 2 |
| One player at a time | the player sample: lines per second | at most 1, also between the kill and the restart |

The sample misses a player that lives less than one second; the `started` records count those. The
probe of the sink plays a `lead-in-*` file and is no entry. A second player between the kill and the
restart means that the unit did not end the old one: the check fails.

## 6. M5 exit record

The exit record under `docs/experiments/` holds, with no host detail (AGENTS.md 3, 10):

- the results of §4 and §5: kill times in UTC, the entry index, each measure and its pass;
- 3 of 3 named refactors and 7 of 7 groups, done or carried (SC-009);
- the contingency-cut decision (US3, news routing);
- the topics of the M4 review that stay open ([spec.md](spec.md), "Assumptions").

`docs/process-improvements.md` gets the M5 column of the process table: sessions used against the
plan of 2 (range 2–3), the late-task share and the escaped defects: 3 of 3 fields (SC-012).
