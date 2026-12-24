// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

/** The desks in running order. `id` is the name of the content file and of the page; `short` is for narrow screens. */
export const desks = [
    { id: '01-tape-machines', name: 'Tape Machines', short: 'Tape' },
    { id: '02-copytaster', name: 'Copytaster', short: 'Copytaster' },
    { id: '03-sub-editor', name: 'Sub-Editor', short: 'Subs' },
    { id: '04-chief-sub-editor', name: 'Chief Sub-Editor', short: 'Chief Sub' },
    { id: '05-duty-editor', name: 'Duty Editor', short: 'Duty Ed.' },
    { id: '06-announcer', name: 'Announcer', short: 'Announcer' },
    { id: '07-pronunciation-unit', name: 'Pronunciation Unit', short: 'Speech' },
    { id: '08-gramophone-library', name: 'Gramophone Library', short: 'Library' },
    { id: '09-newsreader', name: 'Newsreader', short: 'Reader' },
    { id: '10-programme-engineer', name: 'Programme Engineer', short: 'Engineer' },
    { id: '11-as-broadcast-record', name: 'As-Broadcast Record', short: 'Record' },
].map((desk, index) => ({ ...desk, number: index + 1, path: `roles/${desk.id}/` }));

export type Desk = (typeof desks)[number];

/** The desk with this number, counted from 1. */
export const deskOf = (number: number): Desk => {
    const desk = desks[number - 1];
    if (!desk) {
        throw new Error(`There is no desk ${number} in src/lib/desks.ts.`);
    }
    return desk;
};

/** The desks before and after this one. They form a ring: after the last one comes the first one. */
export const neighboursOf = ({ number }: Desk): { previous: Desk; next: Desk } => ({
    previous: deskOf(number === 1 ? desks.length : number - 1),
    next: deskOf(number === desks.length ? 1 : number + 1),
});

/** The number of a desk as its page and the name of its picture write it: 01 to 11. */
export const twoDigits = (number: number): string => String(number).padStart(2, '0');

export const titleOf = ({ number, name }: Desk): string => `Role ${twoDigits(number)} · ${name}`;
