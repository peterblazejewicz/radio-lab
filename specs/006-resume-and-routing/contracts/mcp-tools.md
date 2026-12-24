# Contract: MCP tools (M5 changes)

Everything in
[../../005-mcp-station-controls/contracts/mcp-tools.md](../../005-mcp-station-controls/contracts/mcp-tools.md)
stays in force (four tools, annotations, arguments, errors, replies) except the two points below
(FR-006, SC-002 cases 9 and 12).

## Schema version

Every tool reply and every error reply carries `"schema_version":2`. It is one version for the
server: a change of one reply raises it for all.

```json
{"schema_version":2,"error":"invalid_range"}
```

## `history` records

`records` are the as-run lines as stored, in log order, so an entry that played gives two records
(more when a cut continuity phrase played again).
`event` can be `started`; `outcome` is null on `started` and can be `interrupted` on `ended`
([as-run.md](as-run.md)). Page size and continuation count records, not entries.

```json
{"schema_version":2,
 "records":[
  {"programme_id":"2026-12-24","entry_index":4,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/2"],
   "scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:42+00:00","outcome":null,"reason":null,"development":false},
  {"programme_id":"2026-12-24","entry_index":4,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/2"],
   "scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:01:20+00:00","outcome":"interrupted","reason":null,"development":false}],
 "continuation":null}
```

`status` keeps its fields; its `phase` is `ended` only by the one rule of
[../data-model.md](../data-model.md) ("Programme ended"). `status`, `mute` and `unmute` change in
the version number only.
