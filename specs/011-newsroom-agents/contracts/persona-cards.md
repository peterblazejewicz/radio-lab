# Contract: persona cards (M10)

One JSON file for each of the personas 1 to 15: `src/LabRadio.Shared/Personas/Cards/<id>.json`, UTF-8, snake_case, embedded
in `LabRadio.Shared`. Readers: the three hosts, the page of the director, the two test projects and, after the milestone, the
site, which reads the files from the repository. Apache-2.0, also the cards of the speech personas. In product code a
period name stands only in these files (FR-030).

## Fields

| Field | Type | Rules |
|---|---|---|
| `id` | text | one of the ids below; equal to the file name |
| `number` | 1 to 15 | the number of the persona in the grounding; belongs to the `id` as below |
| `name` | text | the name of the persona in the grounding |
| `responsibility` | text | one sentence |
| `kind` | `llm`, `tool`, `mechanical` | as in the role map |
| `hosts` | list, ≥ 1 | `director`, `writer`, `translator`, `speech`; `translator` is the second instance of the writer host |
| `skills` | list, ≥ 1 | see below |
| `limits` | list, ≥ 1 | see below |

Skill:

| Field | Type | Rules |
|---|---|---|
| `name` | text | snake_case, unique over all cards; `write`, `translate` or `speak` for the skill of that operation |
| `description` | text | what it does; also the text of the skill on the agent card |
| `component` | text | the name of the class that does it, in the product code of one of the `hosts` |
| `callable` | true or false | true only for `write`, `translate` and `speak` |

Limit:

| Field | Type | Rules |
|---|---|---|
| `text` | text | one limit |
| `mark` | `period`, `project` | as in the grounding |
| `source` | text or null | required for `period`: the short source with its page, as in the grounding; null for `project` |
| `enforced` | true or false | false: no code enforces the limit. The page then says so in words |

Every field is required; `source` can be null, but it must be there. Unknown fields are ignored. No text holds a machine
value, an address or a fact about the lab: the site publishes them.

## Personas, skills and components

| `number` | `id` | `kind` | `hosts` | Skill → component |
|---|---|---|---|---|
| 1 | `feed_intake` | mechanical | director | `read_feeds` → `FetchEtiquette` |
| 2 | `item_filter` | mechanical | director | `filter_items` → `ItemFilter` (new) |
| 3 | `news_writing` | llm | writer | `write` → `WriterService` |
| 4 | `bulletin` | mechanical | director | `build_bulletin` → `NewsExecutor`; `check_text` → `RestatementGate` |
| 5 | `story_choice` | mechanical | director | `choose_stories` → `StoryChoice` (new); `last_good_bulletin` → `LastGoodBulletinExecutor` |
| 6 | `continuity` | mechanical | director | `build_running_order` → `RunningOrderExecutor` |
| 7 | `pronunciation` | mechanical | speech | `check_phonemes` → `WordCheck` |
| 8 | `recordings` | mechanical | director | `choose_pairs` → `PairsExecutor`; `download_episode` → `EnclosureDownload`; `keep_archive` → `EpisodeArchive`; `fill_stock` → `EpisodeStock` |
| 9 | `voice` | tool | speech | `speak` → `SpeechAgent` |
| 10 | `playout` | mechanical | director | `play_programme` → `PlayoutService` |
| 11 | `as_run_record` | mechanical | director | `record_as_run` → `AsRunLog` |
| 12 | `japanese_headlines` | mechanical | director | `read_japanese_headlines` → `JapaneseHeadlines` (new) |
| 13 | `translation` | llm | writer, translator | `translate` → `WriterService` |
| 14 | `translation_check` | mechanical | director | `check_translation` → `TranslationGate` |
| 15 | `podcast_choice` | mechanical | director | `choose_episode` → `EpisodeChoice` |

The card of `pronunciation` has the limit "No code confirms the reading of a name", mark `project`, `enforced` false.

## Checks

| Fault (FR-005) | Found by | Stops a host |
|---|---|---|
| a card is missing | the loader | yes |
| a second card for one persona (`id` or `number`) | the loader | yes |
| a field is missing or not valid | the loader | yes |
| a card has no skill | the loader | yes |
| a limit has no mark | the loader | yes |
| the component of a skill does not exist | the skill check, a test | no |
| a skill has no test | the skill check, a test | no |

- Each host loads all 15 cards at its start, before it serves. A fault ends it with exit code 78
  (`ExitCodes.ConfigurationError`) and one line that names each faulty card and field.
- **Skill check.** A test that runs a component carries an attribute with the skill name and the type of the component. The
  check fails, with card and skill, when no type of that name is in a host of the card, when no such test exists, when its
  type is another one, or when the test is skipped. That the test really runs the component is a point of the phase review.
- The cards with the host `speech` are checked in `tests/LabRadio.Speech.Host.Tests`, all others in `tests/LabRadio.Tests`.

## Agent cards of the hosts (FR-007)

The skills of an agent card are the callable skills of the cards that name the host: id and name from `name`, description
from `description`.

| Host | Skills |
|---|---|
| writer host, role `writer` | `write`, `translate` |
| writer host, role `translator` | `translate` |
| speech host | `speak` |

They must equal the operations that the host serves, else the start ends with exit code 78. Name, version, interface, tags
and media types of the agent cards do not change; neither do operations, envelopes and replies.
