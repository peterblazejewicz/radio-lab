# Quickstart: validate M0 (skeleton and speech agent)

Runnable checks for [spec.md](spec.md). Contracts: [contracts/](contracts/). Placeholders:
`<state-root>`, `<asset-root>`, `PORT`, `<token>`; real values live only in untracked files
(AGENTS.md 9.1–9.3). Commands run from the repository root.

## Prerequisites

- .NET SDK as pinned in `global.json`; `reuse` (reuse-tool 6.x, a developer tool).
- A container runtime for the standalone Aspire dashboard (tag pinned in `deploy/README.md`).
- For board checks: the director board with the USB speakerphone and PipeWire (no .NET SDK: the
  hosts are self-contained and the assets are copied from the workstation), and the deploy
  steps of `deploy/README.md`.
- `git config core.hooksPath .githooks` (leak check).

## 1. Fetch the assets (FR-027, SC-011)

```text
dotnet run tools/fetch-assets.cs -- --manifest deploy/assets.json --dest <asset-root>
```

Expected: exit 0; `<asset-root>/model/` holds `model.onnx`, `voices.bin`, `tokens.txt`,
`LICENSE`; `<asset-root>/espeak-ng-data/` matches the tree hash. Change one byte of a downloaded
archive in the download cache and run again: non-zero exit, nothing extracted. The fetch runs on
the workstation only; deploy copies `<asset-root>` to the board.

## 2. Build and test on the workstation (SC-007, SC-008)

```text
dotnet build -c Release
dotnet test -c Release
reuse lint
```

Expected: 0 warnings; all tests pass with no board, audio device or model server (the publish
check runs here too, trait `Category=Publish`); `reuse lint` reports compliance. The tests
include the GPL isolation check, the auth matrix (SC-004), the failure cases (SC-005), the
repeat-key test (SC-003) and the resource-attribute test.

## 3. Run both hosts locally

Start the dashboard with OTLP API-key auth (`deploy/README.md`). Set the keys of
[contracts/configuration.md](contracts/configuration.md) in an untracked environment file for
each host, then:

```text
dotnet run --project src/LabRadio.Speech.Host -c Release
dotnet run --project src/LabRadio.Director.Host -c Release
```

Expected: both hosts start; removing any required key in turn stops the host and logs the key
name (SC-010).

## 4. One `speak` call and one trace (SC-009)

On the workstation (no speaker needed), call the ident route; the speech and download steps run
and the player step fails with `sink_unavailable` on a machine without PipeWire:

```text
curl -s -X POST -H "Authorization: Bearer <token>" http://localhost:PORT/control/ident
```

Expected: the dashboard shows one trace from `POST /control/ident` through the `speak` call into
the speech host; the exported resource has only `service.*` and `telemetry.sdk.*` keys. Repeat
three times (3 of 3).

## 5. K3 (pronunciation front end) at M0 exit (SC-006)

```text
dotnet run tools/k3-run.cs -- --speech http://localhost:PORT --input <state-root>/k3/input --fixtures tests/fixtures/k3 --out <state-root>/k3/run1
```

Expected report: items with a word without phonemes = 0; longest two-sentence briefs synthesised
whole = 20 of 20; Japanese names recognisable = n of 20 (listening check, information); speaking
rate in words per minute (sets the writer word cap for M1); briefs per expansion class.

Expansion measure (record the fixture's SHA-256 first):

```text
dotnet test --project tests/LabRadio.Speech.Host.Tests -c Release -- --explicit only
```

Expected: the test passes and writes, per class, n of 3 expanded correctly and each misread item
to `<state-root>/k3/`. Each class with a misread is listed for a decision before the M1
specification starts. K3 runs again on the 20 counted G3 items before M1 closes.

## 6. Board checks (SC-001, SC-002, US2)

After the deploy steps of `deploy/README.md` (two user units, director after speech):

1. Exit check: 10 `speak` calls between the hosts on the board in a Release build: 10 of 10
   succeed (SC-002).
2. Ident: call `POST /control/ident` 10 times: 10 of 10 play whole with the first word audible
   (listening check, SC-001). Pick the voice (`LabRadio:Synthesis:Sid`) in the first run.
3. Sink check: unplug the speakerphone and call the route: outcome `failed`, reason
   `sink_unavailable`, and no audio on another sink (lab-radio §3.5 board check). The player
   asks for the sink by name (`LabRadio:Playback:Sink`, `pw-play --target` with
   `node.dont-reconnect`), so an absent sink ends the play instead of moving it to another sink.
4. Publish check on the board's copy: the speech host folder holds no `espeak-ng-data`.
5. Asset check on the board (SC-011): the speech host starts with the copied assets; change one
   byte of a copied file (for example `tokens.txt`): the speech host does not start and logs the
   file name; restore the file.

Record counts in the M0 experiment record under `docs/experiments/` (redacted, AGENTS.md 5.8).
