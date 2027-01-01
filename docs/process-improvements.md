# Process improvements: future work

| | |
|---|---|
| Status | Future work. Decided 2026-12-20; nothing in this document is built yet. |
| Done so far | The changes of branch `chore/process-after-m2` (git hooks, `scripts/verify.sh`, agent roles, tasks template, constitution 1.6.0); see its commit messages, AGENTS.md and the constitution. |
| Next decision | At the M3 exit (sections 1 and 2). The section 3 recount of M0 to M3 was done at the M4 exit (2026-12-23). |

## 1. Future work

| Item | When | Note |
|---|---|---|
| Gate recorder: native Claude Code hooks that record each gate (fact-check, `cupid:guard`, phase review, `cupid:review`, `scripts/verify.sh`) and warn when one is missing | Decide at the M3 exit | An event shows that a step started, not that it finished; `SubagentStop` is the event for a finished subagent. |
| Runtime limits for `phase-reviewer`: a PreToolUse hook in its frontmatter that allows only read-only git commands in Bash and only the `advisor` type in Agent | With the gate recorder | Today both limits are instructions only. An Agent-only limit would not make the reviewer read-only. |
| Project Spec Kit extension for the gates (commands, hooks, runtime `events`) | After the gate recorder, if it is kept | A preset cannot register hooks or write agent files. |
| Bounded review loop (review, fix, review again, with a maximum) | Only if one review pass misses findings that a second pass finds | The constitution allows one pass per phase today. |
| Verdict evidence: a record of each gate verdict that the commit checks | Only with the gate recorder | Bind it to the staged tree hash, not to `HEAD`. |
| Headless Spec Kit workflows (planning run, implementation run) | After the above | See section 2.1 for the limits of workflows. |
| Pull requests as decision gates | With the headless workflows | One account cannot approve its own pull request; a merged pull request is the approval signal. |
| Scan and licence classes for `.specify/workflows/**` | In the commit that first tracks a file there | Add it to `REUSE.toml` and `.githooks/leak-scan.sh`, as was done for `.specify/bugs/**`. |
| Wall-clock scan blind spots (`x - y.Value`, `.Subtract(`, an instant from another file or a parameter) | When such a pattern appears in production code | No instance exists today. |
| Scan for repeated regex and format strings in `src/` | If a re-declared format or check reaches a phase review again after constitution 1.7.0 | It cannot find the same check written another way. |

## 2. Basis: tool behaviour

Checked against Spec Kit 1.5.0 and Claude Code 2.1.353. Check again before an item of section 1
is built: both tools change often.

### 2.1 Spec Kit

- Hooks in `.specify/extensions.yml` are not run by the CLI. The skill text tells the agent to
  read the file and run each hook; a mandatory hook is an instruction, not an enforcement. A
  hook with a `condition` is skipped, `priority` is ignored, and `auto_execute_hooks` is not
  read.
- No hook runs between the phases of `implement`.
- The CLI rewrites `.specify/extensions.yml` without its comments.
- Spec Kit sets up no subagents and chooses no model. Extensions cannot ship agent definitions
  (the upstream proposal, `github/spec-kit` issue #4635, was closed on 2026-12-19).
- Workflows (`specify workflow run`) judge a command step by its exit code only, add no
  permission flag to `claude -p`, and end a loop at `max_iterations` without a failure. A gate
  pauses when there is no terminal. Run state holds captured text without redaction.

### 2.2 Claude Code

- A subagent without a model takes the model of its caller.
- In a subagent definition, a type list in `Agent(...)` is ignored; it works only for the main
  thread started with `claude --agent`. Nesting is allowed to three layers below the main
  conversation by default.
- A subagent definition can carry its own `hooks:`, active only while that subagent runs.
- Native hooks can record and block, with limits: a skill typed at the prompt fires
  `UserPromptExpansion`, not the Skill tool hooks; a background subagent fires `PostToolUse` at
  launch; the `if` filter is best-effort.

## 3. Metric

At each milestone exit, add a "Process" table at the end of the exit record in
`docs/experiments/`. M0 to M3 were recounted at the M4 exit (2026-12-23) with these
definitions; the escaped defects of M1, M3 and M4 were updated at the M5 exit (2026-12-25), those of M0
at the M7 exit (2026-12-26), those of M3 and M4 at the M8 exit (2026-12-27), those of M1 to M3 at the M9 exit (2026-12-29), those of M4 at the M10 exit (2026-12-30), those of M0 and M1 at the M11 exit (2027-01-01). The table below replaces the figures of the earlier exit records. Task counts are
the task lines of `tasks.md` in its first commit and at the milestone tag (M4 to M11: at the
exit commit). The numbers show a trend, not a pass or fail. M0 built the scaffold and is not
comparable.

| Measure | Definition | M0 | M1 | M2 | M3 | M4 | M5 | M6 | M7 | M8 | M9 | M10 | M11 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Late-task share | (final tasks − tasks in the first committed `tasks.md`) ÷ final tasks | 61/128 | 54/307 | 22/218 | 6/190 | 1/128 | 21/151 | 4/60 | 6/58 | 5/86 | 28/132 | 17/108 | 8/164 |
| Escaped defects | Defects in committed code first found by an exit check, on a board or in a later milestone; counted on the milestone that built them, with the milestone that found them in brackets | 11: speaker fallback, restart loop, build paths in traces, units not enabled, written forms (all M0); malformed JSON in the `speak` parser, text of a failed call in a span, redirects of calls to the speech host (M6); redirects of the telemetry exporter, audio download tried again after any failure (M7); an unhandled exception in the place of exit code 78 for a wrong setting (M11) | 8: clock sync (M2), playout idle gap (M2, by the scan test); speech fault, late failure after cancel, future publication time (M4); slow restart with a long history (M5); a redirect of a feed not checked against robots.txt (M9); an entry cut by a stop of the unit recorded as a failure of the player (M11) | 1: a redirect of a clip not checked against robots.txt (M9) | 4 in code: link failure without sink probe (M4), enclosure URL that is never sent (after the M4 exit), podcast fetch skipped when the slot moves earlier (M8), a good episode lost because its part file is not decoded (M9); 1 spec gap found by the workstation check | 5: mute kept after a refused programme, mute lost at a restart (M5); gate work of mute not awaited at a stop, sink command that delays an entry (M8); an accepted request of the LAN page is logged as refused (M10) | 0 in M5 code found by an exit check | 0 in M6 code found by an exit check | 0 in M7 code found by an exit check | 0 in M8 code found by an exit check | 2: the translation check drops "first" for 初 and takes "Prefectural" for a name (M9) | 0 in M10 code found by an exit check | 0 in M11 code found by an exit check |
| Sessions against plan | From the exit record | not recorded | 4 | 3 (plan 2) | 4 (plan 2) | 2 (plan 3) | 2 (plan 2) | 2 (plan 2) | 1 (plan 1) | 2 (plan 3) | 3 (plan 6) | 2 (plan 3) | 3 (plan 8) |

- A count of blocked commits or pushes is not used: it rises when a gate is added, so it
  measures the gate, not the process.
- The late-task share does not depend on phase names or commit prefixes, which can drift once
  the metric is known.
- A defect report in `.specify/bugs/` records the milestone that built the defect.
