# Feature Specification: M10 Agents

**Feature Branch**: `feature/m10` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-29

**Status**: Draft

**Milestone**: M10 (agents): a custom agent behind AG-UI, in User Story 4

**Gates touched**: Agents, M10 exit (lab-radio §9.2, Proposed; the success criteria below settle it). K2 (question expiry)
ends with the stub that it tests. The cases of K4, K5 and K6 keep passing.

**Input**: User description: "M10 (agents): persona cards, one class for each persona in Select, removal of the M7
question stub, newsroom status over AG-UI with a read-only token. Source: docs/ideas/lab-radio.md sections 3.8, 8, 9.2
and 12, and docs/grounding/"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio") 4.0.0, §3.5 ("LAN trust
rule", "Human input"), §3.8, §5.3, §7.1, §8 (M10 row and parts), §9.2 and §12 ("M10 specification topics"). Personas:
the [grounding](../../docs/grounding/1940s-radio-newsroom.md) 2.0.0 and the
[role map](../../docs/grounding/radio-lab-role-mapping.md) 3.0.0. M10 builds on the specifications of M0
([001](../001-skeleton-speech-agent/spec.md)) to M9 ([010](../010-more-content/spec.md)); an earlier requirement applies
unchanged unless this specification says otherwise.

Not in M10: the Programme Planner and its card, blocks and the timetable (M11); the audio output agent and its token,
and the move of `status` and `history` out of MCP (M11); an LLM for a persona that has none today (M12, M13); the text
stream and the MCP App (after M13); AG-UI on each agent; a change to what airs; the redesign of the public site; a
version change of a present package; the carried topics of the M9 exit record; suspected defects, which go through the
bug extension.

## Clarifications

### Session 2026-12-29

- Q: Does the persona that reads the feeds (Tape machines and messengers) keep its state and count when a preparation starts?
  → A: yes; its first read after that start begins a new count (FR-020).
- Q: Does a persona show failed after its work when one piece failed and a later one succeeded? → A: yes, until its next reset;
  an entry that did not play counts as a failed piece, except as the entry on the hard out below says (FR-018).
- Q: What does the stream send while no state changes? → A: the present state of all 15 personas again, at least every 10 seconds
  when nothing else was sent (FR-021).
- Q: Is an entry that is left out because of the hard out a failure of the Programme Engineer? → A: no; every other entry that did
  not play is one (FR-018).
- Q: Which persona fails when a time limit or a cancel ends a `speak` call, the work of the Pronunciation Unit and the Newsreader? →
  A: of these two only the Newsreader; the Pronunciation Unit gets back what it had before the call (FR-018, FR-019).
- Q: Does the Pronunciation Unit count a `speak` call whose words all had phonemes, but which failed later? → A: no; it counts the
  calls that gave a recording, and a call that fails later is undone with its count (FR-019).
- Q: Is the Chief Sub-Editor failed when the time limit of the news ends the bulletin, but it airs with the items that are done?
  → A: no, it is done; with no item done it is failed (FR-018).

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker and the LAN page), the **operator** (deploys the
radio, starts development runs, watches the newsroom) and an **outside agent** (a program on the LAN that is not part of
the radio and only reads).

Terms: a **persona** is one of the 16 roles of the grounding; M10 covers 15 of them, all but the Programme Planner. Its
**card** says who it is, what it does and what it may not do. A persona is an **LLM agent**, a **tool agent** or a
**mechanical agent** (lab-radio §3.8 "Agent"). The **selection step** is the one workflow step that chooses the stories of
the bulletin.

The priorities are the build order of lab-radio §8. Story 4 holds the main MAF concept and needs Stories 1 and 2; Story 3
stands alone.

### User Story 1 - Each persona has a card (Priority: P1)

The operator can read, for each of the 15 personas, one card with its name, its responsibility, its kind, its skills and
its limits. The card is true: each skill is done by code that runs and is tested, and a limit that no code enforces says so.

**Why this priority**: the card makes a persona an agent of the project (constitution, principle VII), and the status page of
Story 4 shows it.

**Independent Test**: read the 15 cards and run the card check; then break a copy of a card in each way that the check must
find, and read the three agent cards of the writer hosts and the speech host.

**Acceptance Scenarios**:

1. **Given** the 15 cards, **When** the card check runs, **Then** every skill of every card is tied to code that a test runs.
2. **Given** a card with a skill that no code does, **When** the check runs, **Then** it fails and names the card and the skill.
3. **Given** the card of the Pronunciation Unit, **When** it is read, **Then** it says that no code confirms the reading of a name.
4. **Given** the writer host, its second instance and the speech host, **When** their agent cards are requested, **Then** each
   shows the skills of its own personas that others can call, with the texts of the card files.

---

### User Story 2 - Three personas choose the stories, and the bulletin stays the same (Priority: P2)

The selection step hands its work to three separate parts, one each for the Copytaster, the Monitor and the Duty Editor. The
listener persona hears the same bulletin as before.

**Why this priority**: today one part does the work of three personas, so none of them can report its own state or be tested
alone. Story 4 needs their reports.

**Independent Test**: record the selections of the M9 code for a fixed set of inputs, before the split; run the same inputs
after it and compare.

**Acceptance Scenarios**:

1. **Given** the recorded selections, **When** the same inputs run through the split step, **Then** each result is equal: the
   source, the stories and their order, and the headlines and their order.
2. **Given** the part of the Monitor fails, **When** the stories are chosen, **Then** the English stories are chosen as before and
   there is no Japanese part.
3. **Given** a preparation that was stopped, **When** the director starts again, **Then** the programme is finished once, with no
   content played twice.

---

### User Story 3 - The question stub is gone (Priority: P3)

The operator finds only tools and routes that serve the radio. The question of M7, which changed nothing in any programme, is
removed with its settings.

**Why this priority**: the stub has taught its lesson and no persona owns it; the tag `m7` keeps it. It stands alone and can move.

**Independent Test**: list the tools of the MCP server, call the removed route and tools, and start the director without the
question settings.

**Acceptance Scenarios**:

1. **Given** the M10 build, **When** a client lists the MCP tools, **Then** there are exactly four: `status`, `history`, `mute` and
   `unmute`, with unchanged replies.
2. **Given** the control token, **When** `POST /control/ask` is called, **Then** the answer is 404.
3. **Given** an environment file without the question settings, **When** the director starts, **Then** it runs.

---

### User Story 4 - See which persona works now (Priority: P4)

The operator opens a page and sees the 15 personas, each with its state, since when, and how many items it has handled. The
page changes as the work moves from desk to desk, and choosing a persona shows its card. An outside agent reads the same
status with a token of its own, which opens nothing else.

**Why this priority**: it is the main MAF concept of the milestone and the result that can be seen. It comes last because it shows
what Stories 1 and 2 build; it is the last part, not an optional one.

**Independent Test**: prepare and play a programme from recorded answers on a fake clock with two clients connected; compare
what both received with the work that was done, and search it for fetched text.

**Acceptance Scenarios**:

1. **Given** a signed-in browser after a start of the director, **When** the feeds are read and then a programme is prepared and
   plays, **Then** the page shows each persona go from waiting to working to done, with its start time and its count, without a
   reload.
2. **Given** two clients at once, **When** the states change, **Then** both get the same changes in the same order.
3. **Given** a client that connects in the middle of a programme, **When** its stream starts, **Then** it first gets the present
   state of all 15 personas and then each change.
4. **Given** the writer host does not answer, **When** the bulletin is prepared, **Then** the Sub-Editor shows failed, and the
   Duty Editor shows its work on the last good bulletin.
5. **Given** the read-only token, **When** it is sent to any other route of the radio, **Then** it is refused.
6. **Given** a client that stops reading, breaks off or sends a text of its own, **When** a programme is prepared and plays,
   **Then** the programme is the one of a run without clients.

### Edge Cases

- A persona has nothing to do in a programme, for example the Monitor without a Japanese feed or on a day of nippon.com: it stays
  waiting (FR-018).
- A persona finishes with nothing to pass on, for example no story is usable: it is done with the count 0, not failed (FR-018).
- An item is dropped by a check: that is the work of the check, not a failure (FR-018).
- A call fails and its one retry succeeds: the persona is done (FR-018).
- One of several pieces of work fails, for example one of the two translations of a headline or one of several downloads: the
  persona is failed when its work is over, whatever ended last (FR-018).
- The speech host answers that a word has no phonemes: the Pronunciation Unit failed, and the Newsreader was not reached (FR-019).
- Several feeds are read at the same time: the persona works until the last read ends (FR-018).
- The feeds were read before the preparation starts: the Tape machines and messengers keep their state and the entries read (FR-020).
- The director restarts: every persona is waiting, also one whose work a resumed preparation does not repeat (FR-020).
- A preparation is cancelled at its time limit: the personas that work then are failed, except the Pronunciation Unit in a
  `speak` call, which gets back what it had (FR-018, FR-019).
- The time limit of the news ends the bulletin: with at least one item done it airs, and the Chief Sub-Editor is done; the persona
  whose call was cut is failed (FR-018).
- An entry is left out because it would end after the hard out: the Programme Engineer is done, not failed (FR-018).
- One more client than the limit allows: it is refused; the open streams go on (FR-025).
- The sign-in has expired when the page connects again: the page leads to the sign-in (FR-027).
- The connection is lost without a sign: the page must not show old states as present ones (FR-027).
- No state changes for hours: the stream repeats the present states, and the page does not report a lost connection (FR-021).
- An old question setting is still in the environment file: it has no effect (FR-014).
- A writer or speech host of the M9 build runs beside the M10 director: the programme and the status work, because the states come
  from the director's own calls (FR-019).

## Requirements *(mandatory)*

### Functional Requirements

Cards (User Story 1):

- **FR-001**: There MUST be exactly one card file for each of the personas 1 to 15 of the grounding, and none for the Programme
  Planner, whose work has no code yet.
- **FR-002**: A card MUST hold: an id in modern broadcast terms, the number and the name of the persona, one responsibility, the
  kind (LLM, tool or mechanical), the host or hosts it works in, at least one skill, and its limits. The texts MUST agree with
  the grounding and the role map. A card MUST NOT hold a machine value, an address or any other fact about the lab, because the
  site publishes it.
- **FR-003**: Each skill MUST name the component that does it and say whether another host can call it. The skill of a persona that
  others call MUST have the name of its operation: `write`, `translate` or `speak`. The skill of the Pronunciation Unit is not
  callable.
- **FR-004**: Each limit MUST be marked **period**, with its source as in the grounding, or **project**. A limit that no code
  enforces MUST say so. The card of the Pronunciation Unit MUST say that no code confirms the reading of a name.
- **FR-005**: An automated check MUST tie each skill to code: the named component exists in the product, and a test names the skill
  and runs that component. The check MUST fail and name the card for: a missing card, a second card for one persona, a missing
  field, a card without a skill, a skill whose component does not exist, a skill without a test, and a limit without a mark. For
  the two personas of the speech host the check MUST be in the test project of that host (AGENTS.md L.2).
- **FR-006**: The status page and the agent cards of the hosts MUST take their persona texts from the card files, with no second
  copy in code. The files MUST be plain data that a program outside the radio can read, so that the site can use them; the site
  itself changes after the milestone. The files are Apache-2.0, also those of the speech personas, and no host other than the
  speech host may reference the speech host to read them.
- **FR-007**: Each host MUST keep one agent card, with the skills of its personas that others can call: writer host `write` and
  `translate`, its second instance `translate`, speech host `speak`. Operations, envelopes and replies MUST NOT change.
- **FR-008**: A card that is missing or not valid MUST stop the start-up of a host that reads it, and the message MUST name the
  card.

Selection by persona (User Story 2):

- **FR-009**: The selection step MUST stay one workflow step and MUST call three separate parts, one class for each persona
  (lab-radio §3.8 "Selection by persona"):

  | Persona | Part of the work |
  |---|---|
  | Copytaster | leaves out repeats, items over the age limit, items that aired, and wire copy; from the Japanese headlines the first three |
  | Monitor | reads the Japanese headlines and passes on those of an allowed section, unchanged |
  | Duty Editor | chooses the news source; puts the stories in order; takes at most 8; fills up with Japanese headlines; no story twice |

- **FR-010**: Nothing on air may change: for equal input the step MUST give the same source, stories, headlines and order as the M9
  build, and the same log line on the chosen source. The workflow, its steps and its records MUST NOT change.
- **FR-011**: Each part MUST be testable without the other two and without a workflow. They MUST exchange typed values and MUST NOT
  read each other's state. A failure in the work on the Japanese headlines MUST NOT cost an English story; any other failure in
  the step MUST give an empty selection, as before.
- **FR-012**: The selections of the M9 code MUST be recorded before the first change to the step. There MUST be 20 inputs,
  hand-written, that together cover every rule of the step (SC-004). They stay as a test.

Question stub (User Story 3):

- **FR-013**: The question workflow, the tools `pending_questions` and `answer`, the route `POST /control/ask`, the two question
  settings and their tests MUST be removed. The MCP server MUST offer exactly `status`, `history`, `mute` and `unmute`; their
  replies and the schema version MUST NOT change.
- **FR-014**: A question setting that is still in the environment MUST have no effect.

Newsroom status (User Story 4):

- **FR-015**: One custom MAF agent (`AIAgent`) without an LLM MUST serve the newsroom status over AG-UI, on one route of the
  director host. No other agent gets such a route.
- **FR-016**: The status MUST hold, for each of the 15 personas, exactly: the persona (id and name of its card), its state, its
  start time in UTC and its count. It MUST hold nothing else about the work: no headline, no title, no name of a show, no
  sentence, no link, no id of an item, and no reason of a failure. The reason stays in `status` over MCP and in the log.
- **FR-017**: The state MUST be `waiting`, `working`, `done` or `failed`. The start time is that of the present or last work, and is
  empty while waiting. The count MUST follow the table of FR-019.
- **FR-018**: A persona is `waiting` when it has not worked since the last reset; `working` while at least one piece of its work
  runs, from the start of the first one. When no piece runs, it is `failed` if any piece since the last reset ended with an
  error, a timeout or a cancel, an entry that did not play included, or could not start because a host or a device that it needs
  did not answer; else it is `done`, also when there was nothing to pass on. The order in which pieces end MUST NOT matter. A
  dropped item, a call whose retry succeeds and an entry that is left out because of the hard out are no failures; nor is a
  bulletin of the Chief Sub-Editor that the time limit of the news ends with at least one item done. Only a word without
  phonemes makes the Pronunciation Unit `failed`: when a time limit or a cancel ends a `speak` call, of its two personas only
  the Newsreader is failed (FR-019).
- **FR-019**: The states MUST come from the persona's own part in the director host, from playout, and, for a persona in another
  host, from the director's own calls to that host. No host gets a new operation or route for it. The work and the count:

  | # | Persona | Works while | Counts |
  |---|---|---|---|
  | 1 | Tape machines and messengers | a feed is read | entries read |
  | 2 | Copytaster | the items are sorted in the selection step | items kept |
  | 3 | Sub-Editor | a `write` call runs | texts received |
  | 4 | Chief Sub-Editor | the bulletin is built, from the first story to the last | items in the bulletin |
  | 5 | Duty Editor | the stories are chosen, or the last good bulletin is fetched | stories chosen, those of the last good bulletin included |
  | 6 | Programme announcer | the running order is built | station phrases and links in it |
  | 7 | Pronunciation Unit | a `speak` call runs | calls that gave a recording |
  | 8 | Recorded Programmes and Gramophone Library | pairs are chosen, or an episode is downloaded, taken from the archive or removed, the stock included | pairs and episodes supplied |
  | 9 | Newsreader | a `speak` call runs | recordings received |
  | 10 | Programme Engineer | a programme plays, to its end | entries played |
  | 11 | Programme as Broadcast record | a record is written | records written |
  | 12 | Monitor | the Japanese headlines are read in the selection step | headlines passed on |
  | 13 | Translator | a `translate` call runs, in either host | texts received |
  | 14 | Language Supervisor | the translations of a headline are checked | headlines with a text that may air |
  | 15 | News Talks Editor | the show and the episode are chosen | episodes chosen |

  A `speak` call that ends because a word has no phonemes MUST make the Pronunciation Unit `failed`; any other failed `speak` call,
  one that a time limit or a cancel ends included, MUST make the Newsreader `failed`. The other one of the two MUST get back the
  state, the start time and the count that it had before the call.
- **FR-020**: The start of a preparation, scheduled or development, MUST reset every persona that is not working to `waiting`
  and every count to 0, except the Tape machines and messengers: the feeds are read before the preparation, so this persona keeps
  its state and count, and its first read after that start resets it and begins a new count. The states MUST be kept in memory
  only; after a start of the director every persona is `waiting`.
- **FR-021**: Each client MUST get its own stream: first the present state of all 15 personas, then every change, in order.
  Clients that are connected at the same time MUST get the same changes, each within 1 second. When nothing was sent for 10
  seconds, the stream MUST send the present state of all 15 personas again, as its sign of life. A stream MUST stay open until
  the client leaves, the director stops or FR-025 ends it.
- **FR-022**: The stream MUST accept two credentials only: the sign-in cookie of the LAN page and a new read-only token, sent as a
  bearer token. The control token and the page token MUST be refused there. A refused request MUST get status 401 and no redirect.
- **FR-023**: The read-only token MUST open nothing but the stream: every other route of the three hosts that needs a credential
  MUST refuse it, and the sign-in form MUST NOT accept it.
- **FR-024**: The read-only token MUST be a required setting of the director, at least 32 characters long and different from
  the control token and the page token. A missing or invalid one MUST stop start-up with exit code 78 and name the key, never
  the value. It MUST NOT appear in a URL, a log, a trace or a file that the radio writes, and a token in a URL MUST NOT be
  accepted.
- **FR-025**: At most 8 streams MUST be open at once; one more MUST be refused with status 429. A client that falls behind a fixed
  number of changes MUST be cut off. Neither may affect another stream.
- **FR-026**: What a client sends MUST change nothing: the agent MUST ignore messages, tools and state from the client, MUST keep no
  session after the stream ends, and MUST NOT give one client anything that another one sent. No text that a client sends may
  appear in a log, a trace or a file.
- **FR-027**: One web page of the director MUST show the status, under the sign-in and the strict headers of the LAN page, and
  the LAN page MUST link to it. It MUST show the 15 personas with their state as a word, the start time in the local time of the
  programme and the count, MUST follow the changes without a reload, and MUST show the card of a chosen persona with every skill
  and limit, the marks included. When the stream ends, or gives no sign of life for 30 seconds, it MUST say that the connection
  is lost, MUST mark the states as old and MUST connect again by itself; when the sign-in has expired, it MUST lead to the
  sign-in.
- **FR-028**: The page MUST load nothing from another address, and MUST get its data through one part that can be replaced, so
  that it can run as an MCP App later. The plan MUST record this as an exception to principle V of the constitution (lab-radio
  §3.8 "Newsroom status").
- **FR-029**: Neither a client nor a failure in the status part MAY delay, change or end a fetch, a preparation or a programme.
  The status MUST write no record and no file. The start and the end of each stream MUST give one log line each, with the number
  of open streams.

For all stories:

- **FR-030**: Period names MUST NOT appear in code: no identifier, field name, log line or comment. They come from the card files.
- **FR-031**: The running orders, as-run logs and stores of the M9 build MUST stay readable. A checkpoint of another build
  starts the preparation from the beginning, as before (lab-radio §3.5 "Clocks").
- **FR-032**: `dotnet test` MUST need no board, no audio device and no live model. Inputs and fixtures are hand-written.
- **FR-033**: The documents MUST follow in the same milestone: lab-radio (§3.5 "Human input", §3.8, §5.1, §5.2 with the status,
  §5.3 removed, §7.1, §8 M10 row with its sessions, §9.2, §12), the role map ("Today"), the grounding where a card shows an
  error, the research document (AG-UI), `deploy/README.md`, `deploy/labradio.env.example`, `THIRD-PARTY-NOTICES.md` (a row for
  each new package) and the README.

Changes to earlier requirements:

- **FR-034**: M10 ends every requirement of M7 ([008](../008-question/spec.md)) and its gate K2, so M4 FR-001 holds again (four
  tools). It adds a third secret to the control token and the page token.

### Key Entities

- **Persona card** (new, a file): id, number, name, responsibility, kind, hosts, skills and limits (FR-002).
- **Skill** (new, on a card): its name, what it does, the component that does it, and whether another host can call it.
- **Limit** (new, on a card): its text, the mark period or project, the source of a period limit, and whether code enforces it.
- **Persona state** (new, in memory): persona, state, start time, count.
- **Newsroom status** (new, a stream): the states of the 15 personas, then each change, and the states again in quiet times.
- **Read-only token** (new, a secret): opens the stream for an outside agent.
- **Recorded selections** (new, test data): hand-written inputs of the selection step with the results of the M9 code.
- **Removed**: question, answer, pending question and closed question (M7).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass (cards): 15 of 15 cards hold every field of FR-002, and every skill is tied to code that a test runs; the
  check finds each of the 7 faults of FR-005 in a broken copy: 7 of 7; a missing and an invalid card each stop the start-up of a
  host: 2 of 2; a program outside the radio's code reads 15 of 15 card files; 0 facts about the lab on them.
- **SC-002**: pass (truth of the cards), by a review of every limit against the grounding and the code: 0 limits with a wrong
  mark, 0 period limits without a source, 0 limits that no code enforces and that do not say so; the card of the Pronunciation
  Unit has the statement of FR-004: 1 of 1.
- **SC-003**: pass (agent cards): the skills of the writer host, its second instance and the speech host are those of FR-007,
  with the texts of the card files: 3 of 3; the contract tests of the envelopes pass unchanged: 1 of 1.
- **SC-004**: pass (selection): 20 of 20 recorded selections, each with its log line on the chosen source, are equal before and
  after the split. Together the inputs cover: more than 8 usable items; a repeat; an item over the age limit; an aired item in a
  scheduled run and in a development run; wire copy by dateline and by bracketed credit; the feed's own credit; a stopped first
  source; a disabled second source in a scheduled run and in a development run; no usable item; headlines that fill up to 8; no
  room for headlines; the second source chosen; a section that is not allowed; a link without a section; the same story by
  number, by name, and 47 and 49 hours after it aired; a Japanese store that cannot be read.
- **SC-005**: pass (separate parts): each of the 3 parts has tests that use neither the other two nor a workflow: 3 of 3; a
  failure in the work on the headlines leaves the English stories, and a failure of the Copytaster's or the Duty Editor's part
  in the work on the English stories gives an empty selection: 3 of 3.
- **SC-006**: pass (resume): 5 of 5 stop-and-resume runs, one of them stopped in the selection step, end with one running order,
  0 duplicate records and 0 content entries played twice; a running order, an as-run log and an item store of the M9 build are
  read: 3 of 3.
- **SC-007**: pass (stub removed): (1) the MCP server lists exactly the four tools; (2) a call of each removed tool gets the
  error of an unknown tool; (3) `POST /control/ask` with the control token gets 404; (4) the director starts without the
  question settings and (5) with them; (6) a search finds 0 uses of the stub in the product code, the sample of the settings and
  the README: 6 of 6.
- **SC-008**: pass (states): in recorded runs on a fake clock 15 of 15 personas go from `waiting` to `working` to `done`, with
  the start time and the count that FR-019 states. 9 injected faults make the right persona `failed` and no other: a feed that
  cannot be read (1), a writer host that does not answer (3), a failed download (8), a word without phonemes (7), a speech host
  that does not answer (9), no audio sink (10), a translator that does not answer (13), an error in the choice of the episode
  (15), and a preparation cut at its time limit during a `speak` call (the personas that work then, without the Pronunciation
  Unit, which gets back what it had): 9 of 9. The next preparation resets the states
  and counts of the other 14 and keeps those of the Tape machines and messengers, whose next read begins a new count; after a
  restart of the director 15 of 15 are `waiting`: 3 of 3. A dropped item, a call whose retry succeeds and an entry left out
  because of the hard out make no persona `failed`, and a bulletin that the time limit of the news ends with one item done does
  not make the Chief Sub-Editor `failed`: 4 of 4. A persona with one failed piece is `failed` after its work when a
  later piece succeeds and when a piece that ran at the same time ends after it and succeeds: 2 of 2.
- **SC-009**: pass (streams): in 5 of 5 recorded programmes two clients get the same changes in the same order; a third one that
  joins in the middle first gets the state of that moment: 5 of 5. In 1 minute without a change on a fake clock a client gets the
  present state of all 15 personas 6 times, once every 10 seconds: 6 of 6.
- **SC-010**: pass (no fetched text): every title, lead, headline, episode title, name of a show, credit, link and sentence of
  the recorded runs holds a marker; 0 markers in all streams of SC-008, SC-009 and SC-012, and 0 fields other than those of
  FR-016.
- **SC-011**: pass (credentials): the read-only token is refused on every other route that needs a credential, taken from the
  route lists of the three hosts, and by the sign-in form, 0 exceptions; the route list of the director has 1 AG-UI route; the
  stream accepts the cookie and the read-only token, 2 of 2, and refuses no credential, a wrong token, the control token, the
  page token, an expired cookie and a correct token in the URL, 6 of 6; the setting stops start-up when it is missing, too
  short, equal to the control token or equal to the page token, 4 of 4; a client that sends messages, tools, a state and an id
  of another client's run gets the same status as one that sends none, 1 of 1; 0 secrets and 0 texts sent by a client in the
  logs, traces and files of these runs.
- **SC-012**: pass (isolation): the running order and the as-run records are equal to those of a run without a client: (1) with
  two clients; (2) with 8 clients, a ninth being refused; (3) with a client that never reads and is cut off; (4) with a client
  that breaks off, whose place is free again; (5) with a failure in the status part: 5 of 5. (6) A stop of the director with an
  open stream does not wait for the client; (7) each stream gives one log line at its start and one at its end, with the number
  of open streams; (8) the streams leave no new file in the state root: 3 of 3.
- **SC-013**: pass (page, in a browser): (1) 15 of 15 cards open, each with its skills, limits and marks; (2) after a stop of
  the director the page says that the connection is lost and marks the states as old; (3) after the start it connects by itself;
  (4) after a cut without a sign it says so within 30 seconds; (5) without a valid sign-in it leads to the sign-in; (6) it sends
  0 requests to another address and breaks 0 rules of the strict headers; (7) the LAN page links to it: 7 of 7.
- **SC-014**: pass (director board), development runs count: (1) in one prepared and played programme the page and an outside client
  show the same 15 states at 5 of 5 moments; (2) 10 of 10 changes of the Programme Engineer are on the page within 1 second of the
  as-run record that they follow; (3) the programme reaches its sign-off: 3 of 3.
- **SC-015**: pass (terms): a search of the product code for the period names finds 0 outside the card files. An ordinary use of
  a word such as "monitor" is not counted, its use as the name of a role is; `translator` is the instance role of lab-radio
  §5.2.
- **SC-016**: pass: the tests of M0 to M9 pass with no changed expectation except those that the plan lists, those of the
  removed stub among them, and `scripts/verify.sh` passes with no board, audio device or live model: 1 of 1.
- **SC-017**: pass: the documents of FR-033 describe M10: 8 of 8; the exit record holds the results, the carried topics and the
  process table (sessions against the plan of 3, range 2–4; late-task share; escaped defects): 3 of 3 parts. The session count
  sets no pass limit.

## Assumptions

Defaults that this draft chose where the sources leave the question open:

- The recorded selections use hand-written inputs, not stored feed items: they can be committed, and they reach rules that a
  normal day does not (FR-012).
- The states are not kept over a restart, so a step that a resumed preparation does not repeat shows `waiting` (FR-020).
- The number of failures is not shown: one failed piece of many makes a persona failed, next to the count of what succeeded
  (FR-018).
- The Pronunciation Unit and the Newsreader work at the same time, because the director sees one `speak` call and not the steps
  inside it (FR-019).
- An outside agent gets the names of the personas, not their cards: the read-only token opens the stream only (FR-016, FR-023).
- An old question setting has no effect. The settings that M3 and M6 removed stop start-up instead, because a value would have
  been lost without notice; here nothing is lost (FR-014).
- At most 8 streams, 30 seconds without a sign of life (three that did not arrive), and a token of 32 characters, as the page
  token has (FR-024, FR-025, FR-027).
- The site takes the cards over with its update after the milestone (FR-006).

Facts and limits:

- Checked by the plan research with a small test against the pinned version ([research.md](research.md), Internal lab
  measurement): a browser page can read an AG-UI stream with the sign-in cookie; the place of a stream is free soon after the
  client is gone; the package keeps no session unless it is told to. Inferred, not measured: a stream can stay open for hours.
  SC-010 to SC-013 cover them, except the hours: no exit check waits that long, so only the small test and the quiet minute of
  SC-009 cover those.
- Two clients at once against one custom agent worked in a small test with the package version of lab-radio §7.1 (Internal lab
  note).
- The AG-UI package is a preview and new in the project; it has the version that belongs to the present MAF packages (lab-radio
  §7.1). The licences of the package and of what it brings are read before its row is added (AGENTS.md L.7).
- A persona whose host is not asked in a programme cannot show a fault of that host; `status` over MCP shows it.
- All three hosts get a new build, because each reads the card files: the director host for the status page, the writer host and
  the speech host for their agent cards (FR-006); the order of the updates does not matter, because no call between them changes
  (FR-007).
- No exit check waits for a programme day.
- Estimate: 3 sessions, range 2–4, counted by date, inferred, not measured: M9 took 3 for four parts, M7 1 (their exit records).
  A useful stop is after each story, but the exit needs all four (lab-radio §9.2 "Agents, M10 exit").
- Lab times are UTC (AGENTS.md 2.3).
