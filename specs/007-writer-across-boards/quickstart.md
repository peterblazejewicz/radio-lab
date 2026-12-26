# Quickstart: M6 writer across boards

Commands use placeholders (AGENTS.md 9.2). Secrets come from the environment files, never from a command line. Raw output
stays in the untracked state root; the exit record gets the redacted results. No board work between the preparation lead and
the sign-off of the daily programme.

## 1. Gate on the workstation

```text
scripts/verify.sh
```

## 2. Both hosts on the workstation

Start a model server or the fake one, the writer host with `LabRadio__Model__*`, then the director with
`LabRadio__Writer__BaseUrl` of the writer host, and start a development run (M3 quickstart). Pass: the running order holds
`news_item` entries; the director's log names the prompt hash, the model file and `model` for each item.

`replay`: set `LabRadio__Model__Mode=replay` and copy a corpus into the writer host's state root. The director must select the
same items again: give it a new state root with the same item store. Pass: the same bulletin with the model server stopped.

## 3. GPU board: install and memory (SC-001)

1. Keep a copy of the present unit and environment files. Publish `src/LabRadio.Writer.Host` for linux-arm64; install the
   folder, the unit and the environment file as [deploy/README.md](../../deploy/README.md) says; write the change to the
   board's change log.
2. Start the unit. Pass: active, no restart, no file written outside the state directory; `GET /health` with the token
answers `ready`, and without it 401.
3. Read `MemAvailable` once per second during the 20 calls of §4, and `oom_kill` in `/proc/vmstat` before and after. Pass:
   at least 0.5 GB at every reading, 0 new kills, the model server's process id unchanged.

## 4. GPU board: same writer (SC-002)

Precondition: the writer host's corpus is empty. A disposable runner takes 20 different requests from a copy of the M5
corpus of the director, sends each title through `write` with `allow_recorded` false, and applies `RestatementGate` to the
recorded and to the new text.

Pass: 20 of 20 in the item budget, 20 of 20 with the replay key of the record, 20 of 20 with the same gate verdict. Report the
number of equal texts and the key of each unequal one. Then abandon one call after 200 ms and send the next: it takes no longer
than the slowest of the 20, and the writer host's log shows the end of the first at once.

## 5. Both boards: fresh news and one trace (SC-008, SC-009 part 1)

Update the speech host (it no longer writes a key file into the home folder), then the director: the environment file
first (the new base URL, the four moved keys removed), then the build. Run a
programme. Pass, from the as-run log: news entries `played`, the sign-off `played`; the segment summary says news `ready`; the
last good bulletin was not used. In the dashboard one trace holds the news step, the call, the writer host and the `chat`
span.

## 6. Both boards: writer host stopped (SC-009 part 2)

Stop the writer unit, read `status` (`writer` `unreachable`, `model_server` `unknown`), run a programme. Pass: the last good
bulletin airs and the sign-off is `played`. Start the unit again; `status` shows `ready` twice.

## 7. GPU board: model server on loopback (SC-013 part 7)

Change the model server's address to loopback and `LabRadio__Model__BaseUrl` with it; restart both units. Pass: its health
route answers on the board and refuses the connection from the director board; `GET /health` of the writer host answers `ready`;
a preparation gets fresh news.

## 8. Exit record

`docs/experiments/<UTC date>-m6-exit.md`: the results of §1 and §3 to §7, both runs of the memory check, the carried bugs and
topics with slug, severity and reason, and the M6 column of the process table (`docs/process-improvements.md`).

## 9. Rollback

1. Set the model server's address back to the LAN address; restart its unit.
2. Stop the director; put its M5 environment file and build back; start it. It uses its old corpus.
3. Stop and disable the writer unit.
4. Write the change to the change log of each board.
