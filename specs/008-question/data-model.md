# Data model: M7 question

Types are in `src/LabRadio.Director.Host/Questions/`; all of it is in memory. No record is written, and no contract of another host
changes.

## Question and Answer

| Type | Field | Rule |
|---|---|---|
| `Question` | `Text` | the text that is shown |
| | `Choices` | closed list, compared exactly (ordinal) |
| | `Default` | one of `Choices` |
| `Answer` | `Choice` | one of the choices of its question |
| | `Expired` | true when the host gave the default |

The stub: `Is the room speaker loud enough?`; `yes`, `no`, `not_sure`; default `not_sure`.

## Session entry (one per question)

| Field | Set | Rule |
|---|---|---|
| run, session id | after the start | from MAF |
| request, question | when the host sees the request | the request id is the question id |
| asked at (UTC), start (timestamp) | same instant as the request | the UTC time is only shown |
| end | when the record is closed | null, `answered` with the choice, `expired`, `failed` |

Closed list: the last 64 of {question id, end}, the oldest leaves first.

## States

```text
starting --request seen--> open --answer in time--> answered --output--> ended, 1 line
   |                        |---sweep, expired----> expired  --output--> ended, 1 line
   |                        '---send throws-------> failed   --cancelled-> ended, 1 error line
   |                                                answered / expired --error or no output--> failed, 1 error line
   |                        open --session fails--> failed   ----------> ended, 1 error line
   '--fails, or ends with no request--> removed, 1 error line, status 500
host stop: starting, open --> removed, counted in the stop line; answered, expired, failed with no end yet --> their line at the stop
```

- A place in the limit of 8 is taken by an entry with no end: `starting` and `open`.
- An open question past its lifetime stays `open` until the sweep: not listed, `expired` for an answer, and it holds its place.
- Each transition is made under the one lock. The entry leaves the list of sessions when its line is written, so no line comes twice.

## Reply of `answer`

First match wins; `elapsed` is measured on the monotonic clock.

| Known id | End | Elapsed | Choice | Reply |
|---|---|---|---|---|
| no | | | | `unknown_question` |
| yes | answered | | the same | `accepted` |
| yes | answered | | anything else | `already_answered` |
| yes | expired | | | `expired` |
| yes | failed | | | `question_failed` |
| yes | none | `>= lifetime` | | `expired` |
| yes | none | `< lifetime` | not a choice, missing, wrong type | `invalid_answer` |
| yes | none | `< lifetime` | a choice | `accepted`, or `question_failed` when the send throws |

An exception outside the send gives `internal_error`. A `starting` entry has no id yet.
