# Quickstart: M8 touch display with readings

Commands use placeholders (AGENTS.md 9.2). Secrets come from the environment files, never from a command line. Raw
output stays in the untracked state root; the exit record gets the redacted results. Deploy and roll back outside the
time from the preparation lead to the sign-off of the daily programme.

## 1. Gate on the workstation

```text
scripts/verify.sh
```

Pass: every step; it needs no board, display, audio device or live model.

## 2. Early board check, before the screen is built

A minimal display program with the six settings: one Japanese sentence, one button, no director. It is published like
the display program: `linux-arm64`, self-contained, not single-file (plan.md, "Documents to change"). Stop its unit
after the check.

1. Start it on the director board. Pass: the sentence shows with Japanese glyph forms (by eye: 直, 骨).
2. Touch the four corners and the middle. Pass: 5 of 5 touches are logged at the place of the finger.
3. CPU at rest for a minute. Record it.
4. Unplug the touch display. Pass: the program ends with 69 and does not hang.
5. Plug it in again, twice. Pass: the picture is back within 60 s and a touch works, 2 of 2; the unit is not at its
   start limit.
6. `wpctl set-mute <id> 1` and `0` with the id from `wpctl inspect @DEFAULT_AUDIO_SINK@`. Pass: the room speaker is
   muted and back; the output of `inspect` is shorter than the runner's bound (`ProcessRunner.OutputLimit`).
7. Measure a drawn line with a ruler and set `LabRadio__Display__PixelsPerMillimetre`.
8. Time one read of a pool with readings with the director's reader, first and repeated. Pass: a read
   with warm code takes at most 150 ms, which leaves room in the 500 ms of FR-017 beside 250 ms of polling and about 30 ms of drawing.

A miss in 1 or 2 stops the display part and goes to a decision; the readings and the director part do not depend on
these two. A miss in 4 or 5 goes to a decision before the loss of a device and the unit file are built, a miss in 6
before the check of the default sink, a miss in 8 before the routes. The readings depend on none.

## 3. Readings (workstation)

Before step 3, two models have looked at each row of the closed table (SC-005, contracts/readings-table.md).

1. Place the dictionary: `dotnet run tools/fetch-assets.cs -- --manifest deploy/readings-assets.json --dest
   <readings-asset-root>`, a folder of its own: `<asset-root>` is copied to the board.
2. Start the judge on loopback with the model of the gate record.
3. Work on a copy of the whole import state root (exports, fetch state, audio, pool and log), so that step 6 finds the
   clips and asks for none. Set the keys of [contracts/configuration.md](contracts/configuration.md), run the command
   `readings`. Pass (SC-002): exit 0; each word with a kanji has a reading or a reason; the joins hold; no other field
   changed; `readings-notice.txt` is there. The run takes about 45 minutes (Internal lab measurement, 1,251 sentences).
4. Run it again. Pass: 0 requests. It holds only when no sentence stayed `not_judged`. If one did, run again until none is
   left; a count that does not reach 0 is a miss of SC-002 and goes to a decision.
5. SC-003: pin the sample rule and the judge prompt by SHA-256 before the run; 20 sentences with a shown reading, none
   of the gate record. Pass: at most 2 wrong; 0 of the 9 known mistakes shown. The rule also says how a repeat after a
   fix draws: without the sentences judged before; when fewer than 20 are left, all of them, and the count is stated.
6. Run the normal import with no new export. Pass: the readings are still there.
7. After a pass of steps 3 to 6, keep a copy of the present pool and import log, then put the new pool, the notice and
   the import log into the import state root. §4 copies from there.

## 4. Director board: update

1. Keep a copy of the installed builds, environment files and pool. Copy the pool and its notice as
   [deploy/README.md](../../deploy/README.md) says (temporary name, then rename).
2. Copy the director build and start it. Pass: the unit is active, MCP `status` answers, no new setting is needed.
3. Publish and install the display program (deploy/README.md, section 14), its environment file and `labradio-display.service`; enable and start it. Pass: the idle
   screen shows the next start in local time.
4. Write the change to the board's change log.

## 5. Director board: exit check (SC-014)

One full daily programme.

1. Read the default sink. Pass: its `node.name` is `LabRadio__Playback__Sink`.
2. During the pairs, watch. Pass: 5 of 5 show the text and the readings of the pool; the English comes with its
   sentence.
3. Mute and unmute by touch, once each. Pass: each within 1 s, from the touch line of the display to the information
   line of the director.
4. During the podcast, which is one long entry: stop and start the display unit. Pass: the entry shows at most 15 s
   after the start. Then unplug the touch display and plug it in. Pass: the picture is back within 60 s, 1 of 1; the
   default sink is still that of playout.
5. After the sign-off, compare the display log with the as-run log. Pass: each played entry was drawn at most 500 ms
   after its `started` record. Leave out the entries that start during the stop or the replug of step 4, and
   list each in the exit record.
6. Pass: every entry of the as-run log is `played`, sign-off included.
7. Reboot. Pass: both units come up, the picture is there, the default sink is that of playout.

Not measured: the time from the hand-over of a frame to the light of the screen (research.md R8).

## 6. Exit record

`docs/experiments/<UTC date>-m8-exit.md`: the results of §1 to §5, the carried bugs and topics with slug, severity and
reason, the process table (sessions against the plan of 3, range 2–3; late-task share; escaped defects), and its M8
column in `docs/process-improvements.md`. The record holds no picture and no text of the idle screen and no value of
`next_start_local`: beside the UTC log they show the time zone of the lab (AGENTS.md 2.2, 10.1).

## 7. Rollback

Stop and disable the display unit. Put the M7 director build back and start it. The pool with readings can stay: the M7
build ignores the field. Write the change to the board's change log.
