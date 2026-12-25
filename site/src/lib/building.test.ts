// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { edgesOf, gridArea, percent } from './building.ts';

// The second column of rooms, from line 3 to line 5 of the rows.
const room = { column: 2, rows: [3, 5] as [number, number] };

test('the edges of a room are the sums of the columns and the rows before it', () => {
    // Act
    const edges = edgesOf(room);

    // Assert
    assert.deepEqual(edges, { left: 340, x: 460, right: 580, top: 112, bottom: 472 });
});

test('a room stands one line lower in the grid, whose first row holds the boxes above the building', () => {
    // Act
    const area = gridArea(room);

    // Assert
    assert.equal(area, '4 / 4 / 6');
});

test('a place is a part of the width of all columns', () => {
    // Act
    const middle = percent(760);

    // Assert
    assert.equal(middle, '50%');
});
