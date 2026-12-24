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

export const [, owner, name] = parts;

/** The state of the radio that the site describes. Its tag has the same name in small letters. */
export const checkpoint = 'M3';

export const sourceUrl = `https://github.com/${owner}/${name}/tree/${checkpoint.toLowerCase()}`;
