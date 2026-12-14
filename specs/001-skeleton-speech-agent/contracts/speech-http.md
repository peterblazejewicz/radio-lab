# Contract: HTTP routes of both hosts (M0)

Every route needs the control token (`Authorization: Bearer <control token>`). A missing or
wrong token gives 401 before any handler runs (FR-019). No token travels in a URL. A fallback
authorization policy refuses any route that was mapped without an explicit policy.

## Speech host (loopback only)

| Method and route | Success | Errors |
|---|---|---|
| A2A routes under `/speech` | see [a2a-speak.md](a2a-speak.md) | 401 |
| `GET /speech/.well-known/agent-card.json` | 200, agent card JSON | 401 |
| `GET /audio/{id}` | 200, `audio/wav`, `Content-Length` set, the stored WAV (24 kHz mono, 16-bit PCM) | 400 when `id` is not `^[0-9a-f]{64}$`; 404 when not stored; 401 |

## Director host (loopback only in M0)

| Method and route | Success | Errors |
|---|---|---|
| `POST /control/ident` (empty body) | 200 after playback ends, body `{"outcome":"played"}` | 200 with `{"outcome":"failed","reason":"<reason>"}`; 409 `{"outcome":"busy"}` while an ident runs; 401 |

`reason` values: `speech_unavailable` (connection refused or timeout after the retry),
`speech_error` (typed error or HTTP error from the speech agent; the error `code` is logged),
`download_failed`, `sink_unavailable` (the player exits non-zero). The route catches every
exception and returns `failed`; the host keeps running (SC-005).

The route is the first part of the development trigger named in lab-radio §12. It is not a
station control for the listener persona.
