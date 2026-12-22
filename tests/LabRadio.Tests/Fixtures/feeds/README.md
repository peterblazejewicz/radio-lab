# Feed fixtures

Every file in this folder is written by hand. Every title, lead, place, link, episode and
enclosure is invented; no item or episode comes from a real feed (AGENTS.md L.6, 10.5). Links
and enclosures use the reserved `example` domain. No audio file is committed: the tests generate
their audio.

| File | Format | Shape it follows |
|---|---|---|
| `feed.rdf` | RSS 1.0 (RDF) | the Mainichi English feed |
| `nippon.xml` | RSS 2.0 | the nippon.com English feed |
| `podcast.xml` | RSS 2.0 with the iTunes namespace | the NHK podcast feed |

## `feed.rdf`

The reader and `Select` tests use it. Items and what they test:

| Item | Case |
|---|---|
| 001 | own item with an own dateline; white space to collapse in the title and the lead |
| 002 | wire dateline (`(Kyodo)` in the lead dateline) |
| 003 | wire title credit (`(AP)` in the title) |
| 004 | the feed's own bracketed credit (`(Mainichi)`) |
| 005 | another bracketed credit (not the feed's own, not on the wire list) |
| 006 | no `dc:date` |
| 007 (two items) | links that differ only in host case and fragment: one `item_id` |
| 008 | empty lead; a `dc:date` that does not parse |
| 009 | no title: skipped |
| (no id) | neither `rdf:about` nor `link`: skipped |
| 011 | `rdf:about` differs from `link`: `rdf:about` is the `item_id` |

The channel has a `syn` period of 60 min (`hourly`, frequency 1) and no `ttl`.

## `nippon.xml`

Three items, each with a title, a description, a link, a `guid` equal to the link and a
`pubDate` with a `+0900` offset. The first item has white space to collapse in the title and the
description; the second has markup in a CDATA description, which the reader keeps as text. The
channel has no `ttl` and no `syn` period.

## `podcast.xml`

One episode: a title and a description with white space to collapse, a `pubDate` with a `+0900`
offset, an `audio/mpeg` enclosure on the enclosure host `media.example` with a `length`, a `guid`
that is not the enclosure URL, and an `itunes:duration` of `12:34` (754 s). The channel has no
`ttl` and no `syn` period.
