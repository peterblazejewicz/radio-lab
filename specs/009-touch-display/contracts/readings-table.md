# Contract: closed table of readings (M8, FR-004)

`versions.rules` is 1 for this table. SC-005 has one test per row, written as a literal. Counts are of the present pool:
Internal lab measurement, 2026-12-26. That a row has no exception is a judgement on the language, not a measurement;
two models look at each
row once before the run over the pool (SC-005), a doubted row is removed or narrowed, and SC-003 checks a sample.

## The two classes

By the part-of-speech fields of the analyser's dictionary:

- **何 read alone**: the word 何 that is not part of a number with a counter. A word that the analyser gives as 何と or 何で
  is another word and not in this class.
- **A number with a counter**: one or more words tagged as numbers (数), and the noun directly after them. The analyser
  tags 何 as a number before a counter, so 何か月 and 何か国 are in this class. The row 何 before か means 何 read alone.
- **In neither class**: a number word that the analyser gives whole (十分, 一つ). It is one word, not a number and a
  noun; the analyser reads it and the judge checks it.

Digits carry no reading: after digits only the counter is a word. A numeral in kanji and its counter are one word, one
part. A word of the two classes without a row gets no reading: `held_back`.

## 何 alone (12 rows)

| Next word | Reading | Pool |
|---|---|---|
| です in any form | なん | 9 |
| auxiliary だ in any form except で | なん | 3 |
| の | なん | 10 |
| て | なん | 1 |
| でも | なん | 1 |
| を | なに | 5 |
| が | なに | 11 |
| か | なに | 20 |
| も | なに | 8 |
| an independent verb (動詞・自立) that does not start with つっ or つう | なに | 18 |
| これ | なに | 1 |
| none, or 。 ？ ? ！ | なに | 3 |

## Digits and a counter (16 rows)

| Counter | Number | Reading | Pool |
|---|---|---|---|
| 時 | any | じ | 5 |
| 時半 | any | じはん | 2 |
| 時間 | any | じかん | 2 |
| 秒 | any | びょう | 2 |
| 週間 | any | しゅうかん | 1 |
| 枚 | any | まい | 3 |
| 円 | any | えん | 1 |
| 度 | any | ど | 2 |
| 月 | 1 to 12 | がつ | 4 |
| 分 | last digit 0 (not the number 0), 1, 3, 4, 6, 8 | ぷん | 4 |
| 分 | last digit 2, 5, 7, 9 | ふん | 2 |
| 歳 | not 20 | さい | 7 |
| 人 | not 1, 2 | にん | 3 |
| 階 | last digit not 3 | かい | 1 |
| 杯 | 1 | ぱい | 1 |
| 日 | 4, 14, 24 | か | 1 |

Both rows of 分: only when the next word is neither の nor a noun (3分の1 and 7分咲き are read ぶ or ぶん).

## A numeral in kanji and its counter (9 rows)

| Word | Context | Reading | Pool |
|---|---|---|---|
| 一人 | next word is not a noun that starts with a kanji | ひとり | 5 |
| 二人 | the same | ふたり | 2 |
| 一回 | any | いっかい | 2 |
| 一杯 | any | いっぱい | 1 |
| 一週間 | any | いっしゅうかん | 1 |
| 一晩 | any | ひとばん | 1 |
| 一箱 | any | ひとはこ | 1 |
| 一度 | next: に | いちど | 1 |
| 三分 | next word is neither の nor a noun | さんぷん | 1 |

## 何 and a counter (7 rows)

| Word | Context | Reading | Pool |
|---|---|---|---|
| 何歳 | any | なんさい | 4 |
| 何冊 | any | なんさつ | 1 |
| 何年 | any | なんねん | 1 |
| 何日 | any | なんにち | 1 |
| 何センチ | any | なん over 何 | 1 |
| 何時 | next: ごろ or 頃; next: に, when the word after it does not start with な or も (何時になく is いつになく); or after 今 or いま | なんじ | 12 |
| 何人 | next: いる, いらっしゃる, くらい or ぐらい | なんにん | 5 |

Sum: 44 rows, 171 words of the pool; 15 words are held back.

## Held back on purpose

| Word | Why |
|---|---|
| 一日 | いちにち or ついたち |
| 何時 elsewhere | also a spelling of いつ |
| 何人 elsewhere | also なにじん |
| 何語, 何分 | なにご, なにぶん |
| 何 before に; before と or で as words of their own; before a form of つう | なにに or なんに; なにと or なんと; なんつう |
| 一人, 二人 before a noun in kanji | 二人組, 一人前 and others vary |
| 一度 elsewhere | also ひとたび |
| 20歳, 1日, 20日, 1人, 2人 | one reading over digit and counter, and digits carry none |
| every counter that the pool does not have | no case to check a row against |
