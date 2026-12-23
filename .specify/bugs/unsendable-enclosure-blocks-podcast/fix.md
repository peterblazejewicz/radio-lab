# Bug Fix: an enclosure URL that is never sent keeps its episode chosen

- **Slug**: unsendable-enclosure-blocks-podcast
- **Fixed**: 2026-12-23
- **Assessment**: ./assessment.md
- **Status**: applied

## Summary

The preferred remediation is applied: one check, `FeedDefinition.FailedEnclosureCheck`, decides
whether an enclosure URL may be requested (`https`, no user info, default port, configured host).
The merge, the download with its redirect hops, and the episode choice use it, so an episode that
can never be downloaded no longer keeps an older one from being chosen.

## Changes

| File | Change | Notes |
|------|--------|-------|
| `src/LabRadio.Director.Host/Source/FeedDefinition.cs` | modified | the check and its four names |
| `src/LabRadio.Director.Host/Source/EpisodeStore.cs` | modified | the merge uses the check; own copy removed |
| `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs` | modified | uses the check; same rule as before |
| `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs` | modified | an episode with no stored file needs a URL that passes; takes the feed instead of its age limit |
| `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs` | modified | passes the feed |
| `tests/LabRadio.Tests/Source/EpisodeStoreTests.cs` | modified | 3 cases added |
| `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs` | modified | 7 cases added |

## Diff Highlights (optional)

```csharp
public string? FailedEnclosureCheck(Uri? url) =>
    url is null || url.Scheme != Uri.UriSchemeHttps ? NotHttpsCheck
    : url.UserInfo.Length > 0 ? HasUserInfoCheck
    : !url.IsDefaultPort ? PortNotDefaultCheck
    : this.EnclosureHosts.Contains(url.Host, StringComparer.Ordinal) ? null
    : HostNotConfiguredCheck;
```

## Tests Added or Updated

- `EpisodeStoreTests.MergeAsync_FailedCheck_SkipsAndLogsTheCheckAndHostAsync`: 2 rows, user info and
  port; the log line holds the check and the host, never the user info.
- `EpisodeStoreTests.MergeAsync_UrlCorrectedByALaterRead_StoresTheEpisodeAsync`
- `EpisodeChoiceTests.Choose_UrlMayNotBeRequested_PassesItOver`: 5 rows (not absolute, `http`, user
  info, port, host).
- `EpisodeChoiceTests.Choose_StoredFromAHostNoLongerConfigured_ChoosesIt`
- `EpisodeChoiceTests.HandleAsync_NewestOnAHostNoLongerConfigured_AirsTheOlderAsync`

## Local Verification

- Red run before the fix: 9 of the 10 new cases failed on assertions. The tenth
  (`Choose_StoredFromAHostNoLongerConfigured_ChoosesIt`) guards unchanged behaviour; it failed on a
  mutant that applies the URL check to stored files too.
- `scripts/verify.sh`: all steps passed; tests 2815 total, 2809 passed, 0 failed, 6 skipped. No
  existing expected value changed.
- The reproduction of the assessment on the fixed code: port, user info and changed host each give
  the older episode, ready; a corrected URL gives the corrected episode, ready; the controls are
  unchanged.

## Deviations from Assessment

- None in the design. Two effects that the assessment does not name:
  - When the only recent episode has such a URL, the podcast is omitted as `no_episode`, not
    `download_failed`. The reason is in the merge's skip line of each feed read that still lists the
    item.
  - The merge checks the URL before the type. An enclosure that fails both by host and by type is now
    logged as `host_not_configured`, not `type_not_mpeg`. It is skipped as before.

## Follow-ups

- The wording of M3 FR-009 (what is stored), FR-010 (what is eligible), SC-006 and SC-007 goes into
  the M5 specification. No file under `specs/` is changed here.
- The fix takes effect on the director board only after the director is published again.
