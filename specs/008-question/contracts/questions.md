# Contract: questions (M7)

Adds to the control routes of M1 and the MCP tools of M4, whose rules stay in force: control token on every request (401), JSON in
snake_case, UTC times in ISO 8601 with `+00:00`, `structuredContent` and one text block with the same JSON. Values below are invented.
Contract tests pin every name, code and status as a literal.

## `POST /control/ask`

Empty body. Starts the stub question, at any time of the day. The checks run in the order of the table.

| Status | Body | When |
|---|---|---|
| 401 | none | missing or wrong control token |
| 403 | none | the remote address is missing or not loopback |
| 503 | none | the host stops, also when it stops while the session starts; no error log line |
| 409 | `{"outcome":"too_many_open"}` | 8 places are taken; no error log line |
| 500 | none | the session failed before its request appeared, or any other failure; one error log line |
| 202 | `{"outcome":"asked","question_id":"0f8fad5bd9cb469fa16570867728950e"}` | the question is open |

A repeat asks again: each 202 is a new question. After a lost reply, `pending_questions` shows whether one is open.

## MCP tools

The server now has six tools: those of M4 and these two. The schema version of every reply is 3
(`StationTools.SchemaVersion`).

| Tool | Annotations | Arguments |
|---|---|---|
| `pending_questions` | `readOnlyHint` true, `idempotentHint` true, `openWorldHint` false | none |
| `answer` | `readOnlyHint` false, `destructiveHint` false, `idempotentHint` true, `openWorldHint` false | `question_id`, `choice` |

Both arguments of `answer` are required strings. The input schema cannot show it (research.md R6), so the description says it:
`Answers an open question. Required: question_id (string), the id from pending_questions; choice (string), one of its choices.`

### `pending_questions`

```json
{"schema_version":3,
 "questions":[{"question_id":"0f8fad5bd9cb469fa16570867728950e",
   "text":"Is the room speaker loud enough?",
   "choices":["yes","no","not_sure"],"default":"not_sure",
   "asked_at":"2026-12-26T12:00:00+00:00","seconds_left":297}]}
```

- The oldest question first; an empty list when none is open. A question past its lifetime is not listed.
- `seconds_left`: whole seconds, rounded up, so a listed question never shows 0.

### `answer`

`{"schema_version":3,"outcome":"accepted"}`: the response is handed to the session. It does not promise that the session ends well; the
log has the end. The same choice again gets the same reply while the id is known, so a call with a lost reply can be repeated.

| Error | When |
|---|---|
| `unknown_question` | never given, no longer in the list of closed questions, from before a restart, ended by the host stop, missing, not a string |
| `already_answered` | another choice, or none, for an answered question |
| `expired` | the question has expired, whether or not the sweep has run |
| `question_failed` | the session failed, or did not take the response |
| `invalid_answer` | the question is open and in time, and the choice is not in its list, missing or not a string |
| `internal_error` | any other failure |

The order of the checks is in [data-model.md](../data-model.md). An error reply has the form of M4 (`ToolErrors.Reply`): `isError` true and
`{"schema_version":3,"error":"<code>"}`. No reply repeats an argument.
An argument has no length limit of its own: it is only compared, and the web server bounds the size of a request.

## Log and trace

| What | Level | Holds |
|---|---|---|
| end of a question, `answered` or `expired` | information | question id, end |
| end of a question, `failed` | error | question id, end, type of the failure |
| session failed before its request | error | session id, type of the failure |
| start of a question that fails before it has a session | error | type of the failure |
| sweep that fails for a question, outside the send; the question stays open for the next sweep | error | question id, type of the failure |
| sweep that fails as a whole; the next one comes at the next interval | error | type of the failure |
| host stop | information | number of sessions ended without a response, also 0 |
| host stop that fails | error | type of the failure |
| tool call | information | tool and outcome (M4) |

A send that throws in a sweep gives only the line of the `failed` question. The type of a failure is the type of the original exception:
the inner one of a `TargetInvocationException`, else the exception itself; `none` when a session ended with no exception and no output.

Tag `question_id`: on the request span that asks, on the span of the end executor inside the session, and on the request span that
answers, there only for an id that the host knows. Never in a log or a trace: a choice, an unknown id.
No log line of this project and no reply holds the text of an exception. A library can put it in its own log line or on a span, so no
exception of this project names a text of a client.
