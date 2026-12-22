# Bug Assessment: a future publication date stretches the item age limit

- **Slug**: select-future-pubdate-age
- **Created**: 2026-12-22
- **Source**: pasted text (phase review of the M3 convergence fix, 2026-12-22)
- **Verdict**: valid
- **Severity**: low

## Report (verbatim or summarized)

> `SelectExecutor` ages items by `PublishedAt ?? FetchedAt`. A feed item whose pubDate is in the
> future breaks the premise "an item is chosen at most MaxItemAge after it was fetched": it counts
> as fresh for longer than the age limit allows.

The item-store drop rule of FR-030 (M3, T187) relies on that premise.

## Symptom

An item whose publication date is `s` later than its fetch time passes the age filter until
`fetched_at + MaxItemAge + s`, and sorts ahead of items that are really newer. Expected: no item
is usable more than `MaxItemAge` after its first fetch.

## Reproduction

Read from the code; not run.

1. Store an item with `fetched_at` = T and `published_at` = T + 24 h, on a feed with
   `MaxItemAge` 36 h, not yet aired.
2. Run Select at T + 37 h.
3. The item is usable (`published_at >= now - 36 h`). It stays usable to T + 60 h.

## Suspected Code Paths

- `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs:103-107` — the filter is
  `(PublishedAt ?? FetchedAt) >= now - MaxItemAge`; no age is computed, so a future date passes
  with no upper bound (in effect a negative age).
- `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs:113` — newest-first order uses the same
  value, so a future-dated item leads the list.
- `src/LabRadio.Director.Host/Source/FeedReader.cs:189-192` — `Date` parses and converts to UTC.
  No upper bound, clamp or skew tolerance. A date with no offset is taken as UTC
  (`AssumeUniversal`), so a source-local time with no zone east of UTC lands in the future. An
  unparsable date gives null, which is safe.
- `src/LabRadio.Director.Host/Source/ItemStore.cs:53-57` — no date check on merge; the first copy
  is kept, so a date that the publisher later corrects does not replace the stored one.
- `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs:34-46` — the same expression for the
  episode age limit and for `Newest` (also used by `EpisodeRetention.cs:61`). A future-dated
  episode stays eligible too long and beats newer episodes until it airs.

## Consequence

- **Selected after the store dropped it: no.** Select reads only the store (`SelectExecutor.cs:102`),
  and the drop rule uses `fetched_at` alone.
- **Re-air of an item already aired on schedule: no.** The aired set comes from the as-run log
  (`AsRunReader.cs:37-38`), not from dates. The last-good-bulletin fallback has its own 48 h limit
  from the build time.
- **Stale news: yes.** The item can air up to `MaxItemAge + s` after its fetch. `s` has no bound:
  an unlisted, far-future-dated item that has not aired stays usable until the store drops it, at
  join window + `MaxItemAge` + 48 h + `PreparationLead` after the fetch (more than 10 days at the
  36 h example limit).
- **As-run join lost early: possible, narrow.** It needs an item that the feed no longer lists.
  Retention then ends at `fetched_at + JoinWindow + MaxItemAge + 48 h + PreparationLead`, while the
  join is due until `JoinWindow` after the preparation of the last airing. A fresh airing alone
  misses only if `s > 48 h + PreparationLead`. With a fallback re-air at the extreme end, the
  shortfall is up to `s`. This contradicts FR-030 ("MUST keep each `FeedItem` that aired for at
  least the configured join window").

Spec rules involved:

- `specs/002-first-bulletin/spec.md:430-431` (FR-006): Select drops "items older than the
  configured age for the feed (counted from `published_at`, else `fetched_at`)". The code follows
  this text; the text has no rule for a future date.
- `specs/002-first-bulletin/spec.md:369`: "An item has no `published_at`: its age counts from
  `fetched_at`." `data-model.md:19-20` defines the two fields.
- `docs/ideas/lab-radio.md:394` (Specification topics): "the age limit per feed, `fetched_at` when
  `published_at` is missing". It does not cover a future date.
- `specs/004-podcast-full-programme/spec.md:551-557` (FR-030) and the Clarifications of session
  2026-12-22 (lines 119-127): the drop sum assumes that the item age is checked against a value no
  later than `fetched_at`.
- `specs/004-podcast-full-programme/spec.md:424-429` (FR-010): the episode is chosen "by
  `published_at`, else `fetched_at`".

## Root Cause Hypothesis

The specification treats `published_at` as a past instant and defines the fallback only for a
missing value. The code trusts the publisher's date without an upper bound, while the store prunes
by `fetched_at`. The two clocks agree only when `published_at <= fetched_at`. Confidence: high.

**Likelihood**: low. The trigger is a publisher error: a wrong or missing zone (skew of some
hours, so mostly slightly stale news), a pre-scheduled item listed early, or a wrong day or year
(rare, the only case with a large effect).

## Proposed Remediation

**Preferred**: one effective instant, `min(published_at ?? fetched_at, fetched_at)`, declared once
(a small helper in the director host) and used by the age filter and the order in
`SelectExecutor`, and by `EpisodeChoice.Choose` and `Newest`. Apply it at read time: stored
records keep the publisher's date, items already stored are covered, and no file format changes.
Ties after the clamp keep feed order (stable sort). State the rule in FR-006 and FR-010: a
publication time later than the first fetch counts as the fetch time.

**Alternatives**:
- Clamp in `FeedReader.Date` or at merge. Trade-off: one place, but the publisher's value is lost
  and records already stored stay wrong.
- Widen the drop rule. Trade-off: no finite margin covers an unbounded skew, and stale news stays.
- Drop future-dated items. Trade-off: a feed with a zone error would give no news.

**Files likely to change**:
- `src/LabRadio.Director.Host/Source/` (new helper)
- `src/LabRadio.Director.Host/Workflow/SelectExecutor.cs`
- `src/LabRadio.Director.Host/Podcast/EpisodeChoice.cs` (and its summary)
- `tests/LabRadio.Tests/Workflow/SelectFilterTests.cs`
- `tests/LabRadio.Tests/Podcast/EpisodeChoiceTests.cs`
- `specs/002-first-bulletin/spec.md` (FR-006, the edge case at line 369)
- `specs/004-podcast-full-programme/spec.md` (FR-010)

**Tests to add or update** (test first; `FakeTimeProvider`, exact instants, no real-time waits):
- Select: `published_at` = fetch + 24 h, `fetched_at` = now - 36 h is kept; one tick older is
  dropped.
- Select: a future-dated item sorts by its `fetched_at`, behind an item published and fetched
  later.
- Episode choice: the same age boundary; a future-dated older episode does not beat a newer one.
- Existing fixtures where `published` is later than `fetched` (for example the `Item` helper of
  `SelectFilterTests.cs`, fetched at now - 30 min, used with -5 to -20 min) need a later
  `fetched` value, or their expected order changes.

## Risks & Considerations

- **Slow director clock.** An item fetched while the clock is behind (see the
  `clock-sync-after-cold-boot` bug) gets an early `fetched_at`; with the clamp it then counts as
  old after the clock is corrected, and can leave the age limit early.
- **Spec change.** The rule adds to FR-006 and FR-010; FR-030 needs no change, because its premise
  then holds.
- **Observability.** No new log or as-run value is needed.

## Open Questions

- [NEEDS CLARIFICATION: should a future date be logged per item at fetch? Recommended: no.]
