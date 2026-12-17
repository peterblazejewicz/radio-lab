# Contract: director control routes (M1)

Every route needs the control token (`Authorization: Bearer <control token>`); a missing or wrong
token gives 401 before any handler runs, and the fallback policy refuses unmapped routes (M0). No
token travels in a URL. The director binds loopback only in M1 (M0 `LabRadio:BindAddress` rule).

## Removed

`POST /control/ident` (M0) is removed: it opened the sink outside playout (FR-031). The
development trigger below replaces it (M0 named the ident route the first part of that trigger).

## `POST /control/prepare` (development trigger, FR-037)

Empty body. The route returns when the run is started or refused; preparation and air go on in
the background on the same workflow and playout path as a scheduled programme.

| Status | Body | When |
|---|---|---|
| 202 | `{"outcome":"started","programme_id":"2026-12-15.1"}` | started: development id = the current on-air day's `programme_id` + `.` + the next sequence number from 1; `start_at` = now; `hard_out_at` = that day's |
| 409 | `{"outcome":"busy"}` | the programme gate is held: a programme is being prepared, waits to air (running order written, before `start_at` or before the probe passes), or is airing |
| 409 | `{"outcome":"off_air"}` | now is outside the configured on-air hours |
| 403 | none | the remote address is missing or not loopback |
| 401 | none | missing or wrong control token |

Rules:

- A started run follows every programme rule: backstop, `missed_slot` (recorded under the
  development id), outcome, playout, as-run records. It never writes the last good bulletin.
- Its records do not make the day's `programme_id` terminal; its `played` records do not mark
  items as aired for a scheduled programme. It may re-air aired items: the items that no run has
  aired come first, then the aired ones (FR-006).
- A scheduled preparation that falls due while the gate is held waits for it, then starts under
  the `missed_slot` check.
- The handler catches every exception and returns 409 `busy` only for the gate; any other failure
  is logged and returns 500 with no body detail.

`outcome` values are constants of the route type; contract tests pin them as literals.
