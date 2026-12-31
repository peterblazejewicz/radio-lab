// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

// Shows the states of the personas in the page that the director has written, and says when they are old.

import { watchNewsroom } from "./source.js";

const connection = document.getElementById("connection");
const oldMarks = document.querySelectorAll("[data-old]");
const localTime = new Intl.DateTimeFormat("en", {
    timeZone: document.getElementById("newsroom").getAttribute("data-time-zone"),
    hourCycle: "h23",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
});

watchNewsroom(
    (personas) => {
        for (const persona of personas) {
            document.getElementById(`${persona.id}-state`).textContent = persona.state;
            document.getElementById(`${persona.id}-started`).textContent = persona.started_at === null ? "not yet" : format(persona.started_at);
            document.getElementById(`${persona.id}-count`).textContent = persona.count;
            document.getElementById(`${persona.id}-block`).textContent = persona.block === "" ? "" : ` Block: ${nameOf(persona.block)}.`;
        }

        showConnection("Connected.", false);
    },
    (allPlacesTaken) => showConnection(allPlacesTaken ? "All places are taken." : "Connection lost. The states are old. The page connects again by itself.", true));

function showConnection(text, old) {
    // A screen reader reads the line out each time it is written, so it is written only when it changes.
    if (connection.textContent !== text) {
        connection.textContent = text;
        oldMarks.forEach((mark) => {
            mark.hidden = !old;
        });
    }
}

/** The local time of the programme in the form of the other times on the pages of the director, whatever the language of the browser. */
function format(instant) {
    const parts = Object.fromEntries(localTime.formatToParts(new Date(instant)).map((part) => [part.type, part.value]));
    return `${parts.year}-${parts.month}-${parts.day} ${parts.hour}:${parts.minute}`;
}

/** What names a block: its planned start, which the id has as local time, in the same form; the id of a development run has no start. */
function nameOf(block) {
    const [day, start] = block.split("T");
    return start === undefined ? "development run" : `${day} ${start.slice(0, 2)}:${start.slice(2)}`;
}
