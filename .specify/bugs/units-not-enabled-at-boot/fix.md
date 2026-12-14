# Bug Fix: systemd user units not enabled at boot

- **Slug**: units-not-enabled-at-boot
- **Fixed**: 2026-12-14
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The deploy guide now enables both user units after `daemon-reload`, and the board checks verify the
enabled state. The same enable was applied once on the director board; nothing was restarted.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `deploy/README.md` | modified | §4 new step 6 `enable`; start becomes step 7; §5 enabled check |

## Tests Added or Updated

- None automated. Verification is the board check in §5.

## Local Verification

- `systemctl --user enable labradio-speech labradio-director` on the board (no `--now`): two
  symlinks created in `default.target.wants`.
- `systemctl --user is-enabled labradio-speech labradio-director` printed `enabled` twice.

## Deviations from Assessment

None.

## Follow-ups

- Reboot check by an operator at the board: both units active, speech before director. Not yet run.
