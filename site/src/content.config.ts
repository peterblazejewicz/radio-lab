// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { defineCollection } from 'astro:content';
import { glob } from 'astro/loaders';
import { z } from 'astro/zod';

/** A point on the portrait, in percent from its left and top edges. */
const point = z.tuple([z.number().min(0).max(100), z.number().min(0).max(100)]);

const ledgerEntry = z.strictObject({
    title: z.string(),
    detail: z.string(),
    /** For an entry that the picture shows. */
    pin: z.strictObject({
        /** Where the thing is in the picture. */
        spot: point,
        /** Where the letter stands on a wide screen; a leader line connects it to the spot. */
        label: point,
    }).optional(),
});

const roles = defineCollection({
    loader: glob({ base: './src/content/roles', pattern: '*.yaml' }),
    schema: z.strictObject({
        headline: z.string(),
        room: z.string(),
        component: z.string(),
        componentNote: z.string(),
        facts: z.array(z.string()).length(4),
        portrait: z.strictObject({ alt: z.string(), caption: z.string() }),
        lede: z.string(),
        story: z.string(),
        /** The entries A, B, C and D, in this order. */
        ledger: z.array(z.union([
            /** Text that occurs in exactly one line of the listing; it finds the line of this entry. */
            ledgerEntry.extend({ match: z.string() }),
            /** For an entry without a line in the listing: what stands in place of the line number. */
            ledgerEntry.extend({ note: z.string() }),
        ], 'An entry has a title, a detail, either a match or a note, and a pin if the picture shows it.')).length(4),
        listing: z.strictObject({
            title: z.string(),
            intro: z.string(),
            /** Where the code comes from. The page shows the paths as they stand here; the tape has the first name. */
            files: z.array(z.string()).nonempty(),
        }),
    }),
});

export const collections = { roles };
