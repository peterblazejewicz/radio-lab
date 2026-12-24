// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { tapeColumns, type TapeColumn } from './tape.ts';

// The test reads a tape with its own ITA2 table, so it does not repeat the encoder.
const letters = '∅ E LF A SP S I U CR D R J N F C K T Z L W H Y P Q O B G [FIGS] M X V [LTRS]'.split(' ');
const figures = '∅ 3 LF - SP \' 8 7 CR WRU 4 BEL , ! : ( 5 + ) 2 £ 6 0 1 9 ? & [FIGS] . / = [LTRS]'.split(' ');

function read(columns: TapeColumn[]): string {
    let shifted = false;
    return columns.map(({ bits }) => {
        const sign = (shifted ? figures : letters)[bits];
        if (bits === 27 || bits === 31) {
            shifted = bits === 27;
        }
        return sign === 'SP' ? ' ' : sign;
    }).join('');
}

const printed = (columns: TapeColumn[]): string => columns.map((column) => column.letter ?? '').join('');

/** Role, desk, file, then the tapes of the design: wide (desk and file) and phone (file). */
const roles: [number, string, string, string, string][] = [
    [1, 'TAPE MACHINES', 'FEEDSOURCESERVICE.CS',
        '∅∅CZZC∅L[LTRS]T∅∅∅[LTRS]TAPE MACHINES FEEDSOURCESERVICE[FIGS].[LTRS]CS∅∅∅∅∅∅',
        '∅∅CZZC∅L[LTRS]T∅∅∅[LTRS]FEEDSOURCESERVICE[FIGS].[LTRS]CS∅∅'],
    [2, 'COPYTASTER', 'SELECTEXECUTOR.CS',
        '∅∅CZZC∅BYYL∅∅∅[LTRS]COPYTASTER SELECTEXECUTOR[FIGS].[LTRS]CS∅∅∅∅∅∅∅∅∅∅∅',
        '∅∅CZZC∅BYYL∅∅∅[LTRS]SELECTEXECUTOR[FIGS].[LTRS]CS∅∅'],
    [3, 'SUB-EDITOR', 'WRITERAGENT.CS',
        '∅∅CZZC∅ZYYR∅∅∅[LTRS]SUB[FIGS]-[LTRS]EDITOR WRITERAGENT[FIGS].[LTRS]CS∅∅∅∅∅∅∅∅∅∅∅∅',
        '∅∅CZZC∅ZYYR∅∅∅[LTRS]WRITERAGENT[FIGS].[LTRS]CS∅∅∅'],
    [4, 'CHIEF SUB-EDITOR', 'RESTATEMENTGATE.CS',
        '∅∅CZZC∅U  [LTRS]∅∅∅[LTRS]CHIEF SUB[FIGS]-[LTRS]EDITOR RESTATEMENTGATE[FIGS].[LTRS]CS∅∅',
        '∅∅CZZC∅U  [LTRS]∅∅∅[LTRS]RESTATEMENTGATE[FIGS].[LTRS]CS∅∅'],
    [5, 'DUTY EDITOR', 'LASTGOODBULLETIN.CS',
        '∅∅CZZC∅QYYD∅∅∅[LTRS]DUTY EDITOR LASTGOODBULLETIN[FIGS].[LTRS]CS∅∅∅∅∅∅∅∅',
        '∅∅CZZC∅QYYD∅∅∅[LTRS]LASTGOODBULLETIN[FIGS].[LTRS]CS∅∅'],
    [6, 'ANNOUNCER', 'RUNNINGORDEREXECUTOR.CS',
        '∅∅CZZC∅CYYCR∅∅∅[LTRS]ANNOUNCER RUNNINGORDEREXECUTOR[FIGS].[LTRS]CS∅∅∅∅∅∅',
        '∅∅CZZC∅CYYCR∅∅∅[LTRS]RUNNINGORDEREXECUTOR[FIGS].[LTRS]CS∅∅'],
    [7, 'PRONUNCIATION UNIT', 'SPOKENFORM.CS',
        '∅∅CZZC∅EBSA∅∅∅[LTRS]PRONUNCIATION UNIT SPOKENFORM[FIGS].[LTRS]CS∅∅∅∅∅∅∅',
        '∅∅CZZC∅EBSA∅∅∅[LTRS]SPOKENFORM[FIGS].[LTRS]CS∅∅∅∅'],
    [8, 'GRAMOPHONE LIBRARY', 'PAIRSEXECUTOR.CS',
        '∅∅CZZC∅RYYR∅∅∅[LTRS]GRAMOPHONE LIBRARY PAIRSEXECUTOR[FIGS].[LTRS]CS∅∅∅∅',
        '∅∅CZZC∅RYYR∅∅∅[LTRS]PAIRSEXECUTOR[FIGS].[LTRS]CS∅∅'],
    [9, 'NEWSREADER', 'SPEECHAGENT.CS',
        '∅∅CZZC∅LFYYC∅∅∅[LTRS]NEWSREADER SPEECHAGENT[FIGS].[LTRS]CS∅∅∅∅∅∅∅∅∅∅∅∅∅∅',
        '∅∅CZZC∅LFYYC∅∅∅[LTRS]SPEECHAGENT[FIGS].[LTRS]CS∅∅∅'],
    [10, 'PROGRAMME ENGINEER', 'PLAYOUTSERVICE.CS',
        '∅∅L[LTRS]T∅CZZC∅∅∅[LTRS]PROGRAMME ENGINEER PLAYOUTSERVICE[FIGS].[LTRS]CS∅∅∅∅',
        '∅∅L[LTRS]T∅CZZC∅∅∅[LTRS]PLAYOUTSERVICE[FIGS].[LTRS]CS∅∅'],
    [11, 'AS-BROADCAST RECORD', 'ASRUNLOG.CS',
        '∅∅L[LTRS]T∅L[LTRS]T∅∅∅[LTRS]AS[FIGS]-[LTRS]BROADCAST RECORD ASRUNLOG[FIGS].[LTRS]CS∅∅∅∅∅∅∅∅',
        '∅∅L[LTRS]T∅L[LTRS]T∅∅∅[LTRS]ASRUNLOG[FIGS].[LTRS]CS∅∅∅∅∅∅∅∅'],
];

for (const [number, desk, file, wide, phone] of roles) {
    test(`the tape of role ${number} is punched as in the design`, () => {
        // Arrange
        const long = `${desk} ${file}`;

        // Act
        const wideTape = tapeColumns(number, long, 56);
        const phoneTape = tapeColumns(number, file, 34);

        // Assert
        assert.equal(read(wideTape), wide);
        assert.equal(read(phoneTape), phone);
        assert.equal(printed(wideTape), long.replaceAll(' ', ''));
        assert.equal(printed(phoneTape), file);
    });
}

test('a letter is printed above the column that punches it', () => {
    // Arrange
    const text = 'A.B';

    // Act
    const columns = tapeColumns(2, text, 0);

    // Assert
    const lettered = columns.flatMap((column, index) => column.letter ? [`${index}:${column.letter}`] : []);
    assert.deepEqual(lettered, ['15:A', '17:.', '19:B']);
});

test('a text longer than the minimum still ends in two blank columns', () => {
    // Arrange
    const text = 'ABC';

    // Act
    const columns = tapeColumns(2, text, 1);

    // Assert
    assert.equal(read(columns).slice(-5), 'ABC∅∅');
});

test('a character that the code does not have is an error', () => {
    // Arrange
    const text = 'A_B';

    // Act
    const punch = () => tapeColumns(2, text, 0);

    // Assert
    assert.throws(punch, /"_"/);
});
