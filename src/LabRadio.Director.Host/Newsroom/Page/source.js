// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

// Gets the states of the personas from the stream of the director. The page knows this file only through watchNewsroom, so another
// source of the states can take its place.

const streamAddress = "/newsroom";
const signInAddress = "/page/sign-in";

// The stream repeats the states every 10 s, so a longer silence means that the connection is gone, also when nothing says so.
const longestSilence = 30_000;
const retryDelay = 5_000;

/**
 * Follows the states until the page is left, and connects again by itself after each loss.
 * @param {(personas: object[]) => void} onStates Gets the states of all personas, first the present ones and then each change.
 * @param {(allPlacesTaken: boolean) => void} onLost Is told of each loss and of each try that fails, and whether it failed because all
 * places of the stream are taken; the states that the page has are old from then on.
 */
export function watchNewsroom(onStates, onLost) {
    connect();

    async function connect() {
        const request = new AbortController();
        let allPlacesTaken = false;
        let silence;
        const restartSilence = () => {
            clearTimeout(silence);
            silence = setTimeout(() => request.abort(), longestSilence);
        };

        restartSilence();
        try {
            // An EventSource cannot send a POST, so the events are read from the body of the answer.
            const response = await fetch(streamAddress, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: "{}",
                signal: request.signal,
            });
            if (response.status === 401) {
                location.assign(signInAddress);
                return;
            }

            allPlacesTaken = response.status === 429;
            if (response.ok) {
                for await (const event of eventsOf(response.body)) {
                    restartSilence();
                    if (event.type === "STATE_SNAPSHOT") {
                        onStates(event.snapshot.personas);
                    } else if (event.type === "RUN_ERROR") {
                        break;
                    }
                }
            }
        } catch (error) {
            // No answer, a broken connection, a request ended after a silence, an event that is no JSON and a failure of onStates: each is
            // the loss below. The console says which one, because a failure of onStates comes again with every try.
            console.error(error);
        } finally {
            clearTimeout(silence);
            request.abort();
        }

        onLost(allPlacesTaken);
        setTimeout(connect, retryDelay);
    }
}

/** Reads server-sent events: each ends with an empty line, and a part of the body can end anywhere, also inside a character or a line end. */
async function* eventsOf(body) {
    const reader = body.getReader();
    const decoder = new TextDecoder();
    let text = "";
    for (;;) {
        const { done, value } = await reader.read();
        if (done) {
            return;
        }

        text += decoder.decode(value, { stream: true });
        const events = text.split(/\r\n\r\n|\n\n|\r\r/);
        text = events.pop();
        for (const event of events) {
            const data = event.split(/[\r\n]+/).filter((line) => line.startsWith("data:")).map((line) => line.slice("data:".length));
            if (data.length > 0) {
                yield JSON.parse(data.join("\n"));
            }
        }
    }
}
