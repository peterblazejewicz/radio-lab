# Radio-Lab Bulletin site

A static Astro site for GitHub Pages that presents the roles of the radio's newsroom.

## Commands

Run them in `site/`, with Node 24 or later.

| Command | Does |
|---|---|
| `npm ci` | installs the locked packages |
| `npm run dev` | starts the development server |
| `npm run check` | type-checks the sources |
| `npm test` | tests the code in `src/lib/` |
| `npm run build` | writes the site to `dist/` |
| `npm run test:site` | tests the built site in `dist/`; needs `npm run build` first |

## Content

- `src/lib/desks.ts`: the desks in running order, with their names and addresses.
- `src/content/roles/`: one YAML file and one `.listing.txt` file per role. A ledger entry has either `match`, a text
  that must occur in exactly one line of the listing, or `note`, the words that stand in place of a line number. It has
  a `pin` (`spot` and `label`, in percent of the picture) only if the picture shows it.
  A line of a listing has at most 90 characters, so that it fits from the tablet width on; the build checks it.
  A listing is condensed from the files that `listing.files` names; the page says so.
  The listings of roles 07 and 09 are excerpts of the speech agent host and keep its licence, GPL-3.0-or-later.
- `src/lib/front-page.ts`: the texts of the front page. The notes of its picture have a `pin` too. A label that only one
  component shows stands in that component.
- `src/lib/floor-plan.ts`: the texts and the places of the rooms, and the steps of the day. `src/lib/building.ts` holds
  the measures that the rooms and the arrows share, `src/lib/drawing.ts` the arrows and their words.
- `src/assets/roles/`, `src/assets/then-now/`: the pictures. The number of a desk is the name of its picture.
- `src/pages/font-licences.txt.ts`: the licences of the fonts, served as `/font-licences.txt` because the fonts are.

### Add a role

1. Add the desk to `src/lib/desks.ts`. From here on the build stops and names what is missing in steps 2 to 4.
2. Add `<id>.yaml` and `<id>.listing.txt` to `src/content/roles/`; the id starts with the number of the desk.
3. Add the picture `<number>.webp`, a square of 720 px, to `src/assets/roles/`.
4. Add the crop of its card to `src/components/RoleCards.astro`.
5. Add its room to `src/lib/floor-plan.ts`. The build does not ask for it.
6. Correct the texts that count the roles: search `src/` for "eleven" and "ten desks".

### Add a page

1. Describe the page in `src/lib/pages.ts` and add it to `getPages` there.
2. Add `src/pages/<name>.astro`. The layout `Bulletin` takes the description as its `page`.
3. Add its text version, `src/pages/<name>/index.md.ts`.
4. Link to it, for example from the navigation in `src/components/Masthead.astro`.

`npm run test:site` fails until steps 1 to 3 are done.

### Move a room

Change `column` and `rows` of the room in `src/lib/floor-plan.ts`; the rows are the numbered lines in
`src/lib/building.ts`, where you can also change their heights. The map, the arrows and their words follow, because
`src/lib/drawing.ts` measures them from the edges of the rooms. Then look at the page at 1280 px and 1600 px: an arrow
between two rooms that no longer stand side by side needs a new path in `src/lib/drawing.ts`.

## Layout

| Size | From | Styles ask |
|---|---|---|
| phone | the narrowest screen | nothing, this is the default |
| tablet | 740 px | `@media (width >= 740px)` |
| wide | 1280 px (front page, floor plan) or 1440 px (role pages) | `@container frame (width >= 1100px)` |

"Below wide" means phone and tablet. A page gives its first wide width to the layout as `wideFrom`; the container
`frame` passes 1100 px only from that width on. The `sizes` of the pictures cannot ask a container, so they repeat
these widths.

The site needs Chrome or Edge 120, Firefox 119, or Safari 17.4, because of CSS nesting, `ariaPressed` and
`checkVisibility`. What needs a newer browser may only add to a page that also works without it, as the slide from
page to page, `text-wrap: balance`, `reading-flow`, `round()` and `scrollend` do. The versions are from MDN's browser
compatibility data.

Reading text is in `rem`, so it follows the font size that a reader sets in the browser. Headlines and text that must
fit a picture, a drawing or a line stay in px.

## Metadata and text versions

- `src/lib/pages.ts` describes all pages: address, titles, description and picture. The head, the JSON-LD
  (`src/components/JsonLd.astro`), the first lines of the text versions and `llms.txt` come from it.
- Each page has a text version for AI agents: `index.md` beside its `index.html`, linked from the head and from the
  footer. The files `index.md.ts` in `src/pages/` write it from the same data as the page. `llms.txt` lists all of
  them, in the format of [llmstxt.org](https://llmstxt.org).
- The author in the JSON-LD is the GitHub account that holds the repository. The build reads the name from its public
  profile (`src/lib/author.ts`), so that no file here holds it. The request also works without `GITHUB_TOKEN`; with it
  GitHub allows more of them. If it fails, a local build uses the account name, and a build with `CI` set stops.
- `tests/site.test.ts` checks the built site: the links, the pictures and the anchors lead to what is there, the JSON-LD
  agrees with the page, and a text version has every sentence, heading and fact of its page and adds none. What only
  one of them says, such as a hint on how to use the page, stands in `pageOnly` or `labels` there, under the path of
  the page. No test runs the scripts of the pages.

## Address and links

- `src/lib/repository.ts` takes the repository address from `GITHUB_REPOSITORY` (`owner/name`) or, without it, from the
  `origin` remote. The address of the site follows from it, so the build and `npm run test:site` need the same value.
- The site describes the radio at the checkpoint in `src/lib/repository.ts`; source links point at its tag. Some texts
  name milestones too: when you change the checkpoint, search `src/` for `M` and a digit.

## Audio

There is no player until there is a recording. The podcast is never re-hosted.

## Publishing

`.github/workflows/pages.yml` builds and deploys from `main`. One step is manual, once: on GitHub, set
Settings, Pages, Source to "GitHub Actions".
