// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

/** The address of a page of this site, below the base path. */
export const pageUrl = (path: string): string => `${import.meta.env.BASE_URL}${path}`;

/** The full address of a page or a file of this site, for readers that come from outside. */
export const fullUrl = (path: string): string => new URL(pageUrl(path), import.meta.env.SITE).href;

/** The full address of the text version of a page. */
export const textUrl = (path: string): string => fullUrl(`${path}index.md`);
