# Feed fixtures

`feed.rdf` is an RSS 1.0 (RDF) feed written by hand for the reader and `Select` tests. Every
title, lead, place and link is invented; no item comes from a real feed (AGENTS.md L.6, 10.5).
Links use the reserved `example` domain.

Items and what they test:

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
