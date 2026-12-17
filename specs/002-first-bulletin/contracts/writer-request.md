# Contract: writer request (M1)

The writer is a `ChatClientAgent` over `Microsoft.Extensions.AI.OpenAI` 11.0.1 (OpenAI 2.15.0) and
the model server's OpenAI-compatible route. Sample endpoint `http://gpu-board.example:PORT`
(AGENTS.md 9.2).

## Prompt

- Resource: `src/LabRadio.Director.Host/Writer/writer-v2-title.txt`, byte-identical to the G3
  frozen T prompt, LF line endings.
- SHA-256 of the raw bytes: `08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c`
  (G3 record). Checked at start-up; a mismatch stops start-up (FR-010).
- M1 sends the title alone (form T): the `[user]` section is `Title: {title}`, so the user
  message is `Title: <item title>`, with no lead text. This rendered user message is the writer
  input text (data-model.md `WriterInput`). No dateline strip
  and no lead cut exist in M1; they are built only if the G3 counted run picks form F.
- Sections: lines before `[system]` are not sent; `[system]` (trimmed) → agent instructions →
  system message; `[user]` (trimmed), `{title}` replaced by the item title → user message.

## Health

`GET <BaseUrl>/health`, `Authorization: Bearer <api key>`, each poll ends at `Writer:CallTimeout`
on `TimeProvider`; 200 = healthy. Live mode only, polled every `Writer:HealthPollInterval` up to
`Writer:HealthWait`, inside the news budget (FR-012).

## Chat request

`POST <BaseUrl>/v1/chat/completions`, `Authorization: Bearer <api key>`, sent by the adapter:

```json
{
  "model": "<Writer:ModelFile>",
  "messages": [
    {"role": "system", "content": "<[system] section>"},
    {"role": "user", "content": "Title: <item title>"}
  ],
  "temperature": 0,
  "seed": 42,
  "max_completion_tokens": 128
}
```

- One request per item, a new session (`session: null`), no history, no tools.
- No `chat_template_kwargs`: thinking is off by the server start flag (research.md R7).
- `max_completion_tokens` comes from `ChatOptions.MaxOutputTokens` = `Writer:MaxOutputTokens`;
  the server-side cap is `--n-predict` with the same value, set at deploy; a board check verifies
  that a long reply stops at the cap (research.md R6). No experimental API, no `Patch`.
- `content` may be serialised as a string or as one text part; the test pins the texts, not the
  shape (research.md R8).
- Transport: `NetworkTimeout` and `HttpClient.Timeout` infinite, SDK retries 0, each attempt ends at
  `Writer:CallTimeout` on `TimeProvider`. Project retry: one, after `Writer:RetryDelay`, on a
  timeout or a failure with no HTTP response; every attempt inside `Writer:ItemBudget` (FR-013).

## Reply checks (FR-011)

A writer error, the item drops, no `GateResult`:

- any `TextReasoningContent` with non-blank text (the adapter maps
  `choices[0].message.reasoning_content`);
- reply text with one of `<|think|>`, `<|channel>`, `<channel|>`, `<|turn>`, `<turn|>`,
  `<think>`, `</think>`, `<thinking>`, `</thinking>`, `<start_of_turn>`, `<end_of_turn>`
  (case-insensitive);
- a timeout or transport failure after the retry; an HTTP error status; a replay miss.

Otherwise the reply text becomes `Brief.text` and goes to `RestatementGate`; a blank text drops
there with rule `empty`.

## Replay key and corpus (FR-038)

- Key: lower-case hex SHA-256 over the UTF-8 bytes of
  `<prompt sha256>` + `\n` + `<writer input text>` + `\n` + `<Writer:ModelFile>`. No `programme_id`, no
  time.
- `live`: after each answered call, one record in `replay/writer.jsonl`
  ([state-root.md](state-root.md)).
- `replay`: the answer comes only from the corpus; no request leaves the host; a missing key is a
  writer error.
- The key is the call's idempotency key: the retry reuses it. It is logged and kept in the
  corpus; it is not sent to the model server.

## Fixture tests

- A fake model server records the body; a synthetic title pins messages, `temperature`, `seed`,
  the token-cap field and the absence of `chat_template_kwargs` (literals in the test).
- A reply with `reasoning_content` through the real adapter gives a writer error (FR-044).
