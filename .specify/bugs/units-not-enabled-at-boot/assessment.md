# Bug Assessment: systemd user units not enabled at boot

- **Slug**: units-not-enabled-at-boot
- **Created**: 2026-12-14
- **Source**: pasted text
- **Verdict**: valid
- **Severity**: medium

## Report (verbatim or summarized)

After a director board restart on 2026-12-14, neither systemd user unit (`labradio-speech`,
`labradio-director`) was running; both were started by hand. Both units report `disabled`
(`systemctl --user is-enabled`) although each has `[Install] WantedBy=default.target` and linger
is on. The deploy guide runs stop, copy, daemon-reload and start, but never
`systemctl --user enable`. plan.md names systemd user units with linger as the target platform;
the decision document "Deploy" row: one systemd unit per host.

## Symptom

After a board restart the user manager starts neither unit. Expected: both hosts start at boot,
speech before director.

## Reproduction

1. Deploy per `deploy/README.md` §4 (steps 1 to 6).
2. `systemctl --user is-enabled labradio-speech labradio-director` prints `disabled` twice.
3. Restart the board: neither unit is active.

## Suspected Code Paths

- `deploy/README.md` §4 — no `enable` step between `daemon-reload` and `start`.
- `deploy/README.md` §5 — no check of the enabled state.
- `deploy/systemd/labradio-director.service` — correct: `[Install]`, `After=` and `Wants=` speech.
- `deploy/systemd/labradio-speech.service` — `[Install]` present; no change needed.

## Root Cause Hypothesis

Documentation gap. Without `systemctl --user enable`, no symlink exists in
`default.target.wants`, so the user manager (started at boot by linger) has nothing to start.
Confidence: high.

## Proposed Remediation

**Preferred**: In §4 add `systemctl --user enable labradio-speech labradio-director` after
`daemon-reload` and before start (start at boot; needs the linger of step 1); renumber the
following steps. In §5 add a check: `systemctl --user is-enabled labradio-speech labradio-director`
prints `enabled` twice. Apply the same command once on the running board, without `--now`.

**Alternatives**:
- `enable --now` in one step: restarts nothing here, but couples enable to start; rejected.
- A deploy script: out of scope; the guide is manual.

**Files likely to change**:
- `deploy/README.md`

**Tests to add or update**:
- None automated. Board check: `is-enabled` prints `enabled` twice; reboot check (both units
  active, speech before director).

## Risks & Considerations

- Enabling is idempotent; the units keep running.
- Start order after boot relies on `After=`/`Wants=` in the director unit.

## Open Questions

- None.
