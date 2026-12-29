# Bug Assessment: a good episode is lost because the decoder does not know its part file

- **Slug**: part-file-not-decoded
- **Created**: 2026-12-28
- **Source**: test runs of new shows on the director board (T099)
- **Verdict**: valid
- **Severity**: high

## Report (verbatim or summarized)

> Test runs of Miku Real Japanese and Sumo Kaboom: news and pairs air, the podcast does not.

## Symptom

Each run downloads two whole episodes, logs `<url-hash>.part cannot be opened for decoding` and `Episode lost: ..., unreadable`, and
omits the podcast, `episode_unreadable`. An episode is requested at most once, so each one is lost for good, and the two downloads of
the programme are used up. Expected: the episode plays.

## Reproduction

`sf_open` of libsndfile 1.2.2 on the director board, on the first 3 MB of each file (14 MB for one with a large cover picture):

| File | Zeros between tag and first frame | Name ends in `.part` | Name ends in `.mp3` |
|---|---|---|---|
| Miku Real Japanese, one lost episode | 10 | not recognised | decoded |
| the same without the zeros, or with a tag size that covers them | 0 | decoded | decoded |
| Sumo Kaboom, newest | 10 | not recognised | decoded |
| Sumo Kaboom, oldest; newest and oldest of 4 other shows | 0 | decoded | decoded |

## Suspected Code Paths

- `src/LabRadio.Director.Host/Storage/StateRootPaths.cs` (`EpisodePart`): the part file ends in `.part`.
- `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs` (`StoreAsync`): measures the part file before the commit renames it.

## Root Cause Hypothesis

Some encoders write 10 zeros after the ID3 tag that its size does not count. libsndfile finds no known bytes there and goes by the end
of the file name; `.part` says nothing to it. Confidence: high (reproduced, and gone with the other name).

## Proposed Remediation

**Preferred**: name the part file `<url-hash>.part.mp3`. The sweep at start-up, the archive and the test copy of a state root tell it
from an episode file by that end.

**Not chosen**: measure after the commit (a file without a record would be on disk during the decode, and the archive removes such
files); change the bytes (an episode plays unmodified).
