# Research: M4 MCP and station controls

Plan research for [spec.md](spec.md). Sources, in the order AGENTS.md 5.7, A.3, A.5 and A.6
require: the local knowledge base (one fact used, marked "Internal lab note"; it holds no note on
the MCP server API, cookie sign-in, data protection or rate limiting); the vendored
`agent-framework-builder-dotnet` skill (`SKILL.md`, `references/integrations.md`); the pinned
packages; Microsoft Learn for ASP.NET Core 10; the M1 to M3 design and code (`src/`, `tests/` as
of the M4 specification commit, with the four bug fixes of 2026-12-22). Evidence marks as in M3:
**Read** (package source or code read), **Stated** (official documentation), **Inferred**,
**Board check** (verified at M4 exit, plan.md "Exit checks of M4"). No lab host, token or feed
text is given here.

## R1. Layout and packages

- **Decision**: no new project. The MCP server, the station status, the mute control and the LAN
  page go into `LabRadio.Director.Host` (Apache-2.0), in new folders `Mcp/`, `Station/` and
  `LanPage/`, plus changes in `Playout/`, `Programme/`, `Source/`, `Speech/`, `Writer/` and
  `Configuration/`. One new central pin: `ModelContextProtocol.AspNetCore` 2.4.0, referenced by
  the director host only; it pulls `ModelContextProtocol` and `ModelContextProtocol.Core` 2.4.0
  (exact `[2.4.0]` dependencies). The implement step adds the pin to `Directory.Packages.props`
  and one row to `THIRD-PARTY-NOTICES.md` (L.7): `ModelContextProtocol`,
  `ModelContextProtocol.Core`, `ModelContextProtocol.AspNetCore` 2.4.0, Apache-2.0, director
  host (MCP server).
- **Rationale**: lab-radio §7.1 pins 2.4.0, "the version MAF pins". **Read**:
  `microsoft/agent-framework` at tag `dotnet-1.29.0`, `dotnet/Directory.Packages.props`, pins
  `ModelContextProtocol` 2.4.0 (also an Internal lab note). nuget.org lists
  `ModelContextProtocol.AspNetCore` 2.4.0 (2.4.1 and 2.5.0 exist; not used, §7.1). **Read**
  (nuspec 2.4.0): licence Apache-2.0; `net10.0` asset; `ModelContextProtocol.Core` depends on
  `Microsoft.Extensions.AI.Abstractions` 10.11.0 and the director already resolves 11.0.1 through
  `Microsoft.Extensions.AI.OpenAI`, so NuGet takes the higher version and raises no downgrade
  error (**Inferred**, checked by the first Release build). Nothing touches the speech host or its
  GPL tree (L.1–L.3); `GplIsolationTests` stay unchanged.
- **MAF pattern (A.6)**: the skill names the official MCP C# SDK for MCP tools and states that a
  protocol adapter does not replace application authorization (`references/integrations.md`).
  MAF has no server-side MCP hosting package; `Microsoft.Agents.AI.Mcp` is client-side and is not
  used (lab-radio §7.1). No agent, no harness agent and no workflow change: playout stays a hosted
  service (lab-radio §3.5 "Shape"). The MCP lesson of M4 is server tools in front of an existing
  hosted service.
- **Alternatives**: a separate MCP host process (rejected: mute must reach playout in process,
  and a second host adds a second trust boundary); `WithToolsFromAssembly` (rejected: one explicit
  `WithTools<StationTools>()` keeps the tool list exactly four, SC-005 case 1).

## R2. MCP transport, route and trust (FR-001, FR-002, FR-004, SC-004 cases 1–3, SC-005 cases 1–2)

- **Decision**: `AddMcpServer().WithHttpTransport(o => { o.SessionMode = HttpServerSessionMode.Stateless; o.TimeProvider = <injected>; }).WithTools<StationTools>(RecordJson.Options)`
  and `app.MapMcp(McpRoute).RequireAuthorization(ControlTokenPolicy)` with `McpRoute = "/mcp"`.
  `ControlTokenPolicy` names the control-token scheme only, so the sign-in cookie never
  authenticates an MCP request. The authorization middleware refuses a missing or wrong token
  with 401 before the endpoint runs, so no tool runs (SC-004 cases 1–3). The token check is the
  existing `ControlTokenAuthenticationHandler` (SHA-256 of both values, then
  `CryptographicOperations.FixedTimeEquals`), unchanged.
- **Stateless** (**Read**, `HttpServerTransportOptions.cs`, `HttpServerSessionMode.cs`,
  `McpEndpointRouteBuilderExtensions.cs` at `modelcontextprotocol/csharp-sdk` tag `v2.4.0`,
  `4cbf42ef10`): `Stateless` is the 2.4.0 default; it maps POST only (no GET, DELETE or `/sse`),
  keeps no session, and the 2026-07-28 protocol revision removed sessions from Streamable HTTP.
  The four tools are request and reply; none sends server-to-client messages. Stateless also
  means no session state survives or leaks across requests and nothing grows with idle clients.
  Set explicitly so a later default change cannot switch it. `EnableLegacySse` stays off
  (obsolete; refused in stateless mode).
- **Tools** (**Read**, `McpServerToolAttribute.cs`, `McpServerBuilderExtensions.cs`): one
  `internal sealed class StationTools` marked `[McpServerToolType]`; `WithTools<T>` finds public
  and non-public methods with `[McpServerTool]` and builds one instance per call through the
  service provider. `[McpServerTool(Name = "status", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(StatusReply))]`;
  `history` alike with `ReadOnly = true`; `mute` and `unmute` with `ReadOnly = false`,
  `Destructive = false`, `Idempotent = true`, `OpenWorld = false`. The annotations reach the
  client as `readOnlyHint` and the others in `ToolAnnotations` (SC-005 case 2).
- **Replies and errors** (**Read**, `CallToolResult.cs`, `McpServerImpl.cs`): each tool returns a
  `CallToolResult` with `StructuredContent` (a `JsonElement` of the reply record) and one text
  block with the same JSON. A failure is `IsError = true` with `{"schema_version":1,"error":"<code>"}`, one fixed
  code from a closed list per tool ([contracts/mcp-tools.md](contracts/mcp-tools.md)). The SDK
  turns an exception that escapes a tool into `"An error occurred invoking '<tool>'."` and puts an
  exception message in the reply only for `McpException`; the tools never throw one and catch
  every exception into `internal_error`, so no exception text reaches a reply (FR-004, SC-005
  case 27). Argument binding failures are SDK protocol errors with no lab data.
- **Logs** (FR-004, SC-004 cases 18–19): each tool writes one line `MCP tool {Tool} ended:
  {Outcome}` with `programme_id` in the log scope when one applies, through one helper in
  `Mcp/`. The SDK's own lines name the tool and `IsError` only (**Read**, `McpServerImpl.cs`
  logger messages). No line holds a header: the control-token handler already logs the
  credential name and "missing", "not accepted" or "accepted" (AGENTS.md 7.4).
- **Telemetry**: the SDK has an `Experimental.ModelContextProtocol` activity source (**Read**,
  `Diagnostics.cs`). It is not added to the director's sources in M4: the tool log line is the
  required record, and a new exported source would first need a check of its attributes against
  AGENTS.md 10.4.
- **Browser requests**: the Streamable HTTP endpoint needs the bearer header; the director adds no
  CORS policy, so a page on another origin cannot send it (**Inferred**). No `Origin` check is
  added: the token is the guard (lab-radio §3.5 "LAN trust rule").
- **Test client** (**Read**, `Client/HttpClientTransport.cs`, `McpClient.Methods.cs`):
  `new HttpClientTransport(options, httpClient)` takes the test server's `HttpClient` (no
  socket), `HttpClientTransportOptions.AdditionalHeaders` carries the bearer header, and
  `McpClient.CreateAsync` connects. The types come transitively from the director host's
  reference, so the test project needs no package reference of its own.
- **Alternatives**: `Stateful` (rejected: sessions are gone from the current revision and add an
  idle store); a request filter for the logs (rejected: the helper is shorter and testable).

## R3. Bind addresses (FR-003, SC-010 cases 6 and 8, SC-004 case 17)

- **Decision**: a new optional indexed list `LabRadio:Director:BindAddresses:<n>` in
  `DirectorSettings`. Each entry is an IP literal that is not loopback (loopback is always bound
  by `LabRadio:BindAddress`), not unspecified (`0.0.0.0`, `::`), not multicast and not repeated;
  any other value stops start-up (exit 78, the key named). `AddDirector` adds one
  `Configure<KestrelServerOptions>` that calls `Listen(address, port)` for each entry with the
  shared `LabRadio:Port`. `HostSettings` keeps its loopback-only rule for `LabRadio:BindAddress`,
  so the speech host stays loopback only. Unset list = loopback only (SC-010 case 8).
- **Rationale**: lab-radio §3.5 "LAN trust rule": "Director host: the LAN address plus loopback".
  An unspecified address would bind every interface, which "only the addresses given" excludes.
  Kestrel fails start-up with an exception when a listed address is not on the machine
  (**Inferred**); that is a deploy error, named in `deploy/README.md`.
- The development trigger keeps its loopback check (`DevelopmentTrigger`, unchanged); SC-004 case
  17 tests it with a non-loopback remote address set by a test-host start-up filter. There are no
  display routes before M8.

## R4. Programme in progress and the programme gate (FR-005 phases, FR-011)

- **Decision**: `ProgrammeGate` records its holder: `Hold(programmeId, phase)` and a read-only
  `Current` (`programme_id`, phase), cleared by `Release()`. Phases: `preparing` (set by
  `PreparationRunner.RunAsync` at its start), `waiting_to_air` (set by the runner just before
  `Enqueue`, so playout never sees an older phase, and by playout at the start of `AirAsync`, which covers programmes adopted at
  start-up), `airing` (set by playout at `start_at`). The gate takes a `MuteControl` (R5) and, on
  each holder change and on `Release()`, tells it which programme starts or ends.
- **Rationale**: the spec defines "in progress" as the span in which a programme holds the gate
  (FR-011). The gate is already the one place that every start and end passes; the scheduler,
  the trigger and playout do not change their take and release calls. `status` reads the same
  state for the phases preparing, waiting to air and airing; not prepared, ended and skipped come
  from the files (R8).
- **Alternatives**: a separate tracker type (rejected: a second object that must follow the
  gate's take and release exactly); deriving "in progress" from files (rejected: preparation
  writes no file before its running order).

## R5. Mute (FR-010 to FR-016, FR-031, SC-003, SC-001)

Decided 2026-12-23 (lab-radio 2.9.16, §3.5 "Mute"): an everyday mute. The sound stops at once and
the programme goes on to its schedule with no audio.

- **State** (FR-011, FR-014): `Playout/MuteControl.cs`, owned by playout, holds `on`,
  `programme_id` and `changed_at` under one lock, and writes `playout/mute.json` with
  `AtomicFile.WriteJsonAsync` when mute turns on (the programme); `unmute` and the end of mute's
  programme remove the file (off needs no write, so it works on a full disk); a failed removal
  sets a pending flag that playout clears by removing the file at the next entry boundary or at
  the gate release, one error log line per failure (SC-003 case 23). Off has no change time on
  disk, so after a restart `changed_at` is null until the next change. At start-up
  `PlayoutService.StartAsync` loads it: a missing file is off;
  a file that does not parse is off with one error log line (FR-014, SC-003 case 22); a file that
  is on for a programme that has ended (a programme-level record, or a running order whose every
  entry has a record) is removed; else mute stays on (SC-003 case 17).
- **`mute`** (FR-010, FR-011, FR-015): the tool passes `ProgrammeGate.Current`. No programme →
  reply `nothing_to_mute`, no write, no record (SC-003 case 9). Already on → reply with the
  state, no write (case 7). Else, under the lock: mute on in memory; the registered player call,
  if any, is cancelled through its cut token; the lock is released; the file is written; the tool
  awaits the call's end task, which playout completes after the player call has returned and,
  for a cut entry, its `muted` record is on disk; the reply's `cut` names (`programme_id`,
  `entry_index`) of the entry whose audio was playing, else null (the lead-in, the probe, a
  `gap_after`, before air). A failed file write leaves mute on in memory and returns the reply
  with the error code `state_not_saved` (mute acts at once; only the restart survival is lost); a
  failed removal at `unmute` also replies `state_not_saved` and is retried (see State).
- **Player end before the reply** (FR-010, SC-001): `PwPlayPlayer` passes the caller token to
  `ProcessRunner`, which kills the process tree on cancellation and rethrows at once (**Read**,
  `ProcessRunner.RunCoreAsync`). The implement step adds a wait for the exit after the kill, with
  no time bound (a killed process ends; the kill is `SIGKILL` on Linux), so the cancelled call
  returns only after the child has ended. The shutdown path keeps its outcome.
- **Playout loop** (FR-011 to FR-013): the unit loop of `ProgrammeAir`, its skip reasons and the
  fit check stay as in M1 to M3 (SC-003 case 14). `ProgrammeAir` reads `MuteControl` at each
  entry boundary and registers each player call (an entry with its lead-in, a probe) with a cut
  token linked to the stopping token; `gap_after` delays are not cut.
  - Mute on at an entry boundary: no player call; the entry is recorded `muted` (reason null)
    when its `seconds` end, as a played entry is recorded when its player returns, then its
    `gap_after` runs; both delays on `TimeProvider` (case 3). No probe and no lead-in run; a due
    probe stays due (case 2).
  - A cut while the entry's audio plays: the entry is recorded `muted` at once (before the reply,
    case 1), and the rest of its planned time runs silent, counted from its start (the play start
    plus the lead-in), then its `gap_after`. A cut in the lead-in writes no record; the entry
    passes silent from its planned start and is recorded `muted` when its `seconds` end. A cut
    probe writes no record and stays due.
  - `unmute` takes effect at the next entry boundary: the silent entry keeps its time and its
    `muted` record (case 4); after a `gap_after`, before the first entry or between units, the
    next entry plays (case 5). A muted entry has a record and never plays again (case 6, M1
    FR-031).
  - Before the first entry that plays after `unmute`, a due probe runs (the readiness probe that
    mute left out, or the probe after a failed entry), also inside a unit (case 19). A probe that
    does not pass there ends the unit as a failed entry does (the rest `skipped`,
    `unit_incomplete`), and the M1 retry rule runs before the next unit.
  - The lead-in rule reads the last entry that played with sound; muted entries do not update it,
    so the lead-in is due before the programme's first entry with sound and after an idle gap of
    at least the limit (case 20).
  - Played-entry rules (FR-031): where M1 to M3 ask whether an entry or a unit played
    (`Resolve`, `EarlierReason`, `SkipUnrecordedAsync`), `muted` counts as played: a muted ident
    meets the ident rule (case 10), a muted content unit lets the sign-off play (case 11), and a
    muted first news unit lets the later news units play (case 12).
  - Mute before air: `AirAsync` waits for `start_at` as in M1, and the first unit runs with no
    probe. With mute on to the end, every entry is `muted` or `skipped` `hard_out` by the fit
    check (cases 13, 14). The programme-level branch of `SkipRestAsync` is reached only through
    the probe, which does not run while muted, so mute writes no programme-level record.
  - Restart (FR-012, FR-014, case 18): the loop goes on from the first entry that has no record,
    from the restart time, with no catch-up, so no entry is recorded `muted` for the time the host
    was down. A silent entry that the stop ended has no record and passes again. With mute on,
    the open entries of a unit whose earlier records are all `played` or `muted` pass silent; with
    mute off, or when the unit holds a `failed` or `skipped` record, the M1 `unit_incomplete` skip
    of such a unit stays (decided 2026-12-23). A `RunningOrder` found after `hard_out_at`
    follows M1 FR-028, `muted` counting as played.
- **End of mute** (FR-011, case 16): `unmute`; the gate's release of the muted programme (its
  end, by playout or by the runner); or the gate held by another programme (the muted one can no
  longer be in progress, because one programme holds the gate at a time). Each writes the file
  off. A development trigger while muted gets `busy` (the gate is held), unchanged.
- **Aired** (FR-031, case 15): readers count only `played` records under scheduled ids
  (`AsRunReader`), so a muted item, pair or episode stays selectable with no change.
- **Page** (FR-016, case 21): the page and audio routes do not read `MuteControl`.
- **Alternatives**: mute as a sink volume (rejected: it would need a second sink opener and
  leaves the process running); a programme-level `muted` record (rejected by FR-012); waiting for
  the end of the player through a poll (rejected: the end task is a signal, constitution "Test
  timing"); the earlier cut-and-skip model, in which mute held playout until `unmute` and a muted
  ident lost the rest of the programme (replaced by lab-radio 2.9.16); airing the ident again
  after `unmute` (rejected: a muted ident counts as played, FR-031).

## R6. Dependency health (FR-006, SC-005 cases 15–20)

- **Speech**: `SpeechReadiness` returns a three-value `SpeechHealth` (`ready` on 200, `not_ready`
  on any other answer, `unreachable` on a transport error or the `LabRadio:Speech:DownloadTimeout`
  timeout); `IsReadyAsync` stays as `== ready`, so preparation keeps its behaviour (M1 FR-047).
- **Writer's model server**: `ModelServerHealth` gains `ProbeOnceAsync`, the existing single poll
  with `LabRadio:Writer:CallTimeout`: 200 is `ready`, anything else `unreachable` (the spec gives
  two values). The news executor keeps `WaitHealthyAsync`.
- `status` runs both probes at once, so its reply time is bounded by the larger configured
  timeout; no new timeout setting (constitution II).
- **Feeds and enclosure hosts**: per feed of the feed list, `feed_id`, role, `enabled` (the
  `Enabled` flag, true where the feed has none) and the host state; per enclosure host of the
  podcast feed, its position in `EnclosureHosts` and the host state. Host state from
  `FetchStateStore`: `stopped` and `stop_reason`, `backoff_until`, the request count of the
  current UTC day (0 when `request_day` is another day) against `DailyRequestCap` (20). The last
  request's UTC time and outcome are not in the M3 state: two optional fields are added
  (`last_request_at`, `last_outcome`; [contracts/state-root.md](contracts/state-root.md)),
  written by the provider with each state write after a request. `last_outcome` is the HTTP status
  as three digits, or a fixed code (`transport_error` for any transport exception, the sender's
  existing snake_case failure codes); an exception type name is never stored. Hosts are named by
  `feed_id` and index only, never by host name (FR-004).

## R7. Gate drop rates (FR-007, SC-005 cases 21–23)

- **Decision**: `GateResultLog.ReadLatest` already keeps one row per (`programme_id`, `item_id`),
  the last one. `JsonLines.Read` gains a variant that also returns the count of skipped lines.
  The window is `now - 7 days <= at <= now` on the row's `at` (a persisted instant; the one
  subtraction is listed in the wall-clock scan allow-list, constitution IV). Per `feed_id` and
  rule (`number`, `name`, `overlap`, `empty`): drops and items checked (all rows of the feed in
  the window, pass and drop); plus the unparsable line count for the whole file. The 7 days are a
  policy constant (the spec value), not a setting.
- **Note**: the dedupe runs over the whole file before the window filter, so a repeat row outside
  the window cannot hide one inside it only when both carry the same (`programme_id`,
  `item_id`), which a restart run of the same programme writes within hours (**Inferred**).

## R8. Status reply and the current programme (FR-005, FR-021, FR-023)

- **One resolver** (`Station/CurrentProgramme.cs`) serves `status` and the page. Inputs: now (UTC),
  `ProgrammeGate.Current`, `RunningOrderStore`, `AsRunReader`, `ProgrammeClock`. The on-air day
  `D` is the UTC date of now (M1 FR-034). Order:
  1. The gate holds a programme with a running order (waiting to air or airing): it is current,
     also past 00:00 UTC.
  2. Else among the running orders with id `D` or `D.<n>` and no programme-level record, the one
     with the latest `start_at` is current ("newest written"; `start_at` orders a development run
     against the slot without file times).
  3. Else a state: `before_first_programme` (no running order and no as-run record at all);
     `skipped_day` (`D` has a programme-level record; its reason); `in_preparation` (the gate
     holds `D`, phase preparing); `next_programme` (none of these). The slot of `D` comes from
     `ProgrammeClock`: the local day whose `Day(...).ProgrammeId` equals `D`, among the local
     days of now minus one, now and plus one.
- **Phases** in `status`: `not_prepared`, `preparing`, `waiting_to_air`, `airing`, `ended` (every
  entry has a record) and `skipped` with its reason (a programme-level record). Playout state:
  `idle`, `probing`, `airing` (entry index, kind, unit) and `muted` (the same fields of the entry
  that passes with no audio), published by playout
  as one immutable value it replaces at each change.
- **Segment results**: the running order does not carry segment statuses and reasons, which
  `status` (FR-005) and the page (FR-021: news fallback, omitted segments) need. **Decision
  (decided 2026-12-23, spec FR-030)**: `RunningOrderExecutor` writes `programmes/<programme_id>.segments.json`
  (one record per segment kind: status, reason; for a news fallback the bulletin's build time)
  atomically, before the running order (also on a `content_omitted` skip, which writes no running order); `RunningOrder` stays unchanged as the spec requires. A
  missing file (programmes before M4) gives segments "unknown" in `status` and no marks on the
  page. Alternatives: an optional `segments` field on `RunningOrder` (rejected: the spec keeps
  `RunningOrder` unchanged); deriving the fallback by comparing audio keys with the last good
  bulletin (rejected: a later ready run overwrites it, and omitted reasons cannot be derived).
- **Schema versioning**: `schema_version` = 1 in every reply of the four tools; any change to a
  field name, type or meaning raises it. A contract test pins the field names with literals
  (constitution "Literals and constants"; SC-005 case 3).

## R9. History (FR-008, FR-009, SC-006)

- **Reader**: `AsRunReader` gains `Records()`, all records in file order (the private `ReadAll`
  made available); every in-process reader already goes through it, so `history` and in-process
  callers read the same records (SC-006 case 11).
- **Filters**: none; `programme_id` (exact); or `from` and `to` (ISO 8601 with an offset, compared
  as UTC instants on the record's `at`, `from` included, `to` excluded). Both kinds at once →
  `invalid_filter`; one bound alone, an unparsable bound, `to <= from` → `invalid_range`.
  `page_size` absent = the configured maximum; below 1 or above the maximum →
  `invalid_page_size`. Each record is returned as stored with `development` = the id form of
  `ProgrammeIds.IsDevelopment`.
- **Continuation**: base64url (no padding) of the UTF-8 text `1.<offset>.<fingerprint>`:
  version 1, the count of matching records already returned, and the first 16 lower hex of the
  SHA-256 of the filter's canonical text. Valid only when it decodes, has three parts, version 1,
  an offset ≥ 0 and the fingerprint of the request's own filter; else `invalid_continuation`. The
  log is append-only and an unparsable line is skipped the same way on each read, so an offset
  into the matching sequence stays stable. A continuation is returned only when more records
  match.
- **Alternatives**: a byte offset into the file (rejected: unparsable lines and filters make it
  harder to validate); a timestamp cursor (rejected: records can share `at`).

## R10. LAN page sign-in (FR-017 to FR-020, SC-004 cases 4–16)

- **Cookie scheme** (**Stated**, Microsoft Learn "Use cookie authentication without ASP.NET Core
  Identity", "API endpoint authentication behavior", `CookieAuthenticationOptions`,
  `AuthenticationSchemeOptions.TimeProvider`): `AddCookie(LanPageScheme)` with `Cookie.Name` a
  constant, `HttpOnly = true`, `SameSite = Strict`, `SecurePolicy = None` (no `Secure`, plain
  HTTP in v1), `ExpireTimeSpan` = `LabRadio:LanPage:CookieLifetime`, `SlidingExpiration = false`,
  `LoginPath` = the sign-in route, `TimeProvider` = the injected one (the ticket expiry runs on the
  fake clock in tests). Sign-in uses `IsPersistent = true`, so the cookie carries `expires` (the
  docs: without it the cookie lives for the browser session). The ticket is encrypted by data
  protection, so the cookie never holds the token readable (SC-004 case 11).
- **Policies**: `LanPagePolicy` names the cookie scheme only; the page and audio routes require
  it, so the control token never opens them (SC-004 cases 8, 9). The default and fallback policy
  stay the control-token policy (M0), so the cookie opens no control or MCP route. The sign-in GET
  and POST use `AllowAnonymous()`. The page route redirects to sign-in (302, the cookie handler's
  challenge); the audio route calls `DisableCookieRedirect()` (ASP.NET Core 10) and gets 401
  (**Stated**: "Configure the behavior for specific endpoints"; the 401 keeps a `Location`
  header).
- **Revocation by token change** (FR-020, SC-004 case 16): the sign-in adds one claim, the
  base64 SHA-256 of the LAN page token; `OnValidatePrincipal` compares it with the hash of the
  configured token in fixed time and calls `RejectPrincipal()` on a mismatch. A hash of a token
  of at least 32 characters inside an encrypted ticket reveals nothing usable.
- **Survives restart** (FR-020, SC-004 case 15; **Stated**, "Key storage providers", "Key
  management", "Configure ASP.NET Core Data Protection"): `AddDataProtection().PersistKeysToFileSystem(<state-root>/keys).SetApplicationName("labradio.director")`.
  Without persistence the key ring is in memory and every cookie dies with the process; without a
  fixed application name a deploy to another folder changes the isolation and the keys. Keys roll
  every 90 days and expired keys still decrypt, so any cookie lifetime works. An explicit store
  disables at-rest key encryption: the keys sit unencrypted in the untracked state root, beside
  the other state (AGENTS.md 9.1); ASP.NET Core logs a warning about it at start-up.
  `TempFileCleanup`'s `*.tmp` sweep does not touch `key-*.xml`.
- **POST** (FR-018, FR-019; SC-004 cases 12–14): the handler reads `Request.ReadFormAsync()` itself
  (no form parameter binding, so no antiforgery metadata is added to the endpoint), takes only
  the body field `token`, and ignores the query string, so a token in the query gets no cookie.
  Order: the rate limiter first, then the fixed-time compare (SHA-256 of both, then
  `FixedTimeEquals`), then `SignInAsync` and a 303 to the page. A wrong or missing token gets 401
  and the sign-in form with the text "Sign-in failed."; over the limit gets 429 with the same
  text; no reply says why. There is no sign-out.
- **Rate limit** (FR-019): **Stated**: `FixedWindowRateLimiterOptions` has no time-provider
  option, and the limiter reads the system clock, which the constitution forbids (IV) and which a
  fake clock cannot drive (constitution "Test timing"). **Decision**: a small
  `LanPage/SignInLimiter` keyed by the remote address (IPv4-mapped addresses unmapped): a fixed
  window from the first attempt, measured with `TimeProvider.GetTimestamp`; every attempt counts,
  also a correct one; past `SignInAttempts` in `SignInWindow` every attempt is refused until the
  window ends. Entries whose window has ended are dropped on each attempt, so memory stays bounded
  by the addresses of one window.

## R11. LAN page content, states and headers (FR-021 to FR-024, SC-007, SC-008)

- **Rendering**: server-side HTML from one renderer (`LanPage/PageRenderer.cs`) that writes every
  text through `HtmlEncoder.Default`; no script, no inline style, no Razor. Each unit is a
  `<section>`; the page shows the `programme_id`, a development mark, each entry's display text;
  each pair's Japanese and English (the `pair_japanese` and `pair_english` entries of one
  `ref_ids` pair id) with its credit line; the podcast show and episode title (the episode
  entry's display text), its credit and its publisher link, marked "on the room speaker only";
  the news source name (news entries' `credit`); a news fallback marked "earlier bulletin" (R8);
  each omitted segment named; the Kokoro credit as a fixed line ("English voice: Kokoro, a
  synthetic voice, https://huggingface.co/hexgrad/Kokoro-82M, Apache-2.0", the public URL of
  `THIRD-PARTY-NOTICES.md`). Markup contract: [contracts/lan-page.md](contracts/lan-page.md).
- **Links** (FR-024): only an absolute `https` URL becomes `<a href rel="noreferrer">`; any other
  value is text. The Tatoeba credit line is shown as text (it is one string).
- **Headers on every page reply** (sign-in GET and POST, page, 302, 401, 429):
  `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; media-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'`,
  `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`; set by one endpoint filter
  on the page group. The audio replies carry `nosniff` too.
- **States** (FR-023): R8 step 3; each with its UTC slot time where it has one; the page shows the
  state at load time only.

## R12. LAN page audio (FR-025, FR-026, SC-009)

- **Playlist**: one `<audio controls preload="none" src="/page/audio/<audio_key>">` per entry of
  the current programme, grouped by unit in running-order order, every unit except the podcast
  unit (its link included). No playlist script: each element plays on its own (the Assumptions
  allow a same-origin script but need none).
- **Route** `GET /page/audio/{key}`: the key must match `^[0-9a-f]{64}$` (else 404, no file
  access); it must be the `audio_key` of an entry of the current programme outside the podcast
  unit (else 404); the file `audio/<key>.wav` is served with `Results.File(..., "audio/wav",
  enableRangeProcessing: true)`; a missing file is 404 and the other entries still play.
  `episodes/` is never read by the page.

## R13. Configuration and numbers (FR-027, SC-010)

| Key | Valid | Recommended for `deploy/labradio.env.example` (placeholder there) |
|---|---|---|
| `LabRadio:LanPage:Token` | at least 32 characters; not equal to `LabRadio:ControlToken` | a new random secret |
| `LabRadio:LanPage:CookieLifetime` | `1.00:00:00`–`400.00:00:00` | `90.00:00:00` |
| `LabRadio:LanPage:SignInAttempts` | integer 1–100 | `5` |
| `LabRadio:LanPage:SignInWindow` | `00:01:00`–`1.00:00:00` | `00:15:00` |
| `LabRadio:Mcp:HistoryMaxPageSize` | integer 1–1000 | `100` |
| `LabRadio:Director:BindAddresses:<n>` | optional; R3 | the director board's LAN address |

- **Rationale**: 90 days is "long" (lab-radio §12) and well under 400 days, the cap that RFC
  6265bis sets for a cookie's `expires` (**Stated**, the IETF draft; browsers apply it); 5
  attempts in 15 minutes leave room for typing errors and make guessing a 32-character token
  hopeless; 100 records hold about five programmes of about 20 entries.
- Validated by two new settings types (`LanPageSettings`, `McpSettings`) and `DirectorSettings`
  through the existing `AddSettings` path; each failure names the key, never the value; exit 78
  (M0 contract). Tokens come only from user-secrets or the environment (AGENTS.md 7.2). The token
  equality check compares SHA-256 hashes in fixed time.

## R14. Carried refactors (FR-028, SC-011)

1. `FetchEtiquetteRegistry.DownloadEnclosureAsync` holds the multi-host loop (the open hosts, the
   hop hook, the gate releases); `FetchEtiquette` keeps the per-host steps (open, turn, outcome)
   as internal members and loses its `FetchEtiquetteRegistry` parameter; `EnclosureDownload`
   calls the registry.
2. The registry raises `OperationCanceledException` once when the sender reports a transport
   cancellation (`OperationCanceledException` or `TaskCanceledException` as the exchange failure),
   after the request is counted and with the backoff unchanged; the second check in
   `EnclosureDownload` goes. The one counted M3 expectation that changes, in the same commit:
   M3 SC-012 enclosure-host case (7), the doubled-backoff family (the 49th of 51),
   `HostFetchEnclosureTests.DownloadEnclosureAsync_TransportCancelledByNoToken_LeavesTheBackoffAsync`
   (2 rows): `Assert.Equal(failure, exchange.Failure)` becomes an
   `Assert.ThrowsAsync<OperationCanceledException>`; the asserts on the request count, the
   backoff and `markRequested` stay.
3. `FeedSourceService` computes the next podcast-day preparation start with `ProgrammeClock` and
   `Programme:PreparationLead` and passes it to `FetchFeedAsync`; `FetchEtiquette` and the
   registry drop `IOptions<ProgrammeSettings>` and `ProgrammeClock` (the private
   `NextDayFetchAt` goes). The wall-clock allow-list counts move with the code.
4. `EtiquetteSender.SendAsync` takes one request record (URL, headers, hop rule, sink, header
   check) plus the two hooks and the token: 4 parameters instead of 8; reviewed with (1).
5. A comment at `RunningOrderExecutor.s_numberWords` states that its length follows the largest
   pair count of the pairs executor.
- Test support code that builds these types changes in construction only; no other counted
  expectation changes (SC-011).

## R15. Done before M4 (FR-029, SC-013)

FR-029 and SC-013 are built: the commit "a publication time after the fetch counts as the fetch
time" adds `Source/EffectiveTime.cs` and its 4 tests, through the bug extension. M4 adds no
code for them; one task only checks that the 4 cases run in the gate and traces them.

## R16. Board-only real fetches (spec Assumptions)

Real fetches of the radio's feeds and enclosures run on the director board only; workstation
runs of the director use replays and hand-written fixtures; the Tatoeba import stays a
workstation tool. [quickstart.md](quickstart.md) states the rule; the implement step adds it to
`deploy/README.md`. No code enforces it (a configuration rule of the deploy).

## Coverage

| Spec item | Research |
|---|---|
| FR-001, FR-002, FR-004 | R2 |
| FR-003 | R3 |
| FR-005 | R4, R8 |
| FR-006 | R6 |
| FR-007 | R7 |
| FR-008, FR-009 | R9 |
| FR-010 to FR-016 | R4, R5 |
| FR-017 to FR-020 | R10 |
| FR-021 to FR-024 | R8, R11 |
| FR-025, FR-026 | R12 |
| FR-027 | R13 |
| FR-028 | R14 |
| FR-029 | R15 |
| Assumptions (board-only fetches) | R16 |
