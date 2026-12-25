// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import type { Room } from './floor-plan.ts';

// The building of the wide floor plan. The grid and the arrows both use these numbers, so that an arrow ends at its
// room.

// The columns share the width of the page in these proportions: five rooms, with a margin or a gap before each and a
// margin after the last.
const columnTracks = [42, 240, 58, 240, 58, 240, 58, 240, 58, 240, 46];

// The rows in px. The lines between them are counted from 1, and a room stands between two of these lines.
const rowTracks = [
    64, // line 1, the foot of the boxes above the building
    48, // line 2, the upper wall
    300, // line 3
    60, // line 4
    102, // line 5
    96, // line 6
    102, // line 7
    60, // line 8
    300, // line 9
    54, // line 10
    68, // line 11, the lower wall; line 12 is the top of the boxes below the building
];

const sum = (tracks: number[]): number => tracks.reduce((total, track) => total + track, 0);

/** The height of a line of the rows. */
const lineY = (line: number): number => sum(rowTracks.slice(0, line - 1));

/** A horizontal position or size as a part of the page width. */
export const percent = (x: number): string => `${(100 * x) / sum(columnTracks)}%`;

/** The height from the boxes above the building to those below it. */
export const betweenBoxes = sum(rowTracks);

export const walls = { top: lineY(2), bottom: lineY(11) };

type Place = Pick<Room, 'column' | 'rows'>;

/** The edges of a room; `x` is its middle. */
export const edgesOf = ({ column, rows: [start, end] }: Place) => {
    const left = sum(columnTracks.slice(0, 2 * column - 1));
    const width = columnTracks[2 * column - 1];
    return { left, x: left + width / 2, right: left + width, top: lineY(start), bottom: lineY(end) };
};

export const gridColumns = columnTracks.map((track) => `minmax(0, ${track}fr)`).join(' ');

// The first and the last row of the grid hold the boxes, which grow with their text.
export const gridRows = `minmax(96px, auto) ${rowTracks.map((track) => `${track}px`).join(' ')} minmax(96px, auto)`;

/** The place of a room in the grid: the row of boxes comes before line 1, and a margin or a gap before each column. */
export const gridArea = ({ column, rows: [start, end] }: Place): string =>
    `${start + 1} / ${2 * column} / ${end + 1}`;
