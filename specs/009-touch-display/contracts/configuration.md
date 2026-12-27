# Contract: configuration (M8)

Adds to the M1 to M7 contracts, which stay in force with their rules: values from the environment or untracked files, no
code default, and exit 78 with a log line that names the key and never the value. The director and the other hosts get
no new setting.

## Display program (`LabRadio.Display`)

All six are required.

| Key | Valid values | Start value |
|---|---|---|
| `LabRadio:Display:DirectorBaseUrl` | `http` or `https`, loopback host, no path, query, fragment or user information | `http://localhost:PORT` |
| `LabRadio:ControlToken` | the director's control token, at least 32 characters; secret | |
| `LabRadio:Display:Output` | the kernel driver name of the output's card: 1 to 64 letters, digits, `_` or `-` | |
| `LabRadio:Display:TouchDevice` | `/dev/input/by-id/<link>`: the stable link, one name after the folder; never an event number | |
| `LabRadio:Display:PixelsPerMillimetre` | text size: a decimal number from 2 to 40; pixels of the output per millimetre of the screen | measured with a ruler |
| `LabRadio:Display:RequestTimeout` | `00:00:01`–`00:00:10` | `00:00:06` |

- `RequestTimeout` is the limit of a touch and of the lost connection. Keep it above the director's
  `LabRadio:Playback:SinkControlTimeout` (start value 5 s): else a slow sink command shows the message first and the
  change after it. No host checks the relation.
- The program has no key for the state root and no OTLP key. Its environment file is its own, with these six keys only.
- Constants, not settings: the question interval 250 ms, 5 s while the connection is lost, and the message time 5 s (fixed by the specification), the
  device check each 1 s, the limit of 5 s for a drawn frame.

### Exit codes

| Code | When | Unit |
|---|---|---|
| 78 | a missing or invalid setting; no font of the machine has Japanese | stays down |
| 69 | the output or the touch panel is not found, at the start or later; a frame is not drawn; the output fails | starts again after 5 s |
| 143, or ended by the stop signal | stopped by the unit manager | counts as success |

A well-formed driver name or link that is not found cannot be told from an absent device: 69.

### Log

Standard output, UTC time stamps, no OTLP:

| What | Level | Holds |
|---|---|---|
| entry drawn, once per entry and program run | information | programme id, entry index, the UTC time at which the frame was handed to the screen |
| touch | information | mute or unmute, UTC time of the touch, outcome or type of the failure |
| connection lost; connection back | warning; information | the reason, once per loss: the status or the type of the failure |
| end with 78 or 69 | error | the key, or the device that is missing, by its key |

No line holds a text of an entry, a credit or the token.

## Command `readings` of the import (`LabRadio.Pairs.Import`, workstation)

`dotnet run --project src/LabRadio.Pairs.Import -c Release -- readings`. Without an argument the program is the import
of M2; any other argument ends with 78 and a usage line.

| Key | Valid values | Start value |
|---|---|---|
| `LabRadio:Import:StateRoot` | as in M2; the only `LabRadio:Import:*` key that the command reads | |
| `LabRadio:Readings:DictionaryPath` | absolute path of a folder with `sys.dic`, `matrix.bin`, `char.bin`, `unk.dic` and `COPYING` | |
| `LabRadio:Readings:JudgeUrl` | the model server on the workstation: the rule of `LabRadio:Display:DirectorBaseUrl`; no API key | `http://localhost:PORT` |
| `LabRadio:Readings:JudgeModel` | the model name that the server reports; not empty | |
| `LabRadio:Readings:JudgeTimeout` | `00:00:01`–`00:02:00`, one request | `00:00:30` |

| Exit | Meaning |
|---|---|
| 0 | ended; sentences with `not_judged` are counted on the console and tried by the next run |
| 75 | the model server does not answer at the start, or refuses the connection later; the sentences not yet done stay as they are |
| 78 | a setting, the dictionary, a pool line or the model name is wrong; nothing was written |
| 130 | interrupted (Ctrl+C); at most the sentence in work is lost |

The console shows pair ids, counts and reasons, no sentence text. A run with nothing to judge sends no request.
