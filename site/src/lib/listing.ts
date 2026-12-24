// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { codeToTokens, type ThemeRegistration } from 'shiki';

/** The number, counted from 1, of the only line of the code that contains the match. An error names the file. */
export function lineOf(code: string, match: string, file: string): number {
    const found = code.split('\n').flatMap((line, index) => line.includes(match) ? [index + 1] : []);
    if (found.length !== 1) {
        throw new Error(`"${match}" must be in one line of ${file}, but is in ${found.length}.`);
    }
    return found[0];
}

export interface Span {
    text: string;
    style?: 'bold' | 'red' | 'comment';
}

// The colours only tell the kinds apart; the page styles the kinds itself.
const ink = '#1A1814';
const red = '#A3271C';
const grey = '#5E584C';

/** The bit for bold in the `fontStyle` of a Shiki token. */
const bold = 2;

const theme: ThemeRegistration = {
    name: 'slip',
    type: 'light',
    colors: { 'editor.foreground': ink, 'editor.background': '#EADDBD' },
    tokenColors: [
        { scope: ['keyword', 'storage', 'constant.language', 'entity.name.function'], settings: { fontStyle: 'bold' } },
        // Symbols stay plain; the operators that are words (await, new, is, not) do not.
        { scope: ['keyword.operator'], settings: { fontStyle: '' } },
        { scope: ['keyword.operator.expression'], settings: { fontStyle: 'bold' } },
        { scope: ['string', 'constant.numeric'], settings: { foreground: red } },
        { scope: ['comment'], settings: { foreground: grey, fontStyle: 'italic' } },
    ],
};

/** The C# code as lines of spans. */
export async function highlight(code: string): Promise<Span[][]> {
    const { tokens } = await codeToTokens(code, { lang: 'csharp', theme });
    return tokens.map((line) => line.map(({ content, color, fontStyle = 0 }) => {
        const colour = color?.toUpperCase();
        const style = colour === red ? 'red' : colour === grey ? 'comment' : fontStyle & bold ? 'bold' : undefined;
        return { text: content, style };
    }));
}
