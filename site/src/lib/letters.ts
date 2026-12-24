// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

/** Gives each of the four entries its letter. The entry has it as its id, and the pins that link to it show it. */
export const withLetters = <Entry extends object>(entries: Entry[]) =>
    entries.map((entry, index) => ({ ...entry, letter: 'ABCD'[index] }));
