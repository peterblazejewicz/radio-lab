---
name: spec-fact-check
description: One-pass fact-check of a Spec Kit draft in a fresh-context subagent. Runs as the mandatory after_specify, after_clarify and after_plan hook of this repository. Corrects unambiguous drift in the files the step wrote and reports conflicts for a decision.
---

# spec-fact-check

Project skill of this repository (constitution, "Fact-check of a draft"; AGENTS.md A.1, A.5).
It runs once after `/speckit-specify`, `/speckit-clarify` or `/speckit-plan`.

## Inputs

- **Mode**: `specify`, `clarify` or `plan`. Take it from the arguments; else from the word
  after "mode" in the hook prompt of `.specify/extensions.yml`; else from the Spec Kit command
  that ran just before. If the mode is still unclear, stop and report; do not guess.
- **Feature directory**: `feature_directory` in `.specify/feature.json`. If the file or the
  directory is missing, stop and report.

## Run

Start exactly one subagent (Agent tool, agent type `fact-checker`) with the brief below. Do not pass a
summary of the drafting session: the subagent reads every file itself. Wait for its report, then
print the report. One pass per run of a Spec Kit step: do not start a second check after its
corrections. A new run of the step is a new pass.

## Brief for the subagent

Fact-check the `<mode>` draft in `<feature-directory>`. Read the files yourself.

Authority order (constitution, Governance): AGENTS.md → `.specify/memory/constitution.md` →
`docs/ideas/lab-radio.md` → `spec.md` and `plan.md` → vendored skills (AGENTS.md A.6). A
higher document wins. `spec.md` and `plan.md` are at the same level: neither decides a conflict
between them.

Checks by mode:

- `specify` (`spec.md`):
  1. Fidelity to lab-radio: the milestone scope of lab-radio §8, no dropped constraint, no
     requirement that lab-radio does not support.
  2. Each functional requirement maps to an acceptance scenario or a success criterion; no two
     requirements contradict.
  3. Each success criterion is a counted measure with a pass threshold (AGENTS.md 1.3).
  4. AGENTS.md rules 1–7 and L.1–L.7 hold in the text.
- `clarify` (`spec.md`, the entries under the latest `### Session YYYY-MM-DD` heading of
  `## Clarifications`): each answer is also applied to the requirement, success criterion or
  assumption that it changes, and no older text contradicts it.
- `plan` (`plan.md`, `research.md`, `data-model.md`, `contracts/`, `quickstart.md`):
  1. Each configuration key, error code, route, timeout, path, record field and package version
     has the same value in every file that states it, and matches `spec.md`. A value, format or
     check that `src/` already defines is cited as `Type.Member`; a missing citation is reported.
  2. Each MAF, A2A and .NET API and package version is checked against the version pinned in
     `Directory.Packages.props` or lab-radio (AGENTS.md A.3).
  3. The Constitution Check is honest: a literal timeout, a boundary shortcut or a deferred
     component has a Complexity Tracking row. A missing row is reported for a decision, not
     added.
  4. AGENTS.md rules 1–7 and L.1–L.7 hold in the text.
- All modes: each hardware or runtime fact that is not yet verified is marked as an assumption,
  with the task or check that verifies it.

Corrections:

- Edit only the files of the mode: `specify`, `spec.md` and `checklists/requirements.md`;
  `clarify`, `spec.md`; `plan`, `plan.md`, `research.md`, `data-model.md`, `contracts/` and
  `quickstart.md`.
- Correct a finding only when a higher document states the answer unambiguously. Do not edit
  AGENTS.md, the constitution or lab-radio.
- A conflict between `spec.md` and `plan.md`, or with a higher document that is not clear, is
  reported for a decision and not corrected.
- Never add a requirement, a scope item or a design choice.

Report (at most 25 lines):

1. `fact-check <mode>: <N> corrections, <M> items for a decision`.
2. Each correction: file, the old text in short, the new text in short, the document that
   decides it.
3. Each item for a decision: the conflict, the documents involved, the options.
