// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { fullUrl, textUrl } from './links.ts';
import { site, type Page } from './pages.ts';
import { jpegUrl } from './pictures.ts';
import { sourceUrl } from './repository.ts';

/** Text for Markdown: escapes the signs of code, emphasis, links and tags. */
export const escapeMarkdown = (text: string): string => text.replace(/[\\`*_[\]<]/g, '\\$&');

/** The blocks of a Markdown file, with an empty line between them. */
export const markdown = (blocks: string[]): Response => new Response(`${blocks.join('\n\n')}\n`);

export const list = (items: string[]): string => items.map((item) => `- ${item}`).join('\n');

/** A link to the text version of a page. */
export const link = (text: string, path: string): string => `[${escapeMarkdown(text)}](${textUrl(path)})`;

export const picture = async ({ image, alt }: Page['picture']): Promise<string> =>
    `![${escapeMarkdown(alt)}](${await jpegUrl(image)})`;

/**
 * The text version of a page: a masthead with the addresses of both versions and the origin of the pictures, a rule,
 * the headline and the blocks.
 */
export const textVersion = ({ path, headline }: Page, blocks: string[]): Response => markdown([
    `**${site.name}** · ${site.strap}`,
    list([
        `[Full version](${fullUrl(path)})`,
        `[Text version](${textUrl(path)}), this file`,
        `[List of all text versions](${fullUrl('llms.txt')})`,
        `[Source code on GitHub](${sourceUrl})`,
    ]),
    site.pictures,
    '---',
    `# ${escapeMarkdown(headline)}`,
    ...blocks,
]);
