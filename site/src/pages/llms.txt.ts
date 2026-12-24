// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { story } from '../lib/front-page.ts';
import { frontPage, getPages, site } from '../lib/pages.ts';
import { sourceUrl } from '../lib/repository.ts';
import { escapeMarkdown, link, list, markdown } from '../lib/text-version.ts';

// The format is that of https://llmstxt.org.
export const GET = async (): Promise<Response> => markdown([
    `# ${site.name}`,
    `> ${escapeMarkdown(frontPage.description)}`,
    escapeMarkdown(story.text),
    'Each link below leads to the text version of a page: its full content in Markdown.',
    '## Pages',
    list((await getPages()).map(({ title, path, lede }) => `${link(title, path)}: ${escapeMarkdown(lede)}`)),
    '## Source',
    list([`[Source code on GitHub](${sourceUrl}): ${site.edition}`]),
]);
