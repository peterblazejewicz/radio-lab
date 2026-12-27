# Research: M8 touch display with readings

Plan research for [spec.md](spec.md). Sources, in the order of AGENTS.md 5.7, A.3 and A.5: the local knowledge base
(facts in own words, marked "Internal lab note"); the source, package files and documentation of the pinned packages;
the M0 to M7 design and code. No MAF API is new. Evidence marks: **Read** (source, package or code read), **Run** (small
run on the pinned packages), **Inferred**, **Board check** (verified on the director board; the last table names
the check). Counts, times and sizes from a run are Internal lab measurements, on the workstation unless marked.

## R1. Words and parts (FR-002, FR-003)

- **Decision**: walk the analyser's words with a cursor and find each surface in the sentence. Cut a word into runs of
  kanji (々 counts) and runs of other characters. Compare in hiragana: katakana is folded, ー stays. A kanji run takes at
  least one kana, another run must stand literally in the reading. Count all ways; exactly one gives the parts.
  Neighbouring parts without a reading are joined.
- **Reason**: the analyser drops spaces, so its surfaces joined are not always the sentence. With one form per sentence
  an equal result is an equal list.
- **Run** over the pool (1,251 pairs, 1,192 with a kanji, 2,264 words with a kanji): 2,077 readings of the analyser and
  166 of the table align, 21 words are held back, 0 `not_aligned`, 0 `no_reading`; every join is the sentence.
- **Alternatives**: a reading per kanji (new data and licence); at least one kana per kanji as a further rule (it would
  solve 飲み水, but FR-003 gives no reading when there is more than one way).
- **Kanji outside the basic plane**: the kanji test works on whole characters (`Rune`), not on UTF-16 units, so such a
  word is aligned or gets `no_reading`. The pool has none. The run above tested UTF-16 units.

## R2. The closed table (FR-004)

- **Decision**: 42 rows, in [contracts/readings-table.md](contracts/readings-table.md). A word of the two classes
  without a row is `held_back`. So are four whole words with two common readings: in sentences written for a check
  the judge found 3 of 15 wrong readings of 十分, 人気 and 一月 (**Run**, Internal lab measurement); 何分 is the same case,
  not measured.
- **Reason**: rows exist only for what the pool has and what has one reading in the named context.
- **Run**: of the 9 mistakes of the gate record, 7 are replaced by a row and 2 are rejected by the judge: 0 of 9 are
  shown.
- **Decision** (2026-12-27): a number word that the analyser gives whole is an ordinary word for the analyser and the
  judge, except the four above; the counts of R1 are made this way.
- **Check**: two models look at each row once before the run over the pool; a doubted row is removed or
  narrowed.

## R3. Order and judge (FR-005)

- **Decision**: analyser, table, alignment, judge. The judge lists only aligned readings of the analyser. A reading of
  the table stands in the sentence but is not listed. A sentence with none listed makes no request (80 of the pool).
- **Run**, on 37 sentences with a table or held-back word: not listed, both known mistakes found; listed, one of two.
- **Request**: the one of the gate record: `POST /v1/chat/completions`, `response_format` with a JSON schema,
  temperature 0, seed 1, `max_tokens` 700, thinking off, the same prompt (SHA-256
  `2776b4280006caedca863cb2fe4b84f16297b0c680be3ab566c21abb8d387074`, pinned by a test, `eol=lf` in `.gitattributes`).
- **Valid**: status 200, the content parses, and the words are those of the request in count, order, text and reading. A
  word is rejected when it is `wrong` and the named reading, folded to hiragana, is not empty and differs.
- **One more try** is the same request again. It helps after a time-out or an HTTP error; at temperature 0 the same bad
  answer comes back (**Run**), and the sentence stays `not_judged`.
- **Model check**: one `GET /v1/models` before the first write, when at least one sentence to do has a word for the judge. Without it another
  model would write a false version into every record. A run with nothing to judge makes no request. A connection that is refused after
  the start ends the run with 75; the record of the sentence in work and those after it stay.
- **Time**: about 2.4 s a sentence, one at a time, so about 47 minutes (**Inferred**). The analyser is not thread-safe,
  and the run is rare.
- **Alternatives**: `Microsoft.Extensions.AI.OpenAI` (Internal lab note: it does not send the switch that turns thinking
  off; and three transitive packages for one call); the judge before the table (its verdict on the two classes has no
  value: 0 of 6 found).

## R4. The command and its records (FR-006 to FR-008)

- **Decision**: the argument `readings` of `LabRadio.Pairs.Import`. It has its own settings and never builds the clip
  client. Per sentence: decide, judge, write the pool, then the log. The pool is written whole through
  `JsonLines.WriteAllAsync`, 49 ms (**Run**).
- **Reason for the order**: a stop between the two writes judges one sentence again; the other order would lose its
  readings.
- **A pool line that does not parse** ends the run with 78 before a write: a rewrite would delete it
  (`JsonLines.ReadCounted`).
- **Normal import**: `PoolStore.Refresh` removes the record of a pair whose recording changed and `PoolStore.Create`
  adds a new one. `Refresh` therefore remembers sentence and readings of every stored record, and `Create` sets them
  when the sentence is equal. The memory lasts for one run: when the run ends before the new clip is stored, the pair
  has left the pool and comes back without readings; the next readings run judges it.
- **Compatibility** (**Run**): the M7 build reads all 1,251 records with readings; the new record reads the old pool and
  writes it byte for byte.
- **Alternatives**: a mode setting (stays set by accident); readings inside the normal run (needs the model for each
  import); a second file for readings (can disagree with the pool); versions in the pool record (nothing on the board
  reads them).

## R5. Analyser and dictionary (FR-001, FR-007)

- **Decision**: `DotNetG2P.MeCab` 1.10.0 in the import project only; its own `ITokenizer` is the seam for a fake. The
  dictionary is naist-jdic in the archive of the gate record, fetched by `tools/fetch-assets.cs` with a second manifest,
  `deploy/readings-assets.json`; the tool learns `tar.gz`. `deploy/assets.json` stays, because the speech host embeds
  it.

| File | SHA-256 |
|---|---|
| `https://github.com/r9y9/open_jtalk/releases/download/v1.11.1/open_jtalk_dic_utf_8-1.11.tar.gz` | `fe6ba0e43542cef98339abdffd903e062008ea170b04e7e2a35da805902f382a` |
| `sys.dic` | `ca57d9029691a70a5dfb99afc2844180256161d7130da65b1a867510e129b9a6` |
| `matrix.bin` | `62fd16b4f64c851d5dc352ef0d5740c5fc83ddc7c203b2b0b1fc5271969a14ce` |
| `char.bin` | `888ee94c5a8a7a26d24ab3f1b7155441351954fd51ea06b4a2f78bd742492b2f` |
| `unk.dic` | `ce97851ecda075914fa3ffe7294a1ab34ee4f6d56ba6bf9197d74143b5dffbfe` |
| `COPYING` | `f4eca42ebd930e2c6e57fca58319d989bebcd1510cb7714b149c50f5425135ea` |

- **Notice** (**Read**): `COPYING` names three holders: NAIST, the UniDic Consortium and the Nagoya Institute of
  Technology. The research document §5.6 says that there is no UniDic part; FR-027 corrects it.
- **What a fake cannot show**: that the real analyser gives the fields that the table expects. The run over the pool and
  SC-003 do. A new version of package or dictionary needs both again.

## R6. Cue and state (FR-009, FR-011, FR-012)

- **Decision**: `AsRunLog.RecordStartedAsync` returns the time that it wrote. `PlayoutService` sets `Cue` after that
  record and before the player, again with `Ended` after the `ended` record, and clears it in a `finally` around
  `ProgrammeAir.RunAsync`.
- **Reason**: one immutable reference is atomic, so a reader takes no lock, and content and cue agree.
  `PlayoutService.State` goes to idle in a gap and `status` reads it, so it stays as it is.
- **Run**: on a copy with this change no present test fails for it; each entry's cue has the time of its record; after a
  resume in a phrase the cue goes from null to that phrase.
- **Pool read**: a new `PairPool.Find`, written as `PairPool.EnglishOf`, on the thread of the request, once per cue. It
  is part of the 500 ms of FR-017. On the board, 1,251 records with readings (**Run**, Internal lab measurement): with
  warm code a median of 76–82 ms and at most 106 ms; the first read of a process 264–271 ms, because its code is not
  compiled yet. The time grows with the pool: at about 1,800 records a warm read reaches 150 ms (**Inferred**).
- **First read**: the director calls `Find` once in the background when it starts, so that no request meets the slow
  read. It does not delay the start and logs nothing. A cue in the first moments of a process can still meet it.
- **Null check of a record**: `StateJson.EnsureComplete` keeps, per property, whether it may be null, because each part of
  each reading passes this check when the pool is read. What it accepts does not change.
- **Next start**: the as-run log is read again only when its length or the day changed; it is append-only.
- **Alternatives**: the cue from the as-run log (a file read four times a second); a push (the specification sets
  polling); the pool read by playout (puts a failure into its path); the first slow read as an exception to FR-017; code
  compiled before the publish (not measured on the board); the records kept in memory (the next step when the pool
  grows).

## R7. Trust, load, log and trace of the routes (FR-010, FR-022, FR-024)

- **Decision**: token by `RequireAuthorization()`; then a concurrency policy of the framework's rate limiter over the
  three routes, 4 permits, no queue, status 429; then `DevelopmentTrigger.IsFromLoopback` first in each handler.
- **4** is one state request, one touch and two spare for a display that was just restarted.
- **Run**: 6 state requests give 18 information lines and 6 spans today; with the two category filters and the cleared
  flag 0 and 0. A request without a token keeps its 401, its warning and its span. With 4 held requests the fifth gets
  429 and `/control/ask` is not limited.
- **Alternatives**: a counter of our own (needs the end of the response); a span processor (a second place that knows
  the route); the whole `Microsoft.AspNetCore` category at Warning (hides more).

## R8. Drawing without a desktop (FR-013, FR-017)

- **Decision**: Avalonia on DRM: `StartLinuxDrm` with a forced probe of the connector. No XAML and no theme package: one
  custom control and one small template.
- **Forced probe** (**Read**): with the cached state a connected screen whose mode list is empty ends the start-up with
  an error.
- **Redraw**: an equal state touches no control. **Run**: at rest 0 frames in 10 s, 0.2 % of one core; with a wake-up
  each 250 ms 0 frames.
- **Time of drawing**: `RequestCompositionBatchCommitAsync().Rendered` completes when the frame with the change was
  handed to the screen, 19–28 ms after the state was set (**Run**). One refresh and the transport to the panel follow;
  they are not measured, and the log says "handed to the screen".
- **Expected worst case**: 250 ms, plus the reply with the pool read, plus about 30 ms. **Inferred**; SC-014 measures
  it.
- **HTTP**: a plain `HttpClient` on `SocketsHttpHandler`; the factory would log each request. The time-out runs on
  `TimeProvider`, the transport's own is infinite. No redirect and no proxy (`UseProxy` false), so that a proxy of the
  environment never gets the token. The judge's client has the same two.
- **Alternatives**: a browser in kiosk mode (specification, "Assumptions"); `Avalonia.Desktop` (needs a desktop); lower
  frames per second (adds delay to each change).

## R9. Output, touch panel, loss and return (FR-021)

- **Decision, output**: the setting is the kernel driver name of the card. Each start looks for the first card of that
  driver with a connector that is `connected`, in `/sys/class/drm`. **Reason**: card numbers move at a replug, and the
  name of a connector holds that number.
- **Decision, touch**: the evdev backend with one device, the stable link of the panel. **Run** with a virtual panel:
  the place of a touch is scaled by the axis ranges of the device. The libinput backend drops an absent device without
  an error (**Read**).
- **Decision, loss**: each second, on `PeriodicTimer` with `TimeProvider` and away from the UI thread: the connector is
  still `connected`, and the link still points at the same device. Else one error line and exit 69. Two more triggers: a
  frame that is not `Rendered` within 5 s, and an error of the library while drawing. **A replug between two
  looks** of the whole display is seen by the panel: its kernel folder has a number that is given once (**Read**,
  `torvalds/linux` v6.8, `drivers/input/input.c`). A card that its driver removes gets another number while this program
  holds the old one open (**Read**, `drivers/gpu/drm/drm_drv.c`). **Limit**: with a driver that keeps its cards, a screen
  that alone goes away and comes back between two looks is not seen. The picture then returns without a new start
  (**Inferred** from the source of such a driver; no check covers it).
- **Reason** (**Run**): without its device the input thread of the library spins at a full core and the program goes on.
  A lost screen may give the library no error at all (**Read**). **Board check**: the look each second saw the loss, after
  at most 0.9 s, before any other trigger.
- **Exit**: `Environment.Exit`. The doubt was that the render thread can wait inside the graphics driver. **Board check**:
  no hang in one loss of the display and ten restarts for each of `Environment.Exit` and `_exit` of the C library, so the
  simpler one stays.
- **First start after a plug-in** (**Board check**): it failed 3 of 3 times, because the driver refused the first frame;
  the start 5 s later worked each time. So a failed start of the output ends with 69 too, and the restart of the unit
  covers it.
- **Unit**: a user unit like that of the director, with `Restart=on-failure`, `RestartSec=5`,
  `RestartPreventExitStatus=78`, `SuccessExitStatus=143`, its own environment file, and no order after the director. At
  5 s between starts the default start limit is not reached (**Board check**: 21 starts in a row).
- **Alternatives**: a card number or the first card (moves); reopening the output in the process (no public way); a udev
  rule (needs root).

## R10. Fonts, layout, sizes (FR-014, FR-015, FR-020)

- **Font**: once, before any other text, the program asks the system for a font that has 直 for `ja-JP`, uses that font
  for all text and passes `ja-JP` to each text run. No font name in code or settings. **Run**: when `zh-CN` is asked
  first, the library's cache gives that family for `ja-JP` too, so the first question counts. No match ends with 78.
- **Unit of length**: one logical unit is one millimetre; the text-size setting is the scale. The code holds the numbers
  of FR-020. The button is 16 mm, because rounding to whole pixels can take a part of a millimetre off.
- **One control** for every text: it breaks at Unicode line-break opportunities, never inside a part with a reading; it
  centres text and reading over each other; it goes down in steps of 10 % to the least size; it lists its rectangles for
  the tests. `DesiredSize` is cut to the available size (**Run**), so a test looks at the rectangles.
- **Height**: a text without a partner gets the whole height.
- **Colours**: `#F2F2F2` on `#101418`, 16.5 to 1.
- **Alternatives**: `TextBlock` in panels (no language property, the same breaking code); two controls (the same shrink
  code twice).

## R11. The longest permitted news text (SC-010, case 14): a finding

- **No useful bound exists in characters.** `RestatementGate` has no length rule. The 30 words of lab-radio §12 are a
  planning check outside the prompt.

| Limit in code | Value | In characters |
|---|---|---|
| `ModelSettings.MaxOutputTokens` | a setting, 16–512; start value 128 | about 600 at 128 (4 to 5 characters a token, assumption) |
| `SpeechSettings.MaxCharacters` | a setting, 50–2000; a longer text is refused, the item is dropped | at most 2,000 |
| `NewsExecutor.BulletinLimit` | 60 s for the whole bulletin | about 1,000 at 166.5 words a minute, not exact |

- **Does it fit?** Computed at 5 mm font size with a sans-serif font: 2.4 mm per character on average, 7.2 mm per line.
  Example area: 168 × 97 mm, that is ISO B6 landscape less margins and the bottom row; a neutral size, not that of the
  lab.

| Characters | Height needed | Fits in 97 mm |
|---|---|---|
| 180 (30 words) | 22 mm | yes |
| 600 | 65 mm | yes |
| 850 | 94 mm | just |
| 1,000 | 109 mm | no |
| 2,000 | 217 mm | no |

- **Result**: a text at the start values fits; the longest permitted one does not. FR-015 as first written
  and the least size of FR-020 then contradicted each other. **Decision** (2026-12-27): a text that does not fit at the least size is cut at its end
  with "…". The test of the route carries 2,000 characters, the test of the drawing 600 (whole) and 2,000 (cut).
  Episode titles, show names and the English of a pair have no limit in code either.

## R12. Check of the default sink (FR-026)

- **Decision**: in `PwPlayPlayer.SetSinkMuteAsync`, inside its one time-out: `wpctl inspect @DEFAULT_AUDIO_SINK@`; go on
  only with exit code 0, a first line `id <digits>, …` and a line that is exactly `node.name =
  "<DirectorSettings.Sink>"` after spaces and `*` are trimmed; then `wpctl set-mute <id> 1|0`. Else the result is false,
  and every rule of M4 for a failed command follows. `MuteControl` does not change for it.
- **Reason**: all five changes of the mute go through this method. With the id, no other sink is changed when the
  default moves between the two commands.
- **Run** (director board, reading only): the form of the output, about 60 ms per call. **Board check**: `set-mute` with
  an id; the output shorter than `ProcessRunner.OutputLimit`; both commands within the time-out.
- **Log**: today `MuteControl` writes one error line for a failed command, which cannot tell a wrong sink from a failed
  command. **Decision** (2026-12-27): the player writes one warning line before it returns false on a failed check; it
  names no sink. The result type stays.
- **Alternatives**: `wpctl status` (no node name); `pw-dump` (far above the output limit); a check once at start-up (a
  replug changes the default later).

## R13. Tests of the screen (FR-025)

- **Decision**: `Avalonia.Headless` with a session that the test code starts, real drawing on. `Avalonia.Headless.XUnit`
  12.2.2 needs an xUnit v3 below 4.0.0 and does not restore beside `xunit.v3.mtp-v2` 4.0.4 (**Run**).
- **Test font**: a subset, 47 KB, of the Chinese face of an open CJK font (OFL-1.1): Latin, hiragana, katakana, 13 kanji and the
  table of regional forms. The test draws 直骨 and compares pixels: equal to the `ja-JP` form, not to the `zh-CN` form. It
  passes with and without a CJK font on the machine (**Run**). With a Japanese face the test could not fail.
- **Name of the subset**: "LabRadio Test Glyphs", set in its name table. Clause 3 of OFL-1.1 forbids a reserved font
  name in a modified font. The upstream licence file lists none (**Read**), but the name table has a trademark line, so
  the subset takes no name from upstream. The README beside the font names the upstream, the command, the change and the
  SHA-256.

## Assumptions with the check that verifies them

| Assumption | Verified by |
|---|---|
| A picture with Japanese forms, and touch at the right place, without a desktop on the director board | early board check, quickstart §2 (1), (2): met |
| The program at rest takes little CPU on the board | quickstart §2 (3): 0.23 % of one core |
| An unplugged screen shows as not `connected`, and the exit does not hang | quickstart §2 (4): met |
| Picture and touch are back within 60 s; the output's driver name and the device link stay the same; the start limit is not reached | quickstart §2 (5): met, back within 20 s, 2 of 2; SC-014: met, 20 s |
| `wpctl set-mute` takes an id; the output of `inspect` fits the limit | quickstart §2 (6): met |
| One pool read with readings and warm code takes at most 150 ms on the board | quickstart §2 (8): met, at most 106 ms |
| Pool read, drawing and polling stay under 500 ms on the board | SC-014: met, at most 362 ms |
| The default sink is that of playout after a replug and a reboot | SC-014: met |
| The real analyser gives the fields that the table expects, as in the run | the readings run, SC-003 |
| The start-value text length (tokens to characters) | not verified; it only sets the size of a test |
