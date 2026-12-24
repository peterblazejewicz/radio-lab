// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import now1 from '../assets/then-now/now1.webp';
import now2 from '../assets/then-now/now2.webp';
import now3 from '../assets/then-now/now3.webp';
import now4 from '../assets/then-now/now4.webp';
import now5 from '../assets/then-now/now5.webp';
import then1 from '../assets/then-now/then1.webp';
import then2 from '../assets/then-now/then2.webp';
import then3 from '../assets/then-now/then3.webp';
import then4 from '../assets/then-now/then4.webp';
import then5 from '../assets/then-now/then5.webp';
import { withLetters } from './letters.ts';
import { pictureOf } from './pictures.ts';

// The texts of the front page.

export const headline = 'The Newsroom Goes Agentic';

export const lede = 'The desks of the BBC’s wartime newsrooms, rebuilt on Microsoft Agent Framework.';

export const studio = {
    title: 'What the picture shows',
    picture: {
        image: pictureOf(9),
        alt: 'The Newsreader at the ribbon microphone under the ON AIR sign, an engineer behind the glass',
    },
    walk: 'Walk the newsroom floor',
};

/**
 * The entries of the studio picture. The points of a pin are in percent from the left and top edges of the picture, as
 * in the content of the roles: `spot` is where the thing is, `label` is where the letter hides nothing.
 */
export const notes = withLetters([
    {
        title: 'The red light',
        then: 'The studio was live.',
        now: 'One programme goes out each day.',
        pin: { spot: [84.44, 7.22], label: [60.56, 11.67] },
    },
    {
        title: 'The glass',
        then: 'The engineer had the only hand on the fader.',
        now: 'One service alone opens the loudspeaker.',
        pin: { spot: [78.89, 41.67], label: [78.89, 41.67] },
    },
    {
        title: 'The microphone',
        then: 'From July 1940, a reader who gave his name.',
        now: 'A synthetic voice reads it word for word.',
        pin: { spot: [63.33, 72.78], label: [58.89, 89.44] },
    },
    {
        title: 'The script',
        then: 'Written, checked, then stamped.',
        now: 'A language model writes it. Plain code checks every line.',
        pin: { spot: [71.11, 92.78], label: [74.44, 94.44] },
    },
]);

export const tape = {
    title: 'Real punched tape inside!',
    text: 'Every role page opens with its own tape, in working teleprinter code. Can you read this one?',
    says: 'The tape says:',
    message: 'This is lab radio calling',
    /** Follows the message from the tablet width. */
    voice: ', read by kokoro',
    open: 'Open the first tape',
};

export const story = {
    /** Two lines. */
    title: ['Eleven roles.', 'One language model.'],
    opening: 'In a wartime newsroom each desk had one job. One sorted the tape, another rewrote it for the ear, another checked every name and figure, and only then did a voice read it on air.',
    text: 'Lab Radio keeps those desks and staffs them with software. Each day it prepares one programme: English news about Japan, up to five Japanese sentence pairs and one podcast episode. Only one desk uses a language model, and ordinary code checks every line it writes.',
};

export const about = {
    title: 'About this newsroom',
    text: 'The roles are real; the building is ours. We joined desks from several wartime BBC services into one. The pictures are drawings, not archive photographs.',
};

export const newsroom = {
    title: 'Meet the newsroom',
    text: 'Ten desks and a permanent record.',
    hint: 'Each picture opens its own page.',
    /** The desk with the large card. */
    lead: { id: '03-sub-editor', badge: 'The only language model' },
};

export const thenAndNow = {
    title: 'Then and now',
    text: 'Five parts of the building, before and after.',
    pairs: [
        { then: 'Wire & Teleprinter', now: 'Multi-Feed RSS Source', pictures: [then1, now1] },
        { then: 'Copytaster & Subs', now: 'MAF Workflow, LLM Writer & Code Gate', pictures: [then2, now2] },
        { then: 'Gramophone Library', now: 'Tatoeba Pairs & Unmodified Podcast', pictures: [then3, now3] },
        { then: 'Newsreader', now: 'Kokoro TTS Speech Host (A2A)', pictures: [then4, now4] },
        { then: 'Programme Engineer', now: 'PipeWire Playout, Speaker & As-Run Log', pictures: [then5, now5] },
    ],
};
