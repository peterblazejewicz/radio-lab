# Bug Assessment: an enclosure URL that is never sent keeps its episode chosen

- **Slug**: unsendable-enclosure-blocks-podcast
- **Created**: 2026-12-23
- **Source**: pasted text (search for checks declared twice, constitution 1.7.0, 2026-12-23)
- **Verdict**: valid
- **Severity**: low

## Report (verbatim or summarized)

> The merge stores an https URL on an enclosure host with any port or user info; the download
> refuses both. The refusal comes before the request time is set, so the episode stays eligible
> and can block the podcast until a newer episode comes or it is too old.

## Symptom

The newest episode has an enclosure URL that the download never sends. Each programme chooses it
again and omits the podcast, `download_failed`, although an older eligible episode is stored.
Expected: such an episode is not chosen, as an episode with a spent URL is not.

## Reproduction

Automated on a fake clock and a fake enclosure server, with the real store, choice and download
(throwaway test, not committed):

1. Read a feed item with a good enclosure URL, then a newer item with
   `https://<enclosure host>:8443/...` or `https://guest@<enclosure host>/...`. Both are stored; no
   skip is logged.
2. Run the podcast candidate three times.

| Case | Result |
|---|---|
| Newest URL names a port | 3 of 3 runs `download_failed`, 0 requests, never marked requested |
| Newest URL has user info | the same |
| Control: newest URL is good | ready with the newest episode, 3 of 3 |
| The feed corrects the URL of the same item later | the stored URL stays; still `download_failed` |
| The host of a stored episode is no longer configured | 2 of 2 runs `download_failed`, 0 requests |
| A newer good episode is read | ready with the newer episode |
| The episode passes the age limit | `no_episode` |

So one bad URL blocks the podcast, but only while its episode is the newest eligible one. The last
two rows end the block.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Source/EpisodeStore.cs:242-258` (`FailedCheck`): the merge checks
  `https`, the type and the host, not the port or user info.
- `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs:78-82`, `:141-142` (`Sendable`): checks
  `https`, user info, the port and the host; it returns before the request time is written.
- `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs:40`: an episode with no request time is
  eligible, whatever its URL.
- `EpisodeStore.cs:105-113` (`MergeAsync`): a known episode keeps its URL, so a corrected one is not taken.
- `specs/004-podcast-full-programme/research.md`: R12 (episode store) lists two URL checks, R14
  (enclosure download) four. FR-009 and FR-010 follow R12, so the code matches the text; the gap is
  in the specification.

## Root Cause Hypothesis

"This enclosure may be requested" is written twice with different rules, and the choice asks
neither. A URL that only the download refuses is never spent, so it stays eligible. Confidence:
high (reproduced).

## Proposed Remediation

**Preferred**: declare the check once, on `FeedDefinition` (it owns the enclosure hosts): `https`, no
user info, default port, host in the enclosure hosts. It returns the failed check, so the merge can
log it. Three places use it:

1. The merge skips and logs the item. A corrected URL is then stored by a later read.
2. The download and its redirect hops keep the same rule, now from the shared check.
3. The choice passes over an episode with no stored file whose URL fails the check. This covers
   records that are already stored and a change of the configured hosts. A stored file stays
   eligible: it needs no request.

Two new check names are logged, for example `has_user_info` and `port_not_default`.

**Alternatives**:
- Merge only: the smallest change, but stored records and a changed host still block.
- Choice only: ends the block in every case, but a corrected URL is never taken.
- Mark a refused URL as requested: the block ends after one lost programme, and the mark is false,
  because no request was sent.

**Files likely to change**:
- `src/LabRadio.Director.Host/Source/FeedDefinition.cs`
- `src/LabRadio.Director.Host/Source/EpisodeStore.cs`
- `src/LabRadio.Director.Host/Podcast/EnclosureDownload.cs`
- `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs`
- `src/LabRadio.Director.Host/Workflow/PodcastCandidateExecutor.cs`
- `tests/LabRadio.Tests/Source/EpisodeStoreTests.cs`
- `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs`

**Tests to add or update** (each new test first shown to fail):
- Merge: a URL with a port and one with user info are skipped and logged with check and host, no
  user info in the line (extend `MergeAsync_FailedCheck_SkipsAndLogsTheCheckAndHostAsync`).
- Merge: a later read with a corrected URL stores the episode.
- Choice: the newest episode fails the check and has no file; the older one is chosen.
- Choice: the newest episode fails the check and its file is stored; it is chosen.
- Candidate: with a newest stored episode on a host that is not configured, the older one is ready.
- Stay green unchanged: `DownloadAsync_UrlFailsCheck_...` and `DownloadAsync_RedirectOffTheHosts_...`.

## Risks & Considerations

- Security: no request leaves for such a URL today, and none after the fix. The download keeps its
  own call of the check.
- Impact is small: the programme airs without the podcast. The configured feed holds one item, so an
  older eligible episode is rare, and the next day's read usually brings a newer one.
- `https://host:443/...` is the default port and stays valid.
- The user info of a URL is not logged; the merge logs the host only.
- Takes effect on the director board only after the director is published again.

## Open Questions

- None blocking. FR-009 (what is stored), FR-010 (what is eligible) and SC-006/SC-007 do not state the
  new rule. Proposal: record it in the M5 specification, as M4 did for the publication-time bug.
- Not checked: whether the director board's store holds such a URL. Two local copies hold none.
