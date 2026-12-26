# Contract: `write`, health and card of the writer host

All routes need `Authorization: Bearer <control token>`; else 401 with no body and no model call. HTTP+JSON binding of
A2A, no streaming. No route redirects.

## `POST /writer/message:send`

One user message with one text part, which holds the envelope as JSON. The metadata of the send request (in MAF the run options, not `message.metadata`) holds `op` and `version`
with the values of the envelope; a difference, or a missing one, is `invalid_envelope`.

Request:

```json
{"op":"write","version":1,"idempotency_key":"write:<sha256 of the title>:<32 hex>","payload":{"title":"<title>","allow_recorded":false}}
```

| Field | Rule | Error |
|---|---|---|
| `op` | `write` | `unsupported_op` |
| `version` | 1 | `unsupported_version` |
| `idempotency_key` | 1 to 128 characters of `[A-Za-z0-9._:-]` | `invalid_envelope`; the reply then has a null key |
| `payload.title` | a string; not empty or white space, at most 1000 characters (UTF-16 code units, `string.Length`) | not a string: `invalid_envelope`; else `invalid_title` |
| `payload.allow_recorded` | a Boolean; required | `invalid_envelope` |

The key pattern is that of `SpeechEnvelopeCodec.IsValidIdempotencyKey`, the 64 hexadecimal characters those of
`SpeechEnvelopeCodec.IsValidId`. Checked in the order of `speak`: shape, `op`, `version`, key, payload. An unknown field is ignored.

Success:

```json
{"op":"write","version":1,"idempotency_key":"<as sent>","result":{"text":"<text>","prompt_sha256":"<64 hex>","model_file":"<file>.gguf","source":"model","recorded":true}}
```

`source` is `model` or `corpus`. `text` can be empty.

Error:

```json
{"op":"write","version":1,"idempotency_key":"<as sent>","error":{"code":"model_timeout","message":"The model server did not answer in time."}}
```

| Code | Message |
|---|---|
| `invalid_envelope` | The envelope is invalid. |
| `unsupported_op` | The operation is not supported. |
| `unsupported_version` | The envelope version is not supported. |
| `invalid_title` | The title is empty or too long. |
| `model_unreachable` | The model server gave no answer. |
| `model_timeout` | The model server did not answer in time. |
| `model_error` | The model server gave an error or an unreadable reply. |
| `reasoning` | The reply held reasoning. |
| `replay_miss` | The corpus has no record for the request. |

The first three may have a `detail` with the field name or the unknown word, as `speak` has.

A reply is valid when it has `op` `write`, version 1, a valid or null key, and exactly one of `result` and `error`; a
result needs a non-null text, 64 lower-case hexadecimal characters, a file name and a known `source`. The director also
refuses a key that differs from the one it sent.

## `GET /health`

200 with `{"model_server":"ready"}`; the value is `ready` (its health route answered 200), `unreachable` (any other
answer, no connection, or the probe timeout) or `not_used` (`replay` mode, nothing is asked). The route does not wait for
a `write` call.

## `GET /writer/.well-known/agent-card.json`

Name `labradio.writer`; one HTTP+JSON interface at the configured public base URL plus `/writer`; one skill, `write`;
no streaming, no push notifications. The director does not read it.

## `status` (MCP), schema version 3

```json
"health":{"speech":"ready","writer":"ready","model_server":"ready","feeds":[],"enclosure_hosts":[]}
```

| `writer` | When | `model_server` |
|---|---|---|
| `ready` | the health route answered 200 with a readable body | the value of the body |
| `not_ready` | any other answer, a refused token included | `unknown` |
| `unreachable` | no connection, or no answer within the director's call timeout | `unknown` |

Every tool and error reply has `"schema_version":3`; no other field changes.

## Record on the writer host

`<state-root>/replay/writer.jsonl`, form and key as M1 (`ReplayRecord`, `ReplayCorpus.Key`). The director's old file of the same name is neither read nor
changed.
