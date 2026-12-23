# Quickstart: validate M4 (MCP and station controls)

Runnable checks for [spec.md](spec.md). Contracts: [contracts/](contracts/). Placeholders:
`<state-root>`, `<workstation-state-root>` (under `.experiments/`), `director.example`, `PORT`,
`<token>`, `<page-token>`; real values live only in untracked files or the shell environment
(AGENTS.md 9.1–9.3). Lab times are UTC. Commands run from the repository root.

## Prerequisites

- The M1 to M3 prerequisites ([../004-podcast-full-programme/quickstart.md](../004-podcast-full-programme/quickstart.md)).
- The keys of [contracts/configuration.md](contracts/configuration.md) in the director's untracked
  environment file: the LAN page token (a new secret, not the control token), the cookie
  lifetime, the sign-in limit and window, the `history` page size, the sink-control timeout, and on
  the board the bind list with the board's LAN address. `git check-ignore` confirms the file is ignored before the first
  run (AGENTS.md 9.3).
- **Real fetches on the director board only.** Only the director board fetches the radio's feeds
  and enclosures, so its per-host fetch state is the one record of the fetch etiquette.
  Workstation runs of the director use replays and hand-written fixtures and point no feed key at
  a real feed; the Tatoeba import stays a workstation tool. `deploy/README.md` states the same
  rule.

## 1. Delivery gate

```text
bash scripts/verify.sh
```

Expected: the Release build with 0 warnings (format verify included), every test passing with no
board, audio device, model server, network or real MCP client, and `reuse lint` clean. Counted:
SC-003 26, SC-004 19, SC-005 26, SC-006 11, SC-007 13, SC-008 7, SC-009 7, SC-010 9, SC-013 4.
SC-011: the diff of the M0–M3 test files since the M4 specification commit changes one
expectation only, in `HostFetchEnclosureTests.DownloadEnclosureAsync_TransportCancelledByNoToken_LeavesTheBackoffAsync`:

```text
git diff <spec-commit>..HEAD --stat -- tests/
```

## 2. Test filters per user story

```text
dotnet test --project tests/LabRadio.Tests -c Release --filter-class "LabRadio.Tests.Playout.Mute*"
```

| Story | Classes (`--filter-class`, wildcards allowed) | Counted |
|---|---|---|
| US1 mute | `LabRadio.Tests.Playout.Mute*` | SC-003 cases 1–23, 25, 26 |
| US2 watch | `LabRadio.Tests.Mcp.*`, `LabRadio.Tests.Station.*` | SC-005, SC-006; SC-004 cases 1–3, 18, 19 |
| US3 page | `LabRadio.Tests.LanPage.SignIn*`, `LabRadio.Tests.LanPage.Page*` | SC-004 cases 4, 6, 8, 10–16; SC-007; SC-008; SC-003 case 24 (page part) |
| US4 audio | `LabRadio.Tests.LanPage.Audio*` | SC-009; SC-004 cases 5, 7, 9; SC-003 case 24 (audio part, in `LabRadio.Tests.LanPage.PageMuteTests`) |
| Foundational | `LabRadio.Tests.Startup.*`, `LabRadio.Tests.Director.LanPageSettingsTests`, `LabRadio.Tests.Director.McpSettingsTests`, `LabRadio.Tests.Programme.DevelopmentTriggerTests`, `LabRadio.Tests.Source.*`, `LabRadio.Tests.Podcast.EpisodeChoiceTests`, `LabRadio.Tests.Workflow.SelectFilterTests` | SC-010; SC-004 case 17; SC-011; SC-013 |

## 3. Workstation run (optional, replays only)

Start the director against `<workstation-state-root>` with the speech host and replay settings of
M3, no bind list (loopback only), and an MCP client configured with the Streamable HTTP URL
`http://localhost:PORT/mcp` and the header `Authorization: Bearer <token>`.

- The client lists exactly `status`, `history`, `mute`, `unmute`; `status` returns
  `schema_version` 1.
- A request with no header is refused:

```text
curl -s -o /dev/null -w "%{http_code}\n" -X POST http://localhost:PORT/mcp
```

  prints `401`.

## 4. Mute on the director board (SC-001, M4 exit)

After deploy (`deploy/README.md`), with the bind list set to the board's LAN address, from the
workstation's MCP client at `http://director.example:PORT/mcp` with the control token, during a
programme with a podcast unit (scheduled, or a development run started on the board through the
loopback trigger):

1. While an entry plays, call `mute`. Pass per call: the reply has `outcome` `muted`, and the room
   speaker is silent when the reply arrives (listening check). 3 of 3 calls.
2. While an entry plays with mute on, call `unmute`; one of the three calls during the podcast
   episode. Pass per call: the reply has `outcome` `unmuted`, and the sound is back when the reply
   arrives, in the middle of the entry (listening check). 3 of 3 calls.
3. At the programme's end, `history` for the programme follows FR-012: each entry during which
   `mute` or `unmute` came is `played`; each entry played whole with mute on is `muted`.
4. Record in the M4 exit record: the call times in UTC, the entry of each call and its record, any
   delay heard between the reply and the change of sound, and the MCP client class used.

## 5. LAN page from a second LAN machine (SC-002, M4 exit)

1. Open `http://director.example:PORT/page` in a browser on a second LAN machine: the browser is
   sent to the sign-in page, which shows no programme text.
2. Sign in with `<page-token>`. The page shows the current programme's `programme_id`, every unit
   of its running order, and the Japanese and English of every pair. Pass: each pair's text equals
   the running order file `running-orders/<programme_id>.json` on the board: 1 of 1 programme.
3. Play 1 speech entry and 1 Tatoeba clip from the page's audio elements: 2 of 2 play (dropped
   under the contingency cut).
4. The browser's developer tools show the sign-in cookie as HttpOnly, SameSite Strict, not Secure,
   and the CSP header on the page reply.

## 6. M4 exit record

`docs/process-improvements.md` gets the M4 process table: sessions used against the plan of 3
(range 3–4), the late-task share and the escaped defects: 3 of 3 fields (SC-012). The exit record
under `docs/experiments/` holds the results of §4 and §5 with no host detail (AGENTS.md 3, 10),
and states the contingency-cut decision.
