# Quickstart: M11 non-stop radio

Commands use placeholders (AGENTS.md 9.2). Secrets come from the environment files, never from a command line or a URL. Raw output
stays in the untracked state root; the exit record gets the redacted results. No check waits for a broadcast day: whole windows run
on a fake clock, and the board checks use development runs of short blocks.

## 1. Gate on the workstation

```text
scripts/verify.sh
```

Pass: every step, with no board, audio device or live model. It covers SC-002 to SC-010, SC-012 to SC-016, SC-023, SC-024, SC-026, the card
check of SC-022 and the simulated parts of SC-011, SC-017 to SC-019 and SC-021.

## 2. Stock gate, first part (SC-001), before the build of Story 1 starts

On the director board, M10 build: read `stock_hours` of the MCP tool `status`, once, and the keys `LabRadio__Archive__StockHours` and
`LabRadio__Archive__StockDownloadsPerDay` of its environment file. Record the hours. Fewer than 21 do not stop the build. The M10 build
then gets 10 downloads a day, its highest valid value, and a target of at least 21 hours: change the two keys and restart the director,
only while nothing named in §3 runs on the board.

## 3. Update of the director board to a build of M11

At any hour, but only while no preparation, programme, development run or stock download runs on that board or uses one of its hosts
(decided 2026-12-29).

1. Copy the M11 folder of the director beside the running build. Write the timetable into a copy of its environment file; delete the slot
   setting there ([contracts/configuration.md](contracts/configuration.md)).
2. Dry run, with that copy as the environment and the present state root:

```text
   <install-root>/director-m11/LabRadio.Director.Host --dry-run
```

   Pass (SC-001, second part): at least 21 stored hours that have not aired, and at most 20 requests to any host on any UTC day: 2 of 2.
   The checksums and write times of the state root are the same before and after, and the request counts of `source/hosts/` too. On a miss of
   the hours the update waits, and the M10 build goes on filling the stock.
3. Stop the director. Keep a copy of the build, of the environment file and of the state root: the M11 build removes running orders
   that ended more than 7 days ago.
4. Put the new build and the new environment file in place and start the unit. Pass: the unit is active, and the status names the
   block on air, or the next one: the MCP tool `status`, from Story 4 on `GET /control/status`, which shows the blocks of the day too.
5. Rollback: stop, move the present state root aside and keep it, put the three copies back, start. The M10 build does not start with the M11 environment file, because it needs the slot.

The speech host gets its new build in the same way; its environment does not change.

## 4. Pause, development run, resume (SC-026, board part)

```text
curl -X POST -H @<header-file> http://localhost:PORT/control/pause
curl -X POST -H @<header-file> "http://localhost:PORT/control/prepare?blocks=1&minutes=10"
curl -X POST -H @<header-file> http://localhost:PORT/control/resume
```

1. Pause. Repeat it until the reply says `paused`.
2. Start the run. Pass: 202; the sound of the run only; the page names the development run.
3. After its sign-off, resume. Pass: `on_air`; the block of that time goes on or is filled. No setting was changed: 1 of 1.

## 5. Six short blocks with a restart (SC-020), director board

1. Pause; then `blocks=6&minutes=5`.
2. In the middle of the third block restart the unit, once.
3. From the as-run log. Pass: 6 of 6 blocks; the next `started` record within 60 s of the stop command; the fourth block starts from 60 s
   before to 10 s after its planned start; every entry but the cut one is `played`, also those during which speech was made,
   or `skipped`, `hard_out`, when it no longer fits before the end of its block; one sign-off.
4. In a pause of its own, also later: a start with the logs of a simulated year (SC-011). A generator under `spikes/` (untracked, AGENTS.md
   8.10) writes them: about 300,000 as-run records, and the check results of four news blocks a day. The exit record pins it by SHA-256.
   1. Copy the state root, without `playout/development-run.json` and without its audio files but the fixed phrases, which the start would
      make again, to a folder of its own and put the two logs there. A start by hand fetches the news feeds at once: in the copy set a
      `stop_reason` in `source/hosts/<host>.json` of each feed host, and make the file of a host that has none.
      Copy the environment file; set that folder and an empty timetable in the copy.
   2. Stop the unit, so that never two directors run. Start the same build by hand with the copy, three times. Pass: the first reply of
      `status`, which needs both logs, comes within 60 s of the start, 3 of 3.
   3. Stop it, start the unit, remove the folder.
5. Resume the broadcast.

## 6. Audio output agent and display (SC-018, SC-019), director board

1. Keep the copies of §3, step 3, for the director and the display. Install the director build of Story 4 and the agent, with its unit and
   its environment file, together: never do two programs set the mute. The new keys go into the file of the display before its build.
   Rollback: stop and disable the agent, then §3, step 5, for both.
2. With the display stopped for these 10 minutes: processor time of the agent with the device connected. Record it; no pass limit.
3. During a development run with an episode; rows 8 and 9 with nothing on air, because an entry fails without the speaker:

| # | Do | Pass |
|---|---|---|
| 1 | mute from the display in the middle of an entry | silent at once; the button and the mark change within 1 s; the records are those of a played entry |
| 2 | unmute in the middle of an entry | the sound is back in the same entry |
| 3 | mute, wait for the next block, restart the director | still muted |
| 4 | set time a few minutes ahead | the mute ends then |
| 5 | mute; stop the agent before the set time, start it after | unmuted at its start |
| 6 | make another output the default one, then call each tool | `device_not_connected`, 3 of 3, and `state` says not connected; no output changed |
| 7 | set another level in the middle of an entry | heard |
| 8 | mute, unplug the speaker, plug it in before the set time | not connected, no button; then still muted, with the level of before |
| 9 | as 8, with the set time while it is unplugged | unmuted after the return |
| 10 | restart the agent while muted | mute and level stay |
| 11 | stop the agent during an entry | the entry goes on; the display shows it without a button |

4. Restore the default output, the set time and the unit after the checks.

## 7. Routes and credentials (SC-017)

On the director board, with a header file for each credential: the refusals of
[contracts/control-routes.md](contracts/control-routes.md) and [contracts/audio-output-agent.md](contracts/audio-output-agent.md); `/mcp` and both
mute routes give 404. Search the logs of the day for each token. Pass: 0 lines; 0 "refused" lines from accepted requests of the pages and the
stream.

## 8. Page, display and newsroom beside each other (SC-015, SC-016)

During the run of §5: the page in a browser, the display, the newsroom page. Pass: the three name the block that the as-run log has, at 5 of 5
moments: before the first entry, in the first block, over a change of block, during the restart, after the sign-off.

## 9. Stories (SC-021), only after the terms were read

1. Read the terms of the audio host by hand; record the date, the clauses and the decision. If they forbid the use, stop here; SC-010
   then counts its 11 cases without a story.
2. On the workstation write the story list ([contracts/records.md](contracts/records.md)) and run the import, `LabRadio.Pairs.Import stories`.
   Pass: every stored line has all fields; the report names each story that was left out, with its reason.
3. Update the director as in §3, steps 3 and 4 (rollback: step 5). Copy the audio files, then the list, to the state root of the
   board, and restart the director in a pause: at its start it makes the announcements.
4. Development run of 5 minutes, which no episode fits once its ident, news and pairs have aired: a story or pairs fill it. Repeat with
   another length until a story airs. Pass: its announcement and the whole recording; 0 requests to its host from the board.

## 10. Close (SC-022, SC-025)

1. Review the 16 cards against the grounding and the code, above all the new and the changed ones. Pass: 0 false limits; the search of the
   product code finds 0 period names outside the card files.
2. Documents of FR-052, exit record with results, carried topics, the memory left on the GPU board after the runs, and the process
   table.
