// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { deskOf, desks, titleOf } from '../lib/desks.ts';
import { about, lede, newsroom, notes, story, studio, tape, thenAndNow } from '../lib/front-page.ts';
import { floorPlan, frontPage } from '../lib/pages.ts';
import { escapeMarkdown, link, list, picture, textVersion } from '../lib/text-version.ts';

export const GET = async (): Promise<Response> => textVersion(frontPage, [
    escapeMarkdown(lede),
    `## ${escapeMarkdown(studio.title)}`,
    await picture(studio.picture),
    ...notes.flatMap(({ letter, title, then, now }) => [
        `### ${letter}. ${escapeMarkdown(title)}`,
        list([`Then: ${escapeMarkdown(then)}`, `Now: ${escapeMarkdown(now)}`]),
    ]),
    link(studio.walk, floorPlan.path),
    `## ${escapeMarkdown(tape.title)}`,
    escapeMarkdown(tape.text),
    escapeMarkdown(`${tape.says} ${tape.message}${tape.voice}`),
    link(tape.open, deskOf(1).path),
    `## ${escapeMarkdown(story.title.join(' '))}`,
    escapeMarkdown(story.opening),
    escapeMarkdown(story.text),
    `## ${escapeMarkdown(about.title)}`,
    escapeMarkdown(about.text),
    `## ${escapeMarkdown(newsroom.title)}`,
    escapeMarkdown(newsroom.text),
    list([
        ...desks.map((desk) => {
            const badge = desk.id === newsroom.lead.id ? `: ${escapeMarkdown(newsroom.lead.badge)}` : '';
            return link(titleOf(desk), desk.path) + badge;
        }),
        link(floorPlan.title, floorPlan.path),
    ]),
    `## ${escapeMarkdown(thenAndNow.title)}`,
    escapeMarkdown(thenAndNow.text),
    list(thenAndNow.pairs.map(({ then, now }) => escapeMarkdown(`${then} became ${now}`))),
]);
