# Bug Assessment: the `speak` parser throws on, or misreads, some malformed JSON

- **Slug**: speak-parser-malformed-json
- **Created**: 2026-12-25
- **Source**: pasted text (finding of the M6 contract work, 2026-12-25)
- **Verdict**: valid
- **Severity**: low
- **Decided 2026-12-25**: fixed in M6, in its own commit

## Report (verbatim or summarized)

> An escaped lone surrogate in a property name makes the request parser throw. An error reply with no code reads as
> `invalid_envelope`.

## Symptom

`SpeechEnvelopeCodec` promises a typed error (request) or `false` (reply) for each invalid input. For the inputs below it
throws, or accepts the reply.

## Reproduction

A console program against the built contracts assembly; the result is the same before and after the M6 header helper.

| Input | Expected | Result |
|---|---|---|
| request, last property named `\ud800` (escaped) | `invalid_envelope`, detail `envelope` | `InvalidOperationException` |
| request, unescaped lone surrogate in the string | `invalid_envelope`, detail `envelope` | `ArgumentException` |
| reply, unescaped lone surrogate in the string | `false` | `ArgumentException` |
| reply, `error` without `code` | `false` | valid, code `invalid_envelope` |
| `POST /speech/message:send`, metadata `op` `"\ud800"` (escaped) | 200, `invalid_envelope`, detail `metadata` | HTTP 500 |

The last row ran in the speech host's in-process server; the others were not run in a host.

## Suspected Code Paths

- `src/LabRadio.Contracts/SpeechEnvelopeCodec.cs:87` (`TryParseRequest`) and `:116` (`TryParseReply`): only `JsonException` is
  caught.
- `src/LabRadio.Contracts/EnvelopeHeader.cs:81`, `:106`, `:123`: the property reads that throw; `write` uses them too, and its
  codec catches the exception.
- `src/LabRadio.Contracts/SpeechError.cs`: `Code` is not required.
- `src/LabRadio.Speech.Host/Agent/SpeechAgent.cs:102`, `MetadataAgrees`: `GetString` on the metadata `op` or `version`; found in the
  review of the fix.

Of the other JSON readers in `src/`, the asset manifest reads `JsonElement` values too, but from an embedded build file. The rest read
into typed records, where a lone surrogate in a name gives no exception and one in a value gives a `JsonException`, from files or
UTF-8 bodies, which cannot hold an unescaped one.

## Root Cause Hypothesis

`JsonElement.TryGetProperty` compares unescaped names from the last property to the first and throws `InvalidOperationException` on a
lone surrogate. Parsing a string with an unescaped one throws `ArgumentException`. A missing enum value gets the default, the
first code. Confidence: high (run).

## Impact

Only a caller with the control token can send the first and the last input; it costs that call (HTTP 500). An unescaped lone surrogate
cannot arrive in a UTF-8 body. The project's hosts send none of these inputs. Nothing is played twice, lost or exposed.

## Proposed Remediation

**Preferred**: the catch clauses of `WriteEnvelopeCodec` in the two methods, `JsonRequired` on the code,
and an unreadable metadata string counts as one that does not agree.

**Alternative**: a catch inside `EnvelopeHeader.TryRead` (rejected: `JsonDocument.Parse` throws outside it, so both codecs would need
two catches).

**Files likely to change**: `SpeechEnvelopeCodec.cs`, `SpeechError.cs`, `SpeechAgent.cs`,
`tests/LabRadio.Tests/Contracts/SpeechEnvelopeCodecTests.cs`,
`tests/LabRadio.Speech.Host.Tests/Hosting/SpeechHostHttpTests.cs`.

**Tests to add or update**: the five inputs as new cases; no present case changes.

## Risks & Considerations

- The wire form of valid requests and replies does not change. Both hosts always write the code.
- A reply error without a code becomes `invalid_reply` at the director; the item is dropped as before.
