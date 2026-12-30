# Contract: audio output agent (M11)

MCP over stateless HTTP, `POST /mcp`, on the port and addresses of [configuration.md](configuration.md). It is not part of the radio: the
director never calls it, and it reads no file of the radio.

## Credential

`Authorization: Bearer <audio output token>` on every request. Anything else gives 401 with no body: no token, a wrong one, any other
credential of the radio, a token in the URL. The agent has no page, no agent card and no other route.

## Tools: exactly four

| Tool | Argument | Does |
|---|---|---|
| `mute` | – | mutes the sink of the radio |
| `unmute` | – | unmutes it |
| `set_level` | `level`, whole number, 0 to 100 | sets its level in per cent; the mute does not change |
| `state` | – | reads the state; read-only |

Reply of each, as JSON text and structured content:

```json
{"level": 40, "muted": false, "connected": true}
```

`level` is null before the first read. `muted` and `level` are the last known values while `connected` is false.

| Error (`isError` true, `{"error":"<code>"}`) | When | Changed |
|---|---|---|
| `invalid_level` | `level` is missing, no JSON whole number (the text `"50"` too), below 0 or over 100. The tool checks it, not the package (research.md R18) | nothing |
| `device_not_connected` | the configured sink is absent, is not the default one, or cannot be read | nothing |
| `command_failed` | the sound system refused the command or the call did not end within `CallTimeout` | nothing known: ask `state` |

`state` gives no error for a missing device: `connected` is false. A repeated `mute` or `unmute` gives the same reply and writes nothing.

## Rules

- Only the sink named by `LabRadio:AudioOutput:Sink`, and only while it is the default one; checked before each change (FR-039).
- A mute ends at `unmute` or at `UnmuteTime`, whichever comes first. A mute set at that very minute lasts until the next day.
- A restart of the agent, of the director or a return of the device changes neither mute nor level, but makes up a set time that has
  passed. The device is found within 2 s of its return.
- Calls are served one after another. The agent opens no audio stream.

## Log

One line for each change (tool or set time, and the outcome) and for a device that goes or comes. No token, and no name of a sink.
