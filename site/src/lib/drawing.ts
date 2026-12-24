// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { betweenBoxes, edgesOf, walls } from './building.ts';
import { boxOf, roomOf } from './floor-plan.ts';

// What the wide plan draws around its rooms: the wings and the arrows. Every place starts from an edge of a room or a
// wall, so that a room that moves takes its arrows and their words along.

/** `x` is in the units of the building's columns, `y` in px from the foot of the boxes above the building. */
export type Point = [x: number, y: number];

export interface Arrow {
    /** From the start, around the corners, to the head. */
    points: Point[];
    look?: 'red' | 'parts';
    /** The line ends at another arrow and has no head. */
    joins?: boolean;
    /** What the arrow carries: right of the point, or before it, or in the middle of the gap between two rooms. */
    word?: { text: string; at: Point; side?: 'before' | 'gap' };
}

const tape = edgesOf(roomOf(1));
const copytaster = edgesOf(roomOf(2));
const subs = edgesOf(roomOf(3));
const chief = edgesOf(roomOf(4));
const duty = edgesOf(roomOf(5));
const booth = edgesOf(roomOf(6));
const pronunciation = edgesOf(roomOf(7));
const library = edgesOf(roomOf(8));
const studio = edgesOf(roomOf(9));
const control = edgesOf(roomOf(10));
const record = edgesOf(roomOf(11));

const middleOf = (id: string): number => {
    const { x, width } = boxOf(id);
    return x + width / 2;
};

const operatorX = middleOf('operator');
const sentencesX = middleOf('sentences');
const voiceX = middleOf('voice');
const logsX = middleOf('logs');

const between = (left: { right: number }, right: { left: number }): number => (left.right + right.left) / 2;

const beforeLibrary = between(chief, library);
const beforeStudio = between(library, studio);
const beforeControl = between(pronunciation, control);

// The dashed wall of the wing that is a program of its own, and the middle of the gap before it.
const ownWall = studio.left - 8;
const beforeOwnWall = between(library, { left: ownWall });

const storyX = chief.x - 40;
const briefX = chief.x + 40;
const airX = control.right - 34;

// The height of the words between the walls and the boxes.
const aboveWalls = 22;
const belowWalls = walls.bottom + 24;

/** A later arrow covers an earlier one where they cross. */
export const arrows: Arrow[] = [
    // The feeds to the Tape Machines.
    {
        points: [[tape.x, 0], [tape.x, tape.top]],
        word: { text: 'new stories', at: [tape.x, aboveWalls] },
    },
    // The Sub-Editors to the GPU board.
    {
        points: [[subs.x, subs.top], [subs.x, 0]],
        word: { text: 'one request per story', at: [subs.x, aboveWalls] },
    },
    // The operator to the building.
    {
        points: [[operatorX, 0], [operatorX, walls.top]],
        word: { text: '“prepare the programme”', at: [operatorX, aboveWalls] },
    },
    // The control cubicle to the listener.
    {
        points: [[airX, control.top], [airX, 0]],
        word: { text: 'on air', at: [airX, aboveWalls], side: 'before' },
    },
    // The Tape Machines to the Copytaster.
    {
        points: [[tape.x, tape.bottom], [copytaster.x, copytaster.top]],
        word: { text: 'news items', at: [tape.x, tape.bottom + 20] },
    },
    // The Copytaster to the Chief Sub-Editor.
    {
        points: [[copytaster.right, chief.top + 54], [chief.left, chief.top + 54]],
        word: { text: 'up to 8', at: [between(copytaster, chief), chief.top + 62], side: 'gap' },
    },
    // The Chief Sub-Editor to the Sub-Editors, and back.
    {
        points: [[storyX, chief.top], [storyX, subs.bottom]],
        word: { text: 'one story', at: [storyX, subs.bottom + 42], side: 'before' },
    },
    {
        points: [[briefX, subs.bottom], [briefX, chief.top]],
        word: { text: 'brief', at: [briefX, subs.bottom + 42] },
    },
    // The Chief Sub-Editor to the Duty Editor.
    {
        points: [[chief.left, duty.top + 144], [duty.right, duty.top + 144]],
        word: { text: 'fails', at: [between(duty, chief), duty.top + 118], side: 'gap' },
    },
    // The Chief Sub-Editor to the booth. The word keeps clear of the next wing.
    {
        points: [[chief.right, booth.top + 146], [booth.left, booth.top + 146]],
        word: { text: 'news', at: [between(chief, booth) - 10, booth.top + 120], side: 'gap' },
    },
    // The Chief Sub-Editor to the library.
    {
        points: [
            [chief.right, chief.top + 46],
            [beforeLibrary, chief.top + 46],
            [beforeLibrary, library.bottom - 110],
            [library.left, library.bottom - 110],
        ],
        word: { text: 'at the same\ntime', at: [beforeLibrary, chief.top - 60] },
    },
    // The library to the booth.
    {
        points: [[library.x, library.bottom], [booth.x, booth.top]],
        word: { text: 'pairs, podcast', at: [library.x, library.bottom + 48] },
    },
    // The Chief Sub-Editor to the studio: the news joins the links from the booth.
    {
        points: [
            [chief.right - 14, chief.top],
            [chief.right - 14, chief.top - 72],
            [beforeStudio, chief.top - 72],
        ],
        look: 'red',
        joins: true,
    },
    // The booth to the studio.
    {
        points: [
            [booth.right, booth.top + 64],
            [beforeStudio, booth.top + 64],
            [beforeStudio, studio.bottom - 110],
            [studio.left, studio.bottom - 110],
        ],
        look: 'red',
    },
    // The library to the studio, and back. The words keep clear of the dashed wall.
    {
        points: [[library.right, studio.top + 192], [studio.left, studio.top + 192]],
        look: 'red',
        word: { text: 'words', at: [beforeOwnWall, studio.top + 166], side: 'gap' },
    },
    {
        points: [[studio.left, studio.top + 262], [library.right, studio.top + 262]],
        look: 'red',
        word: { text: 'sound', at: [beforeOwnWall, studio.top + 270], side: 'gap' },
    },
    // The Pronunciation Desk to the studio.
    {
        points: [[pronunciation.x, pronunciation.top], [studio.x, studio.bottom]],
        word: { text: 'phonemes', at: [studio.x, studio.bottom + 38] },
    },
    // The booth to the control cubicle.
    {
        points: [
            [booth.x, booth.bottom],
            [booth.x, booth.bottom + 20],
            [beforeControl, booth.bottom + 20],
            [beforeControl, control.top + 232],
            [control.left, control.top + 232],
        ],
        word: { text: 'running order', at: [booth.x, booth.bottom + 25] },
    },
    // The control cubicle to the registry.
    {
        points: [[control.x, control.bottom], [record.x, record.top]],
        word: { text: 'what aired', at: [control.x, control.bottom + 38] },
    },
    // The Tatoeba sentences to the building.
    {
        points: [[sentencesX, betweenBoxes], [sentencesX, walls.bottom]],
        look: 'parts',
        word: { text: 'sentences and sound', at: [sentencesX, belowWalls] },
    },
    // The voice model to the building.
    {
        points: [[voiceX, betweenBoxes], [voiceX, walls.bottom]],
        look: 'parts',
        word: { text: 'verified files', at: [voiceX, belowWalls] },
    },
    // The building to the logs.
    {
        points: [[logsX, walls.bottom], [logsX, betweenBoxes]],
        look: 'parts',
        word: { text: 'logs', at: [logsX, belowWalls] },
    },
    // The building to the speakerphone.
    {
        points: [[control.x, walls.bottom], [control.x, betweenBoxes]],
        word: { text: 'the programme', at: [control.x, belowWalls] },
    },
];

/** The parts of the building, each with its name at `nameX`. */
export const wings = [
    { name: 'West wing: the news desk', nameX: tape.x + 20, left: tape.left - 24, right: chief.right + 18 },
    { name: 'Centre: library and booth', nameX: library.left - 6, left: library.left - 20, right: library.right + 20 },
    {
        name: 'Its own program (GPL-3.0)',
        nameX: studio.left,
        left: ownWall,
        right: studio.right + 8,
        ownProcess: true,
    },
    { name: 'East wing: control', nameX: control.left - 6, left: control.left - 20, right: control.right + 28 },
];
