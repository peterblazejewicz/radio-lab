# Speech host test fixtures

Hand-written for this repository. No third-party data.

- `tokens-subset.txt`: a token map in the `tokens.txt` line format (`<symbol> <id>`, the first line is the space symbol). It is hand-written and is not a copy of the model file: it lists only the symbols that the test phrases need, with ids numbered from 0 by hand. The ids have no meaning for the tests; only the set of symbols is checked. `θ` is left out on purpose, so a word with that phoneme fails the token-map rule.
- `replay/*.json`: recorded `speak` calls through A2A. Each file holds the request text part, the request metadata, the behaviour of the fake synthesiser, and the expected reply envelope.
