# Research: M7 question

Plan research for [spec.md](spec.md). Sources, in the order of AGENTS.md 5.7, A.3, A.5 and A.6: the local knowledge base
(nothing from it is used here); the vendored `agent-framework-builder-dotnet` skill (workflows, human input); the source of the
pinned packages; the M1 to M6 design and code. Evidence marks: **Read** (source or code read), **Run** (small run on the pinned
packages, Windows workstation, loopback; on a newer .NET runtime than the product's, so the tests of M7 repeat it), **Inferred**,
**Board check** (verified at the M7 exit, plan.md). `MAF:` stands for `microsoft/agent-framework` at tag `dotnet-1.29.0`. Shapes:
[data-model.md](data-model.md); wire and settings: [contracts/](contracts/).

## R1. Workflow of a question (FR-001, FR-002, FR-012)

- **Decision**: `QuestionWorkflow.Build()` makes a workflow of two parts: a `RequestPort<Question, Answer>`, which is the start
  executor, and `QuestionEndExecutor`, whose output is the `Answer`. It has a name and `WithOpenTelemetry()`, and it runs with
  `InProcessExecution.RunStreamingAsync` and no checkpoint manager. One new workflow object per question, as for a programme run.
- **The end executor takes the `ExternalResponse`**, not the `Answer`: only the wrapped response carries the request id, which the
  executor puts on its own span. **Run**: the port sends both forms to the edge; the form that the executor does not handle is
  dropped, the span has the id, and the output is the answer.
- **MAF pattern (A.6)**: a workflow with an external request and no agent. `Workflow.AsAIAgent` is a v1 cut (lab-radio §10).
- **Alternatives**: a host span inside the session (rejected: the host has no handle on the span of the session, and a span
  beside it is not inside it); a loop that asks again after a wrong answer (rejected: the host checks the answer first, FR-010).

## R2. Life of a session (FR-003, FR-005, FR-014)

- **Read (MAF)**: a response is only queued by `SendResponseAsync`; a second response to one request ends the session with an error;
  after an error a further send is silent; the event stream waits at an open request and ends when the workflow has nothing to do;
  after the output the session lives until it is disposed; disposal cancels an executor that runs, also while a request is open.
- **Decision**: the host starts one watch task per session. It reads the events to the first of: the output (the end is known,
  unless the release then fails), an error event, the end of the stream, a cancellation. Then it disposes the run and settles the record under the lock. A send that
  throws leaves the request open in the session, so it also cancels that session: the watch ends, the run is released and the
  error line is written at once. A stream that ends with no request is a session that failed before its request.
- **No time limit on the start**: the first executor is the port itself, which does no I/O and waits for nothing, so a session
  shows its request or fails. **Read**.
- **Telemetry**: the run is started inside the asking request, so the session span is in its trace (**Run**). The spans hold type
  names and ids, no data; an exception outside a step can put its text there, so no exception of this project names a choice,
  and the log holds only the type of a failure. A failing executor gives its own exception in one event and a
  `TargetInvocationException` around it in the next (**Run**), so the type of the inner one is logged.

## R3. One lock, one path to the session (FR-004, FR-005, FR-010)

- **Decision**: `PendingQuestions` holds the sessions and the closed list behind one `SemaphoreSlim(1, 1)`, the form that the
  director uses elsewhere. One private method sends a response: check, send, close, under the lock. Its callers are `AnswerAsync`
  (the tool) and `SweepAsync`. A cancelled request can leave the wait for the lock, never the part under it.
- **Reason (Read)**: the send only queues, so the lock is never held for the time of a workflow step.
- **Place**: a session without an end counts, also while it starts. The check of the limit and the new entry are one step under the
  lock, so nine requests at once give one refusal.
- **Alternative**: `lock` with a blocking wait on the send (rejected: it blocks a thread on a task of a library).

## R4. Expiry (FR-006, FR-007)

- **Decision**: the lifetime starts when the host sees the request, at the same instant as the time of asking: `GetTimestamp()`
  for the lifetime, `GetUtcNow()` for the display. A question is expired when `GetElapsedTime(start) >= lifetime`.
- **Sweep**: `QuestionSweeper` is a `BackgroundService` with a `PeriodicTimer` on the injected clock. A delay after each sweep
  would add the time of the sweep to the interval; the periodic timer does not. Each question has its own `try`, with its own
  reading of the clock inside, so one failure stays with one question. A failure outside the send is logged with the question id
  and its type, and the question stays open for the next sweep; a send that throws makes the question `failed`, with that line
  only. No exception may leave the service, because that stops the host.
- **Tests**: the shared test host leaves the sweeper out, as it does with the feed service and the scheduler, and a test opts
  in. So no earlier test sees a new timer.

## R5. Host stop (FR-014)

- **Read (.NET)**: `ApplicationStopping` fires first; then the web server stops and waits for the requests that run; the other
  hosted services stop after it. The token of a request does not fire at the start of the stop.
- **Decision**: the sweeper's loop ends on `ApplicationStopping`, as `PreparationScheduler` does, and then calls
  `PendingQuestions.StopAsync`. Under the lock it counts and forgets the open and the starting sessions, answers the waiting route
  calls (503), and writes the line of each closed question whose session has not ended. Then it cancels every session and waits
  for the watch tasks. The same token is read under the lock when a place is taken and when the request is seen, so after the stop
  has begun no session starts and no request opens a question (503).
- **The stop line is always written**, also for 0: one rule, and the log shows that the stop ran.
- **Alternative**: `StopAsync` of the hosted service alone (rejected: it runs after the web server, which waits for the route call that
  waits for the session).

## R6. MCP tools (FR-009 to FR-011)

- **Decision**: a second tool class, `QuestionTools`, with the shared helpers `ToolReply.Of`, `ToolErrors.Reply` and
  `ToolLog.Ended`. Two read arguments of the type `JsonElement?` with a default.
- **Reason (Run)**: a missing argument, a null and a number then reach the tool, which gives the typed error; with a `string`
  parameter the SDK answers for the tool. The input schema then shows neither type nor `required`, so the description of the
  tool states both. `page_size` of `history` has this form already.
- **Span of the answering request (Run)**: `Activity.Current` in a tool is the ASP.NET Core request span, because the director does not
  listen to the source of the MCP SDK. The tool sets the tag there, only for an id that the host knows.
- **Idempotent mark**: the same call again changes nothing more. `pending_questions` is read-only.
- **Security**: both arguments are untrusted. They are compared, never formatted, logged or put in a reply.

## R7. Route (FR-003, FR-004)

- **Decision**: `POST /control/ask` in `QuestionTrigger`, with the checks and the reply form of `DevelopmentTrigger`. Order: token (401),
  loopback (403), stop (503), limit (409), session (500 or 202).
- A client that leaves while the session starts does not end the question: the route does not pass its token on, and the question
  ends by its answer or its expiry.
- **Alternative**: a fifth change tool on MCP (rejected in the specification: a control route starts the question).

## R8. Test seam (SC-001 to SC-006)

- **Decision**: the workflow comes from a registered `Func<Workflow>`, as the programme workflow does. A test gives another
  workflow: one that fails, waits or ends before its request, one that fails while its request is open, one whose end executor
  fails or counts the responses, and one whose port takes another response type, so that the send throws. No interface over the
  session.
- **Exactly one response**: MAF refuses a second response to an answered request before any executor gets it, so the counting end
  executor never counts it (**Read**). It ends the session with an error, which gives `failed` only when it comes
  before the output. So the race tests use a workflow with one more step before the output, which waits until both sides are done:
  MAF handles queued responses before the messages of the next step (**Read**), so a second one always ends the session as
  `failed`. The task for these tests proves it once with the check of the lock taken out.
- **A session that fails while its request is open** (**Run**): a start executor sends to the port and to a second executor, which waits
  for a signal and throws. The stream gives the request, an error event and its end. An executor behind the port gets nothing before
  the response, and an `OperationCanceledException` that the second executor throws gives the same events.
- **`internal_error`**: `PendingQuestions` on a clock that throws.
- **Clock**: a test advances one sweep interval at a time, because one large step can merge ticks into one sweep.
- **Race**: both sides wait at a start barrier, then run on the thread pool; the test ends on the end of the session, not on a time.
- **Search for sent texts**: `no` is part of other words, so the search compares whole log values, tag values and words.

## R9. Bug outside the specification

`speech-calls-follow-redirects` is a defect of M0. It is the first work item of the task list, with its own assessment, fix, test
and commit (`.specify/bugs/`), and no requirement of M7 depends on it. The registration it needs, `ConfigureNoRedirect`, exists.

## Assumptions with the task that verifies them

| Assumption | Verified by |
|---|---|
| The MAF behaviour of R1 and R2 holds in the product's runtime | the tests of SC-001 to SC-006 |
| An MCP client of the operator can list and answer a question on the board | board check SC-009 |
| A question on the board does not touch the daily programme | board check SC-009, as-run log |
