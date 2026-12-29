# Quickstart: M9 more content

Commands use placeholders (AGENTS.md 9.2). Secrets come from the environment files, never from a command line. Raw output
stays in the untracked state root; the exit record gets the redacted results. Deploy, restart and roll back outside the time
from the preparation lead to the sign-off of the daily programme, and not while the stock is filled (`status`, log).

## 1. Gate on the workstation

```text
scripts/verify.sh
```

Pass: every step; it needs no board, audio device or live model.

## 2. Show check (SC-001; before the entry of each show)

For each show, with a check tool under `spikes/` that applies the fetch etiquette:

1. Read the terms of the show and of its host; record both with the date in the research document.
2. Hear one minute of the newest, a middle and the oldest episode. Pass: 3 of 3 human-voiced and in the stated language.
3. One HEAD for the newest episode, redirects included. Pass: `audio/mpeg` over HTTPS, and the robots.txt of each host allows the
   path. Note each host. A host that shows up later gets the same check before it enters `EnclosureHosts`.
4. Read the feed: size, stated episode sizes and lengths, hours in total, the host of every enclosure. Pass: within the limits
   of [contracts/configuration.md](contracts/configuration.md). More than one audio host, or a feed host that another show has:
   the show waits for Story 3.
5. A host family: pass only when its domain gives no hosts to unrelated customers.
6. Write the notices row (AGENTS.md L.7).

Pass for M9: at least 4 shows at the start of M9, at least 8 at the exit.

## 3. Japanese headlines gate (SC-013; before any code of Story 4)

**Run on 2026-12-28: missed; error rate accepted, decided 2026-12-28** ([gate record](../../docs/experiments/2026-12-28-m9-japanese-headlines.md)).
Steps 3 to 6 are those of the first form, one model with a schema. The second form, which the product follows, is in the gate
record, sections 2 to 5.

1. Read the terms of the Japanese feed; record them with the date. A term that forbids the use ends the story. Done: private use is
   allowed (2026-12-28, research document §8.1).
2. Look at one fetch: do titles or fields mark wire copy? They do not (2026-12-28): only the allowed sections are used (research.md R16).
3. Probe the model server: a prompt with the line "Answer with a JSON object.", with the schema. Pass: 5 of 5 answers match the
   schema, 0 with thinking (research.md R12).
4. Write prompt, name table and gate rules in the spike on at least 20 development headlines. Count passes, and drops for each rule
   and each word. **Stop point:** fewer than 16 of 20 (80 %) goes to a decision before the freeze (research.md R14). Then freeze prompt,
   schema, table and rules by SHA-256; nothing of them changes after that.
5. Collect 20 own headlines, none used in step 4, with the fetch tool. Run each once, on the GPU board over
   loopback, outside the preparation; stop the spike after it. Fill the review sheet in the state root.
   Pass: at least 14 of 20 pass the rules; 0 passing items with a claim, name or number that is not in the headline; 20 of 20
   calls within 20 s.
6. Write the gate record under `docs/experiments/` with counts and hashes, without a headline.

Speed and verdicts of the first model on the NPU are measured (gate record, sections 6 and 7) and need no new run. Before any code of
Story 4 (T107), as temporary measurements outside a preparation and a programme; a miss goes to a decision:

- **`write` without the prompt cache**, GPU board. Restart the model server with `--no-cache-prompt`, send 10 `write` calls with different
  titles through the present writer host, put the old command back. Pass: 10 of 10 calls within `LabRadio:Model:CallTimeout` (7 s).
- **NPU server on the director board**, with the services of the radio running. Start it on loopback, send the 60 headlines one after the
  other, stop it with SIGTERM. After the update of §4 for Stories 1 to 3. Pass: 60 of 60 calls within 7 s; at least 0.5 GB of memory available at every reading; 0 processes ended
  for lack of memory. Note the median and the highest seconds a headline and the seconds from SIGTERM to the end.

After the code: **recorded answers** (T086, SC-014), 60 of 60 verdicts equal in the product.

## 4. Director board: update

1. Check the free space of the state root against `LabRadio__Archive__MaxBytes`. Keep a copy of the installed build, the
   environment file and the state root.
2. Add the new keys and the shows to the environment file, `Kind` of the NHK entry included. Copy the build and start it. Pass:
   the unit is active; `status` answers with schema version 4, the archive and each show. A new show stays off the air until §5.
3. Pass: the last airing of the NHK show is that of the as-run log before the update.
4. With Story 4, a later update of its own; before the director:
   1. Keep a copy of the installed build and environment file of the director (Stories 1 to 3) and of the writer host of the GPU board.
   2. GPU board: `--no-cache-prompt` on the model server; `LabRadio__Model__Role=writer`; the new writer host.
   3. Director board: the NPU server, then the second instance of the writer host with its environment file (role `translator`, the
      tokenizer file, loopback only).
   4. The NPU server is only ever stopped with SIGTERM: a killed one can block the NPU until the board restarts. Its unit has
      `KillSignal=SIGTERM`, `SendSIGKILL=no`, `KillMode=control-group`, `TimeoutStopSec=60` (at least 3 times the time that T107 noted), no
      watchdog and no action that restarts the board; `Restart=on-failure` with a start limit. It runs as a user of its own in the group that owns the NPU device nodes.
   5. Director: stop it, add the `news_japanese` entry and `LabRadio__Translator__BaseUrl`, copy the build, start it.
   6. Pass: stop and start the NPU server once; it ends within the stop timeout and its health route answers again. `status` shows
      `translator` and `translator_model_server` `ready`; with the server stopped, `translator_model_server` is `unreachable` and the
      English bulletin airs in a development run. `status` answers with schema version 5. During one
      development run with items from Japanese: at least 0.5 GB of memory available at every reading, 0 processes ended for lack of memory.
5. Write the change to the board's change log.

## 5. Each show once (SC-011, first part)

A new show has episodes only after its first daily fetch, so this starts on the day after §4. Until its run has played to the end, a show
takes no turn and gets no stock (`has_played` in `status`). Code does not hold back a new dated show: configure one only while
lasting shows can play, so that the reserve is not needed before its run.

For each show: `POST /control/prepare?feed=<feed-id>` with the control token, inside the on-air hours. A run takes as long as the
episode. Pass: the episode plays to its end; link, page, display and credit name the show. Set `Gain` by ear, then restart.

## 6. Exit checks on the director board

1. **Three programmes (SC-012).** Development runs of §5 count, on any day and with any build. Pass: 3 of 3 programmes, each with another
   show, play their episode to its end; every entry ends before the hard out; at most 20 requests to any host on each of these days
   (`status`, fetch state).
2. **Stock.** After the scheduled programme of a day. Pass: at most `StockDownloadsPerDay` downloads, none before the sign-off.
   Steps 3 and 4 need airings, and they do not wait for them: stop the director, keep a copy of the as-run log, add for each needed
   airing a copy of the episode's `ended` record of §5 with the id of an earlier day that has no programme, start it. The records of §5
   stay, because without them its running orders protect the files. After each step remove the added records. Not while a scheduled
   programme is prepared or on air.
3. **Replay (SC-011).** A development run that names a show whose stored episode has aired, with a configuration in which it is
   the only episode that can play. Pass: it plays with 0 requests and "Repeat" on page and display.
4. **Limit (SC-011).** After the programme of a day; the stock service sends the requests. Set `Podcast:MaxEnclosureBytes` just above the
   size of the episodes of a show with short ones. The stored episodes of lasting shows that have aired must hold at least 3 times that
   size together. Then 3 rounds, on one day. In each: set `Archive:MaxBytes` just
   above the used size, `Archive:StockHours` above the present stock and `Archive:StockDownloadsPerDay` to one more than the
   downloads since the programme; restart; wait for the download. Pass: an aired episode is removed first and the used size stays within
   the limit, 3 of 3; a round that sends no request does not count. Set the four values back.
5. **Hours (SC-011).** Sum of the hours of the shows that passed §2. Pass: at least 1,000.
6. **Story 4 (SC-015).** A development run; on a day with many English items the `MaxItemAge` of the English feed is
   shortened for this run so that 1 to 4 of them are usable (with 0 the radio takes nippon.com).
   Pass: 1 bulletin with the phrase and at least 1 item from Japanese.

## 7. Exit record

`docs/experiments/<UTC date>-m9-exit.md`: the results of §1 to §6, the carried topics with slug, severity and reason, the process
table (sessions against the plan of 6, range 4–9; late-task share; escaped defects), and the M9 column in
`docs/process-improvements.md`. It holds no episode title, no headline, no size of a disk and no local time.

## 8. Rollback

Story 4 alone: stop the director, put back the build of Stories 1 to 3 and its environment file, start it; then disable the second
instance of the writer host and the NPU server (SIGTERM). The updated writer host of the GPU board can stay. All of M9: stop the director. Put back the M8 build **and** its environment file: that build refuses a second podcast entry. The state root
stays: the M8 build reads every file. It deletes the archive at its start, because its clean-up keeps one episode file; keep a copy
of `episodes/` first when the archive must survive. A removed episode is not requested again. With Story 4: disable the second
instance of the writer host and the NPU server (SIGTERM); the updated writer host of the GPU board can stay.
