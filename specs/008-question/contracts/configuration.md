# Contract: configuration (M7)

Adds to the M1 to M6 contracts, which stay in force with their rules: values from the environment or untracked files, no code
default, and exit 78 with a log line that names the key and never the value.

## Director

| Key | Required | Valid values | Start |
|---|---|---|---|
| `LabRadio:Question:Lifetime` | yes | `00:00:10`–`01:00:00` | `00:05:00` |
| `LabRadio:Question:SweepInterval` | yes | `00:00:01`–`00:01:00` | `00:00:05` |

The ends of a range are valid. The form is that of the other durations (`SettingParser.ReadDuration`). No relation between the two is checked: an interval longer
than the lifetime only makes the end of an expired question late by at most one interval.

An M6 build ignores both keys, so they can be set before the update and stay after a rollback. The number of places (8) and the
length of the closed list (64) are constants.
