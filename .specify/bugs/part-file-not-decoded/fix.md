# Bug Fix: a good episode is lost because the decoder does not know its part file

- **Slug**: part-file-not-decoded
- **Fixed**: 2026-12-28
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The part file of an episode is `<url-hash>.part.mp3`. The bytes and the committed name `<sha256>.mp3` are unchanged.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Storage/StateRootPaths.cs` | modified | `EpisodePartSuffix`, used by `EpisodePart` |
| `src/LabRadio.Director.Host/Source/EpisodeStore.cs` | modified | listing and start-up sweep use the new end |
| `src/LabRadio.Director.Host/Podcast/EpisodeArchive.cs` | modified | a part file counts in the size, is no episode and is not removed |
| `tests/LabRadio.Tests/` | modified | the name in 8 test files; a new decode test with zeros after the tag; the archive test also checks the count |
| `specs/010-more-content/` | modified | the name in `data-model.md`, `research.md` and `contracts/records.md` |

## Follow-ups

- Episodes lost before the fix stay lost: an episode is requested at most once.
