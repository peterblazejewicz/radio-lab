# Quickstart: validate M1 (first bulletin)

Runnable checks for [spec.md](spec.md). Contracts: [contracts/](contracts/). Placeholders:
`<state-root>`, `PORT`, `<token>`, `<writer-api-key>`, `http://gpu-board.example:PORT`; real
values live only in untracked files (AGENTS.md 9.1–9.3). Commands run from the repository root.

## Prerequisites

- The M0 prerequisites ([../001-skeleton-speech-agent/quickstart.md](../001-skeleton-speech-agent/quickstart.md)).
- The keys of [contracts/configuration.md](contracts/configuration.md) in the untracked
  environment file of the director host.
- For board checks: both hosts deployed on the director board (`deploy/README.md`), the model
  server on the GPU board started with the flags of contracts/configuration.md, the 20 counted G3
  items in `<state-root>/k3/input` (never committed).

## 1. Build and test on the workstation (SC-002 to SC-010, SC-014, SC-016 to SC-019)

```text
dotnet build -c Release
dotnet test -c Release
reuse lint
```

Expected: 0 warnings; every test passes with no board, audio device or model server. The run
includes the K5 cases (SC-002, 4 of 4), the gate cases (SC-003), the cap (SC-004), the failure
cases (SC-005, 3 runs each), the etiquette cases (SC-006, 14 of 14), the last good bulletin
(SC-007, 3 of 3), the clock cases (SC-008, 6 of 6), replay (SC-009), restart cases (SC-010,
4 of 4), the source and writer-input cases (SC-016), the running-order and start-up
cases (SC-017, 9 of 9), trigger, telemetry and storage (SC-018, 11 of 11) and the outcome cases
(SC-019, 20 of 20), the reasoning fixture (FR-044) and the fold test with ICU.

## 2. Replay run of one programme on the workstation (US1, US5, SC-009)

Hosts: the speech host as in M0; the director with `LabRadio__Writer__Mode=replay`, the
time zone and on-air window set so that now is inside the window, and a state root that holds a
hand-written item store and a replay corpus from an earlier live run (or written by the
explicit test of `tests/LabRadio.Tests/EndToEnd/ReplaySeedTests.cs`). The source service runs in
every writer mode, so a replay run against the real feed URL fetches and merges live items,
which lead `Select`'s list and drop as replay misses: set `LabRadio__Feed__Url` to an https URL
in the documentation domain (for example `https://mainichi.example/rss`, the form of
`TestGate.FeedHost`, so the gate's bound host names match a live run). robots.txt is then
unreachable, no feed request is sent and the hand-written item store stays as it is. On a non-Linux workstation the player plays nothing (M0 no-player provider) and the
clock-sync check is not run.

```text
dotnet run --project src/LabRadio.Director.Host -c Release
curl -s -X POST -H "Authorization: Bearer <token>" http://localhost:PORT/control/prepare
```

Expected: 202 with a development `programme_id` (`<day>.1`); a second call before the programme
ends gives 409 `busy`; `<state-root>/running-orders/<day>.1.json` holds the ident, the first news
unit, one unit per further item and the sign-off; `gate/gate-results.jsonl` holds one row per
gated item with the `programme_id`; the dashboard shows one `prepare_programme` trace with the
workflow, writer and `speak` spans. Without a sink the readiness probe fails and is retried until
no content unit fits, so use short workstation budgets that still pass the cross-checks of
contracts/configuration.md, and an `OnAirEnd` that
leaves just more than `PreparationLead` + `MinimumLength` after now: the run passes the
`missed_slot` check and the programme ends a few minutes later with one programme-level record,
`sink_unavailable`. Run it again on the same items and corpus: equal briefs, `GateResult`s
and running-order entries (SC-009). Remove one record from the corpus: the item drops as a writer
error and no request leaves the host.

When the day's slot minus `PreparationLead` is already past at host start and the day's
programme is not terminal, the scheduler prepares the day's programme (or records `missed_slot`)
first and holds the programme gate, so a trigger then gets 409 `busy`: set `SlotTime` later than
now + `PreparationLead`, or use a day whose programme is terminal.

## 3. Board checks: model server (US6 scenarios 1 and 5, SC-011)

On the GPU board, check the flags exist in the server's build:

```text
<llama-server> --help
```

Expected: `--reasoning`, `--reasoning-format`, `--n-predict`, `-np`, `--api-key` listed. Then from the
director board (bearer key from the untracked file):

```text
curl -s -H "Authorization: Bearer <writer-api-key>" http://gpu-board.example:PORT/v1/models
curl -s -H "Authorization: Bearer <writer-api-key>" http://gpu-board.example:PORT/props
curl -s -H "Authorization: Bearer <writer-api-key>" -d @render-plain.json http://gpu-board.example:PORT/apply-template
curl -s -H "Authorization: Bearer <writer-api-key>" -d @render-kwargs.json http://gpu-board.example:PORT/apply-template
```

`render-plain.json` holds the writer's two messages for a synthetic title; `render-kwargs.json`
the same plus `"chat_template_kwargs":{"enable_thinking":false}` (kept in the state root).
Expected: the loaded model's file name equals `LabRadio:Writer:ModelFile` (1 of 1; record which
field carries it); the two renders are byte-identical and hold no `<|think|>`. Then 10 writer
calls (a development run, or 10 calls from a test harness against the board): 0 of 10 replies
carry reasoning content.

## 4. Board check: output-token cap (FR-009)

Send one chat request with the writer's settings and a user message that asks for a long text
(a synthetic request, not a feed item). Expected: `finish_reason` `length` and
`usage.completion_tokens` equal to `LabRadio:Writer:MaxOutputTokens`. If the reply is longer, the
server flag is missing: fix the deploy before the programmes.

## 5. Board check: clock sync (FR-036)

```text
timedatectl show --property=NTPSynchronized --value
```

Expected: `yes` on the director board; the director log shows the sync check passed before the
source and the scheduler started.

## 6. Board check: three programmes (US6 scenario 4, SC-001, SC-013, SC-015)

Let 3 scheduled programmes air (or development runs inside the on-air hours). Listen at the room
speaker.

Expected per programme: ident, date line, "From The Mainichi.", the further items and the
sign-off, all before `hard_out_at` (3 of 3); every writer call within 20 s (trace durations);
the first word of every entry after the first is audible (every entry counted). On a miss: set
`LabRadio__Playback__IdleGapLimit=00:00:00` and run the 3 programmes again.

## 7. Board check: speakerphone unplugged during an entry (FR-029, spec assumption)

Start a development run; unplug the speakerphone during a news item.

Expected: the entry is recorded `failed`, `player_failed`, within its play limit (lead-in when
played before it + its seconds + the play margin);
the rest of its unit `skipped`, `unit_incomplete`; playout probes the sink at the probe interval;
with the speakerphone back before the hard out, the next unit plays. Record whether `pw-play`
exited non-zero or was ended by the margin.

## 8. K3 re-run on the 20 counted G3 items (US6 scenario 3, SC-012)

```text
dotnet run tools/k3-run.cs -- --speech http://localhost:PORT --input <state-root>/k3/input --fixtures tests/fixtures/k3 --out <state-root>/k3/m1
```

Expected: 0 items with a word without phonemes; 20 of 20 two-sentence briefs synthesised whole.

## 9. Session re-estimate (US6 scenario 6, SC-011)

Count the M1 sessions and re-estimate the remaining milestones once (lab-radio §3.1 "Effort",
§8).

Record every count of sections 3–9 in the M1 exit record under `docs/experiments/` (redacted,
AGENTS.md 5.8).
