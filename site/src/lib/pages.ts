// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import type { ImageMetadata } from 'astro';
import { titleOf } from './desks.ts';
import * as floorPlanTexts from './floor-plan.ts';
import * as frontPageTexts from './front-page.ts';
import { pictureOf } from './pictures.ts';
import { checkpoint } from './repository.ts';
import { getRoles, type Role } from './roles.ts';

export const site = {
    name: 'Radio-Lab Bulletin',
    strap: 'A 1940s newsroom rebuilt on Microsoft Agent Framework',
    language: 'en-GB',
    edition: `Lab Radio as built at the ${checkpoint} checkpoint.`,
    pictures: 'The pictures are not photographs from the 1940s. They were created with today’s generative AI tools.',
};

/** What the head, the JSON-LD, the text version and `llms.txt` say about a page. */
export interface Page {
    /** The address below the base path. */
    path: string;
    title: string;
    headline: string;
    lede: string;
    /** For search results and link previews: 100 to 160 characters. */
    description: string;
    picture: { image: ImageMetadata; alt: string };
}

export const frontPage: Page = {
    path: '',
    title: 'Front page',
    headline: frontPageTexts.headline,
    lede: frontPageTexts.lede,
    description: `${frontPageTexts.lede} ${frontPageTexts.story.title.join(' ')}`,
    picture: frontPageTexts.studio.picture,
};

export const floorPlan: Page = {
    path: 'floor-plan/',
    title: floorPlanTexts.headline,
    headline: floorPlanTexts.headline,
    lede: floorPlanTexts.intro,
    description: `${floorPlanTexts.intro} ${site.strap}: eleven roles, drawn as one building.`,
    // The window behind the desk of the Duty Editor shows the whole newsroom.
    picture: { image: pictureOf(5), alt: 'Duty Editor at his glass-partitioned desk, 1940s' },
};

export const rolePage = (role: Role): Page => ({
    path: role.path,
    title: titleOf(role),
    headline: role.headline,
    lede: role.lede,
    description: `The ${role.name} of a 1940s radio newsroom, rebuilt on Microsoft Agent Framework. ${role.lede}`,
    picture: role.portrait,
});

/** All pages, in the order of `llms.txt` and the JSON-LD. */
export const getPages = async (): Promise<Page[]> => [frontPage, floorPlan, ...(await getRoles()).map(rolePage)];
