// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { spawnSync } from 'node:child_process';

// GitHub Actions sets GITHUB_REPOSITORY; a local build reads the origin remote.
const address = process.env.GITHUB_REPOSITORY
    ?? spawnSync('git', ['config', '--get', 'remote.origin.url'], { encoding: 'utf8' }).stdout;

const parts = /([\w.-]+)\/([\w.-]+?)(?:\.git)?\s*$/.exec(address);
if (!parts) {
    throw new Error('The repository address has no owner and name. Set GITHUB_REPOSITORY to "owner/name".');
}

export const owner = parts[1].toLowerCase();
export const name = parts[2];

/** The tree that the site describes: the M3 tag. */
export const sourceUrl = `https://github.com/${parts[1]}/${name}/tree/m3`;
