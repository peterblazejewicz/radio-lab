// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { twoDigits } from './desks.ts';

/** One column of a five-hole paper tape. */
export interface TapeColumn {
    /** The punched holes: bit 1 is the top row, bit 16 the bottom row. */
    bits: number;
    /** The character that is printed above the column. */
    letter?: string;
}

// ITA2: the position of a sign in its table is the code that punches it.
const letters = [
    'NUL', 'E', 'LF', 'A', ' ', 'S', 'I', 'U', 'CR', 'D', 'R', 'J', 'N', 'F', 'C', 'K',
    'T', 'Z', 'L', 'W', 'H', 'Y', 'P', 'Q', 'O', 'B', 'G', 'FIGS', 'M', 'X', 'V', 'LTRS',
];
const figures = [
    'NUL', '3', 'LF', '-', ' ', "'", '8', '7', 'CR', 'WRU', '4', 'BEL', ',', '!', ':', '(',
    '5', '+', ')', '2', '£', '6', '0', '1', '9', '?', '&', 'FIGS', '.', '/', '=', 'LTRS',
];

/** Codes whose holes, side by side, draw a digit that can be read by eye. */
const digits = [
    ['C', 'Z', 'Z', 'C'],
    ['L', 'LTRS', 'T'],
    ['B', 'Y', 'Y', 'L'],
    ['Z', 'Y', 'Y', 'R'],
    ['U', ' ', ' ', 'LTRS'],
    ['Q', 'Y', 'Y', 'D'],
    ['C', 'Y', 'Y', 'CR'],
    ['E', 'B', 'S', 'A'],
    ['R', 'Y', 'Y', 'R'],
    ['LF', 'Y', 'Y', 'C'],
];

const blank = (count: number): TapeColumn[] => Array.from({ length: count }, () => ({ bits: 0 }));
const control = (sign: string): TapeColumn => ({ bits: letters.indexOf(sign) });

/** The role number as a picture, if there is one, then the text in code, then blank tape. */
export function tapeColumns(number: number | undefined, text: string, minColumns: number): TapeColumn[] {
    const columns = blank(2);
    if (number !== undefined) {
        [...twoDigits(number)].forEach((digit, index) => {
            columns.push(...blank(index ? 1 : 0), ...digits[Number(digit)].map(control));
        });
        columns.push(...blank(3));
    }
    columns.push(control('LTRS'));

    let table = letters;
    for (const character of text) {
        if (table.indexOf(character) < 0) {
            table = table === letters ? figures : letters;
            columns.push(control(table === letters ? 'LTRS' : 'FIGS'));
        }
        const bits = table.indexOf(character);
        if (bits < 0) {
            throw new Error(`The tape code has no "${character}".`);
        }
        columns.push(character === ' ' ? { bits } : { bits, letter: character });
    }

    columns.push(...blank(Math.max(2, minColumns - columns.length)));
    return columns;
}
