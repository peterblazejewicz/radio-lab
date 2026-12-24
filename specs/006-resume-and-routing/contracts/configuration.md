# Contract: configuration (M5)

Adds to the M1 to M4 contracts
([../../005-mcp-station-controls/contracts/configuration.md](../../005-mcp-station-controls/contracts/configuration.md)
and the earlier ones), which stay in force with their rules: values from the environment or
untracked files, no code default, and exit 78 with a log line that names the key and never the
value.

## New key (US3, news routing; contingency cut)

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Programme:LastGoodBudget` | yes | `00:00:01`–`00:01:00` | `00:00:10` |

- It bounds the last-good-bulletin loader: one JSON file and the headers of the bulletin's WAV
  files.
- When US3 is cut, the key does not exist.

Lead rule, checked at start-up (FR-017, SC-006 case 7); the message names every key of the rule:

```text
PreparationLead > NewsBudget + LastGoodBudget + max(PairsBudget, PodcastBudget) + RunningOrderBudget
```

Environment sample line (placeholder):

```text
# 00:00:01 to 00:01:00; the reading of the last good bulletin.
LabRadio__Programme__LastGoodBudget=<duration>
```

**Update of a board**: put the key into the untracked environment file, and check the lead rule with
its value, before the new build starts; else start-up ends with exit 78.

## Changed checks (FR-022, SC-010)

Values that M4 accepted and M5 refuses at start-up. The rules, their owners and tests are in
[../refactor-map.md](../refactor-map.md) (batch 1, settings parsers):

| Rule | Example that is refused |
|---|---|
| a whole number is digits only | `+64` |
| a list index has its canonical form | `LabRadio:Director:BindAddresses:00` |
| a speech host base URL has no path | `http://speech.example:PORT/radio` |
| a state root is an existing, writable, absolute folder | an import state root without write permission |
