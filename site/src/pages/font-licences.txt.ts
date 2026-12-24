// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import jost from '../../node_modules/@fontsource-variable/jost/LICENSE?raw';
import courierPrime from '../../node_modules/@fontsource/courier-prime/LICENSE?raw';
import leagueGothic from '../../node_modules/@fontsource/league-gothic/LICENSE?raw';
import oldStandard from '../../node_modules/@fontsource/old-standard-tt/LICENSE?raw';
import playfairDisplay from '../../node_modules/@fontsource/playfair-display/LICENSE?raw';

// The font licence asks for its notice and its text with every copy of a font, and the site serves copies.
export const GET = (): Response =>
    new Response([courierPrime, jost, leagueGothic, oldStandard, playfairDisplay].join('\n\n'));
