# Tatoeba export fixtures

The five files here are written by hand for the import tests. They follow the column layout of the
official Tatoeba downloads page (tab-separated, one record per line, no header), but every id, text
and name is invented: no Tatoeba sentence, recording or contributor is in them (AGENTS.md L.6, 6.4).
Japanese texts are kana placeholders, English texts are `Placeholder sentence <n>.`, the one
contributor is `<contributor>`, and ids start at `9000001` (Japanese), `9100001` (English) and
`9200001` (audio).

| File | Columns |
|---|---|
| `jpn_sentences.tsv`, `eng_sentences.tsv` | sentence id, language, text |
| `jpn-eng_links.tsv` | two sentence ids |
| `sentences_with_audio.csv` | sentence id, audio id, contributor, licence, attribution URL (empty) |
| `sentences_CC0.csv` | sentence id, language, text, date last modified |

Cases:

| Japanese id | Case |
|---|---|
| 9000001 | CC BY 4.0 recording, linked: a pair |
| 9000002 | CC BY-NC 4.0 recording; two English links (9100003 listed first): the lowest, 9100002 |
| 9000003 | empty licence: excluded |
| 9000004 | another licence (CC BY-ND 4.0): excluded |
| 9000005 | empty contributor: excluded |
| 9000006 | two recordings (9200007 listed first): the lowest, 9200006 |
| 9000007 | no link: excluded |
| 9000008 | link with the English id in the first column |
| 9000009 | 21 code points as written (one kana decomposed), 20 after NFC: kept |
| 9000010 | 21 code points: excluded |
| 9000011 | both sentences in the CC0 file: `CC0 1.0` |
| 9000012 | only the Japanese sentence in the CC0 file: `CC BY 2.0 FR` |
| 9000013 | no recording: excluded |

Each file has one line with the wrong column count; `jpn_sentences.tsv` also has a line with an
empty text, a byte order mark and CRLF line ends (kept by `.gitattributes`).
