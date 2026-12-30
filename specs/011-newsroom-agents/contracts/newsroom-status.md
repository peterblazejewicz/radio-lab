# Contract: newsroom status (M10)

AG-UI over HTTP: one `POST` starts one run, whose events come as Server-Sent Events. Package and version: plan.md, "New
packages".

## Route

`POST /newsroom` on the director host, the only AG-UI route of the radio.

| Request | Answer |
|---|---|
| sign-in cookie of the LAN page, or `Authorization: Bearer <read-only token>` | 200, `text/event-stream`, open until an end below |
| no credential, a wrong or expired one, the control token, the page token, a token in the URL | 401, no redirect |
| a ninth stream | 429; the eight go on. A request without a valid credential takes no place |
| body over 16,384 bytes | 413 |
| no JSON object, or a field of a wrong type | 400 |
| another content type | 415 |
| another method | 405 |

The body is the `RunAgentInput` of AG-UI; `{}` is enough. Messages, tools, state and context are ignored. The run and thread
id that a client sends come back in the first event of its own stream only. No session is kept.

## Events, in order

| Event | When |
|---|---|
| `RUN_STARTED` | first |
| `STATE_SNAPSHOT` | at once, with the present states |
| `STATE_SNAPSHOT` | after each change of a persona, one event for one change, none left out or joined |
| `STATE_SNAPSHOT` | after 10 s without an event: the present states again |
| `RUN_ERROR` | when the agent fails; a fixed text without a detail. The stream then ends. There is no `RUN_FINISHED`: a stream has no planned end |

```json
{"type":"STATE_SNAPSHOT","snapshot":{"personas":[
  {"id":"feed_intake","name":"Tape machines and messengers","state":"done","started_at":"2026-12-29T05:20:00+00:00","count":42},
  {"id":"item_filter","name":"Copytaster","state":"waiting","started_at":null,"count":0}
]}}
```

(Shortened: a snapshot always has 15 personas, in the order of their numbers.)

- Each snapshot is complete and replaces the one before. There is no `STATE_DELTA`.
- Exactly the five fields shown, always present; `started_at` is null only while `waiting`. States: `waiting`, `working`,
  `done`, `failed`.
- The streams that are open get the same changes in the same order, each within 1 s.
- Nothing else is sent: no headline, title, show, link, item id or reason (FR-016).

## Ends

| Cause | What the client sees |
|---|---|
| the client leaves | – ; its place is free |
| 1,024 changes wait for a client that does not read | the connection is cut |
| the director stops | the connection is cut at once; the stop does not wait |

A client connects again by itself and starts with the present states. A blocked client in quiet time is cut by the server's
own limit for slow readers, after about 5 minutes (Internal lab measurement).

## Log and trace

- One line at the start and one at the end of each stream, with the number of open streams; the end line has the cause. One
  line, with the type of the exception only, when the agent fails.
- No trace span is exported for this route, because a client could write text into it (`tracestate`, the query).
- No text of a client in any log, trace or file.

## Page

| Route | Content | Credential |
|---|---|---|
| `GET /page/newsroom` | the page: 15 personas with their cards, written by the server from the card files | cookie; without it, redirect to the sign-in |
| `GET /page/newsroom/source.js` | the one part that gets the data: opens the stream, gives each snapshot to the page, reports a loss, connects again | cookie; else 401 |
| `GET /page/newsroom/page.js`, `GET /page/newsroom/page.css` | display | cookie; else 401 |

- The headers of `/page` apply unchanged; the page loads nothing from another address and has no inline script or style.
- `page.js` knows `source.js` only through one function with two callbacks: new states, connection lost. An MCP App replaces
  `source.js`.
- Per persona: name, state as a word, start time in the local time of the programme (`LabRadio:Programme:TimeZone`), count.
  Opened: responsibility, kind, skills, limits, each limit with its mark, its source and, when no code enforces it, that
  statement.
- After the personas, "Notes on the cards" explains the marks, the kinds, the short names of the sources, which the cards cite,
  and the count.
- Connection lost: when the stream ends, or after 30 s without an event. The page says so, marks the states as old and tries
  again every 5 s. A 401 leads to `/page/sign-in` (`LanPageRoutes.SignInRoute`).
- `GET /page` (`LanPageRoutes.PageRoute`) has a link to it.
