// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { getEntry, type CollectionEntry } from 'astro:content';
import { desks } from './desks.ts';
import { withLetters } from './letters.ts';
import { lineOf } from './listing.ts';
import { pictureOf } from './pictures.ts';

const listings = import.meta.glob<string>('../content/roles/*.listing.txt', {
    query: '?raw',
    import: 'default',
    eager: true,
});

/** The characters that fit in a line of a listing, from the narrowest tablet on. A phone scrolls the listing. */
const longestLine = 90;

type Entry = CollectionEntry<'roles'>['data']['ledger'][number];

/** Where a ledger entry points: to a line of the listing, or to a note in place of a line. */
const referenceOf = (entry: Entry, code: string, file: string): { line?: number; code?: string; reference: string } => {
    if ('note' in entry) {
        return { reference: entry.note };
    }
    const line = lineOf(code, entry.match, file);
    return {
        line,
        code: code.split('\n')[line - 1].trim(),
        reference: `Line ${line}${entry.pin ? '' : ', not pictured'}`,
    };
};

/** The roles in running order: each is a desk with its content and its listing. */
export const getRoles = () => Promise.all(desks.map(async (desk) => {
    const file = `src/content/roles/${desk.id}`;
    const content = await getEntry('roles', desk.id);
    if (!content) {
        throw new Error(`The desk ${desk.id} needs the file ${file}.yaml.`);
    }
    const code = listings[`../content/roles/${desk.id}.listing.txt`]?.trimEnd();
    if (!code) {
        throw new Error(`The desk ${desk.id} needs the file ${file}.listing.txt.`);
    }
    const tooLong = code.split('\n').findIndex((line) => line.length > longestLine);
    if (tooLong >= 0) {
        throw new Error(`Line ${tooLong + 1} of ${file}.listing.txt has more than ${longestLine} characters.`);
    }

    const ledger = withLetters(content.data.ledger).map((entry) => ({
        ...entry,
        ...referenceOf(entry, code, `${file}.listing.txt`),
    }));
    const lines = ledger.flatMap(({ line }) => line ?? []);
    if (new Set(lines).size < lines.length) {
        throw new Error(`Two ledger entries of ${file}.yaml are on one line; a line has room for one letter.`);
    }
    const portrait = { ...content.data.portrait, image: pictureOf(desk.number) };
    const listing = { ...content.data.listing, code };
    return { ...content.data, ...desk, portrait, ledger, listing };
}));

/** The heading of the ledger on the page and in the text version. */
export const ledgerHeading = { title: 'The Newsroom Ledger', hint: 'What each letter means, then and now.' };

export type Role = Awaited<ReturnType<typeof getRoles>>[number];
