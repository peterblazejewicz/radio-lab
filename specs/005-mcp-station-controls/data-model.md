# Data model: M4 MCP and station controls

Adds to the M1 to M3 data models ([../004-podcast-full-programme/data-model.md](../004-podcast-full-programme/data-model.md)
and the earlier ones), which stay in force. All new types are internal to
`LabRadio.Director.Host`; no contract record in `LabRadio.Contracts` changes. File forms:
[contracts/state-root.md](contracts/state-root.md); tool replies:
[contracts/mcp-tools.md](contracts/mcp-tools.md); page: [contracts/lan-page.md](contracts/lan-page.md).
Every value of a closed list below is one constant in the type that owns it.

## MuteState (new; `Playout/`)

| Field | Type | Rules |
|---|---|---|
| `on` | bool | only `mute` sets it true (FR-015) |
| `programme_id` | string? | the programme in progress at the `mute` call; null when off |
| `changed_at` | time? | UTC time of the last change; null when it has not changed since start-up and no file exists |

In memory only (not in the file): a pending unmute and a pending file removal, set by a failed
sink unmute or a failed removal and cleared when a retry succeeds (FR-014).

State transitions (FR-010, FR-011, FR-013 to FR-015). "Sink" is the sink-mute command of
research.md R5; a failed command changes nothing except where the row says so.

| From | Event | To | Sink | Writes |
|---|---|---|---|---|
| off | `mute` with a programme P in progress | on (P) | mute | file |
| off | `mute`, sink command fails | off | mute (fails) | nothing (`sink_control_failed`) |
| off | `mute` with no programme in progress | off | none | nothing (`nothing_to_mute`) |
| on (P) | `mute` | on (P) | none | nothing (`already_muted`) |
| on (P) | `unmute` | off | unmute | file removed |
| on (P) | `unmute`, sink command fails | on (P) | unmute (fails) | nothing (`sink_control_failed`) |
| off | `unmute` | off | none | nothing (`not_muted`) |
| on (P) | entry boundary | on (P) | mute again; a failure logs one error line | nothing |
| on (P) | P ends (every entry recorded or a programme-level record, at a gate release) or another programme holds the gate; a release at a host stop is not an end | off | unmute; a failure sets the pending unmute | file removed |
| off, pending unmute or removal | entry boundary | off | unmute when pending | file removed when pending |
| on (P) | restart, P not ended | on (P) | mute | nothing |
| on (P) | restart, P ended | off | unmute | file removed |
| no file, a file with `on` false, or a file that does not parse | restart | off | unmute | a file removed; one error log line when it does not parse |

Entry outcome (FR-012, FR-031; decided 2026-12-23): mute leaves the as-run log alone. Every entry
is recorded by its M1 outcome, mute on or off: `played` when its player returned true, failed and
skipped as in M1; content played while mute was on counts as aired. Mute writes no `muted`
outcome (`AsRunOutcome.Muted` stays in the M1 contract, unwritten) and no programme-level record.

## ProgrammeGate holder (changed; `Programme/`)

| Field | Type | Rules |
|---|---|---|
| `programme_id` | string | the holder, set by `Hold` |
| `phase` | enum | `preparing`, `waiting_to_air`, `airing` |

`Release()` clears it. The holder exists only while the gate is held (FR-011 "in progress").

## PlayoutState (new; published by `PlayoutService`)

| Field | Type | Rules |
|---|---|---|
| `state` | enum | `idle`, `probing`, `airing`; mute does not change it |
| `entry_index`, `kind`, `unit` | int?, `EntryKind`?, int? | set for `airing` (the entry on air); else null |

One immutable value replaced at each change; read by `status` only.

## SegmentSummary (new; `Workflow/`, file `programmes/<id>.segments.json`; decided 2026-12-23)

| Field | Type | Rules |
|---|---|---|
| `programme_id` | string | as the running order |
| `segments[].kind` | `SegmentKind` | `news`, `pairs`, `podcast`; one each |
| `segments[].status` | `SegmentStatus` | `ready`, `fallback`, `omitted` |
| `segments[].reason` | `SegmentReason`? | as the `SegmentResult` |
| `segments[].bulletin_built_at` | time? | the last good bulletin's build time on a news `fallback`; else null |

## CurrentProgramme (new; `Station/`)

Result of the resolver of research.md R8: either a programme (`RunningOrder`, `development`,
phase, skip reason, `SegmentSummary`?) or one page state `before_first_programme`,
`skipped_day` (reason), `next_programme` (slot UTC), `in_preparation` (slot UTC). Validation: the
on-air day is the UTC date of now; a programme that holds the gate stays current past 00:00 UTC.

## StatusReply (new; `Mcp/`)

The `status` reply of [contracts/mcp-tools.md](contracts/mcp-tools.md): `schema_version` 1,
`programme`, `playout`, `mute`, `health` (`speech`: `ready` | `not_ready` | `unreachable`;
`model_server`: `ready` | `unreachable`; `feeds[]`, `enclosure_hosts[]`), `gate_drops`
(`window_days` 7, `unparsable_lines`, per feed `items_checked` and `drops` per rule).

## HistoryPage and continuation (new; `Mcp/`)

| Field | Type | Rules |
|---|---|---|
| `records[]` | `AsRunEntry` + `development` | log order, as stored; at most the page size |
| `continuation` | string? | base64url of `1.<offset>.<fingerprint>`; null when nothing more matches |

`offset` ≥ 0 counts matching records already returned; `fingerprint` = first 16 lower hex of the
SHA-256 of the filter text (`p:<programme_id>`, `r:<from>/<to>` in UTC round-trip form, or `all`).
A page size of 1 to `HistoryMaxPageSize`; filters per FR-009.

## SignInAttempts (new; `LanPage/`, memory only)

Per remote address (an IPv6 address by its /64 prefix, an IPv4-mapped address unmapped): the monotonic timestamp of the window's first failed attempt and the failed-attempt count (a correct token does not count).
An attempt past `SignInAttempts` within `SignInWindow` is refused; an entry whose window has
ended is dropped at the next attempt.

## Sign-in cookie (new)

Cookie scheme ticket with one claim, the base64 SHA-256 of the LAN page token; persistent,
lifetime `CookieLifetime`, no sliding renewal; encrypted with the persisted data-protection keys
(FR-018, FR-020).

## Playlist (new; page only)

The entries of the current programme outside the podcast unit, by unit in index order, each with
its `audio_key` and display text (FR-025). The audio route accepts exactly these keys (FR-026).

## Settings (new and changed)

| Type | Keys |
|---|---|
| `LanPageSettings` (new) | `Token`, `CookieLifetime`, `SignInAttempts`, `SignInWindow` |
| `McpSettings` (new) | `HistoryMaxPageSize` |
| `DirectorSettings` (changed) | + `BindAddresses` (optional list), + `SinkControlTimeout` (required) |

## Changed readers and probes

| Type | Change |
|---|---|
| `AsRunReader` | + `Records()`: all records in file order |
| `JsonLines` | + a read that returns the records and the count of skipped lines |
| `SpeechReadiness` | + `CheckAsync` → `SpeechHealth`; `IsReadyAsync` = ready |
| `ModelServerHealth` | + `ProbeOnceAsync` (one poll, `CallTimeout`) |
| `FetchState` | + `LastRequestAt`, `LastOutcome` (optional) |
| `ProcessRunner` | waits for the exit after the kill of a cancelled run |
| `IAudioPlayer` | + `SetSinkMuteAsync(bool muted, CancellationToken)`: true when the sink command exited 0 (`PwPlayPlayer`: `wpctl`; `NoAudioPlayer`: no process, true) |
