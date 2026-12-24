// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { defineConfig } from 'astro/config';
import { name, owner } from './src/lib/repository.ts';

export default defineConfig({
    site: `https://${owner}.github.io`,
    base: `/${name}`,
    trailingSlash: 'always',
});
