# Feature Specification: M6 Writer across boards

**Feature Branch**: `feature/m6` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-25

**Status**: Draft

**Milestone**: M6 (across boards): LLM agent behind A2A across boards

**Gates touched**: the check "GPU memory, M6 entry" (lab-radio §9.2). G4 left the call between two
machines open; M6 closes it (SC-008). The cases of K4, K5 and K6 keep passing.

**Input**: User description: "M6 (writer across boards), feature 007: the writer runs as an agent of
its own on the GPU board and the director calls it over A2A. The listener hears the same programme as
before, and a writer that is down costs at most the fresh news."

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio"),
§3.4 ("Writer", "Gate"), §3.5 ("Shape", "Placement", "Service lifecycle", "Envelope encoding",
"Package pinning", "LAN trust rule"), §5.2 (Writer row, contract rules), §6, §8 (M6 row), §9.2 ("GPU
memory, M6 entry") and §12 ("Specification topics", "Budgets and timeouts"); and the G4 record
([docs/experiments/2026-12-13-g4-a2a-typed-calls.md](../../docs/experiments/2026-12-13-g4-a2a-typed-calls.md),
§9). M6 builds on the specifications of M0 ([001](../001-skeleton-speech-agent/spec.md)), M1
([002](../002-first-bulletin/spec.md)), M2 ([003](../003-japanese-pairs/spec.md)), M3
([004](../004-podcast-full-programme/spec.md)), M4 ([005](../005-mcp-station-controls/spec.md)) and M5
([006](../006-resume-and-routing/spec.md)); an earlier requirement applies unchanged unless this
specification says otherwise.

Not in M6: questions (M7); the display (M8); the nippon.com wording check; the lead as writer input; a
second model; streaming replies; card discovery by the director; TLS and mTLS; a MAF version change; a
move of the speech host; suspected defects, which go through the bug extension.

## Clarifications

### Session 2026-12-25

- Q: What does the director send as the item? → A: the title only, as the counted measurement chose
  (FR-002).
- Q: Where does the replay corpus live? → A: on the writer host only, which holds all parts of its key;
  the director reads and writes none (FR-012).
- Q: When is a recorded request answered from the corpus? → A: in `live` mode only when the director says
  so: in a resumed run and on its one retry; any other call asks the model server, as before (FR-012).
- Q: What happens to `replay` mode? → A: it is a mode of the writer host; the director has no writer
  mode (FR-014).
- Q: Who retries? → A: the director only, once, also when a typed error says that the model server gave
  no answer; at most two model calls per item (FR-008).
- Q: How do the time limits fit? → A: item budget, call timeout and retry delay stay with the director;
  the writer host has its own, shorter limit for the model call (FR-009).
- Q: Which failures end the fresh bulletin? → A: none after the health wait; each drops one item, as
  before (FR-010).
- Q: What if the writer host cannot write its corpus? → A: the reply still carries the text and says
  that it is not recorded; this replaces the end of the bulletin (FR-013).
- Q: When may the news step start its calls? → A: when the writer host answers its health route and the route says
  that the model server is ready; the news step waits for both (FR-011).
- Q: What does `status` show? → A: a new field for the writer host beside the one of the model server,
  schema version 3 (FR-016).
- Q: Does a reply name what wrote the text? → A: yes: prompt hash, model file, and whether the text came
  from the model server or from the corpus (FR-004).
- Q: What happens to settings that move? → A: a director with a moved key still set does not start
  (FR-017).
- Q: Does the model server leave the LAN? → A: yes, as the last deploy step, after the board checks; it
  keeps its API key (FR-020).
- Q: In which order are the boards updated? → A: writer host, director, then the address of the model
  server; rollback in the reverse order (FR-020).
- Q: What does "the same programme" mean? → A: the same gate verdict for each recorded request; the
  number of equal texts is reported (SC-002).
- Q: What if a call ends while the model works? → A: the model call ends with it where the server lets
  the host see that; the host's own limit bounds it in every case (FR-009).
- Q: Does the director discover the agent card? → A: no; the host serves its card, the director does not
  read it (FR-007).
- Q: Which addresses does the writer host listen on? → A: loopback and a configured list, as the
  director does; an empty list means loopback only (FR-006).
- Q: What is the `idempotency_key` of `write`? → A: the form of `speak`, the same for the retry; the host
  echoes and logs it, and finds a recorded reply by the replay key only (FR-008).
- Q: What if two calls come at once? → A: the host handles one at a time; the health route does not wait
  for it (FR-009, FR-011).
- Q: What happens to the corpus of M5? → A: it stays on the director, unread, for a rollback; the writer
  host starts with an empty one (FR-015).
- Q: Does the envelope of `speak` change? → A: no; `write` gets its own typed envelope, and what both share
  is declared once (FR-002).
- Q: How long may a title be? → A: at most 1000 characters, a constant of the contract; both boards must agree on it,
  and the model input must have a bound (FR-002).
- Q: May a base URL hold a user name or a password? → A: no; it is refused as a query is, because a public
  base URL goes into the card (FR-018).
- Q: Which other topics carried from M5 are in M6? → A: only the refusal of a base URL with a query or a
  fragment (FR-018). The others go to the M6 exit record.

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker) and the **operator** (builds,
deploys and observes the radio).

### User Story 1 - The news is written on the GPU board (Priority: P1)

The daily programme airs with fresh news as before. The writer is no longer part of the director: an
agent on the GPU board, next to the model server, gets one title per call and returns one short text.
The listener persona hears no difference.

**Why this priority**: it is the milestone: an LLM agent behind A2A on another board. The other stories
protect it.

**Independent Test**: start the writer host against a fake model server and the director against the
writer host, run a preparation with hand-written items, and compare the running order with that of M5 for
the same items and model replies.

**Acceptance Scenarios**:

1. **Given** a healthy writer host and model server, **When** the news step runs, **Then** each selected
   title goes to the writer host in one call, the returned text passes `RestatementGate` on the director,
   and the bulletin airs.
2. **Given** the same titles and model replies as in M5, **When** the preparation ends, **Then** the
   request to the model server and the `RunningOrder` are those of M5.
3. **Given** a request with no token or a wrong one, **When** it reaches any route of the writer host,
   the agent card included, **Then** it is refused and nothing goes to the model server.
4. **Given** a changed prompt or a missing setting, **When** the writer host starts, **Then** it ends with
   exit code 78 and names the cause, never a secret.

---

### User Story 2 - A writer that is down costs only the fresh news (Priority: P2)

The writer host or the model server is down, slow or broken. The listener persona hears a programme with
the last good bulletin, or with fewer news items. The operator sees in `status` which of the two is down.

**Why this priority**: the call now crosses the network and a second host, so there are more ways to
fail.

**Independent Test**: run the preparation with a fake writer host that fails in each defined way, and
count the news results, the drops and the workflow errors.

**Acceptance Scenarios**:

1. **Given** the writer host does not answer, **When** the health wait ends, **Then** the news step ends
   with `writer_unavailable` and the last good bulletin airs through the switch.
2. **Given** a writer host that is up and a model server that is down, **When** `status` is read, **Then**
   it shows the writer host ready and the model server unreachable, and the news step waits and falls back as
   in scenario 1.
3. **Given** two items done and the writer host then lost, **When** the later calls fail, **Then** their
   items drop and the bulletin airs with the two items.
4. **Given** a typed error, an unreadable reply or reasoning in the reply, **When** the director gets it,
   **Then** that item drops and the next one is tried.

---

### User Story 3 - An interrupted preparation asks for nothing twice (Priority: P3)

The director dies during the news step and resumes. The titles that the model server has already answered
are answered from the record on the writer host.

**Why this priority**: M5 gives this rule inside one process; it must hold when the record is on another
board.

**Independent Test**: kill a preparation after some items are written, resume it, and count the requests
at the fake model server.

**Acceptance Scenarios**:

1. **Given** three recorded requests and a killed preparation, **When** it resumes, **Then** none of the
   three reaches the model server again and the running order is that of an uninterrupted run.
2. **Given** the writer host was restarted between the kill and the resume, **When** the run resumes,
   **Then** the recorded requests are still answered from the record.
3. **Given** a writer host in `replay` mode, **When** a request has no record, **Then** the reply is a typed
   error, the item drops, and nothing goes to a model server.

### Edge Cases

- The director gives up on a call while the model works: the model server has one slot, so a call left
  behind delays the next item, at most to the end of the host's own limit (FR-009).
- The model server has answered and the reply is lost on its way to the director: the answer is recorded and
  the retry is answered from the record (FR-012).
- The writer host answers, but refuses the director's token: the health wait never passes; `status` shows
  `not_ready`; the last good bulletin airs.
- The writer host restarts between two items: one item can cost its retry or drop; the next is tried.
- The writer host starts before the model server is ready, or the model server restarts: the writer host
  stays up and reports it; it does not end.
- The dashboard is not reachable from the GPU board: calls go on (M0 FR-021).
- The last line of the corpus was cut by a power loss: the line is skipped and counted, the others are
  used.
- The corpus holds a reply with reasoning: it is refused again (M1 FR-011).
- One board has M6 and the other M5: an M5 director goes on calling the model server while that is on the
  LAN; an M6 director without a writer host airs the last good bulletin.
- An old environment file on the M6 director still names the model server as the writer: a moved key is
  set, so start-up stops (FR-017).
- A preparation that M5 left unfinished is started again by M6: another build wrote its checkpoint, so the
  run starts from the beginning (M5 FR-011) and asks the model server again.
- The title is empty or longer than the limit: a typed error; the item drops (FR-005).

## Requirements *(mandatory)*

### Functional Requirements

Writer host:

- **FR-001**: The writer MUST run as a separate executable with the agent `labradio.writer`, licensed
  Apache-2.0. It MUST NOT reference the speech host or the GPL package (AGENTS.md L.2, L.3). The writer in
  the director MUST be removed.
- **FR-002**: The agent MUST offer one operation, `write`, in the project's envelope (`op`, `version`,
  `idempotency_key`, `payload`; lab-radio §5.2). The payload is the item's title and nothing else of the
  item, and whether a recorded reply may be used (FR-012); a title that is empty or longer than 1000 characters is an
  `invalid_title`. The reply is plain text in the `result` or a
  typed `error`. Any run method of the agent MUST give the same reply. What `write` and `speak` share in the
  envelope MUST be declared once, and the wire form of `speak` MUST NOT change.
- **FR-003**: The writer host MUST own the frozen prompt and its hash check at start-up, the rendering of
  the request, the model server's address and API key, the output limit and the check for reasoning. The
  prompt, the seed, the temperature, the output limit and a new session per item MUST NOT change (M1
  FR-009 to FR-011).
- **FR-004**: A successful reply MUST carry the text, the prompt hash, the model file name, whether the text
  came from the model server or from the corpus, and whether it is recorded. The director MUST log these per
  item, without the text.
- **FR-005**: The typed errors are a closed list: `invalid_envelope`, `unsupported_op`,
  `unsupported_version`, `invalid_title`, `model_unreachable` (no answer), `model_timeout`, `model_error`
  (an HTTP error status or an unreadable reply), `reasoning` and `replay_miss`. An error MUST hold no
  secret, host name, address, path or model text.
- **FR-006**: Every route of the writer host, the agent card and the health route included, MUST need the
  control token; a refused request MUST cause no model call. The card gives the address of the configured
  public base URL. The host MUST listen on loopback and on each address that its environment gives, under
  the rules of the director's list (M4 FR-003), and on no other; with none given, on loopback only. The
  speech host stays on loopback only (M0 FR-012).

Calls from the director:

- **FR-007**: The director MUST take the address of the writer host from its configuration only: it MUST
  NOT read the agent card and MUST NOT follow an address from a reply or a redirect. It MUST build the
  `Brief` and keep the choice and order of the items, `RestatementGate`, the news cap, the budgets,
  `speak` and the last good bulletin.
- **FR-008**: The director MUST retry a `write` call at most once, with the same `idempotency_key`, inside
  the item budget, and only after no answer, a timeout, `model_unreachable` or `model_timeout`. The writer
  host MUST NOT retry. One item therefore costs at most two model calls. This keeps M1 FR-013. A reply that
  does not echo the key MUST be refused. The writer host MUST find a recorded reply by the replay key only,
  never by the `idempotency_key`. The key has the form of `speak`: the operation, the hash of the title and a
  value of its own per call; both hosts log it.
- **FR-009**: The item budget (at most 20 s), the call timeout and the retry delay are settings of the
  director; the limit of one model call is a setting of the writer host. The deploy guide MUST state that
  the writer host's limit is shorter than the director's call timeout, and the values in use MUST meet it.
  The writer host MUST handle one `write` call at a time. When the caller goes away, the writer host MUST
  end the model call if the pinned A2A server reports it; the host's own limit MUST end it in every case.
- **FR-010**: After the health wait, every failure of a call (no answer, a timeout, a refused token, a typed
  error, a reply that is unreadable or answers another key) MUST drop that item only. The news step MUST
  still give exactly one result, and no failure MAY end the workflow (M3 FR-002, M5 FR-016).
- **FR-011**: The writer host MUST have a health route that answers with the state of the model server,
  `ready`, `unreachable` or, in `replay` mode, `not_used`, asked at that moment, within a time limit shorter
  than the director's and without waiting for a `write` call. The health wait of the news step (M1 FR-012)
  MUST pass only when the route answers and the model server is `ready` or `not_used`; otherwise news is
  omitted, `writer_unavailable`. A refused token does not end the wait early. In `replay` mode the host MUST
  NOT ask a model server.

Record, replay and resume:

- **FR-012**: The writer host MUST record each answered model call in a corpus in its own state root, with
  the key of M1 FR-038. A resumed preparation MUST NOT send a recorded request to the model server again (M5
  FR-012), also after a restart of the writer host. In `live`
  mode the host MUST answer from the corpus only when the request allows it, which the director does in a
  resumed run and on its one retry; a request with no record then goes to the model server.
- **FR-013**: When the corpus cannot be written, the writer host MUST still return the text, marked as not
  recorded, and log one error line. This replaces the omitted news of M1.
- **FR-014**: A required setting of the writer host MUST choose `live` or `replay` (M1 FR-038). In `replay`
  it answers from the corpus only, and a missing record is `replay_miss`.
- **FR-015**: No host reads the state root of the other. The corpus that M5 left on the director MUST stay
  unread and unchanged, for a rollback; the corpus of the writer host starts empty.

Operation:

- **FR-016**: `status` MUST show the writer host (`ready`, `not_ready`, `unreachable`; `not_ready` is any
  answer but a readable success, a refused token included) and the model server (`ready`, `unreachable`,
  `not_used`, or `unknown` when the writer host is not `ready`), from one health request. Every MCP tool
  and error reply MUST carry schema version 3 (rule of M5 FR-006).
- **FR-017**: Every setting of the writer host MUST come from its environment; a missing required one or
  any invalid one MUST end start-up with exit code 78 and name the key, never the value. The model
  server's API key and model file, the output limit and the mode leave the director, and its base URL of
  the writer now names the writer host; a director with the key of one of the four still set MUST NOT
  start.
- **FR-018**: A base URL with a query, a fragment or user information MUST be refused at start-up: the
  speech host's base URL on the director, the public base URLs of the speech host and the writer host, the
  writer host's base URL on the director and the model server's base URL on the writer host.
- **FR-019**: One trace MUST span the news step on the director, the call, the writer host and its model
  call. The writer host MUST export traces and logs as the other hosts do (M0 FR-021), with resource
  attributes under AGENTS.md 10.4. No token, key or header, no title, prompt or model text, and no error
  body of the model server MAY appear in a span or the card, whatever the environment asks the telemetry
  to capture; no token, key or header MAY appear in a log.
- **FR-020**: The writer host MUST have a service unit with the restart rules of M5 FR-025. The deploy guide
  MUST describe the unit, the settings, the order of the update (writer host; director; then the model
  server's address to loopback, after the board checks) and the rollback in the reverse order. The model
  server MUST keep its API key.
- **FR-021**: `dotnet test` MUST need no board, no audio device and no live model: the director is tested
  against a fake writer server, the writer host against a fake model server.

Changes to earlier requirements:

- **FR-022**: M6 changes these: M1 FR-009 (the writer is called over A2A, not in process), M1 FR-010 (the
  hash check is on the writer host), M1 FR-012 (the health wait asks the writer host), M1 FR-013 (the
  retry also after a typed error that says the model server gave no answer), M1 FR-038 (corpus and mode on
  the writer host; a failed record), M1 FR-040 (the writer host's logs and spans carry the
  `idempotency_key` instead of `programme_id`, which the request does not hold; the trace and the
  director's log line join them), M4 FR-006 (one more health field; the model server's state comes through
  the writer host), M5 FR-006 (schema version 3), M5 FR-012 (1) (the corpus on the writer host), M5 FR-022
  (3) (query and fragment, FR-018). lab-radio is corrected: §5.2, the director sends the title only and
  the writer host owns the replay corpus; §3.5 "LAN trust rule", the writer host listens on loopback as
  well as on the LAN address; §3.5 "Placement", the director no longer calls the model server, which
  listens on loopback; §3.5 "Service lifecycle", the health wait asks the writer host.

### Key Entities

- **Write request** (new): `idempotency_key`, the title and whether a recorded reply may be used.
- **Write result** (new): the text, the prompt hash, the model file name, the origin of the text (model
  server or corpus) and whether it is recorded.
- **Write error** (new): one code of FR-005 with a fixed message.
- **Replay record** (moved): as in M1, in the state root of the writer host.
- **Writer health** (new): the state of the model server as the writer host sees it.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (GPU memory, M6 entry): with the model server, its cache and the host together on the GPU
  board, at least 0.5 GB of memory is available, 0 processes are ended for lack of memory, and 10 of 10 writer
  calls end within the 20 s item budget. Measured twice: before the plan with a disposable host, and at the
  exit with the finished one: 2 of 2, or the fallback of the Assumptions is in place and recorded.
- **SC-002**: pass (same writer): 20 requests recorded by M5 on the director, sent as titles through the
  writer host on the GPU board with an empty corpus: 20 of 20 answered within the item budget, 20 of 20 with
  the replay key of the record, and 20 of 20 with the gate verdict of the recorded reply. The number of
  equal texts is reported, and each unequal one is listed by its key.
- **SC-003**: pass: on the workstation, for the same items and fake model replies, the request to the model
  server (instructions, message, seed, temperature, output limit) and the `RunningOrder` equal those of M5:
  2 of 2.
- **SC-004**: pass (failures), each with its own test on fakes: (1) writer host down before the first item;
  (2) writer host lost in the middle of the bulletin; (3) model server down behind a healthy writer host; (4)
  a call that times out; (5) a wrong token; (6) a typed error; (7) an unreadable reply; (8) reasoning in the
  reply. Each gives the result of FR-010 or FR-011, exactly one news result per consumer and 0 workflow
  errors: 8 of 8.
- **SC-005**: pass (resume): (1) a preparation killed in the news step sends 0 recorded requests to the
  model server again; (2) the same after a restart of the writer host; (3) one item costs at most 2 model
  calls, retry included, and a retry after a lost reply is answered from the record; (4) a corpus that
  cannot be written still gives the text; (5) `replay` mode with and (6) without a record: 6 of 6.
- **SC-006**: pass (trust): every route of the writer host refuses a missing and a wrong token with 0 model
  calls; 0 configured secrets in its logs, traces, errors and card; with no address given it listens on
  loopback only: 3 of 3.
- **SC-007**: pass (settings): each required setting of the writer host missing, each moved key still set
  on the director, and each base URL of FR-018 with a query, a fragment and user information ends start-up
  with exit code 78 and a log line that names the key: every case of the plan's list, at least one per key
  and per URL, passes.
- **SC-008**: pass (across boards): one trace holds the news step, the call, the writer host and the model call
  of a programme on both boards: 1 of 1.
- **SC-009**: pass (both boards), from the as-run log: one programme with fresh news written on the GPU board,
  and one with the writer host stopped, which airs the last good bulletin; both reach the sign-off: 2 of 2.
- **SC-010**: pass (status), each with its own test: writer host and model server ready; the model server down;
  the writer host down; a refused token; every tool and error reply with schema version 3: 5 of 5.
- **SC-011**: pass: the counted tests of M0 to M5 pass with no changed expectation except those that FR-022
  names, and `scripts/verify.sh` passes with no board, audio device or live model: 1 of 1.
- **SC-012**: pass: lab-radio, `deploy/README.md` and the README status describe M6: 3 of 3; the exit record
  holds the results, the carried bugs and topics and the process table (sessions against the plan of 2,
  late-task share, escaped defects): 3 of 3 parts. The session count sets no pass limit.
- **SC-013**: pass (boundary), each with its own test or check: (1) the writer host references neither the
  speech host nor the GPL package; (2) no writer, prompt or model server key is left in the director; (3)
  the director's log names prompt hash, model file and origin for each item and holds no text; (4) a
  preparation makes 0 requests to the agent card and to any address but the configured one; (5) two calls at
  once give one model call at a time; (6) a corpus of M5 on the director is unchanged after a preparation;
  (7) after the last deploy step the model server answers on the board and does not answer from the LAN, and
  a preparation still gets fresh news; (8) the service unit has the restart rules of FR-020: 8 of 8.

## Assumptions

- The first run of SC-001 passed on 2026-12-25: memory above the limit at every reading, 0 processes ended, 10 of 10
  calls, the longest 2.5 s (Internal lab measurement). If the second run fails, the writer host stays on the
  director board, the same program with another address (lab-radio §9.2); FR-020 then has no step for the
  model server's address, and SC-002, SC-008 and SC-009 run with the writer host there. The other fallback,
  a smaller model, needs a new counted writer measurement first.
- The memory of the finished host is close to that of the disposable one. Checked by the second run of SC-001.
- The pinned A2A server tells the agent when the caller's connection ends. Checked on the workstation,
  2026-12-25; a test covers it (FR-009).
- A text can differ from the recorded one with the same seed and temperature, because the model server's
  build or its cache state can differ. SC-002 therefore counts the gate verdict.
- The model server frees its slot when the writer host drops the connection. Not verified; the plan checks it on
  the board. If it does not, an abandoned call delays the next one until the output limit is reached.
- The corpus of M5 on the director holds more than 20 different requests. Checked, 2026-12-25.
- The first change on the GPU board and each later one there (service unit, control token, open port, model
  server's address) is decided separately before it is made.
- Contingency: lab-radio names no cut for M6. If time runs out, the writer host stays on the director board
  behind A2A, and the move is carried.
- Lab times are UTC (AGENTS.md 2.3).
