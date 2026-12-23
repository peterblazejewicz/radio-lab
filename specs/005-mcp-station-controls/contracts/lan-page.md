# Contract: LAN page routes and markup (M4)

One origin, the director host (FR-017). Routes, their credential and their replies
(research.md R10–R12). The control token opens none of them; the cookie opens nothing else.

| Route | Credential | Replies |
|---|---|---|
| `GET /page/sign-in` | none | 200 sign-in form (no secret) |
| `POST /page/sign-in` | none; body `application/x-www-form-urlencoded`, field `token` | 303 to `/page` with `Set-Cookie`; 401 form "Sign-in failed." (wrong or missing token, a token in the query only); 429 the same form over the rate limit |
| `GET /page` | sign-in cookie | 200 page; 302 to `/page/sign-in` without a valid cookie (the framework's `?ReturnUrl=%2Fpage` query is kept; sign-in always answers 303 to `/page`) |
| `GET /page/audio/{key}` | sign-in cookie | 200 `audio/wav` (range requests allowed); 401 without a valid cookie; 404 for any key that is not a speech or Tatoeba entry of the current programme, or whose file is missing |

## Cookie (FR-018, FR-020)

`Set-Cookie: <name>=<encrypted ticket>; expires=<sign-in + CookieLifetime>; path=/; samesite=strict; httponly`
with no `secure`. The ticket holds one claim, the base64 SHA-256 of the LAN page token, checked in
fixed time on each request; a changed token refuses every earlier cookie. No sign-out route, no
token or signed value in any URL.

## Headers on every reply of `/page` and `/page/sign-in` (FR-024)

```text
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; media-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'
X-Content-Type-Options: nosniff
Referrer-Policy: no-referrer
```

Audio replies carry `X-Content-Type-Options: nosniff`.

## Markup (FR-021 to FR-025)

Server-rendered HTML5, UTF-8, `lang="en"`; Japanese text in `lang="ja"` spans. No script, no inline
style. Every text value is HTML-encoded. Only an absolute `https` URL is an `<a>`; any other link
value is text. Tests read the `data-` attributes, which are part of this contract.

| Element | Attributes | Content |
|---|---|---|
| `<main>` | `data-state` = `current`, `before_first_programme`, `skipped_day`, `next_programme` or `in_preparation` | the page |
| `<p>` | `data-slot` | the UTC slot time (`next_programme`, `in_preparation`) |
| `<p>` | `data-skip-reason` | the reason (`skipped_day`) |
| `<h1>` | `data-programme-id` | the `programme_id`; plus "development run" when `development` |
| `<section>` | `data-unit` = unit number, `data-kind` = `ident`, `news`, `pairs`, `podcast`, `sign_off` | one unit, in running-order order |
| `<p>` | `data-entry` = entry index | an entry's display text |
| `<div>` | `data-pair` = pair id | `<p lang="ja">` Japanese, `<p>` English, `<p data-credit>` the Tatoeba credit line |
| `<p>` | `data-fallback` | "Earlier bulletin" (news fallback) |
| `<p>` | `data-omitted` = segment kind | the omitted segment, named |
| `<p>` | `data-room-speaker-only` | in the podcast unit: show title, episode title, credit, publisher link |
| `<audio>` | `controls`, `preload="none"`, `src="/page/audio/<audio_key>"` | one per speech or Tatoeba entry; none in the podcast unit |
| `<footer>` | `data-credits` | the feed source name, the podcast credit, the Tatoeba lines, the Kokoro line |

The Kokoro line is fixed text: "English voice: Kokoro, a synthetic voice,
https://huggingface.co/hexgrad/Kokoro-82M, Apache-2.0".
