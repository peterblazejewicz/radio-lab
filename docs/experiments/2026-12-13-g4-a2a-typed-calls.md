# G4 (typed calls over A2A, kill test 1): experiment record

| | |
|---|---|
| Date | 2026-12-13 |
| Gate | G4, docs/ideas/lab-radio.md §9.1 |
| Machine | Workstation, Windows, .NET SDK 10.0.303, `net10.0`, Debug build |
| Network | Real sockets. Two processes: the test process (workflow and `A2AAgent`) and the echo host process (Kestrel). Loopback for all cases; case 5 also on the workstation's LAN IPv4 address. |
| Code | `spikes/g4-a2a-typed-calls/` (local, untracked: a disposable experiment, AGENTS.md rule 8.10) |
| Result | **PASS, 8 of 8 cases.** 28 of 28 tests passed in each of 3 runs (84 of 84). No fallback applies. |

All counts and timings in this record are internal lab measurements.

## 1. Criteria (quoted from lab-radio.md §9.1)

> One session, workstation. An echo `AIAgent` behind `AddA2AServer`, called from a workflow executor through `A2AAgent`: (1) envelope and metadata arrive (`AdditionalProperties`); (2) a `UriContent` comes back intact; (3) a small JSON `DataContent` round-trips (decides the envelope encoding); (4) a typed envelope `error` arrives, and a server exception reaches the caller as a failure it can catch; (5) bearer auth over plain HTTP works, card fetch included (`AllowAgentCardHostsInsecureHttp`, or `new A2AAgent(IA2AClient)`); (6) a call as long as the longest planned call survives; (7) 10 of 10 calls succeed from inside a workflow executor; (8) one trace in the dashboard spans the hop.
>
> Fallback: Data part fails: JSON in text (the default). Typed calls fail: E-A (typed MCP services). No joined trace: two traces joined by `programme_id`.

Additions to the criteria for this run (gate direction of 2026-12-13): case 4 also covers "server not listening" and "client timeout shorter than server delay", each passing when the executor catches the failure and the workflow emits no `WorkflowErrorEvent`; case 5 also runs against the LAN address; case 6 uses a 60 s server delay; case 8 is checked with an in-memory OpenTelemetry exporter, not a dashboard.

## 2. Set-up

- Echo agent: a custom `AIAgent` (no LLM) named `labradio.echo`, wrapped with `UseOpenTelemetry`, registered with `AddA2AServer(IHostApplicationBuilder, AIAgent, ...)` and mapped with `MapA2AHttpJson(agent, "/echo")`. The card is built by hand (one `HTTP+JSON` interface; URL from configuration) and served with `MapWellKnownAgentCard(card, "/echo")`. Every route has `RequireAuthorization()` with a static bearer scheme.
- Credential: a random 256-bit value per server start, passed to the host process through the environment. It is not written to logs or files.
- Client: `Executor<EchoRequest, EchoReply>` holds the remote agent and calls `RunAsync` with a new session per call, the envelope in the message, and `op`/`version` in `AgentRunOptions.AdditionalProperties`. The agent comes from the card (`A2ACardResolver.GetAIAgentAsync` with `allowedHosts` and `AllowAgentCardHostsInsecureHttp`) or from `new A2AAgent(new A2AHttpJsonClient(url, httpClient))`. The bearer header is added by a `DelegatingHandler`.
- Server-side evidence: the host records what the agent saw and its finished spans. Tests read both over an authorized diagnostics route that only test runs turn on.
- Tests: xUnit v3 on Microsoft Testing Platform. The test fixture starts the host build output with `dotnet` as a child process.

## 3. Results

| Case | Result | Evidence (tests; counts over 3 runs) |
|---|---|---|
| 1 Envelope and metadata arrive | PASS | `Case1_envelope_and_metadata_arrive_in_AdditionalProperties`: 3 of 3. The server agent read `op=echo`, `version=1` from `AgentRunOptions.AdditionalProperties` (values arrive as `JsonElement`); all four envelope fields equal. |
| 2 `UriContent` intact | PASS | `Case2_UriContent_comes_back_intact`: 3 of 3. URI string (with port and query) and media type `audio/mpeg` equal; the reply holds `TextContent` + `UriContent`. |
| 3 JSON `DataContent` round-trips | PASS | `Case3_small_JSON_DataContent_round_trips`: 3 of 3. It arrives at the server as `DataContent` and returns as `DataContent`, and the JSON value is equal both ways (`JsonElement.DeepEquals`): Japanese text, a non-BMP character, quotes, a backslash, a newline, `1.10` (raw text kept), 2^53+1, null, bool, nested arrays and objects. The bytes are **not** identical: the A2A SDK parses the data part and writes it again (394 B sent, 368 B received; escaping differs). Reference: the same payload as JSON in text: 3 of 3. |
| 4 Typed error; catchable failures | PASS | Typed `error` (`Case4a`): 3 of 3. Server exception, direct call (`Case4b`): `A2AException`, `InternalError`, message "HTTP 500: An internal error occurred." (no server detail): 3 of 3. In the workflow the executor catches it with 0 error events (`Case4c`): 3 of 3. Server not listening (`Case4d`): `HttpRequestException` caught, 0 error events: 3 of 3. Client timeout 2 s against a 5 s server delay (`Case4e`): `TaskCanceledException` caught, 0 error events: 3 of 3. |
| 5 Bearer auth over plain HTTP, card fetch included | PASS | Loopback and LAN address, each 3 of 3: card fetch with bearer, then a call through the card agent (`Case5a`); a call through `new A2AAgent(IA2AClient)` (`Case5b`). A missing or wrong credential (`Case5c`, 2 variants): card GET 401, `message:send` 401, the card resolver throws `A2AException` (`InternalError`, inner `HttpRequestException` 401), and the `A2AAgent` call throws `A2AException` "HTTP 401: Unauthorized"; the agent did not see the request. A card with an `http` interface without `AllowAgentCardHostsInsecureHttp` (`Case5d`) and a card host that is not in `allowedHosts` (`Case5e`) both cause `InvalidOperationException`. The LAN server is bound to a non-loopback IPv4 address (`Case5_lan_server_is_bound_off_loopback`). |
| 6 Longest planned call survives | PASS | `Case6_a_60_s_call_survives_with_the_default_HttpClient_timeout`: 3 of 3, server delay 60 s, elapsed 60.1 s. Client timeout in force: `HttpClient.Timeout` default 100 s (the spike's `EchoClient.CreateHttpClient` sets no timeout); no Kestrel request timeout is set. |
| 7 10 of 10 calls from a workflow executor | PASS | `Case7a`: 10 runs of 1 call, 10 of 10 per run, 30 of 30 total. `Case7b`: 10 calls in one handler, 10 of 10 per run, 30 of 30 total. 0 error events. |
| 8 One trace spans the hop | PASS | `Case8_one_trace_spans_the_hop_across_two_processes`: 3 of 3. There is one trace id from the test root span through the workflow spans (`invoke_workflow`, `executor.process echo-call`), the client `invoke_agent`, `A2AClient/SendMessage` and `System.Net.Http` `POST`, into the server process: `Microsoft.AspNetCore` request span (`HasRemoteParent` true, parent = the client HTTP span id), `REST.SendMessage`, `A2AServer.SendMessage`, and the server `invoke_agent`. The server records the same trace id in `Activity.Current`. Its process id differs from the test process id. |

Information only (not gate criteria), 3 of 3 each:

- An exception that escapes the executor ends the run with `ExecutorFailedEvent` and `WorkflowErrorEvent` and no output (agrees with research §9.10).
- `ErrorContent` returned by the server agent does not arrive; the client gets no content (agrees with research §9.5).
- Reply metadata: the server agent sets `AdditionalProperties` on its `AgentResponseUpdate`. The client finds the key neither on `AgentResponse.AdditionalProperties` nor on the message. The cause was not examined.

## 4. Envelope encoding

G4 result: `DataContent` (`application/json`) round-trips intact at the JSON value level, so the switch condition of lab-radio.md §3.5 ("Envelope encoding") is met. The wire bytes change, so an idempotency key or content hash must not be computed over the received bytes of a data part; hash a canonical form or the typed record. JSON in text also round-trips.

## 5. Package versions used

All exact versions of lab-radio.md §7.1 exist on nuget.org and are used through Central Package Management (`CentralPackageTransitivePinningEnabled`).

| Package | Version | Note |
|---|---|---|
| `Microsoft.Agents.AI`, `Microsoft.Agents.AI.Abstractions`, `Microsoft.Agents.AI.Workflows` | 1.29.0 | Abstractions added for the contracts project (MAF lock-step) |
| `Microsoft.Agents.AI.A2A` | 1.29.0-rc1 | |
| `Microsoft.Agents.AI.Hosting.A2A`, `.Hosting.A2A.AspNetCore` | 1.29.0-preview.261207.1 | |
| `A2A`, `A2A.AspNetCore` | 1.0.0-preview4 | |
| `System.Text.Json` | 11.0.1 | Transitive pin, see §6 |
| `OpenTelemetry`, `OpenTelemetry.Exporter.InMemory` | 1.21.0 | Spike only |
| `xunit.v3.mtp-v2` | 4.0.4 | Spike only |

Transitive, not pinned: `Microsoft.Extensions.AI(.Abstractions)` 11.0.1 (from MAF).

## 6. Facts that contradict or extend the documents

1. lab-radio.md §5.1: "Its code runs in `RunCoreAsync`". The MAF A2A handler calls `RunStreamingAsync` for every new message, the non-streaming `message:send` included, and aggregates the updates into one message (`Microsoft.Agents.AI.Hosting.A2A/A2AAgentHandler.cs`, `HandleNewMessageAsync`, at tag `dotnet-1.29.0`). The speech agent's code must therefore run in `RunCoreStreamingAsync`. The spike lets both methods call one shared method.
2. research §9.5: "`A2AServerServiceCollectionExtensions` is class-level `[Experimental]` … Every host needs warning suppressions." With `AddA2AServer(IHostApplicationBuilder, AIAgent, ...)`, `MapA2AHttpJson(IEndpointRouteBuilder, AIAgent, string)` and a lambda for `A2AServerRegistrationOptions`, the host compiles under `TreatWarningsAsErrors` with **no** suppression (clean build). The client side does need `MAAI001` for `A2AAgentOptions.AllowAgentCardHostsInsecureHttp`; `new A2AAgent(IA2AClient)` needs none. Consequence for lab-radio.md §3.5 ("Package pinning"): the suppression goes where the A2A client code is, not only in hosts that serve A2A.
3. Not in the documents: MAF A2A hosting 1.29.0-preview.261207.1 depends on `System.Text.Json` 11.0.0. That version has two high-severity advisories (GHSA-jhxf-6qff-p2jg, GHSA-mr7c-36pq-2g89; fixed in 11.0.1), and NuGet audit (`NU1903`) fails the build under `TreatWarningsAsErrors`. A central transitive pin to 11.0.1 fixes it without a MAF bump.
4. Not in the documents: `A2ACardResolver` wraps an HTTP failure of the card fetch in `A2AException` with `InternalError`. The status code (401) is only on the inner `HttpRequestException`.
5. Not in the documents: `HttpClient.Timeout` raises `TaskCanceledException`, an `OperationCanceledException`. Research §9.10 says an `OperationCanceledException` thrown in a handler ends the run. So an executor must catch a timeout when the run's own token is not cancelled; a blanket "rethrow every `OperationCanceledException`" filter would turn a speech timeout into a run failure.
6. research §9.5 ("`AgentRunOptions.AdditionalProperties` travel as A2A metadata") holds for requests. In the reply direction, the agent's response properties were not seen by the client (section 3, information). The envelope carries `op` and `version` in the reply, so the contract does not depend on reply metadata.
7. research §9.2: a typed `Executor` that holds the `A2AAgent` was "Inferred"; it now runs (cases 1 to 8).

## 7. Deviations from the plan

- Case 6 uses a 60 s server delay (gate direction), not the 30 s first planned.
- Case 8 uses an in-memory exporter on each side instead of a dashboard (gate direction).
- Case 4 has two more failure modes, and case 5 also runs on the LAN address (gate direction). Cross-machine calls were not tested; both processes run on the workstation.
- The workflow uses a typed executor that holds the `A2AAgent`, not `A2AAgent.BindAsExecutor`.
- Packages that are not in lab-radio.md §7.1 were added: `Microsoft.Agents.AI.Abstractions` 1.29.0, `System.Text.Json` 11.0.1 (security pin), OpenTelemetry 1.21.0 and xUnit v3 4.0.4 (spike only).
- The echo host has test-only diagnostics routes (spans, observations), enabled by an environment variable and behind the same bearer auth.
- Bearer auth is a small static-credential authentication handler, not JWT.
- Only a Debug build on `win-x64` ran; no linux-arm64, Release or board run.

## 8. Commands

From `spikes/g4-a2a-typed-calls/`:

```
dotnet build G4.slnx
G4_STATE_DIR=<state-root>/experiments/g4/runN dotnet test --project tests/G4.Tests/G4.Tests.csproj --no-build --report-xunit-trx --results-directory <state-root>/experiments/g4/runN
```

`G4_LAN_ADDRESS` sets the LAN IPv4 address for case 5; without it the fixture picks the first IPv4 address of an interface with a gateway. Raw output (console, TRX, server logs, observed facts) is written to `<state-root>/experiments/g4/run1` to `run3` and is not tracked.

## 9. Open questions

- Cross-board A2A (M6) over the real LAN, between two machines.
- Calls longer than 100 s need an explicit `HttpClient.Timeout`. Which value should the director host set per remote agent?
- Card fetch (needs `MAAI001` and an `allowedHosts` list) or a configured interface URL with `new A2AAgent(IA2AClient)`?
- Why does reply metadata not arrive? Only matters if a reply ever needs metadata outside the envelope.
- Streaming (`SupportsStreaming` true) and linux-arm64 were not tested.
