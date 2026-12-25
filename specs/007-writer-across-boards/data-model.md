# Data model: M6 writer across boards

Adds to the M1 to M5 data models, which stay in force. Wire forms: [contracts/write.md](contracts/write.md).

## Contracts (`LabRadio.Contracts`)

| Type | Fields | Rules |
|---|---|---|
| `WritePayload` | `Title`, `AllowRecorded` | title not empty or white space, at most 1000 characters (`string.Length`) |
| `WriteResult` | `Text`, `PromptSha256`, `ModelFile`, `Source` (`model`, `corpus`), `Recorded` | `Text` can be empty (the gate drops it); `Recorded` is true when `Source` is `corpus` |
| `WriteErrorCode` | the nine codes of FR-005 | closed list, one fixed message each |
| `WriteError` | `Code`, `Message`, `Detail` | `Detail` is a field name, a contract word, or the operation or version that is not supported, as in `SpeechError`; never model text, an address or a path |
| `WriteEnvelope` | `Op`, `Version`, `IdempotencyKey`, one of payload, result, error | as `SpeechEnvelope` |
| `WriterHealthReply` | `ModelServer` (`ready`, `unreachable`, `not_used`) | body of the health route |

## Writer host (`LabRadio.Writer.Host`)

| Type | Role |
|---|---|
| `ModelSettings`, `WriterHostSettings` | the settings of [contracts/configuration.md](contracts/configuration.md) |
| `WriterAgent` | envelope in, envelope out; both run methods |
| `WriterService` | one call at a time; the limit; corpus or model; reasoning check |
| `WriterPrompt`, `ReasoningCheck`, `ReplayCorpus`, `RecordingChatClient`, `ReplayChatClient` | moved; prompt bytes, key and record form unchanged |
| `ModelFaultChatClient`, `ModelFaultException` | a model fault as the code of the reply with a fixed message: `model_unreachable`, `model_timeout`, `model_error` |
| `ModelServerProbe` | one health request to the model server |

Outcome of one `write` call, first match:

| Condition | Reply |
|---|---|
| envelope, metadata, operation, version or title not valid | `invalid_envelope`, `unsupported_op`, `unsupported_version`, `invalid_title` |
| the caller has gone | none; the call ends |
| the host's limit ends, in the wait or in the model call | `model_timeout` |
| `replay` mode, no record | `replay_miss` |
| reasoning in the reply, also in a recorded one | `reasoning` |
| a record, and `replay` mode or `AllowRecorded` | the record, `source: corpus` |
| no connection, or it breaks | `model_unreachable` |
| HTTP error status, a reply that does not parse, any other fault | `model_error` |
| else | the text, `source: model`, `recorded` true or false |

When the caller goes or the limit ends after the model's answer and before the append, the answer can stay unrecorded; the next
request for it asks the model server.

## Director

| Type | Change |
|---|---|
| `WriterClientSettings` (replaces `WriterSettings`) | keeps `BaseUrl` (now the writer host), `ItemBudget`, `CallTimeout`, `RetryDelay`, `HealthWait`, `HealthPollInterval` |
| `WriterClient` | new: `WriteAsync(itemId, title, resumed)`; the item budget, one retry |
| `WriterReadiness` | new, replaces `ModelServerHealth`: `CheckAsync`, `WaitReadyAsync` |
| `WriterHealth` | `ready`, `not_ready`, `unreachable` |
| `ModelServerState` | new values `not_used`, `unknown` |
| `HealthReply` | new field `writer` before `model_server` |

Result of one item on the director:

| Reply or fault | Retry | Item |
|---|---|---|
| text | no | to the gate |
| no answer, call timeout, `model_unreachable`, `model_timeout` | once, inside the item budget | dropped when the retry fails too |
| any other typed error, error status, unreadable reply, another key | no | dropped |
| the item budget ends | no | dropped |
| the news budget ends | no | the bulletin ends with the items done (M1) |
