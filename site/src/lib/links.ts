// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

/** The address of a page of this site, below the base path. */
export const pageUrl = (path: string): string => `${import.meta.env.BASE_URL}${path}`;
