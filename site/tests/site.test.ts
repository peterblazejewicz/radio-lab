// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

// These tests read the built site, so `npm run build` comes first.

import assert from 'node:assert/strict';
import { existsSync, globSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import { desks } from '../src/lib/desks.ts';
import { name, owner } from '../src/lib/repository.ts';

const dist = new URL('../dist/', import.meta.url);
/** The address that GitHub Pages gives to the site of the repository. */
const root = `https://${owner.toLowerCase()}.github.io/${name}/`;

const read = (path: string): string => readFileSync(new URL(path, dist), 'utf8');

/** The folders of the site that have a file of this name; the front page is the empty path. */
const foldersWith = (file: string): string[] =>
    globSync(`**/${file}`, { cwd: dist }).map((path) => path.replaceAll('\\', '/').slice(0, -file.length)).sort();

const pages = foldersWith('index.html');

/** The first group of the pattern in the HTML of each page. */
const inPages = (pattern: RegExp): (string | undefined)[] =>
    pages.map((page) => pattern.exec(read(`${page}index.html`))?.[1]);

const isOfSite = (address: string): boolean => new URL(address).origin === new URL(root).origin;

/** Says if the site has the file of an address and, for an address with a `#`, the element in that page. */
const isBuilt = (address: string): boolean => {
    const { href, hash } = new URL(address);
    const path = href.slice(0, href.length - hash.length).replace(/\/$/, '/index.html');
    const file = new URL(path.replace(root, ''), dist);
    return path.startsWith(root) && existsSync(file)
        && (hash === '' || readFileSync(file, 'utf8').includes(` id="${hash.slice(1)}"`));
};

/** The addresses of this site in a Markdown text. */
const markdownLinks = (markdown: string): string[] =>
    [...markdown.matchAll(/\]\((.*?)\)/g)].map(([, address]) => address).filter(isOfSite);

const withoutSpace = (text: string): string => text.replace(/\s+/g, '');

const signs: Record<string, string> = {
    '&lt;': '<', '&gt;': '>', '&quot;': '"', '&#34;': '"', '&#39;': "'", '&#38;': '&', '&amp;': '&',
};
const decoded = (html: string): string => html.replace(/&#?\w+;/g, (entity) => signs[entity] ?? entity);

const tag = /<(?:"[^"]*"|[^">])*>/g;

/** The addresses of this site in a page: its links, its pictures in all their sizes and its other files. */
function htmlLinks(page: string): string[] {
    const html = read(`${page}index.html`);
    const single = [...html.matchAll(/ (?:href|src)="([^"]*)"/g)].map(([, address]) => address);
    const sets = [...html.matchAll(/ srcset="([^"]*)"/g)].flatMap(([, set]) => set.split(', '));
    return [...single, ...sets.map((candidate) => candidate.split(' ')[0])]
        .map((address) => new URL(decoded(address), root + page).href)
        .filter(isOfSite);
}

/** The text of a page, with what it says to a screen reader and without white space, which depends on the layout. */
function textOf(html: string): string {
    const body = html.replace(/<(script|style|svg)\b.*?<\/\1>/gs, '');
    const spoken = [...body.matchAll(/ (?:alt|aria-label)="([^"]*)"/g)].map(([, label]) => label);
    return withoutSpace(decoded([body.replace(tag, ''), ...spoken].join('\n')));
}

/** The sentences of the main part of a page that are longer than a label, without the listing. */
function htmlSentences(html: string): string[] {
    const [main] = /<main\b.*<\/main>/s.exec(html) ?? [''];
    return main.replace(/<(script|style|svg|pre)\b.*?<\/\1>/gs, '').split(tag)
        .flatMap((text) => decoded(text).trim().replace(/\s+/g, ' ').split(/(?<=[.:]) /))
        .filter((text) => text.split(' ').length > 3);
}

/** The headings of a page and the facts of its masthead, which can be shorter than a sentence. */
function htmlLabels(html: string): string[] {
    const [facts = ''] = /<ul class="facts\b.*?<\/ul>/s.exec(html) ?? [];
    return [...html.matchAll(/<h[1-3]\b.*?<\/h[1-3]>/gs), ...facts.matchAll(/<li\b.*?<\/li>/gs)]
        .flatMap(([element]) => element.split(tag))
        .map((text) => decoded(text).trim())
        .filter(Boolean);
}

/** What only a page says and not its text version: how to use the page, and what its drawing shows. */
const pageOnly: Record<string, string[]> = {
    '': [
        'the 1940s studio, and what does the job today.',
        'Each picture opens its own page.',
        'See how they work together',
        'Walk the floor plan',
    ],
    'floor-plan/': [
        'Pick a step to see which rooms are at work.',
        'The map stays with you',
        'and marks the room you are in',
        'Tap a room to go there.',
        'The red rooms run as a separate process.',
        'Start in room 1, Tape Machines',
        'one request per story',
        'at the same time',
        'Its own program (GPL-3.0)',
        'Solid lines carry the programme.',
        'Dashed lines bring in parts, or carry the logs out.',
        'The red lines take words to the studio to be voiced; the sound comes back the same way.',
    ],
    ...Object.fromEntries(desks.map(({ path }) => [path, [
        'Tap a letter to read about it.',
        'lettered pins match the picture and the margin of the slip.',
    ]])),
};

/** What only a text version says, because the page shows it by the place of a text. */
const labels: Record<string, string[]> = {
    'floor-plan/': ['Code', 'What arrives'],
    ...Object.fromEntries(desks.map(({ path }) => [path, ['File']])),
};

/** The sentences of a text version and the lines of its code, without its masthead and its lists of links. */
function markdownSentences(markdown: string): string[] {
    const body = markdown.slice(markdown.indexOf('\n---\n') + 5);
    const [before, code = '', after = ''] = body.split(/^```.*\n/m);
    const prose = `${before}\n${after}`
        .replace(/^- .*\]\(.*$/gm, '')
        .replace(/^(?:#+|-|\d+\.) /gm, '')
        .replace(/!?\[(.*?)\]\(.*?\)/g, '$1')
        .replace(/`([^`]*)`|\\(.)|\*/g, (_, inCode, escaped) => inCode ?? escaped ?? '');
    return [...prose.split(/[.:]?\n|[.:] /), ...code.split('\n')].filter(Boolean);
}

test('every page has a text version that its head and llms.txt name, and the reverse', () => {
    // Arrange
    const expected = pages.map((page) => `${root}${page}index.md`);

    // Act
    const texts = foldersWith('index.md');
    const named = inPages(/<link rel="alternate" type="text\/markdown" href="([^"]*)"/);
    const listed = markdownLinks(read('llms.txt')).sort();

    // Assert
    assert.deepEqual(texts, pages);
    assert.deepEqual(named, expected);
    assert.deepEqual(listed, expected.toSorted());
});

test('every page names its own address', () => {
    // Arrange
    const expected = pages.map((page) => `${root}${page}`);

    // Act
    const canonical = inPages(/<link rel="canonical" href="([^"]*)"/);
    const shared = inPages(/<meta property="og:url" content="([^"]*)"/);

    // Assert
    assert.deepEqual(canonical, expected);
    assert.deepEqual(shared, expected);
});

test('the exceptions belong to pages that exist', () => {
    // Act
    const unknown = Object.keys({ ...pageOnly, ...labels }).filter((page) => !pages.includes(page));

    // Assert
    assert.deepEqual(unknown, []);
});

test('no two pages have the same title or the same description', () => {
    // Arrange
    const patterns = [/<title>(.*?)<\/title>/, /<meta name="description" content="([^"]*)"/];

    // Act
    const different = patterns.map((pattern) => new Set(inPages(pattern)).size);

    // Assert
    assert.deepEqual(different, [pages.length, pages.length]);
});

for (const page of pages) {
    test(`the links, the pictures and the anchors of /${page} lead to what the site has`, () => {
        // Act
        const links = htmlLinks(page);

        // Assert
        assert.ok(links.length > 0);
        assert.deepEqual(links.filter((link) => !isBuilt(link)), []);
    });

    test(`the text version of /${page} has every sentence, heading and fact of the page`, () => {
        // Arrange
        const markdown = withoutSpace(read(`${page}index.md`).replace(/\\(.)/g, '$1'));
        const html = read(`${page}index.html`);

        // Act
        const sentences = htmlSentences(html);
        const labels = htmlLabels(html);

        // Assert
        assert.ok(sentences.length > 0);
        assert.ok(labels.length > 0);
        assert.deepEqual(
            new Set([...sentences, ...labels].filter((text) => !markdown.includes(withoutSpace(text)))),
            new Set(pageOnly[page]),
        );
    });

    test(`the text version of /${page} says only what the page says`, () => {
        // Arrange
        const pageText = textOf(read(`${page}index.html`));
        const pageLabels = labels[page] ?? [];

        // Act
        const sentences = markdownSentences(read(`${page}index.md`));

        // Assert
        assert.ok(sentences.length > 0);
        assert.deepEqual(
            sentences.filter((text) => !pageLabels.includes(text) && !pageText.includes(withoutSpace(text))),
            [],
        );
        assert.deepEqual(pageLabels.filter((label) => !sentences.includes(label)), []);
    });

    test(`the JSON-LD of /${page} says what the page says, and its addresses are in the site`, () => {
        // Arrange
        const html = read(`${page}index.html`);
        const [, json] = /<script type="application\/ld\+json">(.*?)<\/script>/s.exec(html) ?? [];
        const [, headline] = /<h1\b[^>]*>(.*?)<\/h1>/s.exec(html) ?? [];
        const [, description] = /<meta name="description" content="([^"]*)"/.exec(html) ?? [];
        const addresses: string[] = [];

        // Act
        const { '@graph': graph } = JSON.parse(json, (key, value) => {
            if (key !== '@context' && /^https?:/.test(value)) {
                addresses.push(value.replace(/#.*/, '')); // the part after `#` names a node of the graph
            }
            return value;
        });
        const content = graph.find((node: { encoding?: object }) => node.encoding);

        // Assert
        assert.equal(withoutSpace(content.headline ?? content.name), withoutSpace(decoded(headline.replace(tag, ''))));
        assert.equal(content.description, decoded(description));
        assert.ok(content.author.name);
        assert.equal(content.author.url, `https://github.com/${owner}`);
        assert.ok(addresses.includes(`${root}${page}`));
        assert.deepEqual(addresses.filter((address) => address !== content.author.url && !isBuilt(address)), []);
    });
}

for (const file of ['llms.txt', ...foldersWith('index.md').map((folder) => `${folder}index.md`)]) {
    test(`the links of ${file} to this site lead to files that exist`, () => {
        // Arrange
        const markdown = read(file);

        // Act
        const links = markdownLinks(markdown);

        // Assert
        assert.ok(links.length > 0);
        assert.deepEqual(links.filter((link) => !isBuilt(link)), []);
    });
}
