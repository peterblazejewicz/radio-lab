// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { deskOf } from '../../lib/desks.ts';
import { atWork, boxes, facts, intro, legend, outsideNote, rooms, steps, titles } from '../../lib/floor-plan.ts';
import { textUrl } from '../../lib/links.ts';
import { floorPlan } from '../../lib/pages.ts';
import { escapeMarkdown, list, textVersion } from '../../lib/text-version.ts';

export const GET = (): Response => textVersion(floorPlan, [
    escapeMarkdown(intro),
    list(facts.map(escapeMarkdown)),
    escapeMarkdown(legend),
    `## ${escapeMarkdown(titles.steps)}`,
    steps
        .map(({ short, long, spots }) => escapeMarkdown(`${short} ${long} ${atWork(spots)}`))
        .map((step, index) => `${index + 1}. ${step}`)
        .join('\n'),
    `## ${escapeMarkdown(titles.rooms)}`,
    ...rooms.flatMap(({ number, name, longName, role, remark, arrival, code, moreCode, short, long }) => {
        const desk = deskOf(number);
        const arrives = arrival && [arrival.text, arrival.note].filter(Boolean).join('. ');
        return [
            `### ${number}. ${escapeMarkdown(longName ?? name)}`,
            `[Role ${number} · ${escapeMarkdown(role ?? desk.name)}](${textUrl(desk.path)})`
                + (remark ? ` · ${escapeMarkdown(remark)}` : ''),
            list([
                ...(arrives ? [`What arrives: ${escapeMarkdown(arrives)}`] : []),
                `Code: \`${[code, moreCode].filter(Boolean).join(' ')}\``,
            ]),
            escapeMarkdown(short),
            escapeMarkdown(long),
        ];
    }),
    `## ${escapeMarkdown(titles.outside)}`,
    escapeMarkdown(outsideNote),
    list(boxes.map(({ name, short, longName, long }) => escapeMarkdown(`${name}: ${short} ${longName}: ${long}`))),
]);
