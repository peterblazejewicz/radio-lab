# Quickstart: M7 question

Commands use placeholders (AGENTS.md 9.2). Secrets come from the environment files, never from a command line. Raw output stays in
the untracked state root; the exit record gets the redacted results. No board work between the preparation lead and the sign-off of
the daily programme.

## 1. Gate on the workstation

```text
scripts/verify.sh
```

## 2. A question on the workstation

Start the director with `LabRadio__Question__Lifetime=00:01:00` and `LabRadio__Question__SweepInterval=00:00:05`.

1. `POST /control/ask` from loopback with the token. Pass: 202 with a `question_id` ([contracts/questions.md](contracts/questions.md)).
2. MCP `pending_questions`. Pass: that id, the three choices, the default and the seconds left.
3. MCP `answer` with the id and `yes`, twice, then with `no`. Pass: `accepted`, `accepted`, `already_answered`.
4. Ask again and wait. Pass: the log says `expired` for the id at most 5 s after the minute; `answer` replies `expired`.
5. Dashboard. Pass: each session is in the trace of its asking request, and no span or log line holds a choice.
6. Ask again and stop the host. Pass: it stops at once with one line and the number 1.

## 3. Director board: update

1. Keep a copy of the present build and environment file. Add the two settings with their start values
   ([contracts/configuration.md](contracts/configuration.md)) to the environment file.
2. Publish, copy and start as [deploy/README.md](../../deploy/README.md) says; write the change to the board's change log. Pass: the
   unit is active, `status` answers, and the MCP server lists six tools.

## 4. Director board: exit check (SC-009)

1. Ask on the board, answer over MCP from the workstation. Pass: `accepted`, and the log says `answered`.
2. Ask and wait. Pass: the log says `expired` within the lifetime and one interval.
3. The next daily programme. Pass: its sign-off is `played` in the as-run log.

## 5. Exit record

`docs/experiments/<UTC date>-m7-exit.md`: the results of §1, §2 and §4, the carried bugs and topics with slug, severity and reason,
the process table (sessions against the plan of 1, range 1–2; late-task
share; escaped defects), and its M7 column in `docs/process-improvements.md`.

## 6. Rollback

Stop the director, put the M6 build back, start it. The two settings can stay. Write the change to the board's change log.
