# Contract: configuration (M10)

Adds to the contracts of M1 to M9, which stay in force except where this file changes a key. Form and start-up failure as in
[M3](../../004-podcast-full-programme/contracts/configuration.md): a missing or invalid value ends start-up with exit code 78
(`ExitCodes.ConfigurationError`) and names the key, never the value. `deploy/labradio.env.example` has placeholders only.

## Director host: new key

| Key | Required | Valid values |
|---|---|---|
| `LabRadio:ReadOnlyToken` | yes | a secret of at least 32 characters (`LanPageSettings.MinTokenLength`), different from `LabRadio:ControlToken` (`HostSettings.ControlTokenKey`) and from `LabRadio:LanPage:Token` (`LanPageSettings.TokenKey`) |

- It opens `POST /newsroom` and nothing else ([newsroom-status.md](newsroom-status.md)). The writer hosts and the speech host
  do not have it and refuse it like any wrong token.
- The key is not under `LanPage` or a newsroom section, because the text stream after M13 (languages) uses the same token
  (lab-radio §3.8 "Credentials").
- Comparison as for the other tokens (`SecretCompare.FixedTimeEquals`), also of the three secrets with each other at the
  start.

## Director host: removed keys

| Key | A value that is still set |
|---|---|
| `LabRadio:Question:Lifetime`, `LabRadio:Question:SweepInterval` (`QuestionSettings.LifetimeKey`, `.SweepIntervalKey`, removed) | is not read and has no effect (FR-014) |

## Not settings

These values are constants. Fixed by the specification: 15 personas, 8 streams, 10 s until the states are sent again, 30 s
without a sign of life on the page. Chosen in plan.md, "Complexity Tracking": 1,024 changes that a client may fall behind
(data-model.md, "Stream"), 5 s between two tries of the page, 16,384 bytes of a request.

The writer hosts and the speech host get no new key.
