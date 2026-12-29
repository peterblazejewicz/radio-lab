# AGENTS.md

Rules for every agent and every human contributor of this repository.

| | |
|---|---|
| Version | 1.21.0 |
| Date | 2026-12-29 |

## Documents

- Idea (the single decision document): [docs/ideas/lab-radio.md](docs/ideas/lab-radio.md)
- Research: [docs/research/lab-radio-research.md](docs/research/lab-radio-research.md)
- After v1 (parked, not a decision source): [docs/ideas/after-v1.md](docs/ideas/after-v1.md)
- Gate records (pre-specification experiments G1–G4): [docs/experiments/](docs/experiments/). Spike code is a disposable experiment and is never tracked (rule 8.10).
- Personas: [docs/grounding/](docs/grounding/), the source of the agents (constitution, principle VII). New newsroom work first names its persona. A period fact changes only with a source, an adaptation only by a dated decision. The role map follows the decision document.
- Superseded documents and forensic reports live in `.archive/`, which is never tracked.

## Agent workflow

- A.1 Spec Kit alone writes specification, plan and task files, under `specs/`: one feature per milestone (001 = M0). The one exception is the mandatory `spec-fact-check` hook, which may correct only the files that its Spec Kit step wrote (constitution, "Fact-check of a draft"). Spec Kit creates no branches. `/speckit-implement` commits each phase that stands alone (Setup with Foundational, then each user story, then Polish) when its delivery gate passes (constitution, "Delivery cadence", with the "Review gate for a phase"), under rule 8: staged by explicit path, hooks run, never pushed. It makes no commit when the plan, the tasks or the implement input says so; a hook failure stops the run.
- A.2 The one installed Spec Kit extension is `bug`, used from M1. `assess` is not installed: the decision document is the intake. The project's hooks in `.specify/extensions.yml` are run by the agent from the skill text, not by the CLI; the `auto_execute_hooks` setting there is reserved and not read.
- A.3 Check every MAF, A2A and .NET API against the pinned package version (official documentation or the package source), not against memory.
- A.4 `scripts/verify.sh` is the gate: a Release build (with the format verify and warnings as errors), `dotnet test` and `reuse lint` (reuse-tool pinned in the script, run with `uvx`). Editor and language-server diagnostics help; they do not replace the gate.
- A.5 Skills by phase. Specify, clarify, plan and tasks: the Spec Kit skills only, plus the project skill `spec-fact-check` as a mandatory `after_specify`, `after_clarify` and `after_plan` hook in `.specify/extensions.yml`, which runs the check in the `fact-checker` agent (Opus); the agent-skills spec, planning and idea skills are not used here (A.1). Plan research: the local knowledge base first (rule 5.7), then Microsoft Learn (the `microsoft-docs` plugin) for MAF, A2A and .NET APIs (A.3). Implement: `cupid:guard` runs before the first edit (a mandatory `before_implement` hook in `.specify/extensions.yml`); tests first (`agent-skills:test-driven-development` and the .NET test skills, for example `code-testing`); C# work with `csharp-expert` and `csharp-refactoring`; tests follow the constitution's "Test style" (MAF naming and Arrange/Act/Assert comments) and "Test timing" (no real-time limit decides a pass) and all code its "Literals and constants" (search first and reuse; one declaration per contract value in production code, literals in contract tests, exact integer expected values) and its "Comments" (behaviour in own words, no planning or rule identifiers), also outside Spec Kit. Review: before each phase commit, the `phase-reviewer` agent (Opus, read-only, fresh context) runs `agent-skills:code-review-and-quality` once on the phase diff (constitution, "Review gate for a phase"); it may ask the `advisor` agent (Fable, read-only) only about an important decision in the phase (a pivot from the plan, an architecture change, a contract change), never to review files, and no agent gives the `advisor` a task; `cupid:review` runs after implement (a mandatory `after_implement` hook). The plugin does not let an agent start it: the agent asks for `/cupid:review` with the range of that implement run, `main...HEAD` for a whole milestone branch, else `<base>..HEAD`, where `<base>` is the commit before the run's first commit. The agent checks each finding against the code, the tests and the spec, marks it confirmed or refuted with the file and line, and records it in the implement report as fixed, recorded as a task or for the next milestone, or rejected with a one-line reason; `agent-skills:code-review-and-quality` is also offered as an optional `after_implement` hook.
- A.6 MAF pattern guide. The vendored `agent-framework-builder-dotnet` skill (Microsoft, MIT) is required in plan research and in implement before a MAF pattern, package or API is chosen; check its advice against the pinned packages (A.3). The decision document and the specification win over it: no Azure or Foundry defaults and no harness agent unless the decision document chooses them. Vendored skills are pinned by upstream tag, commit and per-file SHA-256 in `.claude/skills/vendored-skills.json` and are never edited; a MAF upgrade re-vendors the skill from the matching release tag in the same commit.
- A.7 Formatting. `.editorconfig` is the rule source; C# files are UTF-8 with BOM. Format by hand with `dotnet format LabRadio.slnx` (or one project file) before staging; stage the files it changed with the change that caused them. A Release build runs `dotnet format --verify-no-changes` on each project before it compiles (`Directory.Build.targets`) and fails on a file that is not formatted; it never rewrites a file, so the gate and the staged-copy check build exactly what is committed, and parallel builds do not change files that other agents edit. The staged-copy check is in `.githooks/pre-commit`: it blocks a commit when a staged build input (a C# file, a project or solution file, `.editorconfig`, `global.json`, `Directory.Build.*` or `Directory.Packages.props`) also has unstaged edits, because the format and build checks read the working tree.

## Writing rules

These apply to all generated content: code comments, commit messages, descriptions, discussion, paraphrase and synthesis.

- W.1 Minimal verbosity. A summary, paraphrase or synthesis is never longer than its input text.
- W.2 Use technical language, and language-learning terms (JLPT level, reading, furigana) where they apply.
- W.3 Use established industry terms. Do not use jargon or invented names.

## Licence rules

The map of licences is `REUSE.toml`. Third-party items are in `THIRD-PARTY-NOTICES.md`.

- L.1 The repository is Apache-2.0. The speech agent host (`src/LabRadio.Speech.Host/`) and its in-process tests (`tests/LabRadio.Speech.Host.Tests/`) are GPL-3.0-or-later, because they link a GPL-3.0-or-later G2P package. The two code listings of the site that are excerpts of the speech agent host (roles 07 and 09 in `site/src/content/roles/`) keep its licence. Vendored Spec Kit files and the vendored MAF skill keep MIT; the constitution, the template overrides and the bug reports under `.specify/` (`.specify/bugs/`) are project files (Apache-2.0).
- L.2 Only the speech host references the GPL package. No other project references the speech host. Shared projects (contracts, DTOs, telemetry) are Apache-2.0.
- L.3 The speech agent is a separate executable. Other agents call it only over A2A. No plug-in loading of speech assemblies, no shared memory, no speech-internal types in the contracts. Apache-2.0 tests use a fake A2A speech server.
- L.4 Every source file starts with SPDX headers: `// SPDX-FileCopyrightText: The radio-lab contributors` and `// SPDX-License-Identifier: Apache-2.0` (GPL-3.0-or-later in the speech host).
- L.5 Publish source only: no binaries, containers or model bundles. Models, voices, `espeak-ng-data` and dictionaries are fetched at deploy time with pinned hashes and never committed.
- L.6 Third-party data in a fixture: a separate data file, its licence in `REUSE.toml` and `LICENSES/`, changes stated in a README beside it, attribution by public URL (rule 6.2). Never compile such data into source. Never commit CC BY-NC or personal-only content.
- L.7 A new dependency, asset or content source adds its row to `THIRD-PARTY-NOTICES.md` in the same commit.

## Security and privacy rules

These rules apply to every agent and every human contributor. They apply to every tracked file, every commit message, every fixture, and every published artifact. "Tracked" includes files that a later `git add` would take.

### 1. People and roles

- 1.1 Do not name, describe or point to a person who decides, approves or validates. Write "Decided" with a date, or "the project decided".
- 1.2 Do not write "the owner", "the user", "my", "I", or a passive that implies an approver ("not objected to", "confirmed by", "signed off").
- 1.3 A test criterion names a measure, not a person. Write "pass: 8 of 10 talks have no wrong statement". Do not write "pass: the listener agrees".
- 1.4 A product persona is allowed as a role ("the listener persona, JLPT N5–N4"). Do not add personal attributes that the design does not need (schedule, habits, work, family).
- 1.5 No names, user names, handles or e-mail addresses of contributors in file content. Two exceptions: commit metadata (rule 8.6), and the author in the JSON-LD of the published site. The site build reads that name and account from the public GitHub profile of the account that holds the repository; no tracked file holds them.
- 1.6 "User story" is the Spec Kit term and is allowed. Its actor is a persona or a role (rule 1.4), never "the user".
- Allowed: "owner" as a technical term (file owner, resource ownership, CODEOWNERS, "repository owner" of an upstream project) and all text in vendored tool folders (`.specify/`, `.claude/skills/`).

### 2. Location

- 2.1 The only location is "EU". Do not write a country, region, city, or national adjective for the lab.
- 2.2 Do not add indirect location hints: a local time zone or offset for lab events, a national language list, a national broadcaster or feed chosen because it is local, a local currency, content in the local language, national law by name.
- 2.3 Write all lab times in UTC. A time zone of a source is allowed when it is a fact about the source ("18:00 JST bulletin", a feed's `+0900`).
- 2.4 Write "the national law of the lab's EU member state", never the state.

### 3. Network and hardware set-up

- 3.1 Name machines by role or class only: "director board", "GPU board", "workstation", "USB speakerphone".
- 3.2 Never write an IP address, MAC address, hostname, mDNS name, SSID, port bound to a host, OS account, group id, or SSH detail of the lab.
- 3.3 Never write inventory facts: how many units, exact model variant, RAM or storage size of a lab machine, free disk space, purchase plans, peripherals by product name.
- 3.4 Never describe the current security posture of the lab network ("no auth today", "no DNS", open ports). State the requirement instead ("the LAN trust rule is undecided").
- 3.5 A public product family or runtime name is allowed when a technical fact depends on it and the sentence does not say what the lab has: "llama.cpp CUDA backend", "Jetson-class GPU board", "linux-arm64".
- 3.6 Benchmark tables may name the hardware class in the form "<vendor family>-class, <one capability>" (for example "Jetson-class, CUDA"). They must not add a second identifying property of the same machine (memory size, storage, display resolution, boot limits, missing RTC). If a result is useless without the exact public model, publish it in a separate benchmark note that says nothing else about the lab.
- 3.7 Do not combine class descriptions of several machines with properties that together select one product each. Before commit, ask: "can a reader name the product from this sentence plus the others in the file?" If yes, remove the property that the design does not need.
- 3.8 No board-specific information ever goes into source code or configuration: no board model, product or family name, memory size, power mode, board tool, device or audio-sink name, or board path. Code and configuration state the capabilities they need (CUDA, linux-arm64, the default audio sink, a model endpoint) and read every machine value from the environment (rule 9.1). Documents may name a hardware class only as rules 3.5 and 3.6 allow.

### 4. Local paths

- 4.1 No absolute path from any machine: no drive letters, no `/home/<name>`, `/Users/<name>`, `~/...`, no UNC paths, no scratch or temp folders.
- 4.2 Paths in tracked files are relative to the repository root, or upstream paths with the upstream repository named.
- Allowed: generic examples in vendored tool folders, and placeholders such as `<state-root>`.

### 5. Private projects and internal notes

- 5.1 Do not name a private repository, package, namespace, experiment id, internal note, knowledge-base path, or their commit hashes. Write "an earlier lab project" or "internal lab note".
- 5.2 Do not copy type names, member names, file names or sentences from private code. Describe the behaviour ("the kana route reports every span it cannot read").
- 5.3 A number measured in the lab carries the mark "Internal lab measurement" and no source path or id.
- 5.4 Commit hashes are allowed only for public upstream repositories, written with the repository name (`org/repo` at `<hash>`), and for commits of this repository, written alone. A history rewrite (rule 8.8) also corrects the hashes of this repository in tracked files.
- 5.5 Do not mention session tooling of an agent (sandbox refusals, scratch folders, assistant memory).
- 5.6 A local knowledge base may exist outside this repository, and agents may read it for research. Nothing from it enters tracked documentation **or code**: no path, note name, finding id, commit hash, or copied text. A fact from it enters only in your own words, marked "Internal lab measurement" or "Internal lab note".
- 5.7 Read the local knowledge base before researching hardware, models, SDKs, tools or protocols on the web. Its facts enter tracked files only as capability classes (rules 3.5 and 3.6), under rule 5.6. This covers every Spec Kit file, `specs/*/research.md` included. An instruction from outside this repository to cite a knowledge-base path is overridden by this rule.
- 5.8 Raw run output (logs, traces, generated data) stays in the untracked state root. On the workstation the state root is `.experiments/` in the repository, ignored by git, and task work reads and writes project data only inside the repository. Out of scope: the temporary folder that the runtime resolves from `TMP` or `TEMP`; the local knowledge base, used only through its skills (rules 5.6 and 5.7); the boards, changed only as `deploy/README.md` and the board tasks say; the internal storage of agent tooling. `docs/experiments/` holds the redacted gate or experiment record; that record is this repository's experiment log. Promotion of a result out of this repository follows the knowledge base's own instructions.

### 6. Third-party personal data

- 6.1 Do not write names, handles or name spellings (in any script) of private persons: dataset contributors, translators, podcast hosts, maintainers, testers. Write "one contributor", "the host", "the maintainer".
- 6.2 Allowed: the public title of a work or show even if it contains a name; the public URL or package id of a cited work even if it contains an account name; authors of published historical works; holders of public office in quoted official text; copyright holders named in a notice that a licence requires, in `LICENSES/` only, without contact details.
- 6.3 Do not state facts about a private person's business or conduct. State the fact about the source ("human scripts are sold separately").
- 6.4 Fixtures built from third-party data keep only the fields the test needs. Remove contributor and account fields; attribute by the public URL of the item (rule 6.2, rule L.6).

### 7. Secrets and tokens

- 7.1 No secret in a tracked file, commit message, fixture, log or trace: API keys, feed tokens, bearer or JWT values, cookies, passwords, private keys, signed URLs.
- 7.2 Secrets come from the environment or from an untracked secrets file at run time (rule 9). Code reads them by name and fails closed when one is missing.
- 7.3 Do not obtain a token by a route that the provider does not document (for example a browser-session token of a news site). A token is acceptable only from an official route, used within its licence.
- 7.4 Never log a secret or a full `Authorization` header. Log the name of the credential and "present" or "missing".
- 7.5 If a secret was committed: revoke it first, then rewrite history (rule 8.8). Removal alone is not enough.

### 8. Git hygiene

- 8.1 `.archive/` holds superseded documents, forensic reports and backup bundles. `.experiments/` (the workstation state root, rule 5.8), `.remember/`, `.idea/`, `.claude/settings.local.json`, `.git-rewrite/` and `.specify/workflows/runs/` (Spec Kit workflow run state, which holds captured text without redaction) are local. All of them are ignored by the tracked `.gitignore` and are never added, also not with `git add -f`.
- 8.2 Stage by explicit path. Do not use `git add -A`, `git add .` or `git commit -a`.
- 8.3 Before every commit, run the leak check (rule 11) on the staged diff. A hit blocks the commit. Do not bypass a hook with `--no-verify`.
- 8.4 Agents never push. A human pushes, and only after the scrub check of rule 8.8 passes on the exact commits to be pushed. The pre-push hook runs the pattern and deny-list scan on each commit and annotated tag that the push sends; the `fsck` and `git clone --no-local` checks of rule 8.8 step 5 stay manual.
- 8.5 Do not use `git stash` in this repository while unpublished history may hold a leak. A stash keeps old trees alive.
- 8.6 Commit metadata follows the GitHub convention: the contributor's GitHub name and GitHub no-reply e-mail address (`<id>+<user>@users.noreply.github.com` or `<user>@users.noreply.github.com`), with the local time offset that git records. This exception to rules 1.5 and 2 applies to commit metadata only, never to file content or commit messages. Never use a private mailbox address.
- 8.7 Commit messages follow rules 1 to 7. No paths, hostnames or names of private projects in a message.
- 8.8 If a leak reaches a commit that is not pushed: stop, do not push, and rewrite.
  1. Commit or discard pending work by explicit path. No stash.
  2. Make a bundle of all refs in `.archive/` (or outside the repository) and verify it.
  3. Run `git filter-branch --index-filter` over `-- --all` with `--prune-empty`. Use an index filter, not a tree filter. Do not put the leaked value in the command line.
  4. Delete `refs/original`, `ORIG_HEAD`, `FETCH_HEAD` and `.git-rewrite/`; run `git reflog expire --expire=now --expire-unreachable=now --all`, then `git gc --prune=now`.
  5. Verify: `git fsck --unreachable --no-reflogs` prints nothing; a scan of `git cat-file --batch-all-objects` with the local deny-list prints nothing; a `git clone --no-local` of the repository does not contain the value.
  6. Repeat step 5 after the last agent session, because agent hooks can create new unreachable snapshot commits.
- 8.9 If a leak reaches a pushed commit: treat the value as public. Report it to the maintainers; do not rewrite shared history without a decision.
- 8.10 Spikes are disposable experiments. `spikes/` holds gate spikes, one-off runners and data generators; it is ignored by the tracked `.gitignore` and is never added, also not with `git add -f`. A gate record is the durable result: it names the spike by its local path and pins every file that must stay exact (prompts, generator scripts) by SHA-256. Code that the radio keeps is written again in the product source, not promoted from a spike. A spike may be deleted or replaced at any time.

### 9. Configuration

- 9.1 Board addresses, hostnames, ports, credentials and state-root paths come from environment variables or an untracked user-secrets or `.env` file. They never come from a tracked file, a default value in code, a launch profile, a test, or a sample config.
- 9.2 Tracked sample config uses placeholders only: `http://director.example:PORT`, `192.0.2.x` (documentation range), `<state-root>`.
- 9.3 `.env`, `*.user`, `secrets.json`, `appsettings.*.local.json` and `launchSettings.json` with real endpoints are ignored. Check with `git check-ignore` before the first run.
- 9.4 Agent cards, allowed-host lists and service URLs are built at start-up from configuration. A missing value is a start-up error, not a fallback to a literal.

### 10. Logs, traces, fixtures and replays

- 10.1 A committed fixture, replay record, trace export, screenshot or log sample holds no host detail: no IP, hostname, MAC, OS user, absolute path, machine name, serial number, or local time-zone offset.
- 10.2 Record-and-replay stores write to the untracked state root. To commit a replay as a test fixture, pass it through the project's redaction step and then through the leak check.
- 10.3 Redaction replaces values with stable placeholders (`host-a`, `192.0.2.1`, `<state-root>`), so tests stay deterministic.
- 10.4 Telemetry resource attributes (`host.name`, `host.ip`, `process.owner`, `os.description`) are removed or replaced before any export leaves the lab.
- 10.5 Fetched third-party content in fixtures follows rule 6 and the source's licence. Personal-only sources never enter a tracked fixture.

### 11. Pre-commit checklist and pattern set

Checklist (agent and human, before every commit):

- [ ] Staged by explicit path; `git status --short` shows nothing unexpected; nothing under `.archive/`, `.experiments/`, `.remember/`, `.idea/`.
- [ ] No person who decides; no "owner" wording; test criteria name measures.
- [ ] Location is "EU" only; lab times in UTC.
- [ ] Machines by role or class; no address, hostname, account, size, count or purchase plan.
- [ ] No absolute path.
- [ ] No private project, experiment id, internal path, private hash, or identifier copied from private code.
- [ ] No private third-party name or handle outside a public title or URL, or a required copyright notice (rule 6.2).
- [ ] No secret; config values are placeholders.
- [ ] Fixtures, logs and traces are redacted.
- [ ] The leak check passes on the staged diff.

Generic patterns (Perl-compatible regex, case-insensitive unless marked). The hooks run them on added lines of the staged diff (pre-commit) and of each pushed commit (pre-push). Vendored Spec Kit paths (`.specify/` without the constitution, `.specify/templates/overrides/` and `.specify/bugs/`, and `.claude/skills/speckit-*/`) are exempt from the patterns marked (v), because vendored tool text documents address ranges and uses "owner" as a technical term. Patterns marked (w) only warn: review the line. `AGENTS.md` and `.githooks/` document the patterns, so the generic patterns skip them; the local deny-list still applies. The tracked copy of the patterns is `.githooks/leak-patterns.txt`.

The patterns live in `.githooks/leak-patterns.txt` (one per line; prefix `(v)` = vendored folders exempt, `(w)` = warn only).

Local deny-list. Each clone keeps `.git/info/leak-denylist` (never tracked, never cloned): one extended regex per line for the values that only this lab knows, such as its hostnames, its addresses, private project and namespace names, private experiment id formats, product names of its machines, personal names, the country and national words. The hook reads it if it exists. It does not apply to two files of `src/LabRadio.Director.Host/Gate/Data/`, `common-words.txt` and `japanese-names.txt`: a list of ordinary English words and a list of places and organisations of the world, which hold such values by chance (decided 2026-12-28); the generic patterns still apply to them. The file itself is a secret: do not copy it into a tracked file, an issue, or a commit message.

Hooks: enable them once per clone with `git config core.hooksPath .githooks`. `.githooks/pre-commit` checks forbidden paths, the generic patterns, the local deny-list, and a no-reply commit e-mail. `.githooks/commit-msg` checks the commit message with the same generic patterns and the local deny-list (rule 8.7). `.githooks/pre-push` runs the pattern, deny-list and forbidden-path checks on each commit, annotated tag and ref name that a push sends and the remote does not have yet, merge commits included, and blocks the push on a hit; the no-reply e-mail check stays in pre-commit. The three hooks share `.githooks/leak-scan.sh`. The e-mail pattern excludes the two allowed addresses (the co-author trailer address and `git@github.com`).

The hook prints the matching generic pattern, never the matching text of the deny-list. It needs a `grep` with `-P` (Git for Windows has it). It was tested on 2026-12-12: the synthesis documents pass with one review warning, and a line with a private address, a local path and an e-mail address is blocked.
