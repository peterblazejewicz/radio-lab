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
3. Read the clip fetch state: a stored `stop_reason` ends the run with no request (exit 69).
4. Join (FR-002); print and log the counts; refresh the pool (keep, refresh, remove; FR-005);
   write the pool.
5. Per pair with a stored source and no WAV, one at a time: normalise the source again, with 0
   requests and no crawl-delay wait; store the WAV; log; rewrite the pool.
6. Read robots.txt (the start of the run; again after 24 h).
7. Per pair without a stored clip, one at a time: wait for the crawl delay and any backoff;
   request; store the source; normalise; store the WAV; log; rewrite the pool.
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
| 69 | the source is stopped (403 or 451, now or from the stored fetch state); nothing more requested |
| 75 | robots.txt is unreachable (5xx, transport error or timeout); nothing more requested this run |
| 78 | a setting or an input is missing or invalid, or FFmpeg does not run; nothing requested |
| 130 | interrupted (Ctrl+C) after the pool write of the last finished clip |
