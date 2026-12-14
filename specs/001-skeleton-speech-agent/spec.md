# Feature Specification: M0 skeleton and speech agent

**Feature Branch**: `specs/001-skeleton-speech-agent` (created by hand; Spec Kit creates no branches, AGENTS.md A.1)

**Created**: 2026-12-13

**Status**: Draft

**Milestone**: M0 (skeleton and speech agent): custom `AIAgent` behind A2A; OpenTelemetry

**Gates touched**: K3 (pronunciation front end), at M0 exit. Uses the results of G1 (terms and
licence layout) and G4 (typed calls over A2A).

**Input**: User description: "M0 skeleton and speech agent. Review our docs, especially @docs/ideas/lab-radio.md for details, use available skils, stop and and ask clarifying questions. There is no code implemenation yet in the project, this is the first specicication we have to work on"

Source of the decisions: [docs/ideas/lab-radio.md](../../docs/ideas/lab-radio.md) ("lab-radio"),
§3.3 (ident, pronunciation), §3.5 (architecture rows), §3.6 (stack, licences, deploy), §5.2
(speech component and contract rules), §7, §8 (M0 row) and §9.2 (K3).

## Clarifications

### Session 2026-12-13

- Q: What plays the ident in M0? → A: an on-demand control route on the director host
  (loopback, control token) that renders and plays the ident; it starts the development trigger
  of lab-radio §12.
- Q: Which input closes K3 at M0 exit? → A: the hand-written edge-case set plus the own-item G3
  development briefs that exist now (Mainichi own items and nippon.com items); K3 runs again on
  the 20 counted G3 items before M1 closes (lab-radio §9.2, 2.9.3).
- Q: How are the model, voice and `espeak-ng-data` files provided? → A: a tracked asset manifest
  (public URL and SHA-256 per file) and a fetch step that downloads, verifies and extracts them;
  `espeak-ng-data` comes from the hash-pinned G2P package (G1 record).
- Q (plan review): where does the fetch step run? → A: on the workstation only; deploy copies the
  verified asset folder to the board, where the speech host's start-up hash check (FR-013)
  verifies it, so the board needs no .NET SDK.
- Q (board probe, T068 and T079): which sink plays the ident? → A: the named sink of the required
  setting `LabRadio:Playback:Sink` (contracts/configuration.md), not the default sink; when that
  sink is absent, the play fails with `sink_unavailable` and no audio goes to another sink.

## User Scenarios & Testing *(mandatory)*

Roles: the **listener persona** (JLPT N5–N4 learner, at the room speaker) and the **operator**
(builds, deploys and observes the radio).

### User Story 1 - Render a phrase through the speech agent (Priority: P1)

The operator's director host asks the speech agent to speak one English phrase. The speech
agent returns a reference to the finished audio and its length; the director host fetches the
audio by that reference. The speech agent runs in its own process and is reached only over A2A.

**Why this priority**: it is the main MAF lesson of M0 (a custom `AIAgent` behind A2A) and every
later milestone voices its English through it.

**Independent Test**: on the workstation, start the speech host on loopback and call it from a
test client with the control token; no board and no audio device are needed.

**Acceptance Scenarios**:

1. **Given** a ready speech host, **When** a valid `speak` request for an English phrase
   arrives with the control token, **Then** the reply holds an audio `id` and `seconds`, and the
   audio fetched by that `id` is non-silent and as long as the phrase needs.
2. **Given** a phrase that was already spoken with the same synthesis profile, **When** it is
   requested again, **Then** the reply holds the same `id` and no new synthesis runs.
3. **Given** a request with a missing or wrong control token, **When** it reaches the agent card,
   the `speak` route or the audio route, **Then** it is refused and the agent does not see it.
4. **Given** an invalid request (empty text, text over the character cap, unknown `op`,
   unsupported `version`, a malformed audio `id`), **When** it arrives, **Then** the reply is a
   typed error and no audio is stored.
5. **Given** a phrase with a word that the pronunciation front end cannot convert to phonemes,
   **When** it is requested, **Then** the reply is a typed error that names the word; the word is
   never dropped silently.

---

### User Story 2 - The static ident on the room speaker (Priority: P2)

The listener persona hears the static ident from the room speaker of the director board: "This is
Lab Radio calling, read by Kokoro, a synthetic voice."

**Why this priority**: it is the audible result of M0 (lab-radio §8) and proves the path from the
director host through the speech agent to the speaker.

**Independent Test**: on the director board, call the ident control route and listen; the speech
host can be replaced by a stored ident file to test playback alone.

**Acceptance Scenarios**:

1. **Given** both hosts running on the director board and the speaker present, **When** the ident
   control route is called with the control token, **Then** the director host renders the ident
   through the speech agent, fetches the audio, plays it whole with the first word audible, and
   reports the outcome.
2. **Given** the speaker is absent, **When** the ident is triggered, **Then** playback fails, the
   failure is logged with the reason `sink_unavailable`, and no audio goes to a null sink or to
   another sink.
3. **Given** the speech host is down or times out, **When** the ident is triggered, **Then** the
   director host logs the failure, plays nothing and keeps running.

---

### User Story 3 - Skeleton, boundaries and minimal deploy (Priority: P3)

The operator builds the solution, checks the licence boundary, deploys both hosts to the director
board and follows one `speak` call as one trace in the dashboard.

**Why this priority**: the structure that every later milestone builds on; the M0 exit check is
one A2A call on the board in a Release build.

**Independent Test**: build and test on the workstation; publish for linux-arm64; deploy and run
the exit check on the board.

**Acceptance Scenarios**:

1. **Given** the solution, **When** it is built in Release, **Then** the build has 0 warnings and
   the test run passes on a machine with no board, no audio device and no model server.
2. **Given** the solution, **When** the licence checks run, **Then** `reuse lint` passes and no
   project outside the speech host and its tests references the GPL G2P package, directly or
   transitively.
3. **Given** a linux-arm64 publish of the speech host, **When** its folder is listed, **Then** it
   holds no `espeak-ng-data`.
4. **Given** both hosts deployed to the director board, **When** the director host calls `speak`,
   **Then** the call succeeds and the dashboard shows one trace across both hosts.
5. **Given** a required setting is missing or invalid, **When** a host starts, **Then** it stops
   before it serves anything and logs the name of the setting, never its value.

---

### User Story 4 - Pronunciation front end measured (K3) (Priority: P4)

The operator runs K3 (pronunciation front end) at M0 exit to show that the speech agent speaks
real bulletin text whole.

**Why this priority**: K3 is the M0 exit gate for pronunciation; its speaking rate sets the
writer's word cap for M1.

**Independent Test**: run the K3 input set through the speech agent on the workstation or the
board and count the results.

**Acceptance Scenarios**:

1. **Given** the K3 input set (the hand-written edge-case set plus the own-item G3 development
   briefs saved in the state root; never wire copy), **When** each item is spoken, **Then** no item has a word without phonemes and every two-sentence brief is
   synthesised whole.
2. **Given** 20 Japanese names in English sentences, **When** they are spoken, **Then** the count
   of recognisable names is reported; under 16 of 20, the name table becomes the first after-v1
   item.
3. **Given** the K3 run, **When** it ends, **Then** the Kokoro speaking rate (words per minute)
   is reported.
4. **Given** the G3 counted run has saved its 20 counted own items, **When** K3 runs again on
   them before M1 closes, **Then** the pass rules of scenario 1 hold for them too.
5. **Given** the expansion fixture (7 classes of numbers, dates and abbreviations, 3 items each,
   in carrier sentences, with expected spoken forms; lab-radio §9.2), **When** the expansion
   measure runs, **Then** it reports per class how many items expand correctly, each misread
   item, and how many K3 input briefs contain each class; a class with a misread is listed for a
   decision before the M1 specification starts.

---

### Edge Cases

- The director host's call times out while synthesis still runs: the one retry with the same
  idempotency key returns the finished audio; it does not synthesise again.
- Two `speak` calls arrive at once: synthesis runs one at a time; the second waits or returns the
  stored result.
- A native synthesis call hangs past its hard limit: the speech host process exits and the service
  manager restarts it.
- The audio download is cut short or its size does not match: the file is discarded, never played;
  one retry, then the failure is logged.
- A partial download file is left by a crash: it is deleted at director start-up.
- The ident control route is called while the ident plays: the second call is refused as busy;
  playback is never doubled.
- A fetched asset file has the wrong hash: the fetch step discards it and fails; nothing is
  extracted.
- A model, voice or `espeak-ng-data` file is missing or has the wrong hash: the speech host does not
  start.
- The dashboard is unreachable: both hosts run normally.
- Digits, dates, abbreviations and Japanese names in English text: covered by the K3 edge-case set.

## Requirements *(mandatory)*

### Functional Requirements

Speech agent:

- **FR-001**: The speech agent MUST run as a separate executable, and MUST be the only component
  that links the GPL G2P package; other components reach it only over A2A (constitution I;
  AGENTS.md L.1–L.3).
- **FR-002**: The speech agent MUST offer one operation, `speak`: an envelope with `op`, `version`,
  `idempotency_key` and a payload holding the English text; the reply holds `result` (`id`,
  `seconds`) or a typed `error`. `op` and `version` also travel as request metadata (lab-radio
  §3.5 "Envelope encoding", §5.2).
- **FR-003**: The speech agent MUST convert text to phonemes before synthesis and MUST never use a
  path that drops an unknown word silently; a word with no phonemes gives a typed error that names
  it (lab-radio §3.3 "Pronunciation").
- **FR-004**: The speech agent MUST synthesise with the Kokoro English model of lab-radio §3.3 and
  one configured synthesis profile (voice, speed).
- **FR-005**: The speech agent MUST check each result before it stores it: not silent, and a
  duration within a tolerance for the text; a failed check gives a typed error.
- **FR-006**: The speech agent MUST store audio under a content-hash key of the text and the
  synthesis profile, and MUST return the stored `id` for a repeated request without synthesis.
- **FR-007**: The speech agent MUST synthesise one request at a time and MUST check its store
  for the key after it takes the synthesis lock.
- **FR-008**: The speech agent MUST serve stored audio by `id` on a route that needs the control
  token, MUST validate the `id` strictly, and MUST put no URL in a reply.
- **FR-009**: The speech agent MUST reject empty text and text over a configured character cap.
- **FR-010**: The speech host MUST exit when one native synthesis call outlives a configured hard
  limit.
- **FR-011**: The speech host MUST serve a hand-built agent card behind the control token, under
  the agent name `labradio.speech`.
- **FR-012**: The speech host MUST bind loopback only.
- **FR-013**: The speech host MUST check the model, voice and `espeak-ng-data` files against pinned
  SHA-256 values at start-up and MUST NOT start on a missing file or a mismatch.

Director host (M0 skeleton):

- **FR-014**: The director host MUST build the speech agent client from a configured interface URL
  (no card fetch), send the control token, and use an explicit timeout shorter than the call's
  budget; it retries once, on a transport error or timeout only, with the same idempotency key
  (lab-radio §3.5 "Service lifecycle").
- **FR-015**: The director host MUST fetch audio by `id` into its own state root and MUST accept a
  file only when it is complete and verified (lab-radio §5.2); a partial file is never played and
  is deleted at start-up.
- **FR-016**: The director host MUST play the ident on the named audio sink of the configured
  sink setting, after a silent lead-in of configured length, MUST NOT play it on another sink, and
  MUST log a sink failure (the named sink absent) with the reason `sink_unavailable`.
- **FR-017**: The director host MUST offer an on-demand ident control route (loopback, control
  token) that renders and plays the ident and reports the outcome (played, or failed with its
  reason); a call during playback is refused as busy.
- **FR-018**: The director host MUST bind loopback only in M0, and every route it serves MUST
  need the control token.

Both hosts:

- **FR-019**: Every A2A, agent card, audio and control route MUST refuse a request without the
  correct control token before the agent sees it; no token appears in a URL or a log (constitution
  I; AGENTS.md 7.4).
- **FR-020**: Every host MUST read its machine values, endpoints, token, state root and timeouts
  from the environment or untracked configuration, and MUST stop at start-up on a missing required
  value or any invalid value (constitution IV). The bind address is optional: unset means loopback.
- **FR-021**: Every host MUST export traces and logs over OTLP to the dashboard; one `speak` call
  MUST appear as one trace across both hosts; host-identifying resource attributes MUST be removed
  before export (AGENTS.md 10.4).
- **FR-022**: The envelope and its error type MUST live in the shared contracts project, which
  holds no speech-internal type (AGENTS.md L.3).
- **FR-023**: The test run MUST include a check that fails when a project outside the speech host
  and its tests references the GPL G2P package.
- **FR-024**: A check MUST fail when the speech host's linux-arm64 publish folder holds
  `espeak-ng-data` (lab-radio §3.6).
- **FR-025**: Deploy MUST put each host on the director board as its own service unit (stop,
  copy, start), with the director unit starting after the speech unit.
- **FR-027**: A tracked asset manifest MUST list each model, voice and data file with its public
  URL and SHA-256 value, and no lab value. A fetch step MUST download each file, verify its hash,
  and extract it to a configured folder outside the repository; `espeak-ng-data` MUST come from the
  hash-pinned G2P package (G1 record). The fetch step runs on the workstation; deploy copies the
  verified asset folder to the board, where FR-013 checks it.
- **FR-026**: Tests of Apache-2.0 projects MUST use a fake A2A speech server; the speech host MUST
  have tests without A2A plus a replay test through A2A with recorded envelopes (lab-radio §9.3).

### Key Entities

- **Speak request**: the envelope (`op` = `speak`, `version`, `idempotency_key`) and the payload
  (English text).
- **Speak result**: the audio `id` (content-hash key) and `seconds`.
- **Typed error**: a code from a closed list (for example invalid input, no phonemes, verify
  failed, unsupported operation) and a message without secrets or host details.
- **Synthesis profile**: model, voice, speed and front-end version; its hash is part of the
  audio key.
- **Stored audio**: the speech host's WAV output under its `id`, and the director's copy under the
  same `id`.
- **Asset manifest**: each model, voice and data file with its public URL and pinned SHA-256
  value.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: pass: 10 of 10 ident triggers on the director board play the ident whole, with the
  first word audible (listening check).
- **SC-002**: pass: 10 of 10 `speak` calls between the two hosts on the director board succeed in a
  Release build (M0 exit check).
- **SC-003**: pass: 10 of 10 repeated requests for the same phrase return the same `id`, with 0
  new syntheses.
- **SC-004**: pass: 0 requests without the correct control token reach the agent, over the card,
  `speak` and audio routes, each with a missing and a wrong token (6 of 6 refused).
- **SC-005**: pass: each failure case (speech host down, call timeout, invalid input, word without
  phonemes, speaker absent) is logged with its reason and leaves the director host running, in 3
  of 3 runs per case.
- **SC-006**: pass: K3 has 0 items with a word without phonemes, and 20 of 20 of the longest
  two-sentence briefs are synthesised whole; the name count and the speaking rate are reported;
  the expansion measure reports a result for 21 of 21 fixture items, per class.
- **SC-007**: pass: the speech host's publish folder holds 0 `espeak-ng-data` files; 0 projects
  outside the speech host and its tests reference the GPL package; `reuse lint` reports 0 errors.
- **SC-008**: pass: the Release build has 0 warnings, and the test run passes on a machine with no
  board, no audio device and no model server.
- **SC-009**: pass: 3 of 3 traced `speak` calls show one trace across both hosts.
- **SC-010**: pass: for each required setting removed in turn, the host stops before serving and
  logs the setting's name (every required setting, 0 exceptions).
- **SC-011**: pass: a fresh fetch on the workstation gives files whose hashes match the manifest
  (1 of 1); an archive changed by one byte is rejected by the fetch step (1 of 1); on the board the
  speech host starts with the copied files (1 of 1) and does not start when one copied file is
  changed by one byte (1 of 1).

## Assumptions

- Placement (lab-radio §3.5): in M0 both hosts run on the director board, with A2A on loopback.
  The GPU board, the writer, the workflow, playout, the as-run log, MCP and the LAN page are not
  in M0.
- Development and the test run happen on the workstation; the board is used for the ident, the
  exit check and the sink check (lab-radio §7.2).
- No gain is applied in M0 (playout applies gain from M1); the sink level is set at deploy.
- Numbers for the character cap, the verify thresholds, the timeouts, the hard synthesis limit
  and the lead-in length are set in the plan; G2 used a 0.7 s lead-in.
- Speech-host audio is kept in M0; retention and pruning come with the specification topics of
  lab-radio §12 in a later milestone.
- The agent card is served but not fetched; card discovery is an optional part of M6.
- The G3 development briefs used by K3 stay in the state root and are never committed; the
  edge-case set is hand-written and may be a tracked fixture (AGENTS.md L.6).
- K3's listening check for names and the speaking rate are information that feeds M1 and the
  after-v1 list; they do not block M0 apart from the pass rules of SC-006.
