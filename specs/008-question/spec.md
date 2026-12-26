# Feature Specification: M7 Question

**Feature Branch**: `feature/m7` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-26

**Status**: Draft

**Milestone**: M7 (question): `RequestPort` with host-managed expiry

**Gates touched**: K2 (lab-radio §9.2). The cases of K4, K5 and K6 keep passing.

**Input**: User description: "M7 (question), feature 008: the radio asks a question, and the question ends in
one of two ways: a person answers it over MCP, or it expires and the default counts. The programme never
waits for it."

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio"), §3.5 ("Human
input", "Clocks", "LAN trust rule"), §5.3, §8 (M7 row), §9.2 (K2) and §12 ("Status content"). For what is not in
v1: [docs/ideas/after-v1.md](../../docs/ideas/after-v1.md) ("Radio asks you", "Persistent pending questions").
M7 builds on the specifications of M0 ([001](../001-skeleton-speech-agent/spec.md)) to M6
([007](../007-writer-across-boards/spec.md)); an earlier requirement applies unchanged unless this
specification says otherwise.

Not in M7: spoken questions and "Radio asks you"; an effect of an answer on the programme; questions that
survive a restart; buttons on the LAN page; the display (M8); AG-UI; an LLM in the human path; a change on the
GPU board; a MAF version change; suspected defects, which go through the bug extension.

## Clarifications

### Session 2026-12-26

- Q: Who starts the stub question? → A: a control route, with the control token and from a loopback address only;
  no programme, schedule or start-up asks one (FR-003).
- Q: When is that route open? → A: at any time of the day; a question never takes the programme gate (FR-013).
- Q: What is the stub, and what form has the answer? → A: "Is the room speaker loud enough?" with the choices
  `yes`, `no` and `not_sure`, the last one the default; the answer changes nothing (FR-002).
- Q: Are the lifetime and the sweep interval settings? → A: yes, both required: 10 s to 1 h and 1 s to 1 min;
  start values 5 min and 5 s (FR-015).
- Q: When is a question expired? → A: from the instant at which its lifetime has passed, that instant included,
  with or without a sweep (FR-006).
- Q: Which clock counts, and what is shown? → A: the monotonic clock; the reply shows the time of asking and the
  seconds left (FR-006, FR-009).
- Q: What does an answer to a closed question get? → A: how it ended decides, also after the lifetime; the
  accepted choice sent again is accepted again (FR-010).
- Q: What does an unknown, dropped or pre-restart id get? → A: `unknown_question` in all three cases (FR-010).
- Q: How many questions are kept? → A: at most 8 open and the last 64 closed, both constants (FR-004, FR-008).
- Q: When does `answer` reply `accepted`? → A: when the response is handed to the session; a session that fails
  after that makes the question `failed` (FR-005).
- Q: What happens to open questions when the host stops? → A: the sessions end without a response, and one log
  line gives their number (FR-014).
- Q: Where does the result go, and does the schema version change? → A: the workflow's output and one log line;
  `status` and `history` do not change and the version stays 3 (FR-012, FR-017).
- Q: What do logs and traces hold? → A: ids and how the question ended, never what a client sent, a valid choice
  included (FR-011).
- Q: How are the traces joined? → A: the session is in the trace of the request that asks; the question id is a
  tag on both requests and in the session; no link (FR-012).
- Q: Does a question use checkpoints? → A: no (FR-013).
- Q: What does the race criterion count? → A: 200 concurrent runs and 10 of each fixed order (SC-003).
- Q: How are the requirements without a criterion covered? → A: by more counted cases (SC-004, SC-006, SC-008,
  SC-010).
- Q: Which topics of the M6 exit record are in M7? → A: none in this specification.
- Q: What does `pending_questions` show? → A: id, text, choices, default, time of asking and seconds left, the
  oldest first; no session id (FR-009).
- Q: In which order does `answer` check? → A: the id, how or whether the question ended, the choice; a missing or
  wrongly typed argument gets the error of its value (FR-010).
- Q: What if the session fails before its request appears? → A: status 500 with no detail and one error log line;
  nothing stays open (FR-003).
- Q: What does `answer` reply when the session refuses the response at the send? → A: `question_failed`, for this
  call and later ones (FR-010).
- Q: What does an answer get whose question the host stop has just ended? → A: `unknown_question`, as after a
  restart (FR-010, FR-014).
- Q: In which order does the one function work? → A: check, send, close, as in lab-radio §5.3; a send that throws
  closes the record as `failed` under the same lock (FR-005).
- Q: When does a question take its place in the limit? → A: from the start of its session; the place is free again
  when the session fails before its request appears (FR-003, FR-004).
- Q: How are the last parts without a criterion covered? → A: in the present cases (SC-006, SC-007, SC-008); the
  sums do not change.
- Q: When is a place in the limit free again in the normal case? → A: when the record is closed or the host stop
  ends the question; an expired question that is not yet swept keeps its place (FR-004).
- Q: What does the route reply when all places are taken? → A: status 409 with the outcome `too_many_open` and no
  error log line (FR-004).
- Q: What does the route reply during the host stop? → A: status 503 with no body, for a new request and for one
  whose session is still starting (FR-014).
- Q: What does the stop line count, and what about a question that has just been answered or has expired? → A: the
  sessions that the stop ends without a response; the closed question gets its own line at the stop (FR-012,
  FR-014).
- Q: Which question id may be logged or put on a span? → A: only one that the host knows, open or closed (FR-011).
- Q: When does the lifetime of a question start? → A: when the host sees the request, at the same instant as the time
  of asking (FR-004).
- Q: How are the seconds left shown? → A: as a whole number, rounded up (FR-009).

## User Scenarios & Testing *(mandatory)*

Roles: the **operator** (observes and controls the radio over MCP, and answers questions) and the **listener
persona** (JLPT N5–N4 learner, at the room speaker).

### User Story 1 - A question is answered or expires (Priority: P1)

The operator starts the stub question on the director board, sees it over MCP with its choices, its default and
the seconds left, and answers it. The question ends with that answer. If nobody answers, it ends by itself with its
default, marked as expired.

**Why this priority**: it is the milestone: a request port whose expiry the host manages.

**Independent Test**: on a fake clock, ask a question and answer it; ask one and let the time pass; ask one and
answer it too late. Read how each session ended and which reply each answer got.

**Acceptance Scenarios**:

1. **Given** an open question, **When** one of its choices is given before the expiry, **Then** the reply says
   that the answer was accepted, the session ends with that answer, and the question is no longer listed.
2. **Given** an open question, **When** nobody answers, **Then** it ends with its default, marked expired, at
   most one sweep interval after its expiry.
3. **Given** an open or expired question whose time has passed, **When** an answer comes, **Then** the reply is
   the typed `expired` error and the session gets no second response.
4. **Given** an answer and the sweep, or two answers, at the same time, **When** both act on one question,
   **Then** the session gets exactly one response, and each reply agrees with how the session ended, unless the
   session fails after its response.

---

### User Story 2 - A wrong answer or caller changes nothing (Priority: P2)

A client sends a text that is no choice, an id that does not exist, a second, different answer, or a request
without the token. It gets a fixed error, and the question stays as it was.

**Why this priority**: an answer is the first free input from outside that reaches a workflow.

**Independent Test**: send each wrong call against one open question, compare the question before and after, and
search logs and traces for the sent texts and the secrets.

**Acceptance Scenarios**:

1. **Given** an open question, **When** an answer is not one of its choices, **Then** the reply is a typed error,
   the question stays open, and a correct answer is still accepted.
2. **Given** an answered question, **When** the same answer comes again, also after the lifetime, **Then** the reply
   is the first one; **When** another choice comes, **Then** the reply is a typed error.
3. **Given** a missing or wrong token, **When** either tool or the route that asks is called, **Then** it is
   refused and no question is read, changed or created.
4. **Given** the highest number of open questions, **When** one more is asked, **Then** it is refused and the
   open ones stay as they are.

---

### User Story 3 - The programme does not notice (Priority: P3)

The listener persona hears the daily programme on time and unchanged, whether a question is open, answered,
expired or broken.

**Why this priority**: the radio never waits for a person. The two other stories have value only if this holds.

**Independent Test**: prepare the same programme with no question, with an open question and with a question
that fails, and compare the running orders.

**Acceptance Scenarios**:

1. **Given** an open question, **When** a preparation runs, **Then** its `RunningOrder` is the one of a run
   without a question.
2. **Given** a question session or a sweep that fails, **When** a preparation or a programme runs, **Then** it
   has no error and ends as usual, and later questions still work.
3. **Given** an open question, **When** the director host stops, **Then** it stops without waiting for the
   question, and after the start no question is open.

### Edge Cases

- The answer comes at exactly the expiry time: it is too late (FR-006).
- The answer comes after the expiry and before the next sweep: it is too late (FR-006).
- The time sync steps the clock while a question is open: its time left does not change (FR-006).
- A reply is lost and the client sends the same answer again: it gets the same reply (FR-010).
- The id of a closed question has left the bounded list, or the host was restarted: the id is unknown (FR-010).
- An answer with an argument of the wrong type, an empty one or a very long one: a typed error (FR-010).
- The session does not take the response, ended before it, or fails after it: the question closes as failed; no
  second try (FR-005).
- The session fails before its request appears: the route replies with a failure and nothing stays open (FR-003).
- The host stops while a session starts or an answer has just been given: FR-012 and FR-014 say what is replied and
  logged.
- A question is asked outside the on-air hours or while a programme airs: it is accepted, because it takes no
  part in the programme (FR-013).
- A sweep finds several expired questions and one fails: the others still end (FR-007).

## Requirements *(mandatory)*

### Functional Requirements

Question workflow:

- **FR-001**: A question MUST be a typed request port (`Question` in, `Answer` out) in a workflow of its own,
  with one workflow session per question. The workflow MUST hold no LLM, no agent, no audio and no timer, and
  MUST NOT be part of the preparation workflow.
- **FR-002**: The one question of M7 MUST be a stub: the text "Is the room speaker loud enough?" with
  the closed list of choices `yes`, `no` and `not_sure`; `not_sure` is the default. Its answer MUST change
  nothing in any programme.
- **FR-003**: A control route MUST start the stub question, under the control token and from a loopback address
  only, as the development trigger does (M1 FR-037), but at any time of the day. It MUST reply with the id of the
  question once the question is open. When the session fails before that, the reply MUST be status 500 with no
  detail, with one error log line; nothing stays open and the place in the limit of FR-004 is free again. No
  programme, schedule or start-up asks a question.

Pending questions:

- **FR-004**: When the host sees the request, it MUST record the request id, the session id, the question, the time
  of asking and the start of its lifetime, in memory only. The lifetime starts when the host sees the request, at
  the same instant as the time of asking. The request id is the id of the question. A question takes a place from
  the start of its session. At most 8 places MUST exist. A place is free again when the record of its question is
  closed (answered, expired or failed), when the host stop ends the question, or by FR-003; an expired question that
  is not yet swept keeps its place. With no free place the route MUST reply with status 409 and the outcome
  `too_many_open`, MUST start no session and MUST write no error log line.
- **FR-005**: One function MUST be the only path that sends a response into a question session. Under one lock
  it MUST check the expiry, send the response and move the record to the closed ones. Each question MUST get at
  most one attempt to respond, and exactly one response unless its session failed or the host stopped. A send that
  throws MUST close the record as `failed` under the same lock. The host MUST watch each session to its end and
  then release it. A session that fails before or after its response MUST make the question `failed`. Each failed
  question gives one error log line and no second attempt.
- **FR-006**: A question that is still open MUST be expired from the instant at which its lifetime has passed: an
  answer at exactly that time or later is too late, whether or not a sweep has run. The lifetime MUST be
  measured on the monotonic clock (constitution IV).
- **FR-007**: A hosted service on the injected clock MUST sweep the open questions at a configured interval and
  end each expired one with its default, marked `expired`, no later than one interval after its expiry. A failure
  for one question MUST NOT stop the sweep of the others, later sweeps or the host.
- **FR-008**: A closed question MUST stay known by its id, with how it ended, in a list of the last 64 closed
  questions; the oldest leaves first.

MCP tools:

- **FR-009**: The MCP server MUST have two more tools, `pending_questions` and `answer`, under the control token and
  the reply rules of the present tools (M4 FR-002, FR-004). `pending_questions` MUST be marked read-only and MUST
  list each open question, the oldest first, with its id, text, choices, default, the UTC time of asking and the
  seconds left as a whole number, rounded up, and nothing else. A question whose time has passed MUST NOT be listed.
- **FR-010**: `answer` MUST take the id of a question and one choice, and MUST compare the choice exactly. It
  MUST reply `accepted` when the response has been handed to the session. It MUST check in this order, and the
  errors are a closed list:
  1. the id: `unknown_question` for an id that was never given, has left the list of FR-008, is from before a
     restart, was ended by the host stop, is missing or has the wrong type;
  2. a question that has ended, by how it ended: answered, `accepted` for the same choice and `already_answered`
     for anything else; expired, `expired`; failed, `question_failed`. The lifetime counts only while a question
     is open;
  3. an open question whose lifetime has passed: `expired`;
  4. the choice: `invalid_answer` when it is no choice of the question, is missing or has the wrong type.

  When the session refuses the response at the send, this call MUST get `question_failed`, as later calls do. Any
  other failure is `internal_error`. The tool MUST be marked idempotent. Its description MUST name the type of
  both arguments and that both are required.
- **FR-011**: An answer is untrusted input: what a client sent, a valid choice included, MUST NOT appear in a log, a
  trace, a file, a reply or the text of an exception. A log line and a span MAY hold the session id, how the
  question ended, the error code and the question id, but only an id that the host knows, of an open question or of
  one in the list of FR-008. For any other id they MUST hold the error code and no id.

Operation:

- **FR-012**: The end of each question MUST give one log line with its id and `answered`, `expired` or `failed`,
  written when the end of its session is known; for `failed` it is the error log line of FR-005. A question that is
  closed as answered or expired and whose session has not ended when the host stops MUST get its line at the stop,
  and no second one. The session MUST be in the trace of the request that asks. The question id MUST be a tag on the
  span of that request, on a span inside the session and on the span of the request that answers. `status` and
  `history` MUST NOT change.
- **FR-013**: Neither an open question nor a failure in this part MAY delay, change or end a preparation or a
  programme. A question MUST NOT take the programme gate, MUST be accepted at any time of the day, and MUST
  write no record, file or checkpoint.
- **FR-014**: When the host stops, it MUST end every session and MUST NOT wait for an answer. It MUST log in one
  line the number of the sessions that it ends without a response, those of open questions and those that are still
  starting, and MUST forget these questions. A request to the route that the server still accepts after the stop
  has begun, and one whose session is still starting then, MUST get status 503 with no body and no error log line;
  the first MUST start no session. After a start no question is open.
- **FR-015**: The lifetime of a question (10 s to 1 h) and the sweep interval (1 s to 1 min) MUST be required
  settings of the director; a missing or invalid one MUST end start-up with exit code 78 and name the key, never
  the value.
- **FR-016**: `dotnet test` MUST need no board, no audio device and no live model.

Changes to earlier requirements:

- **FR-017**: M7 changes M4 FR-001 (six tools instead of four). The schema version of the replies stays 3,
  because no present reply changes. lab-radio is corrected: §5.3, the record holds the start of the
  lifetime on the monotonic clock instead of `expires_at`, and the closed list also keeps how a question ended;
  §3.5 "Human input", a control route starts the stub question.

### Key Entities

- **Question** (new): the text, the closed list of choices and the default.
- **Answer** (new): one choice, and whether it came from a person or from the expiry.
- **Pending question** (new, in memory): request id, session id, question, time of asking and start of its
  lifetime.
- **Closed question** (new, in memory, the last 64): the id and how it ended: answered with a choice, expired or
  failed.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (K2), on a fake clock, 3 cases × 3 runs: (1) an answer before the expiry: the session ends
  with the answer; (2) no answer: it ends `expired` with the default within one sweep interval; (3) an answer
  after the expiry: the `expired` error and 0 second responses: 9 of 9.
- **SC-002**: pass (boundary of time): an answer just before the expiry is accepted; one at exactly the expiry, and
  one after it with no sweep yet, get `expired`; a step of the wall clock changes none of the three: 4 of 4.
- **SC-003**: pass (race): exactly one response, and replies that agree with the end of the session, in every
  counted run: 100 runs in which an answer starts together with the clock step that reaches the expiry and its
  sweep (either end is right); 100 runs of two different answers started together (one is accepted); 10 runs in
  which the answer is done just before the expiry and then the sweep comes (it ends with the answer); 10 runs of
  the sweep at the expiry and then the answer (`expired`): 220 of 220.
- **SC-004**: pass (errors), each with its own test: `unknown_question` for (1) an id never given, (2) an id that
  left the list, (3) an id from before a restart, (4) a missing or wrongly typed id; (5) `expired`; (6)
  `question_failed`; (7) `already_answered`, also after the lifetime; `invalid_answer` for (8) a text that is no
  choice, (9) a missing or wrongly typed choice; (10) `internal_error`; (11) the accepted choice sent again gets
  `accepted`, also after the lifetime; (12) one question too many gets status 409, `too_many_open`; (13) a session
  that fails before its request appears gives status 500 and leaves no open question: 13 of 13. After each error of
  `answer` but `question_failed` at the send, the open questions are unchanged. In case 13 the place is free again.
- **SC-005**: pass (trust): both tools and the route that asks refuse a missing and a wrong token: 6 of 6; the route
  refuses an address that is not loopback: 1 of 1; 0 secrets, 0 texts sent as an answer, valid or not, and 0 unknown
  ids in the logs and traces of all runs of this criterion and of SC-004.
- **SC-006**: pass (isolation), each with its own test: (1) a preparation with an open question and one with an
  answered question give the same `RunningOrder` as one without; (2) a question that fails gives 0 workflow errors
  in the preparation; (3) a sweep that fails for one question ends the others and the next sweep runs; (4) the host
  stops with an open question, with no advance of the clock and one log line with the number, a session that has
  ended before is released already, and a request whose session is still starting gets status 503; (5) the state
  root holds no new file after a question; (6) a question is accepted outside the on-air hours and (7) while the
  programme gate is held: 7 of 7.
- **SC-007**: pass (settings): each new setting missing, below its range and above it ends start-up with exit code
  78, names the key and does not show the value: 6 of 6.
- **SC-008**: pass (observation), each with its own test: (1) one log line per ended question with its id and its
  end; (2) the question id on the three spans of FR-012; (3) the MCP server offers exactly six tools with their
  marks, and the description of `answer` names the type of both arguments and that both are required; (4)
  `pending_questions` gives exactly the fields of FR-009, the oldest question first; (5) a question whose time has
  passed is not listed before the sweep; (6) the id in the reply of the route is the one that `pending_questions`
  lists: 6 of 6.
- **SC-009**: pass (director board): one question answered over MCP, one that expires, and the next programme
  reaches its sign-off, from the as-run log: 3 of 3.
- **SC-010**: pass: the tests of M0 to M6 pass with no changed expectation except those that the plan lists, and
  `scripts/verify.sh` passes with no board, audio device or live model: 1 of 1.
- **SC-011**: pass: lab-radio, `deploy/README.md` and the README status describe M7: 3 of 3; the exit record
  holds the results, the carried bugs and topics, and the process table (sessions against the plan of 1, range
  1–2; late-task share; escaped defects): 3 of 3 parts. The session count sets no pass limit.

## Assumptions

- Start values of the two settings on the director board: lifetime 5 min, sweep interval 5 s.
- Checked in the pinned MAF source and with a probe, 2026-12-26: a session waits at a request until the host ends
  it; a response can come from another thread than the one that reads the events; the send only queues, so a session
  that has died takes a response without an error; a second response ends the session with an error; a waiting
  session can be ended; the telemetry holds no request or response data, but the text and stack trace of an
  exception. SC-003 to SC-006 cover them.
- Only the director board changes. No topic of the M6 exit record, section 6, is in M7; the redirect of the
  speech calls is a bug fix of its own, outside this specification.
- Contingency: M7 is the second contingency cut of lab-radio §8. A cut is decided separately.
- Lab times are UTC (AGENTS.md 2.3).
