# Data model: M10 Agents

Adds to the data models of M1 to M9, which stay in force, except that M7 ends (question, answer, pending and closed
question). No record or state file changes. JSON rules are those of M1 (`RecordJson.Options`). Wire forms:
[contracts/persona-cards.md](contracts/persona-cards.md) and [contracts/newsroom-status.md](contracts/newsroom-status.md).

## Persona card (file)

Card, skill and limit as in the contract. In code the 15 ids are one enum, `PersonaId`, whose values are the numbers of the
grounding and whose names (`RecordJson.NameOf`) are the ids of the files; so a missing or unknown card is found by comparing
the two. Period names come from the files only.

## Selection (typed values between the parts)

| Value | From → to | Fields |
|---|---|---|
| usable items of a news feed | `ItemFilter` → step → `StoryChoice` | number stored; items kept |
| Japanese headlines | `JapaneseHeadlines` → step → `ItemFilter` | number stored; items of an allowed section, unchanged |
| usable Japanese headlines | `ItemFilter` → step → `StoryChoice` | items kept |
| choice | `StoryChoice` → step | `SelectedItems`, unchanged record; number of headlines that are no story of the bulletin, counted before the fill-up, for the log line |

| Part | Rules |
|---|---|
| `ItemFilter` | reads the store of a news feed; leaves out a repeated id, an item over the age limit of its feed, an item that aired (scheduled run only) and, where the feed has it on, wire copy. For Japanese headlines the first three |
| `JapaneseHeadlines` | reads the store of the Japanese feed; passes on the items whose link has an allowed section |
| `StoryChoice` | whether a news feed may be used (enabled flag, stop reason) and is taken (it has a usable item); order: not played before, then newest first; at most `StoryChoice.MaxItems` (8); fills up with Japanese headlines that are not the same story (shared name or number with a chosen title, or with one that aired within 48 h, `StoryChoice.s_sameStoryWindow`). Both constants move here from `SelectExecutor` |
| the step (`SelectExecutor`) | writes the window state, walks the news feeds in list order until `StoryChoice` takes one, asks for headlines only when that is the first news feed, writes the log line; a failure in the Japanese part gives no headlines, any other failure an empty selection |

No part calls another one or knows its state. A repeat and the section can be checked in either order, because a store holds
each id once.

## Recorded selection (test data)

One JSON file for each of 20 inputs: programme id, time, feed settings that differ from the default, stored items per feed,
fetch state, as-run records; and the result of the M9 code: feed id, ids of the items in order, ids of the headlines in
order, log line. All texts are hand-written.

## Persona state (memory only)

| Field | Type | Rules |
|---|---|---|
| `id`, `name` | text | from the card |
| `state` | `waiting`, `working`, `done`, `failed` | derived, see below |
| `started_at` | UTC time or null | the start of the first piece of the present or last work; null while `waiting` |
| `count` | whole number, ≥ 0 | per persona as below; can grow while the persona works |

Kept per persona to derive it: the open pieces, whether a piece has ended, whether one has failed.

```text
waiting ──first piece starts──▶ working ──last open piece ends──▶ done     no piece failed since the reset
   ▲                              ▲   │
   │                              │   └────────────────────────▶ failed   at least one did
   └────────── reset ─────────────┴── next piece starts ◀── done, failed
```

### Piece of work

| Step | Effect |
|---|---|
| begin | one more open piece; `working`; `started_at` is set when no other piece was open |
| add *n* | the count grows by *n*; the piece stays open |
| fault | the persona will be `failed` when no piece is open; the piece goes on |
| done | the piece ends without a failure |
| undo | the state, start time and count are those before the piece; when another piece began or ended meanwhile, only the open piece is taken away, with its own count and faults |
| end without done or undo | the piece **failed**: an exception, a time limit or a cancel left it. A *tentative* piece is undone instead: `pronunciation` in a `speak` call, where a cut call is the failure of `voice` |
| fail | a piece that could not start: begins and fails at once |

A result that reports a failure is the fault of the persona whose call or part gave it. The persona around it goes on and is
`done`, also with less or nothing. An exception or a cancel fails every open piece that it ends.

### Reset (FR-020)

At the start of every preparation (scheduled, resumed, development), after the programme gate is taken and before the speech
host is asked: each persona without an open piece is `waiting` with the count 0. A persona with an open piece stays `working`
with its start time; its count is 0 too, and an earlier failure is forgotten. That piece adds nothing to the new count, its end
counts for the state, and an undo only takes it away. `feed_intake` keeps its state and count and is marked instead: its next
piece makes this reset.

### Work of each persona

| `id` | Piece | Count | Failed | No failure |
|---|---|---|---|---|
| `feed_intake` | from the moment a feed is due and a request may be sent, to the read document | entries of the document | request failed, feed gone, host refuses, `robots.txt` allows no request, document unreadable, entries not stored | not modified: +0. Daily cap reached or too late to send: undo. Feed not due or its host stopped earlier: no piece |
| `item_filter` | one read and filter of a feed; one filter of the headlines | items kept | exception | – |
| `news_writing` | one `write` call with its retry | a text that is not blank | no text; the writer host was not ready although there are stories, also when a time limit or a cancel ends the wait for it | the first try failed, the retry did not |
| `bulletin` | from the first story to the last | items in the bulletin | time limit with no item done, exception | all items dropped, no date line: +0. Time limit with items done. Speech or writer host not ready, or no story: no piece. Last good bulletin not stored: the log says so, no persona fails |
| `story_choice` | the choice from a feed; the fill-up with headlines; the read of the last good bulletin | stories and headlines chosen; news items of the last good bulletin | exception, time limit, last good bulletin unreadable | none, or one that is too old, has a recording that is missing or not valid, or has an entry of 0 s or less or over the segment limit: +0 |
| `continuity` | the build of the running order | station phrases and links in it | time limit, exception | no content or no ident, so no running order: +0 |
| `pronunciation` | one `speak` call with its retry | a call that gave a recording | the reply says that a word has no phonemes (`SpeechErrorCode.NoPhonemes`) | any other failed or cut call: undo. The call gave a recording, but its transfer fails: +1 stays |
| `recordings` | the choice of the pairs; the check of the stored files; one download; its measuring; one removal | pairs chosen; +1 for an episode that is stored now, or taken from the archive | pool or files unreadable, pairs for the level but none with a valid clip, stored episode file damaged, download failed or refused, no download in a preparation because the library that measures an episode is missing (one report for all episodes), episode unreadable, removal failed | no pool or no pair for the level: +0. Some pairs without a valid clip: the log says so. No room in the archive: no download, so no piece. A feed read changed the address first: undo |
| `voice` | one `speak` call with its retry and the transfer of its audio | a recording received | no recording, for any reason but a word without phonemes; the speech host was not ready at the start of the preparation | a word without phonemes: undo |
| `playout` | one programme, from its start time to its last entry | +1 for each entry played | an entry that did not play, the audio sink lost, running order unreadable, exception | an entry left out because of the hard out (`AsRunReason.HardOut`), also those after an ident that was left out for it (`AsRunReason.IdentUnavailable`). A programme whose time had passed at a restart: no piece. A running order whose content is not valid, of a programme that has records already: no piece |
| `as_run_record` | one record | +1 | not written | – |
| `japanese_headlines` | the read in the selection step | headlines passed on | exception | the first news feed was not chosen: no piece |
| `translation` | one `translate` call with its retry, in either host | a text that is not blank | no text | – |
| `translation_check` | the check of one pair of texts | a text that may air | exception | dropped: +0 |
| `podcast_choice` | from the tidying of the archive, which comes before the order of the shows, to the episode or none | 1 | time limit, exception | no episode: +0 |

Cases that the table leaves open, as built:

- `feed_intake`: entries that cannot be stored after a good read: `done`, then `failed`. The fetch state of a host cannot be read: no piece.
- `story_choice`: the check whether a feed may be used is a piece of its own.
- `translation`: two texts from one model file are no failure; `translation_check` then has no work.
- `bulletin`, `translation_check`: a result of a check that cannot be written fails the persona that checks.
- `bulletin`: a phrase index that cannot be written at the Japanese attribution fails it; the bulletin airs without the headlines.
- `recordings`: a pool without a readable line fails; an episode that the feed dropped before its request is undone.
- `playout`: a record of the start that cannot be written fails it too, because the programme ends there. An entry that a crash cut
  is no fault of the programme that goes on. The stop of the director during an entry fails it; during the wait there is no piece.
- `continuity`: a line without a recording is left out of the count and is no failure of this persona; nor is a segment summary
  or a phrase index that cannot be written: the log says so.
- `voice`: a resumed preparation whose stored window says that the speech host was not ready makes no call and no new check, so
  `voice` waits.
- A state of the workflow that cannot be read or written fails no persona, except `continuity`, which reads it inside its piece.

The stock of episodes chooses and downloads for the archive, so all of its work is that of `recordings`; a look that
downloads and removes nothing is no piece, also when the library that measures an episode is missing. A damaged item or episode
store counts as empty, as before: the log and `status` say so, and no persona fails.

## Newsroom status (memory only)

The 15 states in the order of the numbers, and the open streams. One lock guards both; nothing is written and no timer runs
in it. A change is a new state of one persona. It is given to every stream inside the lock, without waiting, so all streams
have the same order, and a new stream starts with the states of the moment from which it gets every change.

A fault inside the status is caught there and logged once by its type; the work that reported goes on.

## Stream (memory only)

| Field | Rules |
|---|---|
| waiting changes | at most 1,024. A programme usually makes about 400 changes (estimated from the table above), but an episode whose path `robots.txt` disallows gives two and is not counted as a download, so a preparation can make more than 1,024: 2,002 with 1,000 such episodes (measured; a client that read got all of them). A client that does not read reaches the limit, and its stream ends |
| repeat | 10 s without an event, measured on the monotonic clock: a waiting change is sent; when none waits, the present states, which are those of the last event |
| end | the client leaves, it falls behind, or the director stops |

At most 8 are open. Nothing of the request is kept.
