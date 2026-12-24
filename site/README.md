# Radio-Lab Bulletin site

A static Astro site for GitHub Pages that presents the roles of the radio's newsroom.

## Commands

Run them in `site/`, with Node 24 or later.

| Command | Does |
|---|---|
| `npm ci` | installs the locked packages |
| `npm run dev` | starts the development server |
| `npm run check` | type-checks the sources |
| `npm test` | runs the tests |
| `npm run build` | writes the site to `dist/` |

## Content

- `src/content/roles/`: one YAML file and one `.listing.txt` file per role. Each ledger entry finds its line by `match`,
  a text that must occur in exactly one line of the listing.
- `src/assets/roles/`: the pictures.

## Layout

One page per route. Role pages have a tablet layout from 740 px and a wide layout from 1440 px.

## Address and links

- `astro.config.ts` takes the repository address from `GITHUB_REPOSITORY` (`owner/name`) or, without it, from the
  `origin` remote.
- Source links point at the `m3` tag, the tree that the site describes.

## Audio

There is no player until there is a recording. The podcast is never re-hosted.

## Publishing

`.github/workflows/pages.yml` builds and deploys from `main`. One step is manual, once: on GitHub, set
Settings, Pages, Source to "GitHub Actions".
