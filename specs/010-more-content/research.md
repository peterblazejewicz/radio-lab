# Research: M9 More Content

Phase 0 of [plan.md](plan.md). Facts about the code were read at commit `96fdcb1`; facts about MAF in the assemblies of the
pinned packages (`Directory.Packages.props`), compared with Microsoft Learn. **Inferred** marks a conclusion that no run
showed. Director paths are relative to `src/LabRadio.Director.Host/`.

## R1. Episode identity and old records (FR-004, FR-041)

- **Decision**: `SegmentEntry`, `RunningOrderEntry` and `AsRunEntry` get an optional last field `feed_id`; the first two
  also `replay`. Both are left out of the JSON when null. The stores stay one file per feed, so `EpisodeRecord` needs no feed
  id. An `episode` record of the as-run log without `feed_id` counts for the first dated show of the feed list.
- **Rationale**: `ref_ids` keeps its meaning, so old builds and `history` read on. M8 allowed one podcast feed, which was
  NHK, the only dated show of the start configuration. A rule on the list needs no setting and no look into a store.
- **Alternatives**: `feed_id` inside `ref_ids` (changes a contract value); a setting for the old feed (a key for one
  migration); a search for the id in every store (fails when a store is unreadable).
- An M8 checkpoint is not used by the new build (`BuildStamp.Current` differs), so its form does not matter.

## R2. Turn (FR-005, FR-021)

- **Decision**: `AsRunReader` gets one method that returns the last airing for each (feed id, episode id), from `ended` and
  `played` records of scheduled programmes. The turn is the maximum for each feed. It replaces `AiredEpisodeIds`. One read
  serves the whole choice.
- **Failed plays** (decided 2026-12-27): the method also gives, for each episode, the scheduled programmes in which it ended as
  `player_failed`. A failed play counts for the turn, and an episode with two is not chosen again. Without this the show stays
  first and its newest stored episode, which has not aired, is chosen every day; in M3 the age limit ended that, but a lasting
  show has none. Two, not one, because a lost audio sink gives the same reason for a good file.
- **Shows that have not played** (FR-002, decided 2026-12-27): a lasting show joins the turn and the stock when the log has a `played`
  episode record of it, development runs included. An order of work for the operator cannot do this: the feed of a new show is
  first fetched shortly before the next preparation, so no episode is there to test before the show would be first in the turn.
  Dated shows are left out of the rule: NHK is on the board already. A setting for a trial was rejected: the log has the answer.
- **Rationale**: nothing new to store, so nothing to repair. The log grows by about 4 MB a year (**Inferred** from 22 entries
  a day); one full read for each preparation is acceptable. Bounded reads are M10.
- **Alternatives**: a turn file (a second truth beside the log).

## R3. Choice (FR-006 to FR-008, FR-020)

- **Decision**: `EpisodeChoice` becomes a pure function that returns the ordered list of candidates: lasting shows by turn,
  dated shows in list order, then replays by last airing, each with its kind (`new`, `replay`) and each passed-over show
  with its reason. The executor walks the list: a stored file is taken; else it downloads, at most twice.
- **Too long**: the fit on known seconds is a filter, so such an episode was not tried: it is logged as `too_long` and gives
  no reason. The reason of an omitted podcast is that of the last episode that was downloaded, or that failed without a request
  (a held or stopped host); `no_episode` when there was none (FR-008). `episode_too_long` stays for a download whose measured
  length does not fit.
- **Time**: one download has a third of `Programme:PodcastBudget`. Two that hang leave a third for the measuring and for a
  stored episode. A download that reaches its limit is a failed request, so its host gets the backoff of R4; today a cancelled
  download sets none. The clock is `TimeProvider`. This closes the exception carried from M3 (no time limit of the enclosure GET).
- **Second run of a programme**: downloads already sent are counted from `requested_at`, from `start_at` minus the
  preparation lead on, so a resume does not get two more. A development run is not resumed and counts its own. An episode
  that the first run stored is the newest that has not aired, so it is taken again with no request.
- **Refusals**: an episode that got no request (host held, stopped, capped, robots.txt) is left out for the rest of the run
  and does not count as a download.
- **Alternatives**: a new setting for the download limit (one more value that must fit the budget); a parallel download
  (breaks "one at a time").

## R4. A failed audio request and its host (FR-007, SC-003 (4))

- **Fact**: a failed enclosure request, 404 included, holds its host for its `Retry-After`, else for at least 1 h; a 403 or 451
  stops it (`FetchEtiquette.EnclosureOutcomeAsync`). The next episode of the same show, on the same host, then gets no request.
- **Decision**: this stays. lab-radio §3.2 "Errors" names no exception, and principle VI allows none. The candidate asks for the
  next episode of the same show first, as FR-007 says; when its host is held, it goes on to the next show. The refused episode is
  not lost and does not count as a download.
- **Alternative**, rejected 2026-12-27: a 404 or 410 for an audio file holds nothing, as FR-026 does for a feed that is gone. The
  same show could then play its next episode, but lab-radio §3.2 and FR-026 would have to change, and with several shows another
  one usually fills the slot.
- **Known limit**: `requested_at` is written before the first hop. When a redirect then leads to a host that is held or
  stopped, the episode is lost. Writing it later would allow a second request to the first host.

## R5. Archive (FR-017 to FR-019)

- **Decision**: `EpisodeRetention` becomes `EpisodeArchive`, with one operation "make room for n bytes" and one "remove dated
  files that are done". Used size = the sum of all `*.mp3`, those in progress (`*.part.mp3`) included. Before each download it makes room for
  `Podcast:MaxEnclosureBytes`, so the limit also holds with the part file. Protected: files named by an order of
  `RunningOrderStore.ProgrammeIds()` that has not ended, files of configured shows that have not aired, and the
  stored file that the present preparation falls back to, also when it aired longest ago. An order that
  cannot be read, of a programme with no programme-level record, protects everything: no removal, no download. An order whose
  programme date (UTC) is two or more days before today counts as ended and is not read, because a programme ends at its hard out,
  less than a day after its start.
- **A store that cannot be read** protects the files that no readable record names, because they can be its own; the other
  shows go on. A file that a readable record lets go can go, although the unreadable store may name it too. A folder that cannot be
  listed stops every removal and every download. A file that no record names, with every store readable, belongs to no configured show, so it goes in the first
  class of FR-019.
- **Before Story 2**: one sweep over all shows deletes a file only when each record that names it aired or failed twice, at
  start-up also a file that no record names, and nothing while a store of a configured show cannot be read.
- **Two records, one file**: the file goes only when each record that names it may go.
- **Shows not configured**: the folders `source/*/` with an `episodes.json` and no entry in the feed list.
- **Start-up**: `TempFileCleanup` deletes part files only. Its episode sweep would delete the archive, so it goes in the
  same commit as FR-017. A file that no record names is removed first, by "make room", and not at start-up.
- **Lowered limit**: the trim runs in the stock service (R6), also when the stock is off, once after each programme (the first time that the programme gate is free and no
  preparation is due), because a file that was protected at one trim can air later. A checkpoint of an unfinished preparation can name a replay that no running order names yet; inside
  the time from the preparation start to the end of the programme nothing is trimmed.
- **Alternatives**: room for the stated size only (the feed can be wrong; the limit would break).

## R6. Stock (FR-023)

- **Decision**: a hosted service `EpisodeStock`, last in the start order. It looks once a minute on `TimeProvider`. When the
  day's scheduled programme has ended (`AsRunReader.HasEnded`: all entries of its running order, or a programme-level record; else its hard out) and stock and count allow it, it takes
  `ProgrammeGate` with `TryTake`, does one download with the time limit of R3 and measures it, and releases the gate. It starts
  none that cannot end before the next preparation start, with the time limit once more for the measuring.
- **Rationale**: the gate already keeps preparation, playout and development runs apart, so "one download at a time" and "never
  during a programme" hold without a new lock, and no two downloads can wait for each other's hosts. `TryTake` without `Hold`
  sends no notice to `MuteControl`. The scheduler waits for the gate, so a preparation is never lost to it.
- **After a refusal**: a host that took no request, or a URL that failed, is not tried again before the next programme has ended; else
  it would be asked each minute and keep the other shows out. When the trim or the room fails, or the store of a configured show is
  damaged (its requests and its stock are not known), nothing more is downloaded that day. A store that cannot be opened makes the
  look fail, and the next look, a minute later, tries again.
- **Count of the day**: all `requested_at` from the end of the day's programme on, which is the time of its last record or its hard out. A restart keeps it. A development run in that
  time counts too; it can only lower the number.
- **Development run during a download**: it gets `busy`, as during a programme. A cancelled download would lose its episode.
- **Alternatives**: a part of the preparation (makes it long); a timer of its own (a second clock rule).

## R7. Feeds on one host (FR-026, FR-030, FR-031)

- **Decision**: one state file per host stays. It gets an optional map `feeds`, by feed URL: `next_fetch_at`, `feed_floor`,
  `gone_interval`, `last_programme_day`, `last_request_at`, `last_outcome`. Validators are keyed by URL already. The old
  top-level `next_fetch_at` and `feed_floor` are still written, for a rollback, and are read for a feed without an entry when its
  URL has validators or the file has none.
- **404 and 410**: only the feed's entry waits: doubled up to 24 h; a podcast feed waits for the next programme day.
- **Backoff start of a host**: the shortest interval of its feeds (today the last feed of the list wins).
- **Hold of a podcast host**: on a shared host, a failure of one feed can hold the others into the next day. The day's fetch of
  such a feed is planned at the later of the drawn time and the end of the hold, when that is before the preparation start. A
  hold set by another feed of the host on the same day delays the fetch in the same way, and so does, once a day, a hold that
  the feed's own read of robots.txt got. This
  repeats no fetch: none was sent on that day. A fetch that failed or came too late is not repeated (lab-radio 3.0.2 §3.2, decided
  2026-12-27).
- **Moved programme time**: a day is done when `last_programme_day` is that day. It is written with the first request for the feed
  itself. A stored time outside the present window is drawn again; the 30 minute floor and holds stay. A state file of M8 has
  no day: the old rule holds until the first request for the feed.
- **Alternatives**: one file per feed plus one per host (two writes that must agree); a timestamp instead of a day (wrong when
  the slot moves over midnight).

## R8. Audio hosts (FR-028, FR-029)

- **Decision**: a type `EnclosureHostRule` holds an exact name or a family. A family matches when the host is a DNS name and
  ends with "." and the domain, compared in lower case on `Uri.Host`, which names the fetch state. Each host has
  one name, in ASCII (`xn--` form) and with no final dot: another spelling would give it a second state, which a stop does not reach.
  Start-up refuses a feed URL host or an enclosure host in another spelling; an enclosure URL or a redirect in one matches no rule and
  is not the feed's host, so it gets no request. A family also refuses a host over 246 characters, because the temporary file of the
  state adds 9 to a file name of at most 255. Feed store, choice and each
  redirect hop use this one check. `FetchEtiquetteRegistry` makes the provider of a new host on demand.
- **403 for robots.txt**: on a host with no configured feed the read is stored as `unavailable` (no restrictions) with an optional
  flag `robots_forbidden` in the fetch state. When such a host later serves a feed, the flag makes a new read due before the next
  request, and a 403 then stops it. The shared `RobotsPolicy.Decide` gets a parameter; the pairs import keeps "stop". A new value
  of `RobotsStatus` was rejected: the M8 build could not read the file after a rollback.
- **Status**: an enclosure host is shown by feed and index; a family shows the worst state of the hosts met: a stop, then the latest open hold, the most requests of
  the day, the latest request.
- **A stop from M8** stays (FR-031), also when it came from a robots.txt 403. `deploy/README.md` says how to clear it.
- **Alternatives**: a public suffix list to refuse shared domains (data to maintain for a check that the show check makes).

## R9. Requests of a day (FR-027)

- **Decision**: per feed host `1 + podcast feeds + Σ ceil(24 h / (0.9 × interval))` over the news feeds; more than 20 stops
  start-up. The Mainichi at 3 h gives 9 + 1. The Japanese feed at 4 h adds 7: 17 of 20. A news feed alone on its host needs at least 01:24:13; the range of `Interval` stays.
- **Rationale**: 0.9 is the shortest jittered interval (`FetchEtiquette.Jitter`), 20 is `FetchEtiquette.DailyRequestCap`. Redirects and audio on the same host are not planned; the run-time cap
  covers them.

## R10. Sizes and time

- The only bound of 64 MiB is `PodcastSettings.MaxEnclosureBytesLimit`; it becomes 268435456. The body goes to disk through a
  small buffer. The feed limit already allows 16777216; only the deployed value rises. A feed is read whole into memory; the
  largest first feeds have 2.2 MB, later ones 5.5 MB (research document §4.4).
- 92 MB in 5 minutes need 2.5 Mbit/s. Start values: `PodcastBudget` 15 min, so 5 min for each download; `PreparationLead`
  40 min > 10 min + 10 s + 15 min + 5 min.
- `EpisodeRecord` gets `feed_bytes` from the enclosure `length`; 0 or unreadable is null.
- Ten feeds on one host with a `Crawl-delay` of 10 s need about 2 minutes (**Inferred**); the fetch lead of 30 min covers it.

## R11. Surfaces

- Show title, credit and publisher link come from the configuration at the time of the preparation, not from the stored record,
  because the record is written once. `RunningOrderExecutor.PodcastLink` looks the show up by `feed_id`.
- "Repeat": the page and `DisplayStateBuilder` put "Repeat: " before the text. The display program does not change.
- LAN page: `ProgrammeClock.LocalTime`, format `yyyy-MM-dd HH:mm`, as on the display.
- Gain: podcast gain plus show gain, each −40 to 0 dB. −80 dB gives the linear volume 0.0001 (`PlayoutService`).
- Japanese characters: a new helper in `LabRadio.Shared` for Han, Hiragana, Katakana (half-width too) and 々. Story 4 checks a wider
  set of its own (contracts/translate.md).
- Development run: `POST /control/prepare?feed=<id>`.

## R12. Two translation models (Story 4, FR-037)

- **Decision**: a second op `translate` on the writer host gives the text of the one model of that instance. The host runs twice: on the GPU
  board with the writer model, on the director board with the first translation model. That one has a small `IChatClient` of its own for
  llama-server's `/completion`, under a `ChatClientAgent` like the writer, so telemetry, recording and replay stay as they are. The
  director asks both over A2A, checks and chooses (contracts/translate.md). It repeats the setup of the gate record; no judge, because
  it removed at most two more errors there.
- **Placement** (decided 2026-12-28): the first model runs on the NPU of the director board, in a llama-server with the Hexagon backend.
  Measured (gate record, section 7): at most 3.6 s a headline, quiet or busy; on the CPU up to 72.8 s when the board is busy. Of the 60
  headlines the same 36 air as in the recorded run. **Rejected**: the CPU; the GPU board, where the memory beside the writer model is not measured; one writer host
  that calls both servers, because a model server would then listen on the LAN.
- **One role key** instead of settings for op, prompt and route: the three always change together, and payload and result of `translate` are
  those of `write`, so no new type is needed. **Rejected**: a tokenizer path alone as the switch; a forgotten key would then send the wrong
  prompt to the wrong route with no error.
- **Sequential calls**: the time fits (contracts/translate.md, "Calls of the director"); calls side by side would save at most 2.2 s a headline.
- **Stop of the NPU server**: SIGTERM only. A server that is killed keeps the memory of the NPU, and only a restart of the board frees it
  (Internal lab measurement). So its unit never sends SIGKILL, and a restart of the unit does not help after a kill.
- **Tokenizer**: the community GGUF of the first model splits words differently from its original tokenizer (a Unigram model), so the
  prompt goes out as token ids. `Microsoft.ML.Tokenizers` 2.0.0 gave the ids of the original for 0 of the 60 prompts, 48 of the 60
  titles alone; a Unigram encoder of about 40 lines that reads the publisher's `tokenizer.json` gave 60 of 60 (Internal lab
  measurement, 2026-12-28). So the writer host gets that encoder and no package. The file is a deploy-time asset with a pinned hash.
- **Prompt cache**: with it, answers at temperature 0 changed between runs (Internal lab measurement). The first model's request
  turns it off. The documented `ChatCompletionOptions` of OpenAI 2.15.0 has no field for it (its public `Patch` property, which can
  add JSON to a request, is experimental, SCME0001, and was rejected in specs/002 R6), so the writer's server gets
  `--no-cache-prompt`, which holds for `write` too: its prompt and model do not change, its answers repeat, but it reads the whole prompt
  each time. **Not verified**: that this stays within `LabRadio:Model:CallTimeout` (7 s); T107 times it.
- **Not verified**: the NPU server beside the running services of the radio on the director board, its free memory above all. T107 measures it.
- **Superseded** (2026-12-28): one model with `AIAgent.RunAsync<T>` and a JSON schema. Facts that stay true for a later use (pinned 1.29.0
  and Microsoft.Extensions.AI 11.0.1): stable; it sends `response_format` with `json_schema`, not `strict`; text after the first JSON
  value is accepted silently. The model server enforces the schema, but its grammar also allows a thinking block; the line "Answer
  with a JSON object." in the prompt avoids it (5 of 5, without it 3 of 5).
- **Structured output** has no place in this story: the measured prompts give plain text, and a schema around one text adds nothing.
  A candidate elsewhere is the writer of the English news; that is an open topic (lab-radio §12), not a task.

## R13. Evaluation (Story 4, FR-040)

- **Decision**: in `LabRadio.Tests`: `agent.EvaluateAsync(responses, queries, new LocalEvaluator(FunctionEvaluator.Create(...)),
  expectedOutput: ...)`, on the responses that the agent of the first model gives over the present replay client with no inner client.
  The check takes the recorded text of the second model for the same headline, runs the production checks and the choice, and
  compares with the expected verdict (`first`, `second` or `drop:<rule>`). The test asserts each item and the number of items, because
  an empty set does not pass or fail by itself.
- **Facts**: `Microsoft.Agents.AI` 1.29.0, stable, no new package; the overload that takes recorded responses is in the package.
- **Same set, other models**: a run of the 60 headlines through another model needs only its texts and marks; the comparison with
  frontier models uses them (gate record, section 6).

## R14. Names and the pass rate (Story 4, FR-038, FR-039)

- **In force** (decided 2026-12-28): the two texts are compared. A name passes when the other text has it, also split or joined, when
  a table row found in the headline gives it, or when it is a common English word. The director sends no names. Added: the kinds of
  institution must agree, because school and care-home names were the errors that every model made. The rest of this section is
  the reasoning of the first form; "Surnames" stays in force.

- **Problem**: the names rule treats every capitalised word as a name, the first word of a sentence too. An English title
  contains that word; a Japanese one never does. "Police arrested …" would drop.
- **Decision**: no change of the gate. (1) The prompt asks that each sentence starts with "The", "A", "An" or "In" and that
  offices are written in lower case. (2) The director finds the names of the table in the headline (longest first, no overlap) and
  sends them with the title; the prompt allows only these names and asks for a general word for any other. (3) Every word of a
  mapped English name is allowed, so "Bank of Japan" passes. Superseded: (1), (2) and the next point; (3) stays.
- **Use of the `names` list**: each pair must be a row of the table, its Japanese form in the headline and its English form in
  the text; else rule `name`.
- **Surnames** (decided 2026-12-27): a place name that is also a common surname has a row, with the bare name as its English form.
  "Ishikawa" then passes for the place and for a person; "Ishikawa Prefecture" passes only when the headline has 石川県 or the
  other text has "Prefecture".
- **Risk**: 14 of 20 is not certain. "Police", "Heavy" and other first words, and persons without a row, still drop. The English
  gate says nothing about this: it had 0 drops of the names rule (`docs/experiments/2026-12-13-g3-writer-measurement.md`).
- **Stop point before the freeze** (decided 2026-12-27): at least 20 development headlines, none used in the counted run, with the drops for each rule
  and each word. Fewer than 16 of 20 (80 %) passing: no freeze, and a decision on the prompt, the rules or the end of the story. At a true
  rate of 70 % the counted run would still fail about 4 times in 10. A change of the names rule changes FR-038 first. After the
  freeze no rule changes.
- **Alternatives**: a list of common English words that may start a sentence (large, and it lets names such as "Heath" pass); taken in
  the second form, where the words of the other text do most of the work.

## R15. Numbers in Japanese (Story 4, FR-038)

- **Decision**: a new extractor for the headline gives the same values as `NumberRule`; the English side does not change. It
  reads Arabic and full-width digits, kanji numerals with 十百千 and 万億兆, decimals with 万億兆, 割 as ten per cent, and clock
  times with 午前, 午後, 正午 and 半. 時間 is a duration. A numeral counts only next to a digit, another numeral or a counter of a
  closed list, so 三菱, 千葉, 九州 and 万博 give none; a list of exceptions covers words such as 四日市. Era years are not converted: the text
  fails. A two-digit year (27年) gives 27 and also 2027 (the frozen rule); before 間, ぶり, 半, 前, 後, 以上, 連続 or 目 it is a count of years, never 2027 (27年半 gives 27.5, the others 27).
- **English gaps** (decided 2026-12-27): "half", "twice", "dozens", "hundreds", "thousands", "millions", "billions", "trillions",
  "noon" and "midnight" have no value in `NumberRule`, so they would pass unchecked. A translation with one of them
  fails, rule `number`; the rule for `write` does not change. "Double" and "quarter" stay
  unchecked, because they are also common words without a number; the review of the counted run covers them.

## R16. Selection, phrase, wire copy (Story 4, FR-033 to FR-036)

- **Role**: `news_japanese`. Every feed of role `news` is a link of the fallback chain in `SelectExecutor`, so a third one would
  form a bulletin alone. The new role is read by its own step, only when the chosen feed is The Mainichi in English.
- **Shape**: `SelectedItems` gets an optional second list, at most 8 minus the English items. `NewsExecutor` runs it after the
  English loop, only when an English item passed, under the same 5 items, 60 s and budget.
- **Same story**: compared in `SelectExecutor` before any model call, on the values of R15 and the mapped names, against the
  English items selected and those aired in a scheduled programme in the last 48 h; the item store keeps their titles.
- **Phrase**: a second `attribution` entry. An attribution after an item opens a unit that holds the phrase and all items from
  Japanese, so playout plays or skips them together. The last good bulletin stores entries in order and needs no change. If the
  phrase cannot be rendered, these items are left out.
- **Wire copy** (decided 2026-12-28): the feed marks none: 0 of 20 titles name an agency, and the fields are title, link, subject
  (one value) and date. The link holds the section code. A check by hand of 8 articles found 0 agency credits and 5 named staff
  writers. Allowed are the codes 010 (politics), 040 (society), 310 (accidents and other) and 050 (sport); left out are 030
  (international: 1 article, no writer named) and 100 (business: not checked). 18 of the 20 items stay.
- **Limit**: the sample is small, so wire copy in an allowed section is not noticed. **Alternatives**: a list of agency names (it
  would never match); the article pages (not fetched, lab-radio §3.3 "News items").

## R17. Order of the gate and the code (Story 4, FR-032)

- **Decision**: the gate ran on a spike under `spikes/` that holds the prompts, the rules and the count sheet (AGENTS.md 8.10); the
  code is written again in the product, tests first. Then the 60 recorded answers run through the product: 60 of 60 verdicts must be equal.
- **Rationale**: the measured error rate holds for the product only when it repeats the measured checks.
- **Result** (2026-12-28): missed; error rate accepted, decided 2026-12-28. Two models that must agree on a name catch most misread
  names, but not one that both misread, and no check sees a wrong claim without a name, a number or an institution
  ([gate record](../../docs/experiments/2026-12-28-m9-japanese-headlines.md)).
