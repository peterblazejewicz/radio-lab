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

After any other failure the unit starts again after 5 s, every time (`RestartSec=5`): the delay keeps
it below the default start limit of 5 starts in 10 s, after which it would stay down. A changed unit
file is copied as in step 4, then step 5 and a restart of the unit.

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

## 8. M2: Japanese pairs

Before the M2 build starts, set `LabRadio__Programme__PreparationLead=00:20:00` in the board's
untracked environment file. With 00:15:00 and the start values of the budgets, the M2 build stops at
start-up with exit 78 and names that key, because the lead must exceed the news, pairs and
running-order budgets together. The three new director keys are required (a missing one stops
start-up with exit 78); recommended values: `LabRadio__Programme__PairsBudget=00:02:00`,
`LabRadio__Programme__PairPause=00:00:03`, `LabRadio__Playback__Gain__Tatoeba=-9`.

### Import (workstation)

1. Download the exports from the official Tatoeba downloads page, at most once a week, and unpack
   them into `<import-state-root>/import/exports/`; on the workstation the import state root is a
   folder under the repository's `.experiments/` (AGENTS.md 5.8;
   `specs/003-japanese-pairs/quickstart.md` §2).
2. Set the `LabRadio__Import__*` keys of `deploy/labradio.env.example` in the workstation's
   environment, then run `dotnet run --project src/LabRadio.Pairs.Import -c Release`. The first
   run requests every clip with at least 8 s between requests and takes about 6 hours; a later
   run requests only clips it does not have. Ctrl+C stops it after the last finished clip; the
   next run continues from there.
3. Exit codes: 0 the run ended (failed clips are logged and tried by the next run); 69 the clip
   host answered 403 or 451, now or in an earlier run; 75 robots.txt is unreachable; 78 a setting
   or an input is missing or invalid, or FFmpeg does not run; 130 interrupted.
4. A 403 or 451 stop survives later runs. To resume, delete `import/fetch/<clip-host>.json` under
   the import state root; that file holds the whole fetch state (next request time, backoff and
   the stop).

### Copy to the director board

1. Check the free space on the board first; the clips take about half a gigabyte or less.
2. Copy the clips named in `<import-state-root>/pairs/pool.jsonl` from `<import-state-root>/audio/`
   into the director's `<state-root>/audio/`, skipping names that exist.
3. Then copy `<import-state-root>/pairs/pool.jsonl` to `<state-root>/pairs/pool.jsonl.tmp` and
   rename it to `pool.jsonl` on the board, so the director never reads a half-copied pool.

### M2 board checks

The M2 quickstart (`specs/003-japanese-pairs/quickstart.md`) §6–§9 gives the steps. Record each
count in the M2 exit record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Copy | §6 | every pool record's clip exists on the board; the space the clips use is recorded |
| Three programmes | §7, room speaker | ident, news, 5 pairs, sign-off, every entry ended before the hard out, 3 of 3; 15 of 15 Japanese clips `played`; at least 14 of 15 complete and clearly audible beside the English voice, 0 of 15 barely audible |
| Three development runs | §8 | 15 distinct `pair_id`s over the 3 running orders |
| Speech level | §9, workstation | one speech WAV measures inside the recorded speech range |

## 9. M3: feed list

The M3 director reads its feeds from the feed list `LabRadio__Feeds__<n>__*` of
`deploy/labradio.env.example`. `LabRadio__Feed__Url` and `LabRadio__Feed__MaxItemAge` are removed: a
set old key stops start-up with exit 78 and one log line that names its feed list key, also on a cold
boot, so the director does not run until the file is fixed.

Before the first M3 start:

1. Stop the director and keep a copy of the board's M2 environment file outside the repository, for a
   rollback.
2. Rewrite the board's untracked environment file to the feed list: entry 0 takes the old
   `LabRadio__Feed__Url` value as `LabRadio__Feeds__0__Url` and the old `LabRadio__Feed__MaxItemAge`
   value as `LabRadio__Feeds__0__MaxItemAge`, and keeps the id `mainichi-en`, so the stored items and the
   fetch state stay valid. Remove both old keys. Add the other feed list entries and the new keys of
   the sample.
3. Deploy the M3 build (section 4) and start the units.

Rollback to M2: stop the units, deploy the M2 build and restore the kept M2 environment file with it.
The M2 build needs the old keys, and the M3 build stops when they are set, so one file cannot serve
both builds.

### M3 settings and checks

- Set `LabRadio__Programme__RunningOrderBudget=00:05:00` in the board's untracked environment file.
  With `LabRadio__Programme__PreparationLead` it must satisfy the rule of the sample: the lead is greater
  than the news budget plus the larger of the pairs budget and the podcast budget, plus the running-order
  budget (from M5 also plus the last-good-bulletin budget, section 11); otherwise start-up ends with
  exit 78 and names the keys.
- The podcast feed's enclosure host, `LabRadio__Feeds__2__EnclosureHosts__0`, is required at start-up: a
  missing value ends start-up with exit 78. Start with the feed's own host. If the first feed read skips
  the item as `host_not_configured` (M3 quickstart §6 step 1), set the host that the log names as the bare
  lower-case host name and restart; the next programme day's fetch stores the episode.
- The director needs libsndfile (`libsndfile.so.1`) on the board; it measures the episode, and it is also
  the `pw-play` dependency. Check the director start-up log: `Episode meter SndfileEpisodeMeter
  (libsndfile.so.1) available.` A warning line `... not available: the podcast is omitted,
  episode_unreadable, before any request` means the library is missing; install it and restart.
- An episode store that does not parse (`source/<podcast feed id>/episodes.json` under the state root) is
  not renamed aside, unlike the item store: the file holds the marks that keep each URL requested once. The
  director logs an error line on each read of the store, and the podcast stops (`no_episode`) until the
  file is repaired by hand; the news and the pairs go on. Repair the JSON in place, keeping every record,
  and restart.
- Podcast gain: after the first episode downloads, measure its loudness and set
  `LabRadio__Playback__Gain__Podcast` from the measured loudness as M3 quickstart §7 says,
  then restart before the counted programmes.
- The second news feed's `LabRadio__Feeds__1__Enabled` stays `false` in the environment file. It changes
  to `true` only as a deploy value, after the nippon.com wording check passes (M3 quickstart §9).

## 10. M4: MCP controls and LAN page

### Where real fetches run

Real fetches of the radio's feeds and enclosures run on the director board only, so its per-host
fetch state is the one record of the fetch etiquette. Workstation runs of the director use replays
and hand-written fixtures and point no feed key at a real feed. The Tatoeba import stays a
workstation tool (section 8).

### M4 settings

Add the M4 keys of `deploy/labradio.env.example` to the director board's untracked environment
file: `LabRadio__LanPage__Token`, `LabRadio__LanPage__CookieLifetime`,
`LabRadio__LanPage__SignInAttempts`, `LabRadio__LanPage__SignInWindow`,
`LabRadio__Mcp__HistoryMaxPageSize` and `LabRadio__Playback__SinkControlTimeout`. A missing or invalid
value ends start-up with exit 78 and one log line that names the key.

- The LAN page token is a new secret of at least 32 characters, never the control token: a LAN page
  token equal to `LabRadio__ControlToken` ends start-up with exit 78. The control token stays the MCP
  credential; the page token only signs a browser in.
- `keys/` under the state root holds the keys of the sign-in cookies. It stays in the state root, is not
  encrypted, and anyone who can read the state root can make a valid cookie for the page. Deleting
  `keys/` ends every sign-in cookie; each browser signs in again.

### Bind list

Without `LabRadio__Director__BindAddresses__<n>` the director listens on loopback only. On the board,
set entry 0 to the board's LAN address (an IP literal, not loopback, not `0.0.0.0` or `::`, not multicast,
not repeated; more entries `__1`, `__2`, ... with no gap). An invalid value ends start-up with exit 78 and names the key. A valid
address that the machine does not have makes start-up fail with an exception, not exit 78; the unit then
restarts by its restart policy, so a wrong address shows as repeated restarts in the journal.

Bind-address check after start: list the listening TCP sockets on the board (`ss -ltn`). The director's
`LabRadio__Port` is on loopback and on each listed address, and on no other address; the speech host's
port is on loopback only. From the workstation, `POST /mcp` with no `Authorization` header to the
director's LAN address gets 401.

### Mute and the default audio sink

`pw-play` plays to the sink named by `LabRadio__Playback__Sink`, but `mute` and `unmute` act on the
default audio sink. The configured sink must therefore be the default audio sink: check that the
`node.name` of `wpctl inspect @DEFAULT_AUDIO_SINK@` equals `LabRadio__Playback__Sink` after each deploy and
after each reconnect of the USB speakerphone. If another sink becomes the default, `mute` replies `muted`
while the room speaker keeps playing.

Replug check (M4 board check, outside the counted calls): unplug the USB speakerphone and plug it back,
then check whether the configured sink is still the default audio sink. Do not correct the default first:
a default that changed after the replug is itself a finding. Record the result, then call `mute` and
`unmute` once each during an entry, in that state, and listen. If the default changed or the room speaker
keeps playing after `mute`, record it as a finding for the milestone review: mute must then act on the
configured sink, not on the default one. Only after the record, set the default back for the other checks.

## 11. M5: resume and news routing

### Before the update

- Add the new required key `LabRadio__Programme__LastGoodBudget=<duration>` (00:00:01–00:01:00; start
  value 00:00:10) to the director board's untracked environment file, and check the lead rule with its
  value: `LabRadio__Programme__PreparationLead` is greater than the news budget plus this budget plus the
  larger of the pairs budget and the podcast budget, plus the running-order budget. A missing or invalid
  value, or a broken rule, ends start-up with exit 78.
- Check the environment file of both hosts, and the workstation's environment of the import: M5 refuses
  these values at start-up, and M4 accepted them.

| Refused | Where | Example |
|---|---|---|
| a whole number that is not digits only | counts, sizes and ports; a gain such as `-9` stays valid | `+64` |
| a list index other than 0, 1, 2 and so on, with no leading zero | every list key | `LabRadio__Director__BindAddresses__00` |
| a speech host base URL with a path | director: `LabRadio__Speech__BaseUrl`; speech host: `LabRadio__PublicBaseUrl` | `http://speech.example:PORT/radio` |
| an import state root without write permission | `LabRadio__Import__StateRoot` | a read-only folder |

- M5 changes the restart delay: replace the unit files as section 4 says.

### Deploy and rollback

- Deploy outside the time from the preparation lead to the sign-off. A stop during a preparation uses
  one of its five starts, and a changed build starts that preparation from the beginning; a stop on air
  cuts the entry under way.
- Change `LabRadio__Programme__TimeZone`, `SlotTime`, `OnAirStart` or `OnAirEnd` only when no preparation
  is unfinished: `checkpoints/` under the state root then has no folder of the day.
- Before the update, keep a copy of the installed builds and unit files: `rsync --delete` replaces them.
- Roll back to M4 only after the day's hard out: an M4 build can play a cut entry again that day. Deploy
  the M4 builds and unit files as section 4 says; the environment files can stay.

### Checkpoints

The director writes `checkpoints/<programme_id>/` under the state root during a preparation, and deletes
it when the preparation has its result, before a run from the beginning, and at start-up when it can no
longer be resumed. You may delete `checkpoints/` while the director is stopped: an unfinished preparation
then starts from the beginning.
