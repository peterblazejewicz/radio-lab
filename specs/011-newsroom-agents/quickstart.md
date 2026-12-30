# Quickstart: M10 agents

Commands use placeholders (AGENTS.md 9.2). Secrets come from the environment files, never from a command line or a URL. Raw
output stays in the untracked state root; the exit record gets the redacted results. No check waits for a programme day:
development runs count.

## 1. Gate on the workstation

```text
scripts/verify.sh
```

Pass: every step, with no board, audio device or live model (SC-001, SC-003 to SC-012, SC-015,
SC-016).

## 2. Cards (SC-001, SC-002)

1. A program outside the radio's code reads the 15 files of `src/LabRadio.Shared/Personas/Cards/`. Pass: 15 of 15, each with
   every field of [contracts/persona-cards.md](contracts/persona-cards.md).
2. Compare name, responsibility and kind of each card with the grounding and the role map. Pass: 15 of 15 agree.
3. Compare each limit with the grounding and with the code. Pass: 0 wrong marks, 0 period limits without a source, 0 limits
   with `enforced` true that no code enforces; 1 statement on the reading of names; 0 facts about the lab.

## 3. Page in a browser (SC-013), workstation

Start the director with a test configuration and no other host. Open `/page`, sign in, follow the link to `/page/newsroom`;
keep the network and console view of the browser open.

| # | Do | Pass |
|---|---|---|
| 1 | open each persona | 15 of 15 cards with skills, limits and marks |
| 2 | stop the director | "connection lost", states marked old |
| 3 | start it again | the states come back without a reload |
| 4 | block the connection without closing it (a local proxy that stops forwarding) | "connection lost" within 30 s |
| 5 | delete the cookie, then break the connection | the sign-in page |
| 6 | look at network and console over steps 1 to 5 | 0 requests to another address, 0 violations of the headers |
| 7 | open `/page` | it links to the newsroom |

Then run a development preparation (`POST /control/prepare` with the control token). Pass: the personas change without a
reload.

## 4. Update of the boards

Order: any (no call between the hosts changes). At any hour, but only while no preparation, programme, development run or stock
download runs on that board or uses one of its hosts (decided 2026-12-29).

1. Keep a copy of the installed builds and environment files.
2. Director board: add `LabRadio__ReadOnlyToken` to the environment file, a new random value of at least 32 characters.
   The key goes in before the build: without it the M10 director ends with exit code 78. The M9 build ignores it.
3. Copy the builds of the director, both writer hosts and the speech host; start them. Pass: the units are active; `status`
   answers with the unchanged schema version; the MCP tool list has 4 tools; `POST /control/ask` with the control token gives
   404.
4. Read the agent card of both writer hosts (`/writer/.well-known/agent-card.json`) and of the speech host
   (`/speech/.well-known/agent-card.json`) with the control token. Pass: the skills of
   [contracts/persona-cards.md](contracts/persona-cards.md), 3 of 3.
5. Director board: delete the two `LabRadio__Question__*` lines, after the M10 director is active: the M9 build needs them.

## 5. Exit checks on the director board (SC-014)

One development run with content from the present feeds. Clients: the page in a browser, and a program on the workstation
that reads `POST /newsroom` with the read-only token and writes each event with its time to the state root.

1. Compare the states of the page and of the program at 5 moments: before the run, during the bulletin, during the podcast
   choice, on air, after the sign-off. Pass: 5 of 5 equal.
2. Take 10 changes of the count of `playout` and the `ended` records of the as-run log that they follow. The clocks of both
   machines are synchronised. Pass: 10 of 10 within 1 s.
3. Pass: the programme reaches its sign-off.
4. Search the file of the program for the titles of the run. Pass: 0.
5. For the record, no pass limit: take the network from one client without closing it, and note after how long the end line
   of its stream is in the log (research.md R7).

## 6. Exit record

`docs/experiments/<UTC date>-m10-exit.md`: the results of §1 to §5, the carried topics with slug, severity and reason, the
process table (sessions against the plan of 3, range 2–4; late-task share; escaped defects), and the M10 column in
`docs/process-improvements.md`. No headline, no episode title, no address.

## 7. Rollback

Stop the director, put back the M9 build with its environment file (it needs the two question settings), start it. The state
root stays: M10 writes no new file and changes no record. The writer hosts and the speech host of M10 work with an M9
director.
