# Bug Assessment: the body of a failed `speak` call reaches the trace

- **Slug**: speech-error-body-in-span
- **Created**: 2026-12-25
- **Source**: pasted text (finding of the M6 switch to the writer host)
- **Verdict**: valid
- **Severity**: low
- **Decided 2026-12-25**: fixed in M6, in its own commit

## Report (verbatim or summarized)

> The speech client uses the same telemetry wrapper as the writer client, with no replacement of the message of an A2A error.

## Symptom

When the speech host, or anything that answers at its address, gives an HTTP error, the whole body of the answer becomes the status
text of the director's agent span and leaves with the trace. Expected: a span names the failure and holds no text of the other side.

## Reproduction

A console program with the pinned packages and a handler that answers `500` with `SPOKEN TEXT`:

| Body | Status of the agent span |
|---|---|
| an A2A error with the message `SPOKEN TEXT` | `HTTP 500: SPOKEN TEXT` |
| plain text | `HTTP 500: SPOKEN TEXT` |

The director itself was not run with these answers.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Speech/SpeechClient.cs`, the constructor: the A2A agent goes straight into the telemetry wrapper.
- `src/LabRadio.Director.Host/Writer/WriterClient.cs`, `RunWithoutRemoteMessageAsync`: the same fault, found and fixed in M6 before
  its first commit.

## Root Cause Hypothesis

The A2A client puts the body into the message of `A2AException`; the telemetry of the agent library writes the message of a failed
call into the span, also with the capture of sensitive data off. Confidence: high (run).

## Impact

The speech host does not echo the request in its own errors (read from its code), so today the span holds at most a server message.
A body that echoes the request would bring its text or the control token into the trace store. The log holds no body; the
speech client does not log an A2A error at all. Present since the speech client has agent telemetry.

## Proposed Remediation

**Preferred**: move the replacement of the message out of `WriterClient` to one shared step of the director, with a fixed message, and
use it in both clients.

**Alternative**: the same step in the shared telemetry extension (it would bring the A2A package into the shared project).

**Files likely to change**: `SpeechClient.cs`, `WriterClient.cs`, one new file in the director,
`tests/LabRadio.Tests/Telemetry/`.

**Tests to add or update**: a preparation whose `speak` answers with an error body that holds a marker, the text and the token; none is
in a span.

## Risks & Considerations

- The span was the only place that showed the failure of a `speak` call, so the client must log the error code. The result of the call
  (`a2a_<code>`) does not change.
- A person who reads the trace sees less of a server fault; the server's own log and trace hold it.
