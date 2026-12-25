// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { highlight, lineOf } from './listing.ts';

const code = 'int a = 1;\nint b = 2;\nreturn a;';
const file = 'a.listing.txt';

test('a match gives the number of its line, counted from 1', () => {
    // Arrange
    const match = 'int b';

    // Act
    const line = lineOf(code, match, file);

    // Assert
    assert.equal(line, 2);
});

test('a match that no line has is an error that names the text and the file', () => {
    // Arrange
    const match = 'int c';

    // Act
    const find = () => lineOf(code, match, file);

    // Assert
    assert.throws(find, /"int c" .* a\.listing\.txt/);
});

test('a match that more than one line has is an error that names the text and the file', () => {
    // Arrange
    const match = 'int';

    // Act
    const find = () => lineOf(code, match, file);

    // Assert
    assert.throws(find, /"int" .* a\.listing\.txt/);
});

/** The words of a kind in one highlighted line, without the white space around them. */
async function words(source: string, style: string | undefined): Promise<string[]> {
    const [line] = await highlight(source);
    return line.filter((span) => span.style === style).flatMap((span) => span.text.trim().split(/\s+/)).filter(Boolean);
}

test('keywords, word operators and method names are bold, symbols are not', async () => {
    // Arrange
    const source = 'public async Task Run() { if (x is not null && y == 1) await new Box().Open(); }';

    // Act
    const bold = await words(source, 'bold');

    // Assert
    assert.deepEqual(bold, ['public', 'async', 'Run', 'if', 'is', 'not', 'null', 'await', 'new', 'Open']);
});

test('numbers and strings are red', async () => {
    // Arrange
    const source = 'var x = Pick("feed", 403);';

    // Act
    const red = await words(source, 'red');

    // Assert
    assert.deepEqual(red, ['"feed"', '403']);
});

test('a comment is marked as one, its slashes included', async () => {
    // Arrange
    const source = 'x++; // stopped host';

    // Act
    const comment = await words(source, 'comment');

    // Assert
    assert.deepEqual(comment, ['//', 'stopped', 'host']);
});

test('the spans of a line give the line back, and each line is kept', async () => {
    // Arrange
    const source = 'a = b;\n\n    c();';

    // Act
    const lines = await highlight(source);

    // Assert
    assert.deepEqual(lines.map((line) => line.map((span) => span.text).join('')), source.split('\n'));
});
