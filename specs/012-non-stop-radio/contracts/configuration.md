# Contract: configuration (M11)

Adds to the contracts of M1 to M10, which stay in force except where this file changes a key. Form and start-up failure as in
[M3](../../004-podcast-full-programme/contracts/configuration.md): a missing or invalid value ends start-up with exit code 78
(`ExitCodes.ConfigurationError`) and names the key, never the value (FR-050). `deploy/labradio.env.example` has placeholders only.

## Director host: the timetable

| Key | Required | Valid values |
|---|---|---|
| `LabRadio:Timetable` | yes | set to an empty text: nothing is scheduled. Else it has no value of its own, only the entries below |
| `LabRadio:Timetable:<n>:Start` | each entry | local `HH:mm`, the time zone is `LabRadio:Programme:TimeZone` |
| `LabRadio:Timetable:<n>:News` | each entry | `true` or `false` |
| `LabRadio:Timetable:<n>:Pairs` | each entry | `true` or `false` |
| `LabRadio:Timetable:<n>:Shows:<m>` | this or `Repeats` | id of a configured podcast feed with `Kind` `lasting`; no id twice |
| `LabRadio:Timetable:<n>:Repeats` | this or `Shows` | the `Start` of the block that it repeats |

`<n>` and `<m>` are indexes as in the feed list: `SettingParser.TryListIndex`, from 0 with no gap; a gap stops start-up and names the missing
entry.

| Check of the whole list | Key that the message names |
|---|---|
| no key `LabRadio:Timetable`, neither a value nor an entry; a value that is not empty; an empty value and entries | `LabRadio:Timetable` |
| the first `Start` is not `LabRadio:Programme:OnAirStart` | `…:<n>:Start` |
| a `Start` is not later than the one before, not before `OnAirEnd`, or no time | `…:<n>:Start` |
| a block is shorter than half of `LabRadio:Programme:PreparationLead` | `…:<n>:Start` of the block that is too short |
| a fifth entry with `News` = `true` | `…:<n>:News` |
| an id of no podcast feed, or of a dated show | `…:<n>:Shows:<m>` |
| neither `Shows` nor `Repeats`; both | `…:<n>:Shows` |
| `Repeats` in a block of the first half; the time of no block of the first half; a time that an earlier entry repeats | `…:<n>:Repeats` |
| a block of the second half without `Repeats` | `…:<n>:Repeats` |
| more than 20 planned requests to one host on a UTC day (`FetchEtiquette.DailyRequestCap`) | `LabRadio:Feeds:<n>:Url`, as in M9 |

- First half: `Start` before the middle between `OnAirStart` and `OnAirEnd`. Lengths are those of the local times.
- Planned requests to a host: robots.txt 1; a news feed as in M9; a dated show 1 for each news block; a lasting show 1.

## Director host: other keys

| Key | Change | Valid values | Start value |
|---|---|---|---|
| `LabRadio:Programme:SlotTime` | removed; a value that is still set stops start-up | – | – |
| `LabRadio:Programme:MinimumLength` | new rule | as before, and at most half of `PreparationLead` | `00:02:00`, unchanged |
| `LabRadio:Playback:Margin` | highest value | `00:00:01`–`00:00:10` (until M10 30 s) | `00:00:05`, unchanged |
| `LabRadio:Archive:StockDownloadsPerDay` | highest value; counts for each UTC day | 0–60 (until M10 10) | 45 |
| `LabRadio:Playback:SinkControlTimeout` | removed with Story 4 (station surfaces) | a value that is still set has no effect | – |
| `LabRadio:Mcp:HistoryMaxPageSize` | removed with Story 4 | a value that is still set has no effect (FR-037) | – |

`PreparationLead`, the time limits of the steps and `Podcast:FitAllowance` keep their rules and start values.

## Audio output agent (`src/LabRadio.AudioOutput.Host`)

An environment file of its own. It holds no other token of the radio.

| Key | Required | Valid values | Start value |
|---|---|---|---|
| `LabRadio:AudioOutput:Token` | yes | a secret of at least 32 characters | – |
| `LabRadio:AudioOutput:Port` | yes | 1024–65535 | – |
| `LabRadio:AudioOutput:BindAddresses` | no | as `LabRadio:Director:BindAddresses`; unset means loopback only | unset |
| `LabRadio:AudioOutput:Sink` | yes | a node name, as `LabRadio:Playback:Sink`, with the same value | – |
| `LabRadio:AudioOutput:TimeZone` | yes | an IANA time zone | that of the programme |
| `LabRadio:AudioOutput:UnmuteTime` | yes | local `HH:mm` | – |
| `LabRadio:AudioOutput:CallTimeout` | yes | `00:00:01`–`00:00:09`: one whole call of a tool, its wait for an earlier call and all its commands | `00:00:05` |
| `LabRadio:AudioOutput:StateFolder` | yes | an existing, writable, absolute folder that belongs to this agent only | – |
| `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_EXPORTER_OTLP_HEADERS` | yes | as for the hosts (`HostSettings`) | – |

`Kestrel:Endpoints` must be absent, as for the hosts.

## Display program

| Key | Required | Valid values | Start value |
|---|---|---|---|
| `LabRadio:Display:AudioOutputUrl` | yes | base URL of the agent: `http` or `https`, a loopback host, no path (`SettingParser.TryLoopbackBaseUrl`) | – |
| `LabRadio:Display:AudioOutputToken` | yes | the token of the agent: at least 32 characters, different from `LabRadio:ControlToken` | – |

`LabRadio:Display:RequestTimeout` (range and start value 6 s unchanged) holds for the calls to the agent too. From Story 4 it must be greater
than `LabRadio:AudioOutput:CallTimeout`, which takes the place of `LabRadio:Playback:SinkControlTimeout` in this rule. No program sees both, so
`deploy/labradio.env.example` says it, as today.

The key names of the two programs differ, so a file that is copied by mistake does not start the other program.

## Import tool, command `stories`

Uses the keys of the pairs import (`LabRadio:Import:*`) but `ClipHost` and `MaxClipBytes`. New:

| Key | Required | Valid values | Start value |
|---|---|---|---|
| `LabRadio:Import:StoryList` | yes | absolute path of the hand-written list ([records.md](records.md), "Story list") | – |
| `LabRadio:Import:MaxStoryBytes` | yes | 1–67,108,864 | 33,554,432 |

## Not settings

Fixed by the specification: two preparations at once, 2 downloads in one preparation, 2 starts of an episode or story a day, 60 s of early
start, 10 s of silence, 7 and 30 days, 5 minutes for a story that bridges, 1 to 6 blocks of 5 to 60 minutes and 2 hours for a development
run. Chosen in plan.md, "Complexity Tracking": 10 s between two touches of `playout/on-air`, 8 days of whole records in memory, 2 s
between two looks at the sink, 500 ms between two questions of the display.
