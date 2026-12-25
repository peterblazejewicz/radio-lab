// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { checkpoint } from './repository.ts';

export const headline = 'How the Newsroom Works';

export const intro = 'Follow one day’s copy from the teleprinter to the loudspeaker.';

/** Follows `intro` on the wide plan. */
export const stepsHint = 'Pick a step to see which rooms are at work.';

export const facts = ['Special supplement', 'Inside the building', `Ground floor at ${checkpoint}`, 'MAF .NET 1.29.0'];

export const legend = 'The roles are real; the building is ours. It joins desks from several wartime BBC services into one.';

/** Comes before `legend` on the wide plan, which draws the lines. */
export const linesLegend =
    'Solid lines carry the programme. Dashed lines bring in parts, or carry the logs out. '
    + 'The red lines take words to the studio to be voiced; the sound comes back the same way.';

export const titles = {
    steps: 'The day’s run in six steps',
    rooms: 'Rooms on the floor plan',
    outside: 'Outside the walls',
};

export const outsideNote = 'What the building connects to.';

// Rooms, boxes and steps have two texts: `name` and `short` stand on the wide plan, `longName` and `long` below wide.

export interface Room {
    /** The number of the desk that works in the room. */
    number: number;
    name: string;
    /** Only where it differs from `name`. */
    longName?: string;
    /** The role in this room, only where it differs from the name of the desk. */
    role?: string;
    /** Follows the role below wide. */
    remark?: string;
    code: string;
    /** Follows the code below wide. */
    moreCode?: string;
    short: string;
    long: string;
    caption?: string;
    /** The height of the picture that stays in view when the wide plan crops it. */
    focus: string;
    /** The room runs in a separate process. */
    ownProcess?: boolean;
    /** The place in the building: a column of rooms, counted from 1, and two lines of the rows in `building.ts`. */
    column: number;
    rows: [start: number, end: number];
    /**
     * What arrives from the room before, below wide. A branch leaves the main line; a dashed one is taken only
     * sometimes.
     */
    arrival?: { text: string; branch?: 'solid' | 'dashed'; note?: string };
}

/** What stands outside the walls: on the wide plan a box above or below the building. */
export interface Box {
    id: string;
    name: string;
    longName: string;
    short: string;
    long: string;
    /** The place, in the units of the building's columns. */
    x: number;
    width: number;
    above: boolean;
}

/** The rooms in the order that the day's copy visits them. */
export const rooms: Room[] = [
    {
        number: 1,
        name: 'Teleprinter Alcove',
        code: 'FeedSourceService',
        short: 'Polls each news feed at the host’s own pace. Never edits.',
        long: 'Then, tape machines and messengers brought agency tape on the agencies’ cadence. Now FeedSourceService polls each feed through its host’s etiquette (robots.txt, daily caps, a 403 or 451 stops that host) and merges raw items.',
        focus: '45%',
        column: 1,
        rows: [3, 4],
    },
    {
        number: 2,
        name: 'Copytaster’s Desk',
        code: 'SelectExecutor',
        short: 'Drops wire copy, repeats and old items. Passes on eight at most.',
        long: 'Then, the first filter sorted the tape, merged the agencies’ versions and spiked the noise. Now SelectExecutor walks Mainichi, then nippon.com, drops wire copy, old and aired items, and passes at most eight items from one feed.',
        focus: '40%',
        column: 1,
        rows: [5, 8],
        arrival: { text: 'raw feed items' },
    },
    {
        number: 4,
        name: 'Chief Sub’s Raised Desk',
        longName: 'Chief Sub-Editor’s Raised Desk',
        code: 'RestatementGate + NewsExecutor',
        short: 'Plain code checks every name and number. A story that fails is dropped.',
        long: 'Then, figures and names were checked against the tape and the bulletin built. Now RestatementGate drops on empty, number, name or overlap and never rewrites; NewsExecutor caps the bulletin at five items and 60 s.',
        focus: '35%',
        column: 2,
        rows: [7, 10],
        arrival: { text: 'at most eight items, from one feed' },
    },
    {
        number: 3,
        name: 'Sub-Editors’ Table',
        remark: 'The only language model',
        code: 'WriterAgent',
        moreCode: '(ChatClientAgent)',
        short: 'The only language model. Rewrites each story as one or two spoken sentences.',
        long: 'Then, stories were rewritten for the ear. Now WriterAgent, the only LLM, calls llama-server on the GPU board with a frozen prompt and a fresh session per item; every call is recorded for replay.',
        focus: '35%',
        column: 2,
        rows: [3, 6],
        arrival: { text: 'one item out, one brief back', branch: 'solid' },
    },
    {
        number: 5,
        name: 'Duty Editor’s Desk',
        code: 'LastGoodBulletinStore',
        short: 'If the news fails: the last good bulletin, or silence.',
        long: 'Then, the stamp before air and the shift’s decision. Now, behind a switch on the news result, LastGoodBulletinStore re-airs the last stamped bulletin (≤48 h, with its own date line) or omits fresh news.',
        focus: '30%',
        column: 1,
        rows: [9, 10],
        arrival: { text: 'only when the bulletin fails', branch: 'dashed' },
    },
    {
        number: 8,
        name: 'Gramophone Library',
        role: 'Recorded Programmes',
        code: 'PairsExecutor ‖ PodcastCandidate',
        short: 'Finds up to five Japanese sentence pairs and one podcast episode.',
        long: 'Then, catalogued recordings with duration and credit. Now up to five seeded Tatoeba pairs (only the English goes to TTS) and one podcast episode, aired whole and unmodified.',
        focus: '35%',
        column: 3,
        rows: [3, 6],
        arrival: {
            text: 'Japanese pairs and a podcast',
            branch: 'solid',
            note: 'Fan-out: the news waits on this line while the library works alongside.',
        },
    },
    {
        number: 9,
        name: 'News Studio',
        remark: 'Own GPL-3.0 process',
        code: 'SpeechAgent',
        moreCode: '(labradio.speech)',
        short: 'A synthetic voice reads the news, the English pairs and the links, word for word.',
        long: 'Then, the named reader read only the stamped script. Now SpeechAgent, a separate GPL-3.0 process behind A2A and Bearer auth, voices the news, the English pairs and the links with Kokoro and replies { id, seconds }.',
        caption: 'Small treated studio.',
        focus: '20%',
        ownProcess: true,
        column: 4,
        rows: [3, 6],
        arrival: { text: 'text in over A2A, audio back', branch: 'solid' },
    },
    {
        number: 7,
        name: 'Pronunciation Desk',
        longName: 'Pronunciation Reference Desk',
        remark: 'Own GPL-3.0 process',
        code: 'SpokenForm + WordCheck',
        short: 'Spells out dates, money and numbers. Stops at a word it cannot sound.',
        long: 'Then, reading marks and a shared card index. Now SpokenForm expands dates, money and numbers, and WordCheck runs espeak-ng G2P and fails closed. The curated name table comes after v1.',
        focus: '35%',
        ownProcess: true,
        column: 4,
        rows: [7, 10],
        arrival: { text: 'every word checked before it is voiced', branch: 'solid' },
    },
    {
        number: 6,
        name: 'Presentation Booth',
        role: 'Programme Announcer',
        code: 'RunningOrderExecutor',
        short: 'Waits for all three parts, then adds the opening, links and sign-off.',
        long: 'Then, the ident, links and handovers. Now RunningOrderExecutor holds news, pairs and podcast in its slots until all three are there, then adds the synthetic-voice ident, spoken links and sign-off.',
        focus: '35%',
        column: 3,
        rows: [7, 10],
        arrival: { text: 'Fan-in: news, pairs and podcast meet here' },
    },
    {
        number: 10,
        name: 'Control Cubicle',
        code: 'PlayoutService',
        moreCode: '+ PwPlayPlayer',
        short: 'The only hand on the loudspeaker. Never runs past the end of the slot.',
        long: 'Then, the single hand on the output. Now PlayoutService alone opens the speakerphone, plays each entry with pw-play at its kind’s gain and skips any unit that would run past the hard out.',
        focus: '35%',
        column: 5,
        rows: [3, 6],
        arrival: { text: 'the running order' },
    },
    {
        number: 11,
        name: 'As-Broadcast Registry',
        code: 'AsRunLog',
        moreCode: '& AsRunReader',
        short: 'Writes down what really aired. Each start and end, never changed.',
        long: 'Then, the filed record of what aired. Now AsRunLog is the single writer of as-run.jsonl: a start before each play, an end per entry, or one programme skip.',
        focus: '30%',
        column: 5,
        rows: [7, 10],
        arrival: { text: 'records of each entry' },
    },
];

/** The boxes above the building, then those below it, each from left to right. */
export const boxes: Box[] = [
    {
        id: 'feeds',
        name: 'News and podcast feeds',
        longName: 'News & Podcast RSS Feeds',
        short: 'Mainichi, nippon.com and the NHK World-Japan podcast.',
        long: 'Mainichi EN (primary), nippon.com (fallback) and the NHK World-Japan podcast RSS with its MP3s.',
        x: 0,
        width: 320,
        above: true,
    },
    {
        id: 'gpu',
        name: 'GPU board',
        longName: 'GPU Board · Model Server',
        short: 'Runs the one language model on llama-server.',
        long: 'CUDA llama-server: POST /v1/chat/completions with Bearer auth; live mode only.',
        x: 340,
        width: 330,
        above: true,
    },
    {
        id: 'operator',
        name: 'Operator',
        longName: 'Operator · Control Client',
        short: 'Checks status, mutes the speaker, runs the import tools.',
        long: 'MCP status, history, mute and unmute; /control/prepare (loopback + Bearer) for a development run; LabRadio.Pairs.Import and the asset tools.',
        x: 700,
        width: 330,
        above: true,
    },
    {
        id: 'listener',
        name: 'Listener',
        longName: 'Listener (JLPT N5–N4)',
        short: 'Hears English news, Japanese pairs, a podcast and the sign-off.',
        long: 'Hears the daily English news, five JA/EN sentence pairs, one podcast episode and the sign-off.',
        x: 1180,
        width: 340,
        above: true,
    },
    {
        id: 'sentences',
        name: 'Tatoeba sentences',
        longName: 'Tatoeba Corpus & Pairs.Import',
        short: 'Japanese sentences with licensed audio clips, levelled before use.',
        long: 'Weekly TSV exports and licensed JA clips, made into FFmpeg loudness WAVs and pairs/pool.jsonl.',
        x: 0,
        width: 360,
        above: false,
    },
    {
        id: 'voice',
        name: 'Voice model and parts',
        longName: 'Deploy-Time Asset Sources',
        short: 'Fetched at set-up and checked by SHA-256 before loading.',
        long: 'GitHub Releases (Kokoro model) and NuGet (piper.phonemize), SHA-256 verified before load.',
        x: 380,
        width: 360,
        above: false,
    },
    {
        id: 'logs',
        name: 'Logs and traces',
        longName: 'OTLP Observability Collector',
        short: 'What the rooms report as they work, shown in the Aspire Dashboard.',
        long: 'Aspire Dashboard: W3C traces and scoped logs from the director, workflows and labradio.speech.',
        x: 760,
        width: 360,
        above: false,
    },
    {
        id: 'speakerphone',
        name: 'USB speakerphone',
        longName: 'PipeWire, USB Speakerphone',
        short: 'Plays the finished programme through PipeWire.',
        long: 'pw-play --target <sink> --volume <gain>; libsndfile full-frame MP3 decode meter.',
        x: 1160,
        width: 360,
        above: false,
    },
];

/** A room, by its number, or a box, by its id. */
type Spot = number | string;

/** The steps of the day, each with the spots at work. */
export const steps: { short: string; long: string; spots: Spot[] }[] = [
    {
        short: 'The clock starts today’s programme.',
        long: 'The director starts the preparation on its own schedule, ahead of the programme’s slot.',
        spots: [2],
    },
    {
        short: 'The Copytaster picks the stories. Each is rewritten, checked and voiced.',
        long: 'The Copytaster’s desk picks the items; the Chief Sub asks the Sub-Editors for one brief per item and checks each one.',
        spots: [2, 3, 4, 7, 9, 'gpu'],
    },
    {
        short: 'The library adds Japanese pairs and a podcast. The studio voices the English.',
        long: 'News fans out to the Gramophone Library for pairs and a podcast; spoken parts go through the news studio.',
        spots: [7, 8, 9],
    },
    {
        short: 'The booth waits for all three parts and sets the order.',
        long: 'The Presentation Booth waits for all three segments and writes the running order.',
        spots: [6],
    },
    {
        short: 'The control cubicle plays it, part by part, until time is up.',
        long: 'The Control Cubicle airs it on the speakerphone, unit by unit, until the hard out.',
        spots: [10, 'speakerphone', 'listener'],
    },
    {
        short: 'The registry files what aired. Tomorrow’s desks read it back.',
        long: 'The As-Broadcast Registry files every entry, and tomorrow’s desks read it back.',
        spots: [11],
    },
];

export const roomOf = (number: number): Room => {
    const room = rooms.find((room) => room.number === number);
    if (!room) {
        throw new Error(`There is no room ${number} in src/lib/floor-plan.ts.`);
    }
    return room;
};

export const boxOf = (id: string): Box => {
    const box = boxes.find((box) => box.id === id);
    if (!box) {
        throw new Error(`There is no box "${id}" in src/lib/floor-plan.ts.`);
    }
    return box;
};

/** Says which rooms and boxes are at work in a step. */
export const atWork = (spots: Spot[]): string => {
    const names = spots.map((spot) => (typeof spot === 'number' ? roomOf(spot) : boxOf(spot)).name);
    return `At work: ${names.join(', ')}.`;
};
