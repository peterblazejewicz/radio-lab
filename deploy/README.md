# Deploy

The real environment files are untracked and live outside the repository. `deploy/labradio.env.example`
lists every key; make one real copy per host (both-hosts group plus that host's group).
Names `deploy/labradio.env` and `deploy/.env` are ignored by git.

## 1. Dashboard (workstation)

```text
docker run --rm -d --name aspire-dashboard -p 18888:18888 -p 18889:18889 \
  -e DASHBOARD__OTLP__AUTHMODE=ApiKey -e DASHBOARD__OTLP__PRIMARYAPIKEY=<key> \
  mcr.microsoft.com/dotnet/aspire-dashboard:13.6.5
```

OTLP/gRPC listens on container port 18889. Hosts send the header `x-otlp-api-key=<key>`
(`OTEL_EXPORTER_OTLP_HEADERS`). The dashboard is a developer tool.

## 2. Assets (workstation only)

```text
dotnet run tools/fetch-assets.cs -- --manifest deploy/assets.json --dest <asset-root>
```

## 3. Publish

```text
dotnet publish src/LabRadio.Speech.Host -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/speech
dotnet publish src/LabRadio.Director.Host -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/director
```

## 4. Deploy (board)

1. Once: `loginctl enable-linger <session-user>`.
2. `systemctl --user stop labradio-director labradio-speech` (director first).
3. `rsync --delete` `<publish-root>/speech`, `<publish-root>/director` and `<asset-root>` (with `--exclude cache/`) to `<install-root>`.
   A copy that does not keep file modes (for example from Windows) needs `chmod +x` on
   `<install-root>/speech/LabRadio.Speech.Host` and `<install-root>/director/LabRadio.Director.Host`.
4. Copy `deploy/systemd/*.service` to the user unit folder (`%h/.config/systemd/user/`); set
   `<install-root>` and `<env-file>`. When a host's state root is on a separate volume, add a
   drop-in `<unit>.service.d/state-root.conf` with `[Unit]` and `RequiresMountsFor=<state-root>`
   to each unit, so the unit starts only after that volume is mounted.
5. `systemctl --user daemon-reload`.
6. `systemctl --user enable labradio-speech labradio-director` (start at boot; needs the linger of step 1).
7. `systemctl --user start labradio-speech labradio-director` (speech first).

A failed start-up check (a missing or invalid setting, a failed asset check) ends the host once
with exit code 78 (`EX_CONFIG`) and one error log line that names the key or the file. The units
do not restart on 78 (`RestartPreventExitStatus=78`). Fix the cause, then
`systemctl --user reset-failed <unit>` and start the unit again.

Required director setting: `LabRadio__Speech__SegmentLimit` (00:00:01–00:10:00); recommended value
00:01:00.

Durations of both hosts use `[d.]hh:mm:ss[.fff]`; fractions are valid (for example `00:00:00.5`). A bare
number, `hh:mm` or 24 hours and more without the day part (`36:00:00`, written `1.12:00:00`) stops start-up
with exit 78 naming the key, so check each host's env file before deploying this release (`0` becomes
`00:00:00`).

An item store that does not parse is renamed to `source/mainichi-en/items.json.bad-<UTC time>`
under the state root, with one error log line. The source refills the store at the next fetch
that returns the feed; the renamed file may be inspected and deleted.

A 403 or 451 from the feed host stops the source, and the stop survives restarts. `Select` then gets an
empty list, so news takes the last good bulletin or is omitted. To resume, stop the director, delete
`source/hosts/<feed-host>.json` under the state root and start the director. The file holds the whole fetch
state: the daily request count, the robots.txt cache, the validators, the feed floor and the backoff start
again, so the source may send up to the daily cap again on the same UTC day.

On the board, read the sink name with `wpctl inspect @DEFAULT_AUDIO_SINK@` (property `node.name`) and set `LabRadio__Playback__Sink` to it.

## 5. Model server (GPU board)

The writer calls a llama.cpp server (`LabRadio__Writer__BaseUrl`). Start it with:

```text
<llama-server> -m <model-root>/<model-file>.gguf --host <bind-address> --port PORT \
  --reasoning off --reasoning-format deepseek --n-predict <MaxOutputTokens> -np 1
```

- `<model-file>.gguf` equals `LabRadio__Writer__ModelFile`; the replay key holds it.
- `--n-predict` equals `LabRadio__Writer__MaxOutputTokens`: the server-side output cap. The
  request field is the second layer.
- `--reasoning off` sets thinking off for the whole server; `--reasoning-format deepseek` puts
  any thoughts in `reasoning_content`, which the writer treats as an error.
- `-np 1`: one slot, so each request has the full context.
- The API key comes from the server's environment, never from the command line; it equals
  `LabRadio__Writer__ApiKey`. `--help` names the environment variable of `--api-key`.

Confirm each flag with `--help` on the board's build first (M1 quickstart §3). If `--reasoning`
is missing, use `--chat-template-kwargs '{"enable_thinking":false}'` and run the render
comparison with it.

## 6. Board checks

M0 quickstart §6, checks 1, 4 and 5: exit check, publish check, asset check. Checks 2 (ident)
and 3 (sink) called the ident route, which M1 removed; the M1 board checks replace them.
Enabled check: `systemctl --user is-enabled labradio-speech labradio-director` prints `enabled` twice.
Risk closed (T068): `pw-play` could fall back to another sink when the speaker is absent; the
player call names the sink with `--target` and sets `node.dont-reconnect = true`, so an absent
sink exits non-zero and plays nothing.

## 7. M1 board checks

The M1 quickstart (`specs/002-first-bulletin/quickstart.md`) §3–§9 gives the commands. Record
each count in the M1 exit record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Model server flags | §3, `--help` on the GPU board | `--reasoning`, `--reasoning-format`, `--n-predict`, `-np`, `--api-key` listed |
| Model file | §3, `GET /v1/models` and `GET /props` | the file name equals `LabRadio__Writer__ModelFile`, 1 of 1; record the field |
| Thinking off | §3, `/apply-template` without and with `enable_thinking=false` | byte-identical renders, no `<\|think\|>` |
| Reasoning replies | §3, 10 writer calls | 0 of 10 replies with reasoning content |
| Output-token cap | §4, one request that asks for a long reply | `finish_reason` `length`, `completion_tokens` equal to `LabRadio__Writer__MaxOutputTokens` |
| Clock sync | §5, `timedatectl show --property=NTPSynchronized --value` | `yes`; the director log shows the sync check passed before the source and the scheduler started |
| Three programmes | §6, room speaker | 3 of 3 whole before the hard out; every writer call within 20 s; the first word of every entry after the first audible. On a miss, set `LabRadio__Playback__IdleGapLimit=00:00:00` and run the 3 again |
| Speakerphone unplugged during an entry | §7, development run | entry `failed`, `player_failed`, within its play limit; rest of the unit `skipped`, `unit_incomplete`; the sink probed at the probe interval; the next unit plays when the speakerphone is back; record whether `pw-play` exited non-zero or was ended by the margin |
| K3 re-run | §8, `tools/k3-run.cs` on the 20 counted G3 items | 0 words without phonemes; 20 of 20 briefs synthesised whole |
| Session re-estimate | §9 | recorded, 1 of 1 |
