# Research: M6 writer across boards

Plan research for [spec.md](spec.md). Sources, in the order of AGENTS.md 5.7, A.3, A.5 and A.6: the local
knowledge base (nothing from it is used here); the vendored `agent-framework-builder-dotnet` skill (custom
agent, A2A hosting, observability); the source of the pinned packages; the M0 to M5 design and code. Evidence
marks: **Read** (source or code read), **Run** (small run on the pinned packages, Windows workstation, loopback,
fake model server), **Inferred**, **Board check** (verified at the M6 exit, plan.md). `MAF:` stands for
`microsoft/agent-framework` at tag `dotnet-1.29.0`. Shapes: [data-model.md](data-model.md); wire and settings:
[contracts/](contracts/).

## R1. Projects and packages

- **Decision**: one new project, `src/LabRadio.Writer.Host` (Apache-2.0, web SDK), with the packages that the
  speech host and the director's writer use today; no new package. `Microsoft.Extensions.AI.OpenAI` leaves the
  director. Its tests stay in `LabRadio.Tests`: both sides are Apache-2.0, and the fakes and the replay seed are
  there. `WriterApp` registers and maps the host, as `DirectorApp` does, so a test can build it.
- **MAF pattern (A.6)**: a custom `AIAgent` in front of a `ChatClientAgent`, served with `AddA2AServer` and
  `MapA2AHttpJson`; the director calls it through `A2AAgent`.
- **Alternatives**: a second test project (rejected: it would share most of the fakes); the `ChatClientAgent`
  served directly (rejected: it has no typed envelope, G4).

## R2. The agent and the service behind it (FR-002, FR-005)

- **Decision**: `WriterAgent : AIAgent` reads and answers the envelope; one private method serves
  `RunCoreAsync` and `RunCoreStreamingAsync`. `WriterService` holds the lock, the corpus choice, the model call and
  its limit. The agent never lets an exception out except the caller's cancellation.
- **Reason (Run)**: an exception becomes HTTP 500 with a stack trace in the log, and the message of an `A2AException`
  goes to the caller as it is.
- **Licence**: the metadata check and the agent are written from the contract ([contracts/write.md](contracts/write.md))
  and the Apache-2.0 fake speech server, not from the GPL speech agent.

## R3. Envelope (FR-002)

- **Decision**: an internal header helper in `LabRadio.Contracts` holds the field names, the JSON options, the key
  pattern, the string reader and the header parse in its fixed order; it returns a neutral failure (kind, field, key
  to echo). `SpeechEnvelopeCodec` calls it and keeps its public surface; `WriteEnvelope` and `WriteEnvelopeCodec` are
  new beside it. One error enum per operation.
- **Gate**: `SpeechEnvelopeCodecTests` and `CompatibilityTests` pass with no edit.
- **Alternatives**: one generic envelope type (rejected in the clarification: it touches the `speak` types); one error
  enum (rejected: it widens the closed list of `speak`).

- **Title limit**: 1000 characters, a constant of the contract. M5 had none; the longest title of the M5 corpus is far below it,
  the context of the model server holds it with the prompt, and both boards share the value.

## R4. Cancellation, the lock and the limit (FR-009)

- **Fact (Run)**: when the caller closes or resets the connection, or cancels its own token, the agent's token fires
  within about 10 ms and the HTTP call to the model server ends. A reply that is a message is never detached from its
  request (Read). A caller that vanishes with no packet does not fire it (Inferred).
- **Decision**: the token goes to the lock and to the model call. One limit, `LabRadio:Model:CallTimeout`, starts
  when the call arrives and covers the wait for the lock and the model call; its end is `model_timeout`, and one log line
  says whether it came in the wait or in the call. Nothing is recorded then, so the retry asks the model server. So the host
  always answers before the director's call timeout, and an abandoned call holds the lock for milliseconds.
- **Alternative**: a limit of the model time only (rejected: wait and model time together could pass the director's
  timeout, and the typed error would reach nobody).
- **Board check**: that the token also fires on linux-arm64 (the runs were on the workstation), and that the model server
  frees its slot when the connection drops (quickstart §4).

## R5. What the director's client sees (FR-007, FR-008, FR-010)

| Server | Exception of the A2A client (Run) | Retry |
|---|---|---|
| refused, closed or reset connection | `HttpRequestException` | yes |
| no answer until the call timeout | `TaskCanceledException` | yes |
| 401, 404, 500, any error status | `A2AException`, no status property | no |
| not JSON, empty, wrong shape | `JsonException`, `NotSupportedException` or `A2AException` | no |
| typed `model_unreachable`, `model_timeout` | none: a reply | yes |
| **307** | followed by the default handler; the title reached the other address | no, after the fix |

- **Decision**: `WriterClient` with the catch rules of `SpeechClient`, the item budget and one retry. Its HTTP client
  and the one of the health route have `AllowAutoRedirect = false`. The message of an `A2AException` is never
  logged, because it can hold the remote body.
- The no-redirect handler is one registration of the director. The speech and download clients follow a redirect too; that is
  carried (bug `speech-calls-follow-redirects`), and its fix is then to use the same registration.

## R6. Model faults and trace content (FR-005, FR-019)

- **Fact (Run)**: one trace spans the director, the A2A call, the writer host, the `chat` span and the request to the
  model server, with the activity sources that the hosts register today. With capture off, no span or log line holds the
  title, the prompt or the reply, and none holds the key or the token. But (1) the environment variable
  `OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT=true` turns the capture on; (2) a model fault puts the model
  server's address or its whole error body into the status and the exception event of four spans.
- **Decision**: (1) `EnableSensitiveData = false`, set in code, on every agent of the three hosts (the speech
  host gets the news text), through one shared extension in `LabRadio.ServiceDefaults`; it wins over the variable
  (Run). (2) `ModelFaultChatClient`, a `DelegatingChatClient` directly
  over the adapter and so below the `chat` span, turns each fault into a `ModelFaultException` with a kind and a fixed
  message. The service maps the kind to the error code. That this cleans all four spans is Inferred from the source, not run;
  the trace test of the writer host checks it.
- The model server's address in the spans is accepted, as the speech host's is today: they stay in the lab
  (AGENTS.md 10.4).
- The writer host filters the request lines of the ASP.NET Core hosting category, as the director does.

## R7. Corpus on the writer host (FR-012 to FR-015)

- **Decision**: `ReplayCorpus`, `RecordingChatClient` and `ReplayChatClient` move. The service has two agents, as the
  director has now: one that asks the model server, one that asks the corpus first; `allow_recorded` chooses. In `replay`
  mode both answer from the corpus only.
- **Marks**: the two chat clients set the origin and "recorded" in the additional properties of the `ChatResponse`;
  `AgentResponse` takes them over (Read, `MAF:` `Microsoft.Agents.AI.Abstractions/AgentResponse.cs`). The first test of
  the writer host proves that both marks pass the built agent with its telemetry wrapper; a missing mark is a failure, not a
  default. If they do not pass, the service does the corpus work itself and the two clients go.
- A failed append is caught in `RecordingChatClient`: one error line, "not recorded", the text is returned. The caller's
  cancellation is not caught there.
- The corpus is read after the lock is taken, so a retry finds the reply of the attempt before it.
- `allow_recorded` = the run is resumed, or the call is the retry.

## R8. Health (FR-011, FR-016)

- **Decision**: `GET /health` on the writer host asks `GET <model base URL>/health` once, with its own timeout
  (`LabRadio:Model:ProbeTimeout`), outside the lock. The director's `WriterReadiness` replaces `ModelServerHealth`: one
  request gives both states; the wait loop, its interval and its end stay.
- **Alternative**: the agent card as the health check, as for speech (rejected: it says nothing of the model server).

## R9. Shared start-up code

- **Key ring (Run)**: `AddAuthentication()` registers data protection, which writes a key file into the home folder
  of the account at each first start. `AddControlTokenAuthentication` registers the scheme through
  `AddAuthenticationCore` instead, with the web encoders and the `TimeProvider` that `AddAuthentication()` also registers
  (without the `TimeProvider` every request gave 500): 0 keys, and 401, 401 and 200 for no, a wrong and the right token. The
  speech host gets the same cure; the director keeps its ring in the state root for the page cookies.
- **Bind list (FR-006)**: the reader of the director's list and its Kestrel step move to `LabRadio.ServiceDefaults`
  with the key as a parameter; messages unchanged. The speech host does not call it.
- **Base URLs (FR-018)**: one helper beside `SettingParser.BaseUrl` refuses a query, a fragment and user
  information, also an empty `?` or `#`; five settings use it.
- **Keys**: each key literal stands once in `src/` (constitution, "Literals and constants"). `LabRadio:PublicBaseUrl`
  moves to `LabRadio.ServiceDefaults`, because two hosts read it. The writer host's own keys are new names
  (`LabRadio:Model:*`), so the four keys that the director refuses stay declared in the director only.

## R10. Director after the move

- `WriterClient`, `WriterReadiness` and the smaller `WriterClientSettings` stay in `Writer/`. `NewsExecutor` loses the mode
  check and `ReplayMissException`. The start-up check of the prompt moves. `status` gets `health.writer`, schema
  version 3.
- **Fake writer server**: `FakeWriterServer` has the script members of `FakeModelServer` that the tests use
  (`rig.Model` in 21 files), so most of them need no edit. It runs the real `WriterApp` in process only in the tests that
  join both hosts (US1 end to end, US3 resume).

## R11. Service on the GPU board (FR-020)

- **Decision**: a system unit with `DynamicUser=yes` and `StateDirectory=`, after the model server's unit but not
  requiring it (`After=`, `Wants=`): the host reports a model server that is down. The state root is the state directory, on
  the system volume: the corpus grows by a few hundred bytes per item. The environment file is readable by
  root only; systemd reads it. Restart rules as M5.
- **Reason**: the host needs no audio session, so it needs no user unit (lab-radio §3.5, "Deploy"); a dynamic user owns
  nothing but its state folder.
- **Alternative**: a user unit with lingering (rejected: a change of the board's account for one service).
