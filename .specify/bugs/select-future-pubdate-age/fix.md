# Bug Fix: a future publication date stretches the item age limit

- **Slug**: select-future-pubdate-age
- **Fixed**: 2026-12-22
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The preferred remediation is applied: one effective instant,
`min(published_at ?? fetched_at, fetched_at)`, declared once as `EffectiveTime.Of` in the
director host. The age filter and the order of `SelectExecutor`, and the age limit and `Newest`
of `EpisodeChoice`, use it.

Decided 2026-12-22:

1. The rule is applied at read time: stored records keep the publisher's date and no file format
   changes. Ties after the clamp keep feed order (stable sort) for items, and go by episode id
   for episodes, as before.
2. No per-item log of a future date at fetch (the open question of the assessment).
3. No file under `specs/` is changed here (see Follow-ups).

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Source/EffectiveTime.cs` | added | the effective instant of a feed entry |
| `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs` | modified | age filter and newest-first order |
| `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs` | modified | age limit, `Newest` (also used by retention), summaries |
| `tests/LabRadio.Tests/Workflow/SelectFilterTests.cs` | modified | two tests added, `Item` helper fetch time |
| `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs` | modified | two tests added, four fixtures' fetch times |

## Diff Highlights (optional)

```csharp
public static DateTimeOffset Of(DateTimeOffset? publishedAt, DateTimeOffset fetchedAt) =>
    publishedAt < fetchedAt ? publishedAt.Value : fetchedAt;
```

## Tests Added or Updated

- `SelectFilterTests.HandleAsync_PublishedAfterFetch_IsAgedFromTheFetchAsync`: published 24 h
  after the fetch; fetched exactly 36 h before now is kept, one tick older is dropped.
- `SelectFilterTests.HandleAsync_PublishedAfterFetch_IsOrderedAsOfTheFetchAsync`
- `EpisodeChoiceTests.Choose_PublishedAfterFirstRead_IsAgedFromTheFirstRead`: the same boundary
  at 24 h.
- `EpisodeChoiceTests.Choose_PublishedAfterFirstRead_DoesNotBeatANewerEpisode`
- Fixtures with a publication time later than the fetch time now have a later fetch time:
  - `EpisodeChoiceTests.Choose_SeveralPublished_ChoosesTheNewest` (failed under the rule).
  - `EpisodeChoiceTests.Choose_AiredInScheduledProgramme_PassesItOver`,
    `Choose_DevelopmentAiring_DoesNotCountAsync`, `Choose_RequestedNotStored_PassesItOver`
    (still passed, but only through the episode id tie-break).
  - The `Item` helper of `SelectFilterTests`: fetched at now instead of now - 30 min (the order
    tests still passed, but only through feed order).

## Local Verification

- Red run before the production change: 4 of 4 new tests failed on assertions.
- Green run after it: 4 of 4 passed.
- `scripts/verify.sh` (Release build with format verify and warnings as errors, `dotnet test`,
  `reuse lint`): all steps passed; tests 2467 total, 2461 passed, 0 failed, 6 skipped. No
  success-criterion test expectation changed.

## Deviations from Assessment

- The helper is a new file, `Source/EffectiveTime.cs`.
- Four fixtures were changed although they did not fail, so that they keep testing the order or
  the filter that their names state. No expected value changed.

## Follow-ups

- The specification wording (M1 FR-006 with its missing-`published_at` edge case, and M3 FR-010:
  a publication time later than the fetch counts as the fetch time) goes into the M4
  specification through `/speckit-clarify`.
- Unchanged risk from the assessment: an item fetched while the director clock is behind can
  leave the age limit early (see the `clock-sync-after-cold-boot` bug).
