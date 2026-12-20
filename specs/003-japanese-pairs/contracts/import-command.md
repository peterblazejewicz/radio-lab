# Contract: import command line (M2)

The Tatoeba import is an offline batch run by the operator on the workstation (FR-001). It takes
no arguments: every value comes from the environment ([configuration.md](configuration.md),
`LabRadio:Import:*`), and the inputs are the unpacked exports in the import state root
([import-state-root.md](import-state-root.md)).

```text
dotnet run --project src/LabRadio.Pairs.Import -c Release
```

## Run

1. Validate the settings: a failure stops the run before the first request (exit 78).
2. Delete `*.tmp` and `*.part` under the import state root; empty `import/work/`. Read the
   exports; run `<FfmpegPath> -version`. Any failure stops the run before the first request
   (exit 78).
3. Read the clip fetch state: a file that does not hold a complete state ends the run with no
   request (exit 78); a stored `stop_reason` ends the run with no request (exit 69).
4. Join (FR-002); print and log the counts; refresh the pool (keep, refresh, remove; FR-005);
   write the pool.
5. Per pair with a stored source and no WAV, one at a time: normalise the source again, with 0
   requests and no crawl-delay wait; store the WAV; log; rewrite the pool.
6. Read robots.txt (the start of the run; again after 24 h), after any stored `backoff_until`,
   under FR-027 (data-model.md "robots.txt decision"): a good read (a 2xx, or a 4xx other than 403, 429 and 451) is stored with its time; a
   403 or 451 stores `stop_reason` and ends the run (exit 69); a 429 or 5xx within 12 h of
   `robots_failed_at`, or with no good read of at most 30 days, and a timeout, a transport error,
   a robots.txt redirect off the host or over the limit, a body over the size cap or a status FR-027 does not name, end the run with nothing more
   requested (exit 75); a 429 or 5xx after the 12 h with a good read of at most 30 days goes on
   under its rules.
7. Per pair without a stored clip, one at a time: wait for the crawl delay and any backoff;
   request (under stored rules, a `robots_review` record and a console warning first); store the
   source; normalise; store the WAV; log; rewrite the pool. After a 403 or 451 on a clip request,
   each pair not yet fetched is logged `failed`, `source_stopped`, with no request. After a
   robots.txt stop or a run that may not fetch (exit 75), the pairs that the run does not reach
   get no clip record; a later run after exit 75 tries the pairs that are not stored, and after a
   403 or 451 stop (clip or robots.txt) the stored stop keeps every later run from any request
   (exit 69, step 3). The `run_ended` record carries the stop reason.
8. Log `run_ended` with the counts and the smallest gap between request starts.

The import is resumable per clip: a killed or interrupted run loses at most the clip in flight,
and the next run requests no stored clip.

## Console output

One line per clip, no sentence text and no contributor name, for example:

```text
[132/1253] audio 9200001: stored, -18.4 -> -16.0 LUFS, TP -2.3 dBTP; next request 10:00:17Z; about 4 h 59 min left
[133/1253] audio 9200002: dropped (below_floor), after -23.1 LUFS
[134/1253] audio 9200003: failed (http_status 404); backoff 16 s
```

The time left is (clips left) × (crawl delay) × (requests per clip seen so far). Times are UTC. A
start line gives the join counts and the crawl delay; an end line gives the counts of
`run_ended`.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | the run ended; failed clips (if any) are logged and are tried by the next run |
| 69 | the source is stopped (403 or 451 on any request, robots.txt included, now or from the stored fetch state); nothing more requested |
| 75 | robots.txt cannot be read and FR-027 allows no fetch (step 6); nothing more requested this run |
| 78 | a setting or an input is missing or invalid, the clip fetch state is unreadable, or FFmpeg does not run; nothing requested |
| 130 | interrupted (Ctrl+C) after the pool write of the last finished clip |
