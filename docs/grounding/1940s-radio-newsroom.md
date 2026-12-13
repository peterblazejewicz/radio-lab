# 1940s BBC Radio Newsroom Grounding

| | |
|---|---|
| Version | 1.2.1 |
| Date | 2026-12-12 21:30 UTC |
| Status | Frozen background reference for illustrations. Decisions are in `lab-radio.md` |
| Companion | [radio-lab-role-mapping.md](radio-lab-role-mapping.md) |
| Idea | [lab-radio.md](../ideas/lab-radio.md) |
| Research | [lab-radio-research.md](../research/lab-radio-research.md) |

## 1. Purpose

This document gives `radio-lab` a shared domain model and vocabulary from **1940s BBC radio news**: the wartime News Division, the Overseas services, BBC Monitoring and the Japanese Service.

In the 1940s, radio was the main news medium. Accurate, correctly pronounced bulletins on a fixed clock needed strict separation between intake, selection, rewriting, building the bulletin, approval, pronunciation, recordings, reading and transmission. `radio-lab` solves the same problem with Microsoft Agent Framework (MAF) .NET agents on edge boards: it turns untrusted feeds into daily audio, and no single component or model may act across a boundary.

Each role has an operational contract and a **visual and spatial context** for the "1940s helicopter view" (C4-style overview) and for role illustrations. The role text states historical facts with sources (section 7). The visual context is illustration guidance; its props (lamps, spikes, paper colours) are not sourced claims.

## 2. Historical accuracy boundary

- **Verified period roles and institutions:** agency tape machines and messengers (Reuters, Press Association, Exchange Telegraph, British United Press, Associated Press); the Copytaster; Sub-Editors; the Chief Sub-Editor; Duty Editors; the Newsreader; programme announcers; the Greenwich Time Signal and Big Ben; the Pronunciation Unit (from the 1926 Advisory Committee on Spoken English; the unit name dates from the 1940s); Recorded Programmes and the Gramophone Library; the Programme Engineer; the Peak Programme Meter (1938); the BBC-Marconi Type A ribbon microphone (1934); BBC Monitoring (26 August 1939 at Wood Norton, Caversham Park from 1943); switch censors; the Japanese Service (July 1943).
- **Intentional composite for `radio-lab`:** Home news, the Overseas services, Monitoring and the Japanese Service were separate divisions with separate tasks. No 1940s division aired an English Japan-news flash, a beginner Japanese sentence lesson and a podcast in one programme. The Japanese Service broadcast **to** Japan; `radio-lab` brings news **about** Japan to one learner in the EU. This document joins the verified roles into one newsroom chain to model the daily programme.
- **Corrected in 1.1.0** (section 7): newsreaders were named, not anonymous, from 1940; recordings were edited and assembled, not played unmodified; switch censors covered unscripted speech, not only foreign languages; Monitoring summarised; the Chief Sub-Editor built the bulletin and the Duty Editor stamped it; "backbench", "copy boy", "Studio Manager", "Programme Sheet" and "Language Supervisor" are newspaper terms, later terms or unverified.

## 3. Newsroom signal flow

```mermaid
flowchart TB
    tape["1. Tape machines & messengers<br/>(agency tape)"]
    taster["2. Copytaster<br/>(sort, merge versions, spike)"]
    sub["3. Sub-Editor<br/>(rewrite for the ear)"]
    chief["4. Chief Sub-Editor<br/>(builds the bulletin and running order)"]
    duty["5. Duty Editor<br/>(stamps the script before air)"]
    announcer["6. Programme announcer<br/>(ident, links, time)"]
    pron["7. Pronunciation Unit<br/>(card index)"]
    rec["8. Recorded Programmes<br/>(recordings, shadow records)"]
    reader["9. Newsreader<br/>(named; reads the stamped script)"]
    eng["10. Programme Engineer<br/>(volume, levels, output)"]
    log["11. Programme as Broadcast record<br/>(registry)"]

    tape --> taster --> chief
    chief -->|"stories"| sub
    sub -->|"copy"| chief
    chief --> duty --> reader --> eng --> log
    pron --> reader
    chief --> rec --> eng
    duty --> announcer --> eng
```

## 4. Role catalogue

Each role is one responsibility with inputs, outputs, hard boundaries, failure handling and visual context.

---

### Role 1: Tape machines and messengers

- **Period department:** News Division (Broadcasting House; the Overseas news room).
- **Responsibility:** continuous intake of agency tape. It runs on the agencies' cadence, not on the air clock.
- **Inputs:** agency teleprinter traffic.
- **Outputs:** torn lengths of tape, carried by messengers to the Copytaster.
- **Hard boundaries:** never edits, summarises or ranks. It only delivers what the agencies sent.
- **Failure:** a silent machine produces no tape; the desk works from the other agencies and invents nothing.
- **Visual context:** a row of electromechanical tape machines behind the Copytaster's desk, paper spooling into baskets, a messenger tearing off lengths.
- **Not part of this role:** BBC Monitoring. Its monitors listened to foreign broadcasts, and about 30 Monitoring sub-editors cut about one million words a day to a 50–60 thousand-word summary. That is editing, and `radio-lab` has no counterpart (section 6).

---

### Role 2: Copytaster

- **Period department:** News Division intake.
- **Responsibility:** the first editorial filter. Sorts the incoming tape, merges the versions of one story from several agencies, spikes the noise, and passes stories to the Chief Sub-Editor.
- **Inputs:** agency tape from Role 1.
- **Outputs:** sorted, de-duplicated stories with a treatment.
- **Hard boundaries:** writes no broadcast prose and changes no fact. Selects, merges and routes only.
- **Failure:** heavy volume is absorbed by stricter selection; light volume passes fewer stories, with no padding.
- **Visual context:** a wooden desk at the head of the tape machines, a metal spike of rejected copy, labelled trays, a wall clock in sight.

---

### Role 3: Sub-Editor

- **Period department:** the news sub-editors' table.
- **Responsibility:** rewrites a selected story into short spoken English for the ear, timed for reading. Names the source when needed. Never copies agency sentences.
- **Inputs:** stories passed by the Chief Sub-Editor.
- **Outputs:** spoken-word copy, dictated to typists.
- **Hard boundaries:** works only from the supplied copy; adds no fact, no speculation, no unverified number; never touches the microphone.
- **Failure:** thin or cut-off copy is kept to what it states (the headline alone if the body adds nothing); copy that cannot be phrased cleanly is returned or dropped.
- **Visual context:** a long table of sub-editors dictating to typists, pencils, stopwatches for timing copy read aloud.

---

### Role 4: Chief Sub-Editor

- **Period department:** the head of the sub-editors' table.
- **Responsibility:** plans and builds the bulletin: which stories, in what order, at what length, to fit the slot. Checks names, figures and claims against the tape, and initials each story as he reads it (Singleton 1943, p.22). Was a trained security censor; doubtful items went to the Ministry of Information room.
- **Inputs:** stories from the Copytaster; copy from the sub-editors; recordings available from Recorded Programmes.
- **Outputs:** the built bulletin and its running order, for the Duty Editor's stamp.
- **Hard boundaries:** cuts and drops; does not rewrite at air time.
- **Failure:** an item that fails a check is dropped before air. Late copy can go to the reader at the microphone (section 5).
- **Visual context:** a raised desk at the head of the table, the tape beside each typed story, red and blue pencils, a clock above.

---

### Role 5: Duty Editor

- **Period department:** four Duty Editors covered 24 hours in 8-hour shifts and stood in for the Editor.
- **Responsibility:** the shift's senior decision. Stamps the script before air (on the European Central Desk); the stamp is the approval. Holds the shift's decision when copy fails or runs thin.
- **Inputs:** the built bulletin from the Chief Sub-Editor; policy from the Editor's morning conference.
- **Outputs:** the stamped script; the decision on a thin or failed shift.
- **Hard boundaries:** never reads on air and never operates the desk.
- **Failure:** a script that is not stamped does not air. On a failed shift: the last stamped bulletin, a reduced programme, or silence (composite: the sources show shadow records, section 5, not a written rule).
- **Visual context:** a glass-partitioned desk overlooking the table, a rubber stamp beside the script, a telephone to the studio.

---

### Role 6: Programme announcer

- **Period department:** presentation (programme announcers).
- **Responsibility:** the station's voice between programmes: the identification, the spoken links, the time. Overseas news opened with an identification tune, then Big Ben, then "This is London calling; here is the news". Studio clocks were checked against Greenwich before the hour.
- **Inputs:** the day's schedule; the studio's readiness.
- **Outputs:** idents, links and clean handovers.
- **Hard boundaries:** changes no news copy and no selection; owns only identification, links and handovers.
- **Failure:** when a studio is not ready, the announcer holds or fills by plan, never cutting into a broken feed.
- **Visual context:** a small booth with a studio clock and sweep second hand, red and green lamps, a desk microphone, the typed schedule.

---

### Role 7: Pronunciation Unit

- **Period department:** the Pronunciation Unit, from the 1926 Advisory Committee on Spoken English.
- **Responsibility:** correct pronunciation of names and terms for English-speaking announcers. The newsreader rang the pronunciation experts, who asked specialists (for example the Burmese expert at the Ministry of Information); for some names the reader rang an embassy himself. The reader wrote the answer on the script and in a notebook that was later copied into a card index for all readers (Singleton 1943, p.23).
- **Inputs:** names and terms in the day's copy.
- **Outputs:** cards in the index; readings written on the script.
- **Hard boundaries:** never lets an unconfirmed pronunciation air as confirmed.
- **Failure:** a name with no confirmed reading is asked again or reworded around.
- **Visual context:** a reference desk with card-index drawers, dictionaries, a telephone, reading marks pencilled above names on a script.
- **Composite:** reading marks over Japanese text (furigana) for a learner have no period counterpart; in `radio-lab` they are library data (Role 8).

---

### Role 8: Recorded Programmes and Gramophone Library

- **Period department:** Recorded Programmes Department (about 2,000 jobs a week in 1942) and the Gramophone Library (about 200,000 records and a 700,000-card catalogue by 1945).
- **Responsibility:** recordings for air: commercial records, and BBC direct-cut discs (cellulose on aluminium), steel tape and film. Recordings were edited and assembled into programmes. Prepared recordings shadowed live programmes, ready to take over on a breakdown.
- **Inputs:** requests from the news and programme staff.
- **Outputs:** catalogued recordings with duration and credit.
- **Hard boundaries:** no recording without its catalogue card and credit.
- **Failure:** a missing or damaged recording is left out cleanly; a shadow record covers a broken live feed.
- **Composite:** `radio-lab` plays podcast episodes whole and unmodified because of today's licence terms, not because of period practice.
- **Visual context:** floor-to-ceiling shelves of numbered sleeves, a card-catalogue drawer, twin turntables with weighted arms.

---

### Role 9: Newsreader

- **Period department:** announcers (news readers).
- **Responsibility:** reads the stamped script into the microphone with calm, even pacing. Reads the copy through before air and may ask the sub-editor to reword a sentence for the ear. From 13 July 1940 the reader gave their name before each bulletin, so that listeners could detect an enemy imitation.
- **Inputs:** the stamped script; pronunciation cards; the cue light.
- **Outputs:** spoken audio into the studio microphone.
- **Hard boundaries:** adds no commentary, invents nothing, operates no transmission control.
- **Failure:** on a script fault or a cut, stops cleanly and waits for the cue; never fills with ad-lib.
- **Visual context:** a small treated studio, a baize-covered table, a BBC-Marconi Type A ribbon microphone, a red light above the window, typed sheets.

---

### Role 10: Programme Engineer

- **Period department:** Engineering Division (Programme Engineer, a 1940s title).
- **Responsibility:** the single hand on the output. Balances the microphone and recordings so that the listener hears even loudness (the Peak Programme Meter, 1938), cues recordings, works the cue lights, and fades to silence on a fault.
- **Inputs:** the studio microphone, recordings, the running order.
- **Outputs:** levelled programme audio to the transmitter; cue lights to the studio.
- **Hard boundaries:** the only output; never changes words.
- **Failure:** on a microphone fault, a skip or a cut, fades cleanly to silence or a standby, without clipping.
- **Visual context:** a dim control cubicle behind angled glass, a sloping desk with rotary faders, Peak Programme Meters, twin turntables, headphones, cue switches.

---

### Role 11: Programme as Broadcast record

An artifact and its registry, numbered for the map, not a desk.

- **Period department:** departmental registries (filing); after the period, a Historical Records Office (1957) and the BBC Written Archives Centre at Caversham (1970), which holds scripts and "Programme as Broadcast" records.
- **Responsibility:** the record of what actually aired, with its changes, kept for later review.
- **Inputs:** the scripts and running orders as aired.
- **Outputs:** a permanent, read-only record.
- **Hard boundaries:** never on the broadcast line; never changed after filing.
- **Failure:** later review of the record drives changes to the next shift's work.
- **Visual context:** metal filing cabinets with dated folders marked "As Broadcast", a clerk filing a stamped script.

## 5. Period practices

| Practice | What happened | Source |
|---|---|---|
| Morning conference | The Editor, the Duty Editor and the News Talks Editor set the lead story and its treatment | Singleton (1943) |
| Copy deadline | The bulletin was ready 15 minutes before air; the reader read it through, then left for the studio 5 minutes before air | Singleton (1943) |
| Ident | Identification tune, Big Ben, "This is London calling; here is the news"; the ident was repeated in the bulletin | Singleton (1943) |
| Self-identification | From July 1940 the reader gave their name, so that listeners could detect an imitation | BBC Year Book 1941 |
| Late copy | The Chief Sub-Editor, beside the reader, cut the microphone with a key to brief them; the reader said "Here is a late message which has just come in" | Singleton (1943) |
| Hard out | The bulletin ended at a fixed time "no matter what", for the stations that rebroadcast it | Singleton (1943) |
| Shadowing | Prepared recordings took over when a live programme broke; a recorded Big Ben replaced the live chimes during raids | BBC Year Book 1945; Sussex oral history |
| Pronunciation loop | The reader rang the experts (or an embassy), marked the script and noted the name for the card index used by every reader | Singleton (1943), p.23 |

## 6. Not mapped to `radio-lab`

| Period element | Reason |
|---|---|
| BBC Monitoring | Its output was edited summaries of foreign broadcasts; `radio-lab` runs no speech-to-text on the boards |
| Switch censor | Cut unscripted live speech on a deviation; `radio-lab` renders all audio before air, and mute is a listener control |
| Greenwich pips | One programme a day needs no time signal |
| Late copy at the microphone | No live reader; copy that misses the deadline waits for the next programme |
| Morning conference | Code selects; no human in the content path |
| Talkback | Status tools cover it |

## 7. Sources

- Singleton, *London Calling the World* (1943): https://worldradiohistory.com/UK/BBC/BBC-Annual/London-Calling-the-World-Britain-Advances-1943.pdf
- BBC Year Book 1941: https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1941.pdf
- BBC Year Book 1943: https://americanradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1943.pdf
- BBC Year Book 1944: https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1944.pdf
- BBC Year Book 1945: https://americanradiohistory.com/UK/BBC/BBC-Annual/BBC-Year-Book-1945.pdf
- *BBC at War* (1946): https://www.worldradiohistory.com/UK/BBC/BBC-Annual/BBC-At-War-White-1946.pdf
- Briggs, *The War of Words* (1970): https://www.worldradiohistory.com/UK/BBC/BBC-Books/War-of-the-Worlds-Briggs-1970.pdf
- Ministry of Information policy committee minutes (1940): https://moidigital.ac.uk/papers/ministry-of-information-policy-committee-minutes-and-papers-1940-inf-1-848/idm140328468907072/
- Greenwich Time Signal: https://www.rmg.co.uk/stories/topics/bbc-pips-history-royal-observatory-greenwich-time-service
- BBC-Marconi Type A: https://collection.sciencemuseumgroup.org.uk/objects/co35179
- Peak Programme Meter: https://www.ioa.org.uk/system/files/publications/J%20EMMETT%20A%20PROGRAMME%20LOUDNESS%20METER.pdf
- BBC Monitoring: https://en.wikipedia.org/wiki/BBC_Monitoring; BBC World Service: https://en.wikipedia.org/wiki/BBC_World_Service; Pronunciation Unit: https://en.wikipedia.org/wiki/BBC_Pronunciation_Unit; BBC Archives: https://en.wikipedia.org/wiki/BBC_Archives
- Oral history of the BBC in the Second World War: https://blogs.sussex.ac.uk/connected-histories-of-the-bbc/2019/10/31/opening-up-the-oral-history-of-the-bbc-during-world-war-two/

Not verified: yellow tape paper; a separate teleprinter room; the location of the Japanese section inside 200 Oxford Street; the founding years of the Gramophone Library and Recorded Programmes; whether readers stayed named after 1945; how on-air corrections were handled; "Programme as Broadcast" as a 1940s term.

## 8. Changelog

- 1.1.0 (2026-12-12): fact-checked against period sources. Roles 1, 4, 5, 6, 8, 9, 10 and 11 corrected (named newsreaders, edited recordings, Chief Sub-Editor builds and Duty Editor stamps, programme announcer, Programme as Broadcast record); newspaper and later-era terms removed; sections 5 (period practices), 6 (not mapped) and 7 (sources) added; flow diagram redrawn. Role numbers unchanged.
- 1.2.1 (2026-12-13): frozen as background; the alignment link removed (the alignment documents are archived).
- 1.2.0 (2026-12-12): review round 2 (record archived). Role 7 and the pronunciation loop follow Singleton p.23 (the reader rang the experts; the experts asked specialists); Role 4 initials each story (p.22); Role 11 marked as a record and registry, not a desk, with the 1957 and 1970 bodies marked post-period.
- 1.0.0 (2026-12-12): first version.
