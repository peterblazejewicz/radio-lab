# 1940s BBC Radio Newsroom Grounding

| | |
|---|---|
| Version | 2.0.3 |
| Date | 2026-12-31 |
| Status | Source of the personas of `radio-lab`. M10 (agents) ended on 2026-12-30: a period fact changes only with a source, an adaptation only by a dated decision. Decisions are in `lab-radio.md` |
| Companion | [radio-lab-role-mapping.md](radio-lab-role-mapping.md) |
| Idea | [lab-radio.md](../ideas/lab-radio.md) |
| Research | [lab-radio-research.md](../research/lab-radio-research.md) |

## 1. Purpose

This document gives `radio-lab` a shared domain model and vocabulary from **1940s BBC radio news**: the wartime News Division, the Overseas and European services, BBC Monitoring, Programme Planning and the Japanese Service.

Decided 2026-12-29: **groundings > personas > agents**. This document gives the 1940s role, the persona adapts it, the agent does the work. New newsroom work first names its persona; when none fits, this document is extended first.

**Adaptation rule.** A persona keeps the mechanics of the period role. Its context may change: another desk, another direction of translation, a day instead of a week. The line "Adapted" describes the full duty in the radio; the companion says what is built.

In the 1940s, radio was the main news medium. Accurate, correctly pronounced bulletins on a fixed clock needed strict separation between intake, selection, rewriting, building the bulletin, approval, pronunciation, recordings, reading and transmission. `radio-lab` solves the same problem with Microsoft Agent Framework (MAF) .NET agents on edge boards: it turns untrusted feeds into daily audio, and no single component or model may act across a boundary.

Each role has an operational contract and a **visual and spatial context** for the "1940s helicopter view" (C4-style overview) and for role illustrations. The role text states historical facts with sources (section 7) and marks project rules. The visual context is illustration guidance; its props (lamps, spikes, paper colours) are not sourced claims.

## 2. Historical accuracy boundary

- **Verified period roles and institutions:** agency tape machines and messengers (Reuters, Press Association, Exchange Telegraph, British United Press, Associated Press); the Copytaster; Sub-Editors; the Chief Sub-Editor; Duty Editors; the News Talks Editor; the Newsreader; programme announcers; the Greenwich Time Signal and Big Ben; the Pronunciation Unit (from the 1926 Advisory Committee on Spoken English; the unit name dates from the 1940s); Recorded Programmes and the Gramophone Library; the Programme Engineer; the Peak Programme Meter (1938); the BBC-Marconi Type A ribbon microphone (1934); BBC Monitoring (26 August 1939 at Wood Norton, Caversham Park from 1943); translators and language supervisors; the Programme Planning Department; the Registry; switch censors; the Japanese Service (July 1943).
- **Intentional composite for `radio-lab`:** Home news, the Overseas and European services, Monitoring and the Japanese Service were separate divisions with separate tasks. No 1940s division aired an English Japan-news flash, a beginner Japanese sentence lesson and a podcast in one programme. The Japanese Service broadcast **to** Japan; `radio-lab` brings news **about** Japan to one learner in the EU. This document joins the verified roles into one newsroom chain to model the daily programme.
- **Corrected** (section 7): newsreaders were named, not anonymous, from 1940; recordings were edited and assembled, not played unmodified; switch censors covered unscripted speech, not only foreign languages; Monitoring summarised; "Language Supervisor" is a period title; "backbench", "copy boy", "Studio Manager" and "Programme Sheet" are newspaper terms, later terms or unverified.

## 3. Newsroom signal flow

```mermaid
flowchart TB
    tape["1. Tape machines & messengers<br/>(agency tape)"]
    monitor["12. Monitor<br/>(foreign-language source)"]
    taster["2. Copytaster<br/>(sort, merge versions, spike)"]
    duty["5. Duty Editor<br/>(chooses and orders the stories)"]
    chief["4. Chief Sub-Editor<br/>(hands out, initials, fits to time)"]
    sub["3. Sub-Editor<br/>(rewrite for the ear)"]
    trans["13. Translators"]
    lang["14. Language Supervisor<br/>(checks the translation)"]
    pron["7. Pronunciation Unit<br/>(card index)"]
    reader["9. Newsreader<br/>(named; reads the initialled script)"]
    planner["16. Programme Planner<br/>(timetable, news as fixed points)"]
    announcer["6. Programme announcer<br/>(ident, links, service to time)"]
    talks["15. News Talks Editor<br/>(chooses the talk)"]
    rec["8. Recorded Programmes<br/>(recordings, shadow records)"]
    eng["10. Programme Engineer<br/>(volume, levels, output)"]
    log["11. Programme as Broadcast record<br/>(registry)"]

    tape --> taster --> duty --> chief
    monitor --> taster
    chief -->|"stories"| sub
    sub -->|"copy"| chief
    chief -->|"headline"| trans --> lang
    lang -->|"checked text"| chief
    chief --> reader --> eng --> log
    pron --> reader
    chief -->|"no bulletin"| duty
    duty -->|"last good bulletin"| announcer
    planner --> announcer --> eng
    talks --> rec
    announcer -->|"fill-up records"| rec
    rec --> eng
```

## 4. Role catalogue

Each role is one responsibility. Each boundary and failure rule is marked **(period)** with its source, or **(project)**; a mark covers the text since the mark before it. Section 7 has the short names of the sources; pages are printed pages.

---

### Role 1: Tape machines and messengers

- **Period department:** News Division (Broadcasting House; the Overseas news room).
- **Responsibility:** continuous intake of agency tape. It runs on the agencies' cadence, not on the air clock.
- **Inputs:** agency teleprinter traffic.
- **Outputs:** torn lengths of tape, carried by messengers to the Copytaster.
- **Hard boundaries:** delivers what the agencies sent (period: S p. 22); never edits, summarises or ranks (project).
- **Failure:** a silent machine produces no tape; the desk works from the other agencies and invents nothing (project).
- **Adapted:** publishers' feeds, fetched at intervals. The Japanese feed is the source of the Monitor (Role 12); the same code fetches it.
- **Visual context:** a row of electromechanical tape machines behind the Copytaster's desk, paper spooling into baskets, a messenger tearing off lengths.

---

### Role 2: Copytaster

- **Period department:** News Division intake.
- **Responsibility:** the first editorial filter. Sorts the incoming tape, merges the versions of one story from several agencies, spikes the noise, and passes the stories on.
- **Inputs:** agency tape from Role 1; headlines from Role 12.
- **Outputs:** sorted, de-duplicated stories for the Duty Editor.
- **Hard boundaries:** sorts, merges and routes (period: S p. 22); writes no broadcast prose and changes no fact (project; a European News copy taster dictated news flashes, Br plate 11a).
- **Failure:** heavy volume is absorbed by stricter selection; light volume passes fewer stories, with no padding (project).
- **Adapted:** one English feed for each bulletin, so no versions to merge. Drops repeats, old and aired items, and wire copy.
- **Visual context:** a wooden desk at the head of the tape machines, a metal spike of rejected copy, labelled trays, a wall clock in sight.

---

### Role 3: Sub-Editor

- **Period department:** the news sub-editors' table.
- **Responsibility:** rewrites a selected story into short spoken English, "written for the ear and not for the eye" (S p. 22), timed for reading. A sub-editor in the studio could cut the reader off the air (S p. 25).
- **Inputs:** stories handed out by the Chief Sub-Editor.
- **Outputs:** spoken-word copy, dictated to typists.
- **Hard boundaries:** works only from the supplied copy; adds no fact, no speculation, no unverified number; never copies agency sentences (project).
- **Failure:** thin or cut-off copy is kept to what it states (the headline alone if the body adds nothing); copy that cannot be phrased cleanly is returned or dropped (project).
- **Adapted:** a language model writes from the headline. A fixed phrase, not the copy, names the source.
- **Visual context:** a long table of sub-editors dictating to typists, pencils, stopwatches for timing copy read aloud.

---

### Role 4: Chief Sub-Editor

- **Period department:** the head of the sub-editors' table.
- **Responsibility:** builds the bulletin: hands out the stories, reads and initials each one, and fits them to the slot (S pp. 20–22). Was a trained security censor; doubtful items went to the Ministry of Information room (S pp. 24–25).
- **Inputs:** stories from the Duty Editor; copy from the sub-editors; checked translations.
- **Outputs:** the built, initialled bulletin, for the Newsreader.
- **Hard boundaries:** the bulletin fits its time (period: S p. 29); checks names, figures and claims against the tape; cuts and drops, does not rewrite (project).
- **Failure:** late copy can go to the reader at the microphone (period: S pp. 28–29); an item that fails a check is dropped before air (project).
- **Adapted:** does not choose the stories. S p. 22 gives the choice to this role, YB45 p. 30 to the Duty News Editor; decided 2026-12-29: Role 5. The check is code. A Japanese headline goes to both Translators.
- **Visual context:** a raised desk at the head of the table, the tape beside each typed story, red and blue pencils, a clock above.

---

### Role 5: Duty Editor

- **Period department:** four Duty Editors covered 24 hours in 8-hour shifts and stood in for the Editor (S p. 6). Home News had a Duty News Editor (YB45 p. 30).
- **Responsibility:** the shift's senior decision. Chooses the stories and their order, "the order of importance as we think it will be agreed by a majority of listeners" (YB45 p. 30). Holds the shift's decision when copy fails or runs thin.
- **Inputs:** stories from the Copytaster; policy from the Editor's morning conference.
- **Outputs:** the stories in order, for the Chief Sub-Editor; the decision on a thin or failed shift.
- **Hard boundaries:** stopping inaccuracies is "the business of correspondents and of Duty Editors" (period: YB45 p. 31); at the European Central Desk, "only when he had stamped the script could the bulletin go on the air" (period: Br p. 420); no story twice; never reads on air and never operates the desk (project).
- **Failure:** on a failed shift: the last good bulletin, a reduced programme, or silence (project).
- **Adapted:** also chooses the news source. By rule: the newest story first, at most 8, the Monitor's included. Role 4 checks the copy; nothing is stamped.
- **Visual context:** a glass-partitioned desk overlooking the table, a rubber stamp beside the script, a telephone to the studio.

---

### Role 6: Programme announcer

- **Period department:** presentation (programme announcers, apart from the news readers since early in the war, YB41 p. 86).
- **Responsibility:** the station's voice between programmes: the identification, the spoken links, the time. Overseas news opened with an identification tune, then Big Ben, then "This is London calling; here is the news" (S pp. 27–28). Studio clocks were checked against Greenwich before the hour. Keeps the service to time: a senior announcer was "entirely responsible for the smooth running of broadcasting", overruns and lost lines included (YB41 p. 88); the presentation announcer decided when to fade out a programme or play "fill-up" records (Eng62 p. 20).
- **Inputs:** the day's schedule; the studio's readiness.
- **Outputs:** idents, links and clean handovers; requests for records.
- **Hard boundaries:** a programme ends on time, with no long gap after it (period: YB41 p. 88); changes no news copy and no selection (project).
- **Failure:** fills a gap with records (period: Eng62 p. 20); never cuts into a broken feed (project).
- **Adapted:** the Newsreader's voice speaks the links; the ident says that it is synthetic. Asks the Library in plain words for music that suits a bulletin; the period had records fetched for announcers (YB41 p. 87), not this choice.
- **Visual context:** a small booth with a studio clock and sweep second hand, red and green lamps, a desk microphone, the typed schedule.

---

### Role 7: Pronunciation Unit

- **Period department:** the Pronunciation Unit, from the 1926 Advisory Committee on Spoken English.
- **Responsibility:** correct pronunciation of names and terms for English-speaking announcers. The newsreader rang the pronunciation experts, who asked specialists (for example the Burmese expert at the Ministry of Information); for some names the reader rang an embassy himself. The reader wrote the answer on the script and in a notebook that was later copied into a card index for all readers (S p. 23).
- **Inputs:** names and terms in the day's copy.
- **Outputs:** cards in the index; readings written on the script.
- **Hard boundaries:** never lets an unconfirmed pronunciation air as confirmed (project).
- **Failure:** a name without a confirmed reading is asked again (period: S p. 23) or reworded around (project).
- **Adapted:** code gives each word a reading; nothing confirms that of a name. Reading marks over Japanese text (furigana) for a learner have no period counterpart; in `radio-lab` they are library data (Role 8).
- **Visual context:** a reference desk with card-index drawers, dictionaries, a telephone, reading marks pencilled above names on a script.

---

### Role 8: Recorded Programmes and Gramophone Library

- **Period department:** a composite of two: the Recorded Programmes Department (about 2,000 jobs a week in 1942, YB43 p. 58) and the Gramophone Library (about 200,000 records and a 700,000-card catalogue by 1945, YB45 p. 59).
- **Responsibility:** recordings for air: commercial records, and BBC direct-cut discs (cellulose on aluminium), steel tape and film. Recordings were edited and assembled into programmes. Prepared recordings shadowed live programmes, ready to take over on a breakdown.
- **Inputs:** requests from the news and programme staff.
- **Outputs:** catalogued recordings with duration and credit.
- **Hard boundaries:** each record has its catalogue cards (period: YB45 p. 59); no recording without its credit (project).
- **Failure:** a shadow record covers a broken live programme (period: YB45 p. 60); a missing or damaged recording is left out cleanly (project).
- **Adapted:** plays podcast episodes whole and unmodified because of today's licence terms. Chooses the sentence pairs by rotation. Finds music for a request in plain words, or makes it, which has no period counterpart.
- **Visual context:** floor-to-ceiling shelves of numbered sleeves, a card-catalogue drawer, twin turntables with weighted arms.

---

### Role 9: Newsreader

- **Period department:** announcers (news readers).
- **Responsibility:** reads the initialled script into the microphone with calm, even pacing. Reads the copy through before air and may ask the sub-editor to reword a sentence for the ear. From 13 July 1940 the reader gave their name before each bulletin, so that listeners could detect an enemy imitation.
- **Inputs:** the initialled script; pronunciation cards; the cue light.
- **Outputs:** spoken audio into the studio microphone.
- **Hard boundaries:** writes no news and gives "a straightforward reading" (period: YB45 p. 29); operates no transmission control (project).
- **Failure:** on a script fault or a cut, stops cleanly and waits for the cue; never fills with ad-lib (project; a reader handed raw tape had to "manage as best you can", S p. 29).
- **Adapted:** a synthetic voice, named in the ident; asks for no change of the text.
- **Visual context:** a small treated studio, a baize-covered table, a BBC-Marconi Type A ribbon microphone, a red light above the window, typed sheets.

---

### Role 10: Programme Engineer

- **Period department:** Engineering Division (Programme Engineer, a 1940s title, YB43 p. 89). A composite: the studio engineer at the volume control (S pp. 25–27), the recording engineers (S p. 12), the continuity operator (Eng62 p. 20).
- **Responsibility:** the hand on the output. Balances the microphone and recordings so that the listener hears even loudness (the Peak Programme Meter, 1938), cues recordings, works the cue lights, and fades to silence on a fault.
- **Inputs:** the studio microphone, recordings, the running order.
- **Outputs:** levelled programme audio to the transmitter; cue lights to the studio.
- **Hard boundaries:** a bulletin past its time is cut (period: S p. 29); the only output to the speaker (project; editors could also cut the microphone, S pp. 25, 29); never changes words (project).
- **Failure:** on a microphone fault, a skip or a cut, fades cleanly to silence or a standby, without clipping (project).
- **Adapted:** code plays one entry at a time with a set gain. A unit of the running order (one or more entries) that does not fit is left out whole, not cut.
- **Visual context:** a dim control cubicle behind angled glass, a sloping desk with rotary faders, Peak Programme Meters, twin turntables, headphones, cue switches.

---

### Role 11: Programme as Broadcast record

The persona is a registry clerk.

- **Period department:** departmental registries (filing); the Registry, which "existed to serve the whole organization" (Br p. 28); after the period, a Historical Records Office (1957) and the BBC Written Archives Centre at Caversham (1970), which holds scripts and "Programme as Broadcast" records. Not in the sources: who filed these records.
- **Responsibility:** the record of what actually aired, with its changes, kept for later review.
- **Inputs:** the scripts and running orders as aired.
- **Outputs:** a permanent, read-only record.
- **Hard boundaries:** never changed after filing (project).
- **Failure:** later review of the record drives changes to the next shift's work (project).
- **Adapted:** code writes the record entry by entry during the programme; an entry whose start cannot be written does not play. Other roles read what has aired.
- **Visual context:** metal filing cabinets with dated folders marked "As Broadcast", a clerk filing a stamped script.

---

### Role 12: Monitor

- **Period department:** BBC Monitoring.
- **Responsibility:** takes in foreign broadcasts, by voice and "from morse and other agency transmissions" (YB45 p. 51); transcribes and translates them (BaW p. 29); flashes important news to the newsrooms (BaW p. 28).
- **Inputs:** foreign broadcasts and agency text.
- **Outputs:** English copy for the newsrooms.
- **Hard boundaries:** passes an item on or leaves it out, never rewrites it; does not know the bulletin (project).
- **Failure:** nothing to pass on, no Japanese part (project).
- **Adapted:** has a source of its own, as in the period: a Japanese feed. Reads its headlines, does not listen; passes on those of the allowed sections, unchanged. Role 13 translates them.
- **Not part of this role:** about 30 Monitoring sub-editors cut about one million words a day to a 50–60 thousand-word summary, "mistranslations queried" (BaW p. 29). The query is with Role 14.
- **Visual context:** a row of receivers, a monitor with headphones and a shorthand pad, a teleprinter to the newsroom.

---

### Role 13: Translator

- **Period department:** the language services; the German Region had "some thirty announcers and translators" (YB43 p. 11).
- **Responsibility:** puts the English news into the language of the service. Some announcers also had "the task of translating the news into their own tongue" (YB41 p. 86).
- **Inputs:** the English story.
- **Outputs:** the story in the language of the service.
- **Hard boundaries:** adds nothing and explains nothing; never writes Japanese for air (project).
- **Failure:** no text from one Translator, no headline; the other text does not replace it (project).
- **Adapted:** from Japanese into English. Two Translators, each with its own language model, translate the same headline.
- **Visual context:** a crowded basement room, two typewriters with the same story, dictionaries.

---

### Role 14: Language Supervisor

- **Period department:** the foreign-language services, later the European Service (Man p. 81; Br p. 260).
- **Responsibility:** checks the translators' work. In the first years of the foreign-language services, language supervisors and switch censors together were "to ensure both accuracy of translation and a faithful reading of the text at the microphone" (Man p. 81). From 1941 the German Service joined this work with the sub-editor's: the writer of the English story checked its translation (Br p. 428).
- **Inputs:** the source text and its translation.
- **Outputs:** the checked translation.
- **Hard boundaries:** chooses or drops, never rewrites (project).
- **Failure:** in doubt, the text does not air (project).
- **Adapted:** compares two translations with the headline and with each other. Code checks first, then a language model as judge, which can reject a text, never correct it.
- **Not in the sources:** how a supervisor checked a text, and whether one could stop a bulletin.
- **Visual context:** a desk by the studio door, the source text and its translations side by side, a pencil.

---

### Role 15: News Talks Editor

- **Period department:** the Overseas news department.
- **Responsibility:** chooses "the talks which illustrate the news" (S p. 7) and makes Radio News Reel from talks, interviews and recordings (S pp. 10–11).
- **Inputs:** the morning conference; dispatches and recordings; the time in the schedule.
- **Outputs:** the talk for the programme.
- **Hard boundaries:** the programme "must fit exactly into the agreed time schedule" (period: S p. 17); never edits an episode; takes only shows that passed their check (project).
- **Failure:** the next episode that fits, else a programme without a talk (project).
- **Adapted:** chooses podcast episodes by rule: the lasting shows of a block take turns; a dated show airs only in a news block, in the place of omitted news (decided 2026-12-30). No link between the talk and the news.
- **Visual context:** a chart of talks, discs in paper sleeves, a stop-watch.

---

### Role 16: Programme Planner

- **Period department:** the Programme Planning Department (Home and Forces programmes).
- **Responsibility:** selects from the offers of the producing departments and arranges a weekly schedule around "fixed points" such as the news bulletins, "planned eight weeks before transmission" (HB42 pp. 26–27).
- **Inputs:** offers of the departments.
- **Outputs:** the schedule.
- **Hard boundaries:** the Controller of Programmes approves the schedule (period: HB42 p. 27); plans, never airs (project).
- **Failure:** a timetable that breaks a rule stops the start-up; a gap on air is for Role 6 (project).
- **Adapted:** a day, not a week; its second half repeats the episodes of the first, with fresh news. A check in code replaces the approval.
- **Visual context:** a wall chart in coloured blocks, the news times pinned first.

## 5. Period practices

| Practice | What happened | Source |
|---|---|---|
| Morning conference | The Editor, the Duty Editor and the News Talks Editor set the lead story and its treatment | S pp. 4–8 |
| Copy deadline | The bulletin was ready 15 minutes before air; the reader read it through, then left for the studio 5 minutes before air | S pp. 20–24 |
| Ident | Identification tune, Big Ben, "This is London calling; here is the news"; the ident was repeated in the bulletin | S pp. 24, 27–28 |
| Self-identification | From July 1940 the reader gave their name, so that listeners could detect an imitation | YB41 pp. 86–87; Br p. 202 |
| Late copy | The Chief Sub-Editor, beside the reader, cut the microphone with a key to brief them; the reader said "Here is a late message which has just come in" | S pp. 28–29 |
| Hard out | The bulletin ended at a fixed time "no matter what", for the stations that rebroadcast it | S p. 29 |
| Repeats | Recordings repeated a broadcast at other hours | YB43 pp. 58–59 |
| Shadowing | Prepared recordings took over when a live programme broke; a recorded Big Ben replaced the live chimes during raids | YB45 p. 60; Sussex oral history |
| Check of a translation | A language supervisor, not the translator, answered for its accuracy | Man p. 81; Br p. 428 |
| Pronunciation loop | The reader rang the experts (or an embassy), marked the script and noted the name for the card index used by every reader | S p. 23 |

## 6. Not mapped to `radio-lab`

| Period element | Reason |
|---|---|
| Switch censor | Cut unscripted speech, or a deviation from the script (Br p. 45). Generated speech is checked as text. Nothing checks the speech of a podcast episode before air: only its show is checked, once, and a cut would modify the episode |
| Greenwich pips | No time signal: a block can start up to 60 seconds early (decided 2026-12-30) |
| Late copy at the microphone | No live reader; copy that misses the deadline waits for the next programme, from M11 for the next news block |
| Morning conference | Code selects; no human in the content path |
| Talkback | The status route and the newsroom status cover it |

## 7. Sources

- **S:** Singleton, *London Calling the World* (1943): https://worldradiohistory.com/UK/BBC/BBC-Annual/London-Calling-the-World-Britain-Advances-1943.pdf
- **YB41:** BBC Year Book 1941: https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1941.pdf
- **HB42:** BBC Handbook 1942: https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1942.pdf
- **YB43:** BBC Year Book 1943: https://americanradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1943.pdf
- BBC Year Book 1944: https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1944.pdf
- **YB45:** BBC Year Book 1945: https://americanradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1945.pdf
- **BaW:** *BBC at War* (1946): https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-At-War-White-1946.pdf
- **Eng62:** *BBC Engineering Development* (1962): https://worldradiohistory.com/UK/BBC/BBC-Books/BBC-Engineering-Development-1962.pdf
- **Br:** Briggs, *The War of Words* (1970): https://www.worldradiohistory.com/UK/BBC/BBC-Books/War-of-the-Worlds-Briggs-1970.pdf
- **Man:** Mansell, *Let Truth Be Told* (1982): https://www.worldradiohistory.com/UK/UK-Books/Let-the-truth-Be-Told-Mansell-1982.pdf
- Ministry of Information policy committee minutes (1940): https://moidigital.ac.uk/papers/ministry-of-information-policy-committee-minutes-and-papers-1940-inf-1-848/idm140328468907072/
- Greenwich Time Signal: https://www.rmg.co.uk/stories/topics/bbc-pips-history-royal-observatory-greenwich-time-service
- BBC-Marconi Type A: https://collection.sciencemuseumgroup.org.uk/objects/co35179
- Peak Programme Meter: https://www.ioa.org.uk/system/files/publications/J%20EMMETT%20A%20PROGRAMME%20LOUDNESS%20METER.pdf
- BBC Monitoring: https://en.wikipedia.org/wiki/BBC_Monitoring; BBC World Service: https://en.wikipedia.org/wiki/BBC_World_Service; Pronunciation Unit: https://en.wikipedia.org/wiki/BBC_Pronunciation_Unit; BBC Archives: https://en.wikipedia.org/wiki/BBC_Archives
- Oral history of the BBC in the Second World War: https://blogs.sussex.ac.uk/connected-histories-of-the-bbc/2019/10/31/opening-up-the-oral-history-of-the-bbc-during-world-war-two/

Not verified: yellow tape paper; a separate teleprinter room; the location of the Japanese section inside 200 Oxford Street; the founding years of the Gramophone Library and Recorded Programmes; whether readers stayed named after 1945; how on-air corrections were handled; "Programme as Broadcast" as a 1940s term (reported: "Programmes as Broadcast" on a sheet of 1936); the staff of the Registry (reported: 73 in 1941); whether the sub-editors' copy named the agency; how the overseas services planned programmes; a Japanese section in BBC Monitoring (none found).

## 8. Changelog

- 2.0.3 (2026-12-31): M11 (non-stop radio): no time signal and talkback in section 6; Role 15 adapted to the blocks (decided 2026-12-30). No period fact changed.
- 2.0.2 (2026-12-30): status: M10 (agents) has ended; a correction now follows the rule in AGENTS.md, "Documents".
- 2.0.1 (2026-12-30): Roles 10, 11 and 15 corrected to the code: the only output to the speaker, a whole unit is left out, the record is written before an entry plays, only the lasting shows take turns. Role 11: the limit "never on the broadcast line" (project) removed, because its record can stop an entry.
- 2.0.0 (2026-12-29): the source of the personas, no longer frozen. Adaptation rule; rules marked period or project; Roles 3, 4, 5, 6, 8, 9, 10 and 11 corrected; Roles 12 to 16 added; flow diagram redrawn; Monitoring leaves section 6.
- 1.2.1 (2026-12-13): frozen as background; the alignment link removed.
- 1.2.0 (2026-12-12): review round 2. Role 7 and the pronunciation loop follow Singleton p.23; Role 4 initials each story (p.22); Role 11 marked as a record and registry, not a desk.
- 1.1.0 (2026-12-12): fact-checked against period sources. Roles 1, 4, 5, 6, 8, 9, 10 and 11 corrected; newspaper and later-era terms removed; sections 5, 6 and 7 added; flow diagram redrawn. Role numbers unchanged.
- 1.0.0 (2026-12-12): first version.
