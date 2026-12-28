# Headline fixtures

`headlines.json` is the evaluation set of the translation gate (`HeadlineEvaluationTests`). It is written by
hand: every headline, answer and personal name is invented, and no headline comes from a real feed (AGENTS.md
L.6, 10.5). Only the public places and organisations are real; what the headlines say of them is invented.
The answers stand for the recorded texts of two models, with the errors that the gate must find.

| Field | Meaning |
|---|---|
| `covers` | the check, the number form or the number word that the item is for; `man`, `oku` and `cho` are 万, 億 and 兆; `first` is the word for 初, which the gate does not read as a number; `longer_row` is a longer row of the name table that wins over a shorter one |
| `headline` | the Japanese headline, unique in the file |
| `first`, `second` | the answers of the two models, never equal |
| `expected` | `first` or `second`, the text that airs, or `drop:<rule>` |
