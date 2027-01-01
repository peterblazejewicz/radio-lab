# Deploy

The real environment files are untracked and live outside the repository. `deploy/labradio.env.example`
lists every key; make one real copy per host (all-hosts group plus that host's group; the writer
host's copy leaves out `LabRadio__StateRoot`, section 12). The display program is not a host: its file
holds only its own block (section 14). The audio output agent has a file of its own (section 17), and
the NPU server one with its key only (section 15).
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
2. From M11 pause the broadcast first (section 17, "Pause").
   `systemctl --user stop labradio-director labradio-speech` (director first).
3. `rsync --delete` `<publish-root>/speech`, `<publish-root>/director` and `<asset-root>` (with `--exclude cache/`) to `<install-root>`.
   A copy that does not keep file modes (for example from Windows) needs `chmod +x` on
   `<install-root>/speech/LabRadio.Speech.Host` and `<install-root>/director/LabRadio.Director.Host`.
4. Copy `deploy/systemd/labradio-director.service` and `deploy/systemd/labradio-speech.service` to the
   user unit folder (`%h/.config/systemd/user/`; the writer host's unit is a system unit, section 12); set
   `<install-root>` and `<env-file>`. When a host's state root is on a separate volume, add a
   drop-in `<unit>.service.d/state-root.conf` with `[Unit]` and `RequiresMountsFor=<state-root>`
   to each unit, so the unit starts only after that volume is mounted.
5. `systemctl --user daemon-reload`.
6. `systemctl --user enable labradio-speech labradio-director` (start at boot; needs the linger of step 1).
7. `systemctl --user start labradio-speech labradio-director` (speech first); then resume.

A failed start-up check (a missing or invalid setting, a failed asset check) ends the host once
with exit code 78 (`EX_CONFIG`) and one error log line that names the key or the file. The units
do not restart on 78 (`RestartPreventExitStatus=78`). Fix the cause, then
`systemctl --user reset-failed <unit>` and start the unit again.

After any other failure the unit starts again after 5 s, every time (`RestartSec=5`): the delay keeps
it below the default start limit of 5 starts in 10 s, after which it would stay down. A changed unit
file is copied as in step 4, then step 5 and a restart of the unit.

Required director setting: `LabRadio__Speech__SegmentLimit` (00:00:01–00:10:00); recommended value
00:01:00.

Durations of all hosts use `[d.]hh:mm:ss[.fff]`; fractions are valid (for example `00:00:00.5`). A bare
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
again, so the source may send up to the daily cap again on the same UTC day. From M9 a host can serve several feeds and audio (section 15, "Stops").

On the board, read the sink name with `wpctl inspect @DEFAULT_AUDIO_SINK@` (property `node.name`) and set `LabRadio__Playback__Sink` to it.

## 5. Model server (GPU board)

Section 15 has the model server of the director board.

The writer host calls a llama.cpp server (`LabRadio__Model__BaseUrl`). Start it with:

```text
<llama-server> -m <model-root>/<model-file>.gguf --host <bind-address> --port PORT \
  --reasoning off --reasoning-format deepseek --n-predict <MaxOutputTokens> -np 1 --no-cache-prompt
```

- `<bind-address>` is a loopback address while the writer host runs on the same board. With the writer
  host on the director board it is the GPU board's LAN address (section 12).
- `<model-file>.gguf` equals `LabRadio__Model__File`; the replay key holds it.
- `--n-predict` equals `LabRadio__Model__MaxOutputTokens`: the server-side output cap. The
  request field is the second layer.
- `--reasoning off` sets thinking off for the whole server; `--reasoning-format deepseek` puts
  any thoughts in `reasoning_content`, which the writer treats as an error (for `translate`: as no text).
- `-np 1`: one slot, so each request has the full context.
- `--no-cache-prompt` (from M9): with the prompt cache, answers at temperature 0 can change between runs. With the flag 10 of
  10 `write` calls took at most 1.6 s (Internal lab measurement).
- The API key comes from the server's environment, never from the command line; it equals
  `LabRadio__Model__ApiKey`. `--help` names the environment variable of `--api-key`.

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
| Model file | §3, `GET /v1/models` and `GET /props` | the file name equals `LabRadio__Model__File`, 1 of 1; record the field |
| Thinking off | §3, `/apply-template` without and with `enable_thinking=false` | byte-identical renders, no `<\|think\|>` |
| Reasoning replies | §3, 10 writer calls | 0 of 10 replies with reasoning content |
| Output-token cap | §4, one request that asks for a long reply | `finish_reason` `length`, `completion_tokens` equal to `LabRadio__Model__MaxOutputTokens` |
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
   next run continues from there. Every hop of a redirect is checked against robots.txt.
3. Exit codes: 0 the run ended (failed clips are logged and tried by the next run); 69 the clip
   host answered 403 or 451, now or in an earlier run; 75 robots.txt is unreachable; 78 a setting
   or an input is missing or invalid, or FFmpeg does not run; 130 interrupted.
4. A 403 or 451 stop survives later runs. To resume, delete `import/fetch/<clip-host>.json` under
   the import state root; that file holds the whole fetch state (next request time, backoff and
   the stop).

### Copy to the director board

The director is stopped while the files are copied: its clean-up removes an audio file that no pool names and that
was not used for 30 days, and a new clip can have an older write time.

1. Check the free space on the board first; the clips take about half a gigabyte or less.
2. Pause the broadcast (section 17, "Pause"), then `systemctl --user stop labradio-director`.
3. Copy the clips named in `<import-state-root>/pairs/pool.jsonl` from `<import-state-root>/audio/`
   into the director's `<state-root>/audio/`, skipping names that exist.
4. When the pool has readings (from M8, section 14), copy the notice of their dictionary before the pool:
   `<import-state-root>/pairs/readings-notice.txt` to `<state-root>/pairs/readings-notice.txt.tmp`, then rename it
   to `readings-notice.txt`.
5. Then copy `<import-state-root>/pairs/pool.jsonl` to `<state-root>/pairs/pool.jsonl.tmp` and
   rename it to `pool.jsonl` on the board, so the director never reads a half-copied pool.
6. `systemctl --user start labradio-director`, then resume.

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
  the item as `host_not_configured` (M3 quickstart §6 step 1), set the host of the enclosure URLs in the feed as
  the bare lower-case host name (from M9 the log gives only the check and the number of items) and restart; the next fetch of the show stores the episode.
- The director needs libsndfile (`libsndfile.so.1`) on the board; it measures the episode, and it is also
  the `pw-play` dependency. Check the director start-up log: `Episode meter SndfileEpisodeMeter
  (libsndfile.so.1) available.` A warning line `... not available: the podcast is omitted,
  episode_unreadable, before any request` means the library is missing; install it and restart.
- An episode store that does not parse (`source/<podcast feed id>/episodes.json` under the state root) is
  not renamed aside, unlike the item store: the file holds the marks that keep each URL requested once. The
  director logs an error line on each read of the store, and the podcast stops (`no_episode`; from M9
  only that show, `store_unreadable`) until the file is repaired by hand; the news and the pairs go on. Repair the JSON in place, keeping every record,
  and restart.
- Podcast gain: after the first episode downloads, measure its loudness and set
  `LabRadio__Playback__Gain__Podcast` from the measured loudness as M3 quickstart §7 says,
  then restart before the counted programmes.
- The second news feed's `LabRadio__Feeds__1__Enabled` stays `false` in the environment file. It changes
  to `true` only as a deploy value, after the nippon.com wording check passes (M3 quickstart §9).

## 10. M4: LAN page

M11 removed the MCP server and the mute of the director: section 17 has the status route and the audio output agent.

### Where real fetches run

Real fetches of the radio's feeds and enclosures run on the director board only, so its per-host
fetch state is the one record of the fetch etiquette. Workstation runs of the director use replays
and hand-written fixtures and point no feed key at a real feed. The Tatoeba import stays a
workstation tool (section 8).

### M4 settings

Add the M4 keys of `deploy/labradio.env.example` to the director board's untracked environment
file: `LabRadio__LanPage__Token`, `LabRadio__LanPage__CookieLifetime`,
`LabRadio__LanPage__SignInAttempts` and `LabRadio__LanPage__SignInWindow`. A missing or invalid
value ends start-up with exit 78 and one log line that names the key. The builds M4 to M10 also need
`LabRadio__Mcp__HistoryMaxPageSize` and `LabRadio__Playback__SinkControlTimeout`.

- The LAN page token is a new secret of at least 32 characters, never the control token: a LAN page
  token equal to `LabRadio__ControlToken` ends start-up with exit 78. The control token stays the credential
  of the control routes; the page token only signs a browser in.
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
port is on loopback only. From the workstation, `GET /control/status` to the director's LAN address gets
401 with no `Authorization` header.

### Default audio sink

`pw-play` plays to the sink named by `LabRadio__Playback__Sink`. The audio output agent (section 17) changes that sink
only while it is the default audio sink. While another sink is the default one, or the sink is absent or cannot be read,
`mute`, `unmute` and `set_level` answer `device_not_connected` and change nothing, `state` says `"connected":false`, and
the touch display has no button. The radio plays on.

Check that the `node.name` of `wpctl inspect @DEFAULT_AUDIO_SINK@` equals `LabRadio__Playback__Sink` after each
deploy, after each reboot and after each reconnect of the USB speakerphone or of the touch display, which can be a
sound device too. If it differs, `wpctl status` lists the sinks with their ids; `wpctl set-default <id>` sets the
default. Then read it again.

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

- Pause the broadcast before a deploy or a rollback, and resume it after (section 17, "Pause"). A build older
  than M11 has no pause: wait until nothing is prepared or on air. A stop during a preparation uses
  one of its five starts, and a changed build starts that preparation from the beginning; a stop on air
  cuts the entry under way.
- Change `LabRadio__Programme__TimeZone`, `OnAirStart`, `OnAirEnd` or the timetable only when no preparation
  is unfinished: `checkpoints/` under the state root then has no folder of the day.
- Before the update, keep a copy of the installed builds and unit files: `rsync --delete` replaces them.
- Roll back to M4 only after the day's hard out: an M4 build can play a cut entry again that day. Deploy
  the M4 builds and unit files as section 4 says; the environment files can stay.

### Checkpoints

The director writes `checkpoints/<programme_id>/` under the state root during a preparation, and deletes
it when the preparation has its result, before a run from the beginning, and at start-up when it can no
longer be resumed. You may delete `checkpoints/` while the director is stopped: an unfinished preparation
then starts from the beginning.

## 12. M6: writer host

The writer host takes the prompt, the model call and the replay corpus from the director. It runs on the
GPU board as a system unit (`deploy/systemd/labradio-writer.service`); the director calls it over the LAN. For the Japanese
headlines of M9 a second instance runs on the director board (section 15).
Deploy and roll back in a pause of the broadcast (section 11).

### Publish and copy

```text
dotnet publish src/LabRadio.Writer.Host -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/writer
```

Copy `<publish-root>/writer` to `<install-root>/writer` on the GPU board with `rsync --delete`. A copy
that does not keep file modes needs `chmod +x` on `<install-root>/writer/LabRadio.Writer.Host`.
The self-contained build needs the ICU library of the operating system on the GPU board.
The unit runs as a dynamic user: `<install-root>` is readable by every user and is outside home folders.

### Install

The unit needs systemd 236 or later (`systemctl --version`).

1. Make the writer host's environment file (settings below), owned by root and readable by root only
   (`chown root:root`, `chmod 600`). systemd reads it; the host's user does not.
2. Copy `deploy/systemd/labradio-writer.service` to the system unit folder. Set `<install-root>`,
   `<env-file>` and `<model-server-unit>` (the unit of the model server).
3. `sudo systemctl daemon-reload`, then `sudo systemctl enable --now labradio-writer`.

The unit restarts by the rules of section 4. After exit code 78, fix the cause, then
`sudo systemctl reset-failed labradio-writer` and start it. Logs: `journalctl -u labradio-writer`.
The state root is the unit's state directory (`%S/labradio-writer`); the corpus is
`replay/writer.jsonl` in it. The director's old corpus is neither read nor changed.

### Writer host settings

All are required unless marked optional. A missing or invalid value ends start-up with exit 78 and one
log line that names the key.

| Key | Value |
|---|---|
| `LabRadio__ControlToken` | the director's control token |
| `LabRadio__Port` | the port of the writer host |
| `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_EXPORTER_OTLP_HEADERS` | section 1 |
| `LabRadio__PublicBaseUrl` | `http://gpu-board.example:PORT`; no path, query, fragment or user information |
| `LabRadio__WriterHost__BindAddresses__0` | optional; the GPU board's LAN address (rules of the director's bind list, section 10). Unset: loopback only, and the director board cannot reach the host |
| `LabRadio__BindAddress` | optional; a loopback address, IPv4 loopback when unset |
| `LabRadio__Model__Role` | from M9: `writer` (this host; ops `write` and `translate`) or `translator` (the second instance of section 15; op `translate`) |
| `LabRadio__Model__TokenizerFile` | from M9, with the role `translator` only: the absolute path of the `tokenizer.json` of section 15; its SHA-256 is checked at start-up. With `writer` it must not be set |
| `LabRadio__Model__Mode` | `live` |
| `LabRadio__Model__BaseUrl` | the model server: http or https, a path allowed, no query, fragment or user information |
| `LabRadio__Model__ApiKey` | the model server's API key; 16 to 512 characters, no white space; secret |
| `LabRadio__Model__File` | the model file name, ending `.gguf` |
| `LabRadio__Model__MaxOutputTokens` | 16 to 512; with `writer` start value `128`, equal to `--n-predict` (section 5); with `translator` `200` |
| `LabRadio__Model__CallTimeout` | 00:00:01 to 00:00:20; start value `00:00:07` |
| `LabRadio__Model__ProbeTimeout` | 00:00:00.5 to 00:00:10; start value `00:00:03` |

Do not set `LabRadio__StateRoot` in this file: the unit sets it, and a value in the environment file
would win.

### Limits

The writer host handles one call at a time. Its limit covers the wait and the model call.

```text
LabRadio__Model__CallTimeout  < LabRadio__Writer__CallTimeout < LabRadio__Writer__ItemBudget
LabRadio__Model__ProbeTimeout < LabRadio__Writer__CallTimeout
```

The values in use are 7 s, 8 s and 20 s; the probe limit is 3 s. The director checks that
its call timeout is below its item budget. The two relations with `LabRadio__Model__*` are across two
boards, so no host checks them: check them after each change.

### Director settings

- `LabRadio__Writer__BaseUrl` is now the writer host (`http://gpu-board.example:PORT`): http or https,
  no path.
- Remove `LabRadio__Writer__Mode`, `LabRadio__Writer__ApiKey`, `LabRadio__Writer__ModelFile` and
  `LabRadio__Writer__MaxOutputTokens`. The director does not start while one of them is set (exit 78).
- `ItemBudget`, `CallTimeout`, `RetryDelay`, `HealthWait` and `HealthPollInterval` stay.
- M6 refuses a query, a fragment (also an empty one) and user information in a base URL:
  `LabRadio__Speech__BaseUrl` and `LabRadio__Writer__BaseUrl` of the director,
  `LabRadio__PublicBaseUrl` of the speech host. Check both environment files before the update.

### Order of the update

Before: keep a copy of the installed builds, unit files and environment files outside the repository.

1. Writer host (publish, copy and install above). `LabRadio__Model__BaseUrl` is still the model server's
   LAN address, and the M5 director runs on.
   Checks: `systemctl is-active labradio-writer` prints `active`, and `systemctl show -p NRestarts
   labradio-writer` shows 0. `ss -ltn` lists its port on loopback and on the listed address only.
   `GET /health` with `Authorization: Bearer <control token>` answers 200 with
   `{"model_server":"ready"}`, without the header 401. Pass the token from a file
   (`curl -H @<header-file>`), never on the command line.
2. Speech host. Stop the director, then the speech host. Copy only `<publish-root>/speech` to
   `<install-root>/speech` (`rsync --delete`). Start the speech host. The director stays stopped until step 3.
   Check: `systemctl --user is-active labradio-speech` prints `active`.
3. Director. Change its environment file first (the new base URL, the four keys removed), then copy the
   build and start it.
   Checks: the unit is `active`; `GET /control/status` (section 17) shows `writer` `ready` and `model_server`
   `ready`; after a block with news, the as-run log shows its news entries `played`, and news is `ready`, not
   the last good bulletin.
4. Model server on loopback. Change the model server's `--host` to a loopback address and
   `LabRadio__Model__BaseUrl` with it. Restart the model server, then the writer host.
   Checks: the model server's health route answers on the GPU board and refuses the connection from the
   director board; `GET /health` of the writer host answers `ready`; a preparation gets fresh news.

Write each change to the change log of the board.

### Rollback to M5

The reverse order. An M5 director cannot reach a model server on loopback, so its address goes back first.

1. Set the model server's `--host` back to the GPU board's LAN address; restart it.
2. Stop the director. Put its M5 environment file and build back; start it. It uses its old corpus.
3. `sudo systemctl disable --now labradio-writer`.
4. The M6 speech host can stay: `speak` keeps its wire form. To restore the M5 one, stop the director and
   the speech host, copy the M5 build back, then start the speech host and the director.
5. Write the change to the change log of each board.

### Fallback: writer host on the director board

The GPU board keeps only the model server, on its LAN address: step 4 of the update is not done.

- Install the writer host on the director board as above, with the same system unit. Remove
  `<model-server-unit>` from the unit's `After=` and `Wants=` lines, and keep `network-online.target`:
  the model server is on the other board.
- Writer host: its own `LabRadio__Port`, no `LabRadio__WriterHost__BindAddresses__<n>`,
  `LabRadio__PublicBaseUrl=http://localhost:PORT`, `LabRadio__Model__BaseUrl=http://gpu-board.example:PORT`.
- Director: `LabRadio__Writer__BaseUrl=http://localhost:PORT`.
- From M9: `LabRadio__Model__Role=writer`. Beside the instance of role `translator` (section 15) this one needs its own unit name,
  install folder, port and environment file, and in the unit its own `StateDirectory=` with the same name in `LabRadio__StateRoot`.

### M6 board checks

The M6 quickstart (`specs/007-writer-across-boards/quickstart.md`) §3–§8 gives the steps. Record each
result in the M6 exit record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Install and memory | §3 | unit active, no restart, no file written outside the state directory; at least 0.5 GB of memory available at every reading of 20 calls, 0 new out-of-memory kills, the model server's process id unchanged |
| Same writer | §4 | 20 of 20 in the item budget, with the recorded replay key and the same gate verdict |
| Abandoned call | §4 | the next call takes no longer than the slowest of the 20 |
| Fresh news and one trace | §5 | news and sign-off `played`; one trace holds the news step, the call, the writer host and the `chat` span |
| Writer host stopped | §6 | the last good bulletin airs, the sign-off is `played`, `GET /control/status` shows `writer` `unreachable` |
| Model server on loopback | §7 | as step 4 above |

## 13. M7: questions

M10 removed the questions (section 16): `pending_questions`, `answer`, `POST /control/ask` and the two
`LabRadio__Question__*` settings are gone. The tag `m7` keeps them.

## 14. M8: touch display and readings

The display program draws on the touch display of the director board, without a desktop. Over loopback it asks the
director for the present state and, from M11, the audio output agent (section 17) for the mute. It has one button, mute
and unmute. The readings are made on the workstation and come
with the pool. Only the director board changes; the director needs no new setting.

### Readings (workstation)

1. Fetch the dictionary of the analyser. Use a folder of its own: section 4 copies all of `<asset-root>` to the board,
   and nothing on the board uses the dictionary.

   ```text
   dotnet run tools/fetch-assets.cs -- --manifest deploy/readings-assets.json --dest <readings-asset-root>
   ```

2. Start a model server with an OpenAI-compatible route on a loopback address of the workstation, with the model that
   judges the readings. The gate record (`docs/experiments/2026-12-26-m8-readings.md`) names the model of the evidence.
3. Set the `LabRadio__Readings__*` keys of `deploy/labradio.env.example` and `LabRadio__Import__StateRoot`; the command
   reads no other `LabRadio__Import__*` key. `LabRadio__Readings__DictionaryPath` is `<readings-asset-root>/dictionary`.
4. Keep a copy of `pairs/pool.jsonl` and `import/import-log.jsonl` of the import state root, then run:

   ```text
   dotnet run --project src/LabRadio.Pairs.Import -c Release -- readings
   ```

Do not run it and an import run (section 8) at the same time: each writes the whole pool, so one result would be lost.
The command requests no clip and changes only the readings. The first run over about 1,250 pairs takes about 45 minutes
(Internal lab measurement). A later run does only sentences that are new, changed or not judged, or all when a version of
the analyser, dictionary, rules, prompt or model changed. A normal import run (section 8) keeps the readings of a pair
whose sentence did not change.

| Exit code | Meaning |
|---|---|
| 0 | the run ended; the last line counts the sentences that were not judged, and the next run tries them |
| 75 | the model server does not answer; the sentences not yet done stay as they are |
| 78 | a setting, the dictionary, a pool line or the model name is wrong, or the argument is unknown; the pool is not changed |
| 130 | interrupted (Ctrl+C); at most the sentence in work is lost |

Then copy the notice and the pool to the board as section 8, "Copy to the director board", says.

### Publish and copy

```text
dotnet publish src/LabRadio.Display -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/display
```

Copy `<publish-root>/display` to `<install-root>/display` on the director board with `rsync --delete`. A copy that does
not keep file modes needs `chmod +x` on `<install-root>/display/LabRadio.Display`.

The board needs:

- the system libraries of the display program in `THIRD-PARTY-NOTICES.md` (Mesa, libdrm, libevdev, Fontconfig) and a font with
  Japanese; `fc-list :lang=ja` lists the fonts;
- access of the session user's account to the graphics card, the GPU and the input devices, on many systems by the groups
  `video`, `render` and `input`. A new group counts after a reboot, because the user manager stays on (linger);
- no desktop or other program that draws on the touch display.

### Display settings

The display program has an environment file of its own, `<display-env-file>`, with these eight keys and no other. It holds
secrets: only the session user may read it (`chmod 600`). All eight are required; the builds before M11 do not read the
two of the audio output agent.

| Key | Value |
|---|---|
| `LabRadio__Display__DirectorBaseUrl` | `http://localhost:PORT` with the director's `LabRadio__Port`; http or https, a loopback host, no path, query, fragment or user information |
| `LabRadio__ControlToken` | the director's control token |
| `LabRadio__Display__Output` | the kernel driver name of the card of the touch display; 1 to 64 letters, digits, `_` or `-` |
| `LabRadio__Display__TouchDevice` | `/dev/input/by-id/<link>`, the stable link of the touch panel; never an event number, which a replug can change |
| `LabRadio__Display__PixelsPerMillimetre` | the text size, a decimal number from 2 to 40: pixels of the output per millimetre of the screen |
| `LabRadio__Display__AudioOutputUrl` | `http://localhost:PORT` with `LabRadio__AudioOutput__Port` (section 17); form as `DirectorBaseUrl` |
| `LabRadio__Display__AudioOutputToken` | the value of `LabRadio__AudioOutput__Token`; the control token here ends start-up with exit 78 |
| `LabRadio__Display__RequestTimeout` | 00:00:01 to 00:00:10; start value `00:00:06` |

- Driver name: in `/sys/class/drm`, the entry `card<n>-<connector>` of the touch display has `connected` in its file
  `status`; the line `DRIVER=` in `card<n>/device/uevent` gives the name.
- Link of the touch panel: `ls -l /dev/input/by-id/` with the touch display plugged in and unplugged. When several
  links come and go, the one of the touch panel prints `ID_INPUT_TOUCHSCREEN=1` with
  `udevadm info --query=property --name=/dev/input/by-id/<link>`. The program accepts any link that leads to a device, so a
  wrong one shows only when a touch does nothing.
- Text size: measure the width of the picture with a ruler and divide the width of the output in pixels by it (the first
  line of the file `modes` of the same `card<n>-<connector>`, unless it is empty). Check it when the button shows: it is
  40 mm wide and 16 mm high. Else the new value is the present one × 40 ÷ the measured width in millimetres.
- `LabRadio__Display__RequestTimeout` is the limit of a touch and of the lost connection. Keep it above
  `LabRadio__AudioOutput__CallTimeout` of the audio output agent (start value `00:00:05`), else a slow mute shows the
  message first and the change after it. No program checks this relation: check it after each change.

### Update

Deploy and roll back in a pause of the broadcast (section 11).

1. Keep a copy of the installed director build, the environment files and the pool outside the repository.
2. Copy the notice and the pool (above).
3. Publish the director (section 3), stop it, copy only `<publish-root>/director` to `<install-root>/director`
   (`rsync --delete`; a copy that does not keep file modes: section 4 step 3) and start it.
   Checks: `systemctl --user is-active labradio-director` prints `active`, `GET /control/status` answers, and the display route
   answers 200 on the board, with a header file that holds `Authorization: Bearer <control token>`:

   ```text
   curl -i -H @<header-file> http://localhost:PORT/control/display
   ```

4. Copy the display program and make its environment file. Copy `deploy/systemd/labradio-display.service` to the user
   unit folder (section 4) and set `<install-root>` and `<display-env-file>`. Then `systemctl --user daemon-reload` and
   `systemctl --user enable --now labradio-display`. The linger of section 4 step 1 is needed.
   Checks: `systemctl --user is-active labradio-display` prints `active`; the screen shows the station name and
   the next start in local time. The button is there when the audio output agent runs and its sink is connected
   (section 17); check it with a touch.
5. Read the default audio sink (section 10).
6. Write the change to the change log of the board.

The display unit has no order after the director: it can start first, and then shows the lost connection.

### Exit codes of the display program

| Code | When | Unit |
|---|---|---|
| 78 | a setting is missing or invalid, or no font has Japanese | stays down |
| 69 | the output or the touch panel is absent at the start or is lost later, the output fails, or a frame is not drawn within 5 s | starts again after 5 s |
| 143, or ended by the stop signal | the unit manager stopped it | counts as success |

- After 78, fix the cause, then `systemctl --user reset-failed labradio-display` and start it.
- An `Output` or `TouchDevice` value of the right form that is not found gives 69, not 78: the program cannot tell it from
  an unplugged touch display. A unit that starts again every 5 s with the touch display plugged in has a wrong value.
- The first start after a plug-in can end with 69, because the screen can refuse its first frame. The next start works.
- After a replug the picture comes back without a command, within 60 s.

### What the display shows

| Screen | Meaning |
|---|---|
| station name and `Next programme: <date> <time>`, in the time zone of `LabRadio__Programme__TimeZone` | nothing plays; without the line nothing is planned |
| station name and `The broadcast is paused` | nothing plays, and the broadcast is paused (section 17) |
| the text or title of an entry with its credit; for a pair the Japanese with readings, then the English | the entry on air. A text that does not fit at the least size ends with "…" |
| `Mute` or `Unmute` | the button; it shows only while the audio output agent answers and its sink is connected (section 10, "Default audio sink") |
| `Muted`, beside the button | the speaker is muted |
| `That did not work`, for 5 s | the touch failed or had no answer; the log of the agent has the reason (section 17) |
| `No connection to the radio` | no usable answer of the director for the time of `LabRadio__Display__RequestTimeout`; the display then asks every 5 s and goes on by itself. The button stays |

### Log

`journalctl --user-unit labradio-display`, times in UTC. No line holds a text of an entry or the token.

| Event | Line |
|---|---|
| entry drawn, once per entry | information: `Entry <index> of <programme id> drawn at <time>.` |
| touch | information: `Touch <mute or unmute> at <time>: <done, refused by the agent, or the failure>.` |
| connection lost, once per loss | warning: `Connection to the director lost (<status or type of the failure>).` |
| connection back | information: `Connection to the director is back.` |
| the same for the audio output agent | `Connection to the audio output agent lost (<status or type of the failure>).`, `Connection to the audio output agent is back.` |
| end with 78 or 69 | error: the key of the setting or device, or that no font has Japanese |

`status 401` in a lost line: the token is not that of the director, or not that of the agent. `status 404` from the
director: it is older than M8. The director writes no line for an answered state request.

### Rollback to M7

1. `systemctl --user disable --now labradio-display`.
2. Stop the director, put the M7 build back and start it. The pool with readings can stay: the M7 build ignores them.
3. Write the change to the change log of the board.

### M8 board checks

The M8 quickstart (`specs/009-touch-display/quickstart.md`) §4 and §5 gives the steps. Record each result in the M8 exit
record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Update | §4 | both units active; the idle screen shows the next start in local time |
| One programme | §5 | every entry `played`, sign-off included; each entry drawn at most 500 ms after its `started` record, without those that start during the stop or the replug below; 5 of 5 pairs with the text and the readings of the pool |
| Mute and unmute by touch | §5 | each within 1 s, 2 of 2 |
| Display unit stopped and started during an entry | §5 | the entry shows at most 15 s after the start |
| Touch display unplugged and plugged in | §5 | the picture is back within 60 s, 1 of 1 |
| Default sink after the replug and after a reboot | §5 | the sink of playout, 2 of 2 |

## 15. M9: more content

The feed list takes any number of shows, several feeds can share a host, episodes of lasting shows stay in an archive
and can air again, and a stock is filled between the preparations. For this only the director changes; the speech host, the
writer host and the display program stay. The optional last part, headlines from Japanese, also changes both boards' model
servers and writer hosts ("Japanese headlines" below); it is installed since 2026-12-28.

### Settings

All are required unless the table says otherwise; a missing or invalid value ends start-up with exit 78 and one log
line that names the key. Ranges are in `deploy/labradio.env.example`.

| Key | Change | Start value |
|---|---|---|
| `LabRadio__Feeds__<n>__Kind` | new, podcast entries only: `dated` or `lasting` | `dated` for the present show; `lasting` for shows whose episodes keep their value |
| `LabRadio__Feeds__<n>__Gain` | new, podcast entries only: dB, -40 to 0, added to `LabRadio__Playback__Gain__Podcast` | `0`, then by ear |
| `LabRadio__Feeds__<n>__MaxItemAge` | on a podcast entry: `dated` only; set on a `lasting` show it stops start-up | the present value |
| `LabRadio__Feeds__<n>__EnclosureHosts__<m>` | a family `*.<domain>` is valid too | from the show check; a host added later only when its robots.txt allows the path of the audio |
| `LabRadio__Archive__MaxBytes` | new | `10737418240` |
| `LabRadio__Archive__StockHours` | new | `24` |
| `LabRadio__Archive__StockDownloadsPerDay` | new; range and day changed with M11 (section 17) | `45`; until M10 `4` |
| `LabRadio__Podcast__MaxEpisodesPerShow` | new | `1000` |
| `LabRadio__Podcast__MaxEnclosureBytes` | upper limit now 268435456 | `134217728` |
| `LabRadio__Feed__MaxBodyBytes` | value raised | `16777216` |
| `LabRadio__Programme__PodcastBudget` | value raised; one download has a third of it | `00:15:00` |
| `LabRadio__Programme__PreparationLead` | value raised with the budget (rule of section 11) | `00:40:00` |

`ShowTitle` and `Publisher` are spoken: a Japanese character in one of them stops start-up. Each feed URL is
listed once. Host names are in ASCII (an international name in its `xn--` form), without a final dot.

### Update

Deploy, restart and roll back in a pause of the broadcast (section 11): `paused` means that no stock download runs either.

1. Check that the state root has free space for `LabRadio__Archive__MaxBytes`.
2. Stop the director. Keep a copy of its installed build, its environment file and its state root, `episodes/`
   included, outside the repository.
3. Change the environment file as above. Keep the present show's entry, with its `Id`, as the first `dated` entry:
   its episode store stays in use, and episode records of the as-run log without a feed id count for that show.
   With another id or order, its aired episodes count for no show or the wrong one. Add the new shows.
4. Publish the director (section 3), copy only `<publish-root>/director` to `<install-root>/director`
   (`rsync --delete`; a copy that does not keep file modes: section 4 step 3) and start it.
5. Checks: the unit is `active`; `GET /control/status` (section 17; `status` below) has `schema_version` 6, `archive` and
   one `shows` entry for each show; the present show's `last_aired_at` matches its last airing before the update.
6. From the next day, after the first daily fetch of the new feeds, run each new show once (below).
7. Write the change to the change log of the board.

Running orders, the as-run log, episode stores, episode files and the fetch state of M8 are read as they are,
stops and waits included.

### Shows

One `podcast` entry is one show; the example file lists its keys. A new show needs no code.

- `lasting`: episodes of any age. A lasting show airs in the blocks that name it (section 17); the shows of a block take
  turns, the one that aired longest ago first. Their files stay in the archive and can air again.
- `dated`: episodes within `MaxItemAge`. A dated show is the reserve of the news: an episode of it airs in a block with news
  that has neither fresh news nor a last good bulletin. A file goes after its episode aired or passed the age limit.

Before an entry is added, the show passes its check (`specs/010-more-content/quickstart.md` §2): terms of the show
and of its host read and recorded with the date; audio of the newest, a middle and the oldest episode human-voiced
and in the stated language; audio `audio/mpeg` over HTTPS, every host noted, its robots.txt allows the path; feed and episode sizes within the limits;
a host family only as allowed below; the row in `THIRD-PARTY-NOTICES.md`. Real fetches follow section 10.

A new show joins the turn and gets stock only after a run played one of its episodes to the end. Code enforces this
for a lasting show only: run a new dated show before a block with news can need it. Pause the broadcast and start a
development run of one show on the board (section 17, "Development run"):

```text
curl -i -X POST -H @<header-file> "http://localhost:PORT/control/prepare?feed=<feed-id>"
```

The run plays one block, with episodes of this show only, stored or never requested, aired or not. A
download counts in the stock's number of the day.

Pass: the episode plays to its end, link, page, display and credit name the show, and `status` shows `has_played`
`true`. Then set its `Gain` by ear, restart and resume.

### Feeds on one host

Schedule, validators and the wait after a 404 or 410 are per feed. Stop, `Retry-After`, backoff, daily cap,
robots.txt, `Crawl-delay` and one request at a time are per host, so a failure of one feed or audio file can delay
the others on its host.

Start-up stops when the feeds of one host need more than 20 scheduled requests a day: 1 for robots.txt, 1 for each
lasting show, for each dated show 1 for each block with news, and for each news feed 24 h divided by 0.9 times its `Interval`, rounded up. A news feed alone on its host
therefore needs an `Interval` of at least `01:24:13`. A feed redirect to another host is not followed: change the
entry's `Url`.

### Audio host families

`*.<domain>` (at least two labels in the domain) covers every host below the domain, not the domain itself and no IP
address. Each host that is met has its own fetch state and the full rules. A domain that gives hosts to unrelated
customers is not allowed; no code checks this, the show check does.

On a host that serves only audio, a 403 for robots.txt counts as no restrictions. A 451 for robots.txt, and a 403 or
451 for the audio, stop that host.

### Stops

A stopped host gets no request, for feeds or audio, also after a restart. `status` shows it in `health.feeds` or in
`health.enclosure_hosts` (by feed and position in `EnclosureHosts`; for a family, the worst of its hosts). To clear
it: stop the director, delete `source/hosts/<host>.json` under the state root (for an audio host, the log line of the
stop names it) and start the director. That file holds the whole fetch state of the host, so
counts, waits, validators and feed schedules start again (section 4).

A stop from M8 stays, also one that a 403 for robots.txt of an audio host caused; clear it the same way. A host that
also serves a configured feed stops again on such a 403.

### Archive

All episode files under `episodes/`, part files included, stay within `LabRadio__Archive__MaxBytes`. Before each
download the director makes room for `LabRadio__Podcast__MaxEnclosureBytes`; when it cannot, it sends no request.
Files of dated shows that aired or are over the age limit go at each preparation, also when there is room. Otherwise
files go only when room is needed, in this order: files that no record names and files of shows no longer configured,
then episodes that failed to play in two scheduled blocks, then aired episodes, the one aired longest ago first.
A removed episode is not requested again.

Never removed: a file that the running order of an unfinished block names; an episode that a block has chosen (one that
playout has added as fill only until it has ended), or that a later block of the day repeats; the stored episode that the present preparation falls back to; an episode of a configured
show that has neither aired nor failed twice (a dated one over its age limit goes).

A lowered limit takes effect at the first look of the stock after a preparation ("Stock" below); protected files stay, and
no download starts until the limit holds.

| Unreadable | Effect |
|---|---|
| `episodes/` or a folder under `source/` | nothing is removed, no download starts |
| the episode store of one show (`source/<feed-id>/episodes.json`) | that show is passed over; files that no readable record names stay. Damaged: no stock download until the next preparation has ended or a restart; repair it as in section 9. Cannot be opened: the stock tries again each minute. Exception: the limit was lowered, and the archive is still over it after the first look after a preparation, because the files of this show stay. Then no stock download starts until the next preparation has ended or a restart |
| a running order of an unfinished block | nothing is removed, no download starts |

With no episode of its shows left to play as new, a block repeats the stored one that aired longest
ago, with no request; page and display show "Repeat".

### Stock

Between the preparations the director looks once a minute and downloads one episode at a time, while the stored unplayed
episodes of lasting shows are below `LabRadio__Archive__StockHours` and fewer than `LabRadio__Archive__StockDownloadsPerDay`
episodes were requested on this UTC day, those of the preparations included. No download starts when it could not end
before the next preparation: two thirds of `PodcastBudget`, 10 minutes at the start value. None starts in a pause or with an
empty timetable. It takes the show whose stock covers the fewest of its blocks; dated shows, shows that no block names and
shows that have not played get none. `0` in either key turns the stock off.

### Japanese headlines

Part 4 of M9, off without its feed entry. After the English items the bulletin takes headlines of the Japanese feed of The
Mainichi. Two models translate each one: the first on the NPU of the director board, behind a second instance of the writer
host, the second is the writer model on the GPU board. Code checks both texts; an item that fails is dropped.

The flags and variables below are measured beside the running radio: ready after 2.5 s, 60 of 60 calls within 7 s, median
2.1 s, highest 3.7 s, ended 0.2 s after SIGTERM (Internal lab measurement). The unit text below is the installed one, with placeholders.

#### Engine and model

- `<engine>`: a public llama.cpp build with the Hexagon backend for linux-arm64, with its folders `bin` and `lib`. Its release, URL and
  SHA-256 are recorded outside the repository; compare the hash before unpacking.
- `<model-root>` holds the two files of `THIRD-PARTY-NOTICES.md`, "CAT-Translate 3.3B". Check them with `sha256sum`:

| File | SHA-256 |
|---|---|
| `cat-translate-3.3b-Q4_K_M.gguf` | `3291c9ed2d55feba6bce21141e59feff8470379889327367d77a7d41f294f64c` |
| `tokenizer.json` of the publisher | `7d59e63a3188c11f74698e68ecb2360471536f1218ca3a01b13e619e8d19f18a` |

- `<dsp-link-folder>` holds one link, `libcdsprpc.so`, to the DSP runtime library of the system. Without it in
  `LD_LIBRARY_PATH` the server does not start.
- `<dsp-library-folder>` is the folder of the system with the libraries that run on the DSP.
- `<engine>`, `<model-root>`, `<dsp-link-folder>` and the `<install-root>` of the second instance of the writer host are outside home
  folders and readable by every user.

#### NPU server

The server runs as a system unit, `labradio-npu.service`, under a user of its own in two groups: the one of the
NPU device nodes and the one of the system DMA heap (`ls -l` and `getfacl` on both show them):
`sudo useradd --system --shell /usr/sbin/nologin <npu-user>`. `<npu-env-file>` (root only, `chmod 600`) holds one
line, `LLAMA_API_KEY=<npu-api-key>`: a new key, 16 to 512 characters without white space.

```ini
[Unit]
Description=radio-lab model server of the Japanese headlines (NPU)
# After 3 failed starts in 5 minutes the unit stays down.
StartLimitIntervalSec=300
StartLimitBurst=3

[Service]
ExecStart=<engine>/bin/llama-server -m <model-root>/cat-translate-3.3b-Q4_K_M.gguf --host 127.0.0.1 --port PORT \
  -dev HTP0 -ngl 99 --no-host -t 4 -fa on -np 1 -c 2048 -ub 512 --cache-ram 0
Environment=LD_LIBRARY_PATH=<engine>/lib:<dsp-link-folder>
Environment="ADSP_LIBRARY_PATH=<engine>/lib;<dsp-library-folder>"
Environment=GGML_HEXAGON_OPBATCH=2048 GGML_HEXAGON_NDEV=1
EnvironmentFile=<npu-env-file>
User=<npu-user>
SupplementaryGroups=<npu-group> <dma-heap-group>
Restart=on-failure
RestartSec=5
# SIGTERM only: a killed server can block the NPU until the board restarts.
KillSignal=SIGTERM
SendSIGKILL=no
KillMode=control-group
TimeoutStopSec=60
# When memory runs out, this server ends before the radio. The value is above that of the user units.
OOMScoreAdjust=500

[Install]
WantedBy=multi-user.target
```

Copy it to the system unit folder as `labradio-npu.service`, set the placeholders, then `sudo systemctl daemon-reload` and
`sudo systemctl enable --now labradio-npu`.

- Stop it only with `systemctl stop`; never send SIGKILL. The unit has no watchdog and no action that restarts the board.
- After a kill, also one by the system for lack of memory, a restart of the unit may not help. The English bulletin goes on without
  it; restart the board by hand in a pause of the broadcast.
- Pinning to CPU cores is not needed.

#### Second instance of the writer host

Install the build of section 12 on the director board with `deploy/systemd/labradio-writer.service`, as "Publish and copy" and
"Install" there say, with an `<install-root>` of its own;
`<model-server-unit>` is `labradio-npu.service`. Its environment file has the keys of "Writer host settings", with these values:

| Key | Value |
|---|---|
| `LabRadio__Port` | a port of its own |
| `LabRadio__PublicBaseUrl` | `http://localhost:PORT` with that port |
| `LabRadio__WriterHost__BindAddresses__<n>` | not set: loopback only |
| `LabRadio__Model__Role` | `translator` |
| `LabRadio__Model__TokenizerFile` | `<model-root>/tokenizer.json` |
| `LabRadio__Model__BaseUrl` | `http://localhost:PORT` with the port of the NPU server |
| `LabRadio__Model__ApiKey` | the key of `<npu-env-file>` |
| `LabRadio__Model__File` | `cat-translate-3.3b-Q4_K_M.gguf` |
| `LabRadio__Model__MaxOutputTokens` | `200` |

Mode and the two timeouts are those of section 12. Another tokenizer file ends start-up with exit 78 and one log line
with the key and both hashes.

#### Director settings

- One feed entry with `Role` `news_japanese`, at any index (the last one is the simplest to remove), on the host of the first news feed. It takes `Id`, `Url`,
  `SourceName`, `Role`, `MaxItemAge` (start value `1.00:00:00`) and `Interval` (start value `04:00:00`), all required, and no other key.
  With an `Interval` of `03:00:00` for the English feed the host then has 17 scheduled requests a day ("Feeds on one host").
- `LabRadio__Translator__BaseUrl=http://localhost:PORT`, the second instance. Without the feed entry the key must not be set.
- `ItemBudget`, `CallTimeout` and `RetryDelay` of `LabRadio__Writer__*` hold for each call to both instances.

#### Order of the update

Both writer hosts before the director: an instance without `translate` refuses the call, and each Japanese item drops.

1. Keep a copy of the installed builds of the director and of the writer host, their environment files and unit files.
2. GPU board: add `--no-cache-prompt` to the model server (section 5) and restart it. Stop the writer host, add
   `LabRadio__Model__Role=writer`, copy the new build and start it. The director in use goes on with it.
3. Director board: the NPU server. Check: `curl -i http://localhost:PORT/health` answers 200. Stop and start the unit once; it ends
   within its stop timeout and answers again.
4. Director board: the second instance. Check: its `GET /health` answers `{"model_server":"ready"}`
   (section 12, "Order of the update", step 1).
5. Stop the director. Add the feed entry and `LabRadio__Translator__BaseUrl`, copy the build and start it ("Update", step 4). Check: `status` shows
   `translator` and `translator_model_server` `ready`.
6. Write each change to the change log of its board.

### Log and status

Director log lines new or changed in M9:

| Line | Meaning |
|---|---|
| `Show passed over: feed <id>, <reason>.` | `not_played`, `no_episode`, `too_long`, `too_large` or `store_unreadable` |
| `Episode to air: feed <id>, episode <id>, <new or replay>, <stored or not stored>.` | the choice |
| `Episode for the stock: feed <id>, episode <id>; ...` | a stock download starts |
| `Episode lost: feed <id>, episode <id>, <outcome>.` | requested, no file; not requested again |
| `Episode file damaged: feed <id>, episode <id>.` | the bytes do not match the name, or the file cannot be read; the next episode plays. Delete the file by hand (its `sha256` is in `episodes.json` under the episode id): until then it keeps its space and counts as stock |
| `Episode store of <id> not read (<failure>).` | the store cannot be opened; its show is passed over, and the other shows play and download. The stock gets no download until it can be opened; see "Archive" for a lowered limit |
| `robots.txt holds <id> a second time: ...` | the feed of this show is not fetched before this preparation. The count is not stored: a restart before the preparation start begins it again; the feed still gets at most one request for each preparation |
| `Episode file removed: <sha256>, <reason>, <n> bytes used after it.` | archive |
| `No room for a download: ...`, `Archive over its limit: ...` | too little can be removed for a download; over the limit with only protected files left |
| `Running order of <id> is unreadable: ...`, `Episode archive not read or changed (<failure>): ...` | nothing is removed, no download starts; see "Archive" |
| `Look at the episode stock failed (<failure>).` | the stock tries again a minute later |
| `Items of feed <id> skipped: <check>, number <n>.` | one line for each failed check of a read; `host_not_configured`: an audio host is missing in `EnclosureHosts`, the show check lists the hosts; read the robots.txt of a new one first |
| `Feed <id> is gone (<status>); it alone waits until <time>.` | 404 or 410; the other feeds of the host go on |
| `Feed <id> redirects to another host, <host>; the redirect is not followed.` | change the `Url` |
| `robots.txt does not allow the path of <id>, or a path that it redirects to; ...` | no request for that path; the feed tries again at its normal next fetch. `last_outcome` of the feed in `status` is a redirect status such as `302` when the redirect is refused. Change the `Url`, or take the entry out |
| `Feed <id> is held until <time>, past the preparation start; ...` | the host waits; the show gets no fetch before this preparation |
| `Enclosure host stopped (<reason>): <host> refused ...` | see "Stops" |
| `Select read no items of <id> (<failure>).` | the items of the Japanese feed are unreadable; the bulletin has English items only |
| `Translator not ready ...` | a `status` call got no 200 from the second instance of the writer host |
| `Item <id> dropped: writer error <error>.` | also for a headline; `same_model_file`: both instances have the same model |
| `Item <id> dropped by the gate: rule <rule>.` | also for a headline; new rules `JapaneseText` and `Institution` |
| `Items from Japanese ended (<failure>).` | the bulletin airs with the items it has |

The MCP `status` of M9 and M10 had `schema_version` 5 (4 in a build without the Japanese headlines); the parts below are the
same in `GET /control/status`. New: `archive` (`used_bytes`, `limit_bytes`, `episodes`, `stock_hours`) and `shows` (`feed_id`, `kind`, `has_played`, `last_aired_at`,
`lost_episodes`); a value that cannot be read is null. In `health.feeds`, `last_request_at` and `last_outcome` are now
those of the feed, not of its host. New with version 5: `health` has `translator` and `translator_model_server`, with the
values of `writer` and `model_server`, or null without a `news_japanese` entry; the gate drops of a feed have
`japanese_text` and `institution`.

### Rollback of the Japanese headlines

To turn them off, remove the `news_japanese` entry and `LabRadio__Translator__BaseUrl`, renumber the feed entries after it (a gap in
the list ends start-up with exit 78) and restart the director. To go back to the build
without them:

1. Stop the director. Put back its build **and** its environment file: that build refuses the role `news_japanese`. Start it.
   It skips gate results with the new rules and counts them in `unparsable_lines`; this is expected.
2. On the director board `sudo systemctl disable --now labradio-writer`, then `sudo systemctl disable --now labradio-npu` (SIGTERM).
3. The new writer host of the GPU board can stay.
4. Write the change to the change log of the board.

### Rollback to M8

1. Stop the director. Keep a copy of `episodes/` when the archive must survive: the M8 build deletes all but at most one
   episode file at its start, and removed episodes are not requested again.
2. Put back the M8 build **and** its environment file: that build refuses a second podcast entry. The state root can
   stay: the M8 build reads every file.
3. Start it. With the Japanese headlines installed, do steps 2 and 3 of their rollback.
4. Write the change to the change log of the board.

### M9 board checks

The M9 quickstart (`specs/010-more-content/quickstart.md`) §4 to §6 gives the steps. Record each result in the M9 exit
record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Update | §4 | unit active; `status` with the archive and each show; the last airing of the present show unchanged |
| Each new show once | §5 | the episode plays to its end and every surface names the show |
| Three programmes | §6 | 3 of 3 programmes, each with another show, development runs included, play their episode to its end before the hard out; at most 20 requests to any host on each of these days |
| Stock | §6 | at most `StockDownloadsPerDay` downloads; until M10 none before the sign-off |
| Replay | §6 | a stored aired episode plays with 0 requests and "Repeat" on page and display |
| Limit | §6 | an aired episode is removed first and the used size stays within the limit, 3 of 3 |
| Hours | §6 | the checked shows hold at least 1,000 hours |
| Japanese headlines: update | §4, step 4 | `translator` and `translator_model_server` `ready`; with the NPU server stopped `translator_model_server` is `unreachable` and the English bulletin airs; at least 0.5 GB of memory available at every reading, 0 processes ended for lack of memory |
| Japanese headlines: bulletin | §6 | 1 bulletin with the phrase and at least 1 item from Japanese |

## 16. M10: newsroom agents

Each of the 16 personas (15 until M10) has a card, and the director shows the state of each as a page and as an AG-UI stream (`POST /newsroom`,
`specs/011-newsroom-agents/contracts/newsroom-status.md`). The director, both writer hosts and the speech host get a new
build; the display program and the model servers stay.

### Settings

Add the new key to the director board's environment file **before** the build goes in: without it the M10 director ends with
exit code 78 and one log line that names the key. The M9 build ignores it. Delete the two old lines only **after** the M10
director is active: the M9 build ends with exit code 78 without them. The writer hosts and the speech host get no new key.

| Key | Change |
|---|---|
| `LabRadio__ReadOnlyToken` | new, required: a random value of its own, at least 32 characters, different from `LabRadio__ControlToken` and `LabRadio__LanPage__Token`. It opens the newsroom stream and nothing else |
| `LabRadio__Question__Lifetime`, `LabRadio__Question__SweepInterval` | delete both lines after the update; M10 does not read them |

### Update

At any hour, but only while no preparation, programme, development run or stock download runs on the board or uses one of its
hosts: a preparation on the director board calls the writer host of the GPU board. From M11 a pause of the broadcast gives
this state (section 17). The order of the hosts is free.

1. Keep a copy of the installed builds and environment files outside the repository.
2. Add `LabRadio__ReadOnlyToken` to the director's environment file.
3. Publish (sections 3 and 12). Stop each host, copy its build (`rsync --delete`; a copy that does not keep file modes:
   section 4 step 3 and section 12) and start it: the director, the writer host of each board and the speech host.
4. Checks: each unit is `active`; `GET /control/status` answers with `schema_version` 6; `POST /mcp` and `POST /control/ask`
   with the control token give 404; the page and the stream below answer.
   The three agent cards, read with the control token, have the skills of
   `specs/011-newsroom-agents/contracts/persona-cards.md`: `GET /writer/.well-known/agent-card.json` on both writer hosts and
   `GET /speech/.well-known/agent-card.json` on the speech host. On the director board read them from the board itself: these
   hosts listen on loopback only.
5. Delete the two `LabRadio__Question__*` lines from the director's environment file.
6. Write the change to the change log of each board.

### Page

Sign in at `http://director.example:PORT/page/sign-in` with the LAN page token and follow "Newsroom" on the page, or open
`/page/newsroom`. It shows the state, start time and count of each persona, the block of its last work, and its card.

### Stream for an outside program

The header file holds `Authorization: Bearer <read-only token>`, so the token is never on the command line. `-N` writes each
event at once:

```text
curl -N -H @<header-file> -H 'Content-Type: application/json' -d '{}' http://director.example:PORT/newsroom
```

The first event is `RUN_STARTED`. Then come `STATE_SNAPSHOT` events, each with all 16 personas: the present states, one after
each change, and the last ones again after 10 s without one. The stream stays open until the client leaves, the client
falls behind, the director stops or the agent fails (then a last event `RUN_ERROR`).

| Status | Meaning |
|---|---|
| 200 | the stream is open |
| 400 | the body is not a JSON object, or a field has a wrong type |
| 401 | no credential, or a wrong one: the control token and the LAN page token as bearer token, or a token in the URL, too |
| 405 | a method other than `POST` |
| 413 | a body over 16,384 bytes |
| 415 | another content type than JSON |
| 429 | 8 streams are open; a client that vanished without closing still counts for about 15 minutes |

### Log

`journalctl --user-unit labradio-director`. No line holds a token or a text of a client.

| Event | Line |
|---|---|
| a stream starts | information: `Newsroom stream started; <n> open.` |
| a stream ends | information: `Newsroom stream ended (<cause>); <n> open.` The cause is `the client left`, `the client fell behind`, `the director stops` or `the agent failed` |
| the agent of a stream fails | error: `Newsroom stream failed (<type of the failure>).` |
| a refused request for the stream | warning: `Credential ReadOnlyToken missing; request refused.`, with another bearer token `present but not accepted` |
| a refused request for another route that needs the control token | the same with `ControlToken`. An accepted request writes neither line |
| a state report is lost | warning: `Newsroom status: one report is lost (<type of the failure>).` |

### Rollback to M9

From M11 go back to M10 first (section 17).

1. Stop the director. Put back the M9 build **and** its environment file: that build needs `LabRadio__Question__Lifetime`
   (start value `00:05:00`) and `LabRadio__Question__SweepInterval` (start value `00:00:05`). `LabRadio__ReadOnlyToken` can stay.
2. Start it. The state root stays: M10 writes no new file and changes no record.
3. The M10 writer hosts and speech host work with an M9 director.
4. Write the change to the change log of the board.

### M10 board checks

The M10 quickstart (`specs/011-newsroom-agents/quickstart.md`) §4 and §5 gives the steps. Record each result in the M10 exit
record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Update | §4 | units active; 404 on `POST /control/ask`; the agent cards with their skills, 3 of 3 |
| States | §5, step 1 | page and stream show equal states at 5 of 5 moments of a development run |
| Delay | §5, step 2 | 10 of 10 changes of the `playout` count within 1 s of their as-run record |
| Programme | §5, step 3 | it reaches its sign-off |
| No fetched text | §5, step 4 | 0 titles of the run in the recorded stream |
| Client without network | §5, step 5 | the time until the end line of its stream is recorded; no pass limit |

## 17. M11: non-stop radio

The director plays a timetable of blocks through all the on-air hours. It prepares a block while the one before plays and
fills what would be silent; the broadcast can be paused. Mute and level of the room speaker belong to a program of its own,
the audio output agent. The director, the speech host and the display program get a new build, and the agent is new; the
writer hosts of M10 and the model servers can stay.

A missing or invalid setting ends each program (director and its dry run, speech host, writer host, agent, display, import)
with exit code 78 and names the key. For a writer host this needs its M11 build, installed as section 12 says.

### Settings

Ranges are in `deploy/labradio.env.example`. Director:

| Key | Change | Start value |
|---|---|---|
| `LabRadio__Timetable__<n>__*` | new, required: the blocks of a day (below) | – |
| `LabRadio__Programme__SlotTime` | removed; a set value stops start-up | – |
| `LabRadio__Programme__MinimumLength` | at most half of `LabRadio__Programme__PreparationLead` | `00:02:00` |
| `LabRadio__Playback__Margin` | at most `00:00:10` (until M10 `00:00:30`) | `00:00:05` |
| `LabRadio__Archive__StockDownloadsPerDay` | 0 to 60 for each UTC day (until M10 0 to 10) | `45` |
| `LabRadio__Archive__StockHours` | at least 21, else the stock stays below the pass of the dry run | `24` |
| `LabRadio__Playback__SinkControlTimeout`, `LabRadio__Mcp__HistoryMaxPageSize` | without effect: delete them. The M10 build needs them | – |

Timetable, in local time of `LabRadio__Programme__TimeZone`, entries from 0 with no gap:

- `Start` (`HH:mm`), `News` and `Pairs` (`true` or `false`) are required. The first `Start` is `OnAirStart`; a block lasts
  until the next `Start`, the last one until `OnAirEnd`, and is at least half of `PreparationLead` long. At most four blocks
  have news.
- A block that starts in the first half of the on-air hours has `Shows__<m>`: ids of lasting shows, from 0 with no gap. Name only
  shows with `has_played` `true` ("Status" below): a block passes over the others.
- A block that starts in the second half has `Repeats`: the `Start` of a block of the first half, whose episodes it airs again.
  No two blocks repeat the same one.
- The limit of 20 scheduled requests a day to a host holds (section 15, "Feeds on one host").
- `LabRadio__Timetable=` with no entries: nothing is scheduled, and there is no stock. With neither the key nor an entry the
  director does not start.

The keys of the agent are below, the two new ones of the display program in section 14.

Tokens: `LabRadio__ControlToken`, `LabRadio__LanPage__Token`, `LabRadio__ReadOnlyToken` and `LabRadio__AudioOutput__Token`
all differ from each other. The director compares the first three, the display program the first and the last. No program
compares the other pairs: check them by hand.

### Dry run

The dry run shows the next 7 broadcast days with the episodes in stock. It sends no request and changes no file, so the
director in use can run on. `<new-env-file>` is the absolute path of the new environment file of the director; systemd reads it
as it does for the unit.

```text
systemd-run --user --pipe --wait --collect -p EnvironmentFile=<new-env-file> \
  <install-root>/director-m11/LabRadio.Director.Host --dry-run
```

| Line | Meaning |
|---|---|
| `gate part=stock result=<pass or miss> at_least_hours=21.0` | whether the stored episodes that have not aired last at least 21 hours; `stock not_aired_hours` has the hours, rounded down (`stock_hours` of the status can say 21.0 for a `miss`) |
| `gate part=requests result=<pass or miss> at_most=20` | whether no host gets more than 20 requests on a UTC day; `highest_requests` has the highest number, `requests` each one |
| `day date=…` | hours with new and with replayed episodes, and hours that nothing fills |
| `block id=…` | start (UTC), length and parts of a block, its fill and its time without content |
| `episode block=…` | an episode of the block above: `new`, `replay` (aired before) or `repeat` (of the block that it repeats) |
| `note …` | something is missing or unreadable in the state root, or the timetable is empty. `episodes_without_length` is no fault: such an episode counts with the median of its show |
| `limit …` | what the report does not know |

Go on only when both parts say `pass`; the exit code is 0 with a `miss` too. After 78 each line names a wrong setting.

- `miss` of the stock: the update waits, and the M10 build goes on filling. Give it `LabRadio__Archive__StockDownloadsPerDay=10`,
  its highest value, and `LabRadio__Archive__StockHours` of at least 21; restart it only while nothing runs (step 5 of "Update from M10").
- `miss` of the requests: change the timetable or the feed list.

### Pause

Before each deploy, restart, rollback or development run, at any hour. The header file holds
`Authorization: Bearer <control token>`:

```text
curl -i -X POST -H @<header-file> http://localhost:PORT/control/pause
curl -i -X POST -H @<header-file> http://localhost:PORT/control/resume
```

Repeat the pause until it answers `paused`: the entry on air, each preparation and a download go on to their end, an
episode too. Then nothing of the broadcast runs on either board. The pause holds over a restart and over days, until the
resume; feeds are still fetched.

| Route | Status | Body | Meaning |
|---|---|---|---|
| pause | 200 | `{"broadcast":"pausing","since":"…","running":[…]}` | still running: `entry`, `preparation`, `download` |
| pause | 200 | `{"broadcast":"paused","since":"…","running":[]}` | nothing runs |
| resume | 200 | `{"broadcast":"on_air"}`, with an empty timetable `"none"` | the block of now goes on or is filled |
| resume | 409 | `{"outcome":"busy"}` | a development run is on; the pause stays |
| both | 401 / 403 | – | missing or wrong control token / the caller is not on loopback |
| both | 500 | – | the state root was not written; nothing changed |

### Status

`GET /control/status`, with the same header file and from the board only, replaces the MCP tool `status`:

```text
curl -i -H @<header-file> http://localhost:PORT/control/status
```

`schema_version` is 6. New: `broadcast` (`state` `on_air`, `pausing`, `paused` or `none`, and the development run) and `day` (the
block on air, the next start, the blocks of the day with their states, seconds of fill and of silence). `playout`, `health`,
`gate_drops`, `archive` and `shows` are as before; `programme` and `mute` are gone. The MCP tool `history` has no
replacement: the records are in `as-run/as-run.jsonl` under the state root.

### Development run

A development run plays blocks at once, each with news, pairs and episodes of the lasting shows. With a timetable it needs a
broadcast that is `paused`.

```text
curl -i -X POST -H @<header-file> "http://localhost:PORT/control/prepare?blocks=1&minutes=10"
```

`blocks` is 1 to 6 (1 when absent) and `minutes` 5 to 60 for each block (60 when absent), together at most 120 minutes; without
both the block ends with the on-air hours at the latest. `feed` names the one show whose episodes play (section 15, "Shows").
The run goes on after a restart of the director.

| Status | Meaning |
|---|---|
| 202 | `{"outcome":"started","programme_id":"…","blocks":[…]}` |
| 400 | `{"error":"invalid_run"}`: another number, or more than 120 minutes; `{"error":"unknown_feed"}`: `feed` is no configured show, is empty or comes twice |
| 401 / 403 | missing or wrong control token / the caller is not on loopback |
| 409 | `{"outcome":"busy"}`: the broadcast is not paused, or a development run is on; `{"outcome":"off_air"}`: outside the on-air hours, the run would end after them, or fewer than 5 minutes are left |
| 500 | the run did not start; the director log has one error line |

### Audio output agent

An MCP server beside the radio, on the director board, with four tools: `mute`, `unmute`, `set_level` and `state`. The radio does
not need it. The touch display calls it, and any MCP client with its token can.

```text
dotnet publish src/LabRadio.AudioOutput.Host -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/audio-output
```

1. Publish it and copy `<publish-root>/audio-output` to `<install-root>/audio-output` (`rsync --delete`). A copy that does not
   keep file modes needs `chmod +x` on `<install-root>/audio-output/LabRadio.AudioOutput.Host`. Make
   `<audio-output-state-folder>`, a folder outside `<install-root>/audio-output`, because `--delete` would remove the state
   file: `audio-output.json` keeps the mute and the level.
2. Make its environment file, `<audio-output-env-file>`, with the keys below and no other. Only the session user may read it
   (`chmod 600`).
3. Copy `deploy/systemd/labradio-audio-output.service` to the user unit folder (section 4) and set `<install-root>` and
   `<audio-output-env-file>`. A state folder on a separate volume needs the drop-in of section 4, step 4. Then `systemctl --user daemon-reload` and
   `systemctl --user enable --now labradio-audio-output`. Never start it while an M10 director runs: only one program may set the mute.

| Key | Value |
|---|---|
| `LabRadio__AudioOutput__Token` | a random value of its own, at least 32 characters |
| `LabRadio__AudioOutput__Port` | a port of its own |
| `LabRadio__AudioOutput__BindAddresses__<n>` | optional; as the bind list of section 10. Unset: loopback only, which is enough for the display |
| `LabRadio__AudioOutput__Sink` | the value of `LabRadio__Playback__Sink`; it must be the default audio sink (section 10) |
| `LabRadio__AudioOutput__TimeZone` | the value of `LabRadio__Programme__TimeZone` |
| `LabRadio__AudioOutput__UnmuteTime` | local `HH:mm`: the set time of each day, at which a mute ends. A time before `OnAirStart`, for example `06:00`, keeps a forgotten mute out of the next broadcast day |
| `LabRadio__AudioOutput__CallTimeout` | start value `00:00:05`; below `LabRadio__Display__RequestTimeout` (section 14) |
| `LabRadio__AudioOutput__StateFolder` | `<audio-output-state-folder>`, an absolute path |
| `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_EXPORTER_OTLP_HEADERS` | section 1 |

Checks: `systemctl --user is-active labradio-audio-output` prints `active`; `ss -ltn` lists its port on loopback only; `state`
answers with `"connected":true`, and 401 without the header. The header file holds `Authorization: Bearer <audio output token>`:

```text
curl -i -H @<audio-output-header-file> -H 'Content-Type: application/json' -H 'Accept: application/json, text/event-stream' \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"state","arguments":{}}}' http://localhost:PORT/mcp
```

`mute` and `unmute` are called in the same way; `set_level` takes `"arguments":{"level":40}`, 0 to 100 per cent.

- A mute ends at `unmute` or at the set time, whichever comes first. A block, a restart and an unplugged speaker do not end it; a
  set time that passed meanwhile is made up.
- After a restart of the agent or a replug the sink gets the mute and the level of `audio-output.json` again. A change by another
  program, such as `wpctl`, holds only until then.

### Stories

Recorded stories are fill. The import runs on the workstation, after the terms of the audio host were read.

1. Write the story list, a JSON list of objects with `id`, `title`, `title_en`, `audio_url` (https), `source`, `credit` and `licence`
   (`specs/012-non-stop-radio/contracts/records.md`). It stays untracked.

   `audio_url` is the final address of the recording, after all redirects. The import does not follow a redirect to another host, which
   has a robots.txt of its own: it leaves the story out (`redirect_refused`), and each refusal lengthens the wait for the host. If the
   final address changes before a recording is stored, change it in the list. Later leave it: a new address is a new download.
2. Set `LabRadio__Import__StoryList`, `LabRadio__Import__MaxStoryBytes` (start value `33554432`) and the keys of section 8, but not
   `ClipHost` and `MaxClipBytes`, then run:

   ```text
   dotnet run --project src/LabRadio.Pairs.Import -c Release -- stories
   ```

   It names each story that is left out, with the reason. Exit codes and stops are those of section 8. A stored recording is not
   requested again.
3. Copy the audio files first: `<import-state-root>/stories/audio/` to `<state-root>/stories/audio/` on the director board. Then
   copy `<import-state-root>/stories/stories.jsonl` to `<state-root>/stories/stories.jsonl.tmp` and rename it to
   `stories.jsonl`. The clean-up leaves stories alone, so the director can run.
4. Restart the director in a pause: at its start it makes the announcement of each new story. Before that a story can air without one.

### Update from M10

At any hour. Steps 1 to 3 change nothing that is in use.

1. Publish the director and the speech host (section 3), the display program (section 14) and the agent (above).
2. Copy `<publish-root>/director` to `<install-root>/director-m11`, beside the build in use (file modes: section 4 step 3). Copy the
   director's environment file to `<new-env-file>` (`chmod 600`) and change it as "Settings" says.
3. Dry run (above): both parts `pass`.
4. Note the level of the sink (`wpctl get-volume @DEFAULT_AUDIO_SINK@`) for a rollback: the agent can change it, the M10 director cannot.
   Unmute the speaker, with the display or the MCP tool `unmute` of the M10 director. A sink that the M10 director has muted stays muted after the
   update; the agent then shows it as muted, and the mute ends at `unmute` or at the set time.
5. The M10 build has no pause: wait until no preparation, programme, development run or stock download runs. Then stop the
   display program, the director and the speech host, in this order. Keep a copy of the three builds, their environment
   files, their unit files and the director's state root outside the repository. The M11 build removes `playout/mute.json`, the
   files of programmes that ended more than 7 days ago and speech files that were not used for 30 days, so the rollback
   needs the state root.
6. Copy the new speech host to `<install-root>/speech` (`rsync --delete`) and start it; its environment file stays.
7. Copy `<install-root>/director-m11` to `<install-root>/director` (`rsync --delete`), put `<new-env-file>` in the place of the
   environment file, replace the unit file of the director (section 4 step 4; new is `KillMode=mixed`, so that content that a stop
   cuts is recorded as `shutdown`, not as `player_failed`), run `systemctl --user daemon-reload` and start the director. The block of this time is prepared late or filled.
8. Install the agent (above).
9. Add `LabRadio__Display__AudioOutputUrl` and `LabRadio__Display__AudioOutputToken` to the display's environment file, copy its
   build and start it. The display program and the director change together: the state that one asks of the other has changed.
10. Checks: the four units are `active` (without a connected screen that of the display starts again and again with exit code 69); `GET /control/status` answers 200 with `schema_version` 6 and the blocks of the day;
    `POST /mcp` on the director's port gives 404 with the control token; `state` of the agent says `"connected":true`; the display
    shows the entry or the next start, and its button mutes and unmutes.
11. Delete `<install-root>/director-m11`. Write the change to the change log of the board.

A later update between M11 builds: pause, stop, copy, start, check, resume.

### Log

No line holds a token or a text of an entry. Director (`journalctl --user-unit labradio-director`), new in M11:

| Line | Meaning |
|---|---|
| `Broadcast pause: <pausing or paused>, running: <work>.`, `Broadcast resume: <outcome>.` | an answered call |
| `Development run <id> started: <n> blocks of <n> minutes.`, `Development run refused: <outcome>.` | an answered call |
| `The broadcast is paused; the preparation of <id> waits for the resume.`, `Two preparations run; that of <id> waits until one has ended.` | no fault |
| `The pause file is not readable (<failure>); the broadcast is paused until a resume.` | resume it |
| `The file of the development run is not readable (<failure>); no run goes on.` | start the run again |
| `Another preparation still downloads an episode after <limit>; this one sends no request.` | the block takes stored episodes |
| `A fixed phrase was not made (<failure>); one is tried every <wait> until it works.` | look at the speech host; entries air without that phrase |
| `Episode file <sha256> is missing or damaged; it is no fill.` | see `Episode file damaged` in section 15 |
| `stories.jsonl: <n> story line(s) left out.` | a field or an audio file is missing: copy the audio files, then the list |
| `Silence not recorded (<failure>).` | the as-run log lacks this silence |
| `Old files of <id> removed.`, `<n> unused speech file(s) removed.` | the clean-up at the start and at the end of the on-air hours |
| `<file> not readable (<failure>): no speech file is removed.` | the clean-up needs this file to know what to keep: repair it |

Audio output agent (`journalctl --user-unit labradio-audio-output`):

| Line | Meaning |
|---|---|
| `The speaker is connected.`, `The speaker is not connected.` | the sink came or went, or another one is the default (section 10) |
| `Speaker change <change>: done.` | a tool, `unmute_time` (the set time) or `restore` (after a restart or a replug) |
| `Speaker change <change>: <device_not_connected or command_failed>.` | nothing changed for the first; ask `state` after the second |
| `The state file of the speaker cannot be used (<failure>); the speaker stays as it is.` | a mute that is on then counts from this start |
| `The state file of the speaker could not be written (<failure>); a restart does not know the last change until a later look writes it.` | the agent tries again at each look; when the line comes again, check the state folder |
| `Credential AudioOutputToken missing; request refused.`, or `present but not accepted` | a caller without the token of the agent |

### Rollback to M10

1. Pause the broadcast until `paused`. Unmute the speaker and set the level that it had before the update: the M10 director knows neither the
   mute nor the level of the agent.
2. `systemctl --user disable --now labradio-audio-output`. Stop the display program, the director and the speech host.
3. Move the present state root of the director to a folder of its own and keep it: only it has the as-run records, the episodes, the
   stories and the stops of hosts since the update. Then put back the builds of the director and the display program, the environment
   file of the director and its state root, from the copies. The M10 director does not start with the M11 file: it needs `SlotTime`, the two deleted keys and at most
   10 `StockDownloadsPerDay`. The M11 speech host, the unit file of the director and the display's environment file can stay.
4. Start the speech host, the director and the display program. The old state root knows no request and no airing since the update:
   an episode can be requested or aired again, and the requests of the day are counted from the copy. A host that has stopped since
   the update (a 403 or 451), or that has a `backoff_until` in the future, must not be asked now: before the start copy its
   `source/hosts/<host>.json` from the folder of step 3.
5. Write the change to the change log of the board.

The rollbacks of the older sections start from the build of their own section: go back to M10 first.

### M11 board checks

The M11 quickstart (`specs/012-non-stop-radio/quickstart.md`) §3 to §9 gives the steps. Record each result in the M11 exit
record under `docs/experiments/` (redacted, AGENTS.md 5.8).

| Check | Quickstart | Pass |
|---|---|---|
| Dry run and update | §3 | both parts `pass`, 2 of 2; the state root unchanged by the dry run; the unit active with the blocks of the day |
| Pause, development run, resume | §4 | only the run is heard; `on_air` after the resume, with no setting changed |
| Six short blocks with a restart | §5 | 6 of 6 blocks, 0 failed entries but the cut one, one sign-off |
| Start with the logs of a year | §5, step 4 | first `status` within 60 s, 3 of 3 |
| Audio output agent and display | §6 | 11 of 11 |
| Routes and credentials | §7 | the refusals of the contracts; 404 on `/mcp` and both mute routes; 0 lines with a token |
| Page, display and newsroom | §8 | the block of the as-run log at 5 of 5 moments |
| Stories | §9 | announcement and whole recording; 0 requests of the board to the audio host |
