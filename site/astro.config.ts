// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { defineConfig, fontProviders } from 'astro/config';
import { name, owner } from './src/lib/repository.ts';

// The fonts come from the installed Fontsource packages, so a build needs no font server.
const provider = fontProviders.npm({ remote: false });

export default defineConfig({
    site: `https://${owner.toLowerCase()}.github.io`,
    base: `/${name}`,
    trailingSlash: 'always',
    // The default drops line breaks between elements, and with them the space between two words.
    compressHTML: true,
    // Astro adds a fallback of the same size to each font, so that the text does not move when the font arrives.
    fonts: [
        {
            provider,
            name: 'Playfair Display',
            cssVariable: '--masthead',
            weights: [900],
            styles: ['normal'],
            fallbacks: ['Didot', 'Georgia', 'serif'],
        },
        {
            provider,
            name: 'League Gothic',
            cssVariable: '--headline',
            styles: ['normal'],
            fallbacks: ['Bebas Neue', 'Impact', 'Arial Narrow', 'sans-serif'],
        },
        {
            provider,
            name: 'Jost Variable',
            cssVariable: '--sans',
            weights: ['100 900'],
            styles: ['normal'],
            fallbacks: ['Futura', 'Century Gothic', 'sans-serif'],
        },
        {
            provider,
            name: 'Old Standard TT',
            cssVariable: '--serif',
            weights: [400, 700],
            fallbacks: ['Georgia', 'Times New Roman', 'serif'],
        },
        {
            provider,
            name: 'Courier Prime',
            cssVariable: '--mono',
            weights: [400, 700],
            styles: ['normal'],
            fallbacks: ['Courier New', 'monospace'],
        },
    ],
});
