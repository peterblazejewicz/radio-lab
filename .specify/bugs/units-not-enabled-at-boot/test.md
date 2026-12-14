# Bug Verification: systemd user units not enabled at boot

- **Slug**: units-not-enabled-at-boot
- **Tested**: 2026-12-14
- **Assessment**: ./assessment.md
- **Fix**: ./fix.md
- **Result**: pass

## Summary

Both units report `enabled` and are linked into `default.target.wants`. After a board restart
(2026-12-14, 16:00 UTC) the user manager started both units without a manual step, speech before
director, and one ident played.

## Checks Performed

| Check | Command / Action | Result | Notes |
|-------|------------------|--------|-------|
| Enabled state | `systemctl --user is-enabled labradio-speech labradio-director` | pass | `enabled` twice |
| Links | `ls` of `default.target.wants` in the user unit folder | pass | both unit links present |
| Reproduction (post-fix) | board restart; `is-active` and the unit journal of this boot | pass | both `active`; speech started 20.28 s after boot, director 0.01 s later |
| Ident after restart | `POST /control/ident` | pass | `played`, HTTP 200, 6.9 s |
| Regression suite | none | skipped | change is documentation plus a service state |

## Output Excerpts

```text
[   20.275431] systemd: Started labradio-speech.service
[   20.286737] systemd: Started labradio-director.service
[   22.217557] LabRadio.Director.Host: Now listening on: http://<loopback>:<port>
[   29.005139] LabRadio.Speech.Host: Now listening on: http://<loopback>:<port>
{"outcome":"played"} http=200
```

## Residual Risks

- The director accepts requests about 7 s before the speech host listens after boot; an ident in
  that window would fail its `speak` call (not observed). No change: the director calls the
  speech agent per request.

## Recommendation

Close the bug.
