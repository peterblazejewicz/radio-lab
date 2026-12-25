// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import type { APIRoute, GetStaticPaths } from 'astro';
import { neighboursOf, titleOf } from '../../../lib/desks.ts';
import { floorPlan, rolePage } from '../../../lib/pages.ts';
import { getRoles, ledgerHeading, type Role } from '../../../lib/roles.ts';
import { escapeMarkdown, link, list, picture, textVersion } from '../../../lib/text-version.ts';

export const getStaticPaths = (async () =>
    (await getRoles()).map((role) => ({ params: { id: role.id }, props: role }))
) satisfies GetStaticPaths;

export const GET: APIRoute<Role> = async ({ props: role }) => {
    const { portrait, listing } = role;
    const { previous, next } = neighboursOf(role);
    return textVersion(rolePage(role), [
        escapeMarkdown(titleOf(role)),
        escapeMarkdown(role.lede),
        list([role.room, `${role.component}: ${role.componentNote}`, ...role.facts].map(escapeMarkdown)),
        escapeMarkdown(role.story),
        await picture(portrait),
        `*${escapeMarkdown(portrait.caption)}*`,
        `## ${ledgerHeading.title}`,
        ledgerHeading.hint,
        ...role.ledger.flatMap(({ letter, title, detail, reference, code }) => [
            `### ${letter}. ${escapeMarkdown(title)}`,
            escapeMarkdown(detail),
            escapeMarkdown(reference) + (code ? `: \`${code}\`` : ''),
        ]),
        `## ${escapeMarkdown(listing.title)}`,
        escapeMarkdown(listing.intro),
        `Condensed from \`${listing.files.join(' & ')}\``,
        `\`\`\`csharp\n${listing.code}\n\`\`\``,
        '## Desks',
        list([
            `Previous: ${link(titleOf(previous), previous.path)}`,
            link(floorPlan.title, floorPlan.path),
            `Next: ${link(titleOf(next), next.path)}`,
        ]),
    ]);
};
