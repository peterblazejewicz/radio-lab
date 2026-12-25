// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import type { ImageMetadata } from 'astro';
import { getImage } from 'astro:assets';
import { twoDigits } from './desks.ts';

const pictures = import.meta.glob<ImageMetadata>('../assets/roles/*.webp', { import: 'default', eager: true });

/** The picture of a desk, by its number. */
export const pictureOf = (number: number): ImageMetadata => {
    const file = `assets/roles/${twoDigits(number)}.webp`;
    const picture = pictures[`../${file}`];
    if (!picture) {
        throw new Error(`The desk ${number} needs the picture src/${file}.`);
    }
    return picture;
};

/** The full address of a picture as a JPEG, because not every service that reads the metadata takes WebP. */
export const jpegUrl = async (image: ImageMetadata): Promise<string> =>
    new URL((await getImage({ src: image, format: 'jpeg' })).src, import.meta.env.SITE).href;
