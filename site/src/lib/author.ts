// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import { owner } from './repository.ts';

/** The public GitHub profile of the account that holds the repository; the name is in no file of the repository. */
const getProfile = async (): Promise<{ name: string | null }> => {
    const { GITHUB_TOKEN } = process.env;
    const response = await fetch(`https://api.github.com/users/${owner}`, {
        headers: GITHUB_TOKEN ? { Authorization: `Bearer ${GITHUB_TOKEN}` } : {},
        signal: AbortSignal.timeout(5000),
    });
    if (!response.ok) {
        throw new Error(`GitHub answered ${response.status}.`);
    }
    return response.json();
};

const profile = await getProfile().catch((error: Error) => {
    const message = `The GitHub profile with the name of the author was not read: ${error.message}`;
    // The published site must have the name; a local build also works without a connection.
    if (process.env.CI) {
        throw new Error(message);
    }
    console.warn(`${message} The JSON-LD has the account name in its place.`);
    return { name: null };
});

export const author = {
    '@type': 'Person',
    name: profile.name ?? owner,
    alternateName: owner,
    url: `https://github.com/${owner}`,
};
