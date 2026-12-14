# Contract: A2A `speak` (speech agent)

Agent `labradio.speech`, A2A HTTP+JSON binding, message-only (no tasks). Every route needs the
control token (`Authorization: Bearer <control token>`); without it the reply is 401 and the
agent does not run.

| Route (relative to the speech base URL) | Purpose |
|---|---|
| `POST /speech/message:send` (and the other routes of the A2A HTTP+JSON group) | `speak` |
| `GET /speech/.well-known/agent-card.json` | hand-built agent card |
| `GET /audio/{id}` | stored audio, see [speech-http.md](speech-http.md) |

## Request

One user message with one `TextContent` holding the envelope as JSON. `op` and `version` are
also sent in `AgentRunOptions.AdditionalProperties` (A2A message metadata).

```json
{
  "op": "speak",
  "version": 1,
  "idempotency_key": "<string, 1-128 chars, [A-Za-z0-9._:-]>",
  "payload": { "text": "This is Lab Radio calling, read by Kokoro, a synthetic voice." }
}
```

Rules:

- `op` must be `speak`; `version` must be `1`; the metadata values, when present, must equal the
  envelope values.
- `payload.text`: at least 1 character after trimming and at most `LabRadio:Synthesis:MaxCharacters`
  (FR-009). A character outside the allow-list of [data-model.md](../data-model.md) ("Front-end
  word check") gives `no_phonemes` for its word, not `invalid_text`.
- The key of the stored audio does not depend on `idempotency_key`; the same spoken text (the request
  text after expansion) with the same synthesis profile always gives the same `id`.

## Reply

One agent message with one `TextContent` holding the envelope as JSON. Reply metadata is not
used (G4: it does not arrive).

Success:

```json
{
  "op": "speak",
  "version": 1,
  "idempotency_key": "<echo>",
  "result": { "id": "<64 lower-case hex chars>", "seconds": 3.42 }
}
```

Typed error (no `result`):

```json
{
  "op": "speak",
  "version": 1,
  "idempotency_key": "<echo, or null if missing or invalid>",
  "error": { "code": "no_phonemes", "message": "No phonemes for a word.", "detail": "東京" }
}
```

## Error codes (closed list)

| `code` | When | `detail` |
|---|---|---|
| `invalid_envelope` | not JSON, missing field, wrong type; `idempotency_key` fails its length or pattern; request metadata `op` or `version` disagrees with the envelope | field name, `idempotency_key`, or `metadata` |
| `unsupported_op` | the envelope `op` is not `speak` | the `op` value |
| `unsupported_version` | the envelope `version` is not 1 | the version |
| `invalid_text` | empty after trimming, over the cap | `length=<n>` |
| `no_phonemes` | a word fails the front-end word check | a word of the spoken text (equal to the request word unless an expansion rule rewrote it), or `U+XXXX` of a phoneme that only the full text produces |
| `verify_failed` | output silent or duration out of range | `silent` or `duration` |
| `synthesis_failed` | the engine returned no samples | none |

The reply echoes `idempotency_key` only when it passed validation; otherwise it is `null`, and
`detail` never repeats an invalid key. `message` and `detail` never hold secrets, host names or
paths (AGENTS.md 7, 10). An unhandled
server exception surfaces to the caller as `A2AException` (HTTP 500), not as a typed error.

## Agent card

Hand-built from configuration at start-up (AGENTS.md 9.4): name `labradio.speech`, a
description, version, one interface (`ProtocolBinding` HTTP+JSON, URL = the configured public
base URL + `/speech`), capabilities with streaming off, one skill `speak` (tags `tts`,
`english`), input and output modes `text/plain`.
