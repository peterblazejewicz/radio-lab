# Refactor map: M5 carried refactors

Plan artifact for FR-021 (refactors with no behaviour change), FR-022 (checks that become one
rule), SC-009 (unchanged expectations) and SC-010 (rule tests) of [spec.md](spec.md). It fixes, for
each item, the one owning member, its callers afterwards, the test that pins the value, and the
batch, so that separate groups can be built without a second choice of owner or a file collision.

- Search first, reuse: before a member is added, search `src/` for the meaning, not only the text.
  Every new member is in this map; a further one needs a line here in the same commit.
- One batch is one commit. Places are named by member, because lines move in earlier phases.
- A test that pins a value writes the literal itself. Test support uses the production member. No
  expectation changes, except where Behaviour names an input.
- A message text that a test pins stays. No code comment names a batch, rule or requirement.
- Not in this map, because earlier phases build them: the one "programme has ended" rule (FR-001)
  and the record of a preparation that ends by an exception (FR-023).

Prefixes: `C` = `src/LabRadio.Contracts`, `SH` = `src/LabRadio.Shared`, `SD` =
`src/LabRadio.ServiceDefaults`, `D` = `src/LabRadio.Director.Host`, `I` =
`src/LabRadio.Pairs.Import`, `S` = `src/LabRadio.Speech.Host` (GPL-3.0-or-later; no other project
references it), `T` = `tests/LabRadio.Tests`, `TS` = `tests/LabRadio.Speech.Host.Tests`.
"(new)" = the member does not exist yet; else it is present.

## Named refactors

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour | Batch |
|---|---|---|---|---|---|
| F2, feed fetch by use | `D/Source/FetchEtiquette`: `FetchNewsFeedAsync(FeedDefinition feed, DateTimeOffset endBy, CancellationToken)`, `FetchPodcastFeedAsync(FeedDefinition feed, DateTimeOffset preparationStart, DateTimeOffset nextPreparationStart, CancellationToken)` (new names) | `FeedSourceService` (one call each); the tests that call `FetchFeedAsync` | `T/Source/HostFetchFeedTests` (a feed of the other role throws `ArgumentException`) | none | 2 |
| F3, reply builder for all replies | `D/Mcp/ToolReply` (new): `static CallToolResult Of<T>(T content, bool isError)`; replaces `ToolErrors.Result` | `StationTools`, `ToolErrors.Reply(string code)` (stays) | `T/Playout/MuteToolTests`, `T/Mcp/StatusContractTests` | none | 4 |
| F5, named outcome of a failed sink command | `D/Playout/MuteControl.SinkControlFailed` = `sink_control_failed` (new); `MuteChange.Outcome` becomes non-null; `ToolErrors.SinkControlFailed` refers to it | `MuteControl` (both failure returns), `StationTools` | `T/Playout/MuteToolTests` | none | 4 |

## Batch 1: settings parsers (rules 1, 2, 3, 6)

New `SH/Configuration/SettingParser.cs`, `public static class SettingParser`. References: `SD` and
`S` add `SH`; `SH` does not reference `SD`; `I` drops `SD` (its one use is the duration parser). In
the same commit the OpenTelemetry row of `THIRD-PARTY-NOTICES.md` reads "both hosts (shared service
defaults)". `HostSettings.TryParseDuration` and `.DurationForm`, `DirectorSettings.ReadDuration`,
the `TryHttps` and `TryInt` copies and `SpeechSettings.Folder` are removed.

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| Duration text | `const string DurationForm`; `bool TryDuration(string? text, out TimeSpan value)` (moved) | `ReadDuration`; the three "above 0" durations of `DirectorSettings` (call timeout, call budget, download timeout), which keep their messages | `T/Shared/Configuration/SettingParserTests` (new; the two duration tests of `HostSettingsTests` move here); `T/Director/DirectorSettingsTests` (message) | none |
| Duration in a range | `TimeSpan? ReadDuration(IConfiguration configuration, string key, TimeSpan min, TimeSpan max, List<string> failures)` (moved from `DirectorSettings`, message kept) | all `D` settings classes with a range; `SpeechSettings` (hard limit), `ImportSettings` (request timeout) | settings tests (key named, value not) | none; the two messages of `S` and `I` take this form |
| Whole number (rule 1) | `bool TryWholeNumber(string? text, out int value)`: digits only; range and message stay with the caller | `HostSettings` (port), `WriterSettings`, `FeedSettings`, `PodcastSettings`, `LanPageSettings`, `McpSettings`, `ImportSettings`, `SpeechSettings` (speaker id, threads, characters) | `SettingParserTests` | `+64`, and `-0` where the range starts at 0: accepted before, except by the port and `WriterSettings`; refused now |
| List index (rule 2) | `bool TryListIndex(string key, out int index)`: `0` or digits with no leading zero | `DirectorSettings` (bind addresses), `FeedListSettings` (feeds, enclosure hosts) | `T/Source/FeedListSettingsTests` (`01`, `x`); `T/Director/DirectorSettingsTests` | `BindAddresses:00` and `EnclosureHosts:00`, `EnclosureHosts:x`: accepted before; refused now |
| https URL | `bool TryHttpsUrl(string? text, [NotNullWhen(true)] out Uri? url)` | `FeedSettings`, `FeedListSettings`, `ImportSettings`, `PageRenderer.Link` | `T/Director/FeedSettingsTests`, `T/Import/ImportSettingsTests`, `T/LanPage/PageContentTests` | none |
| http or https URL | `bool TryHttpOrHttpsUrl(string? text, [NotNullWhen(true)] out Uri? url)` | `HostSettings` (OTLP), `WriterSettings`, `SpeechSettings` (public base URL), `ItemIds` (trims first) | `T/ServiceDefaults/HostSettingsTests`, `T/Director/WriterSettingsTests`, `T/Source/ItemIdsTests`, `TS/Configuration/SpeechSettingsTests` | none |
| Base URL form | `Uri BaseUrl(Uri url)`: no query, no fragment, one trailing slash | `DirectorSettings`, `WriterSettings` (a path stays allowed for the model server) | `DirectorSettingsTests`, `WriterSettingsTests` | none |
| No path (rule 3) | `bool HasNoPath(Uri url)`: the path is `/` | `DirectorSettings` (speech base URL, http only as before), `SpeechSettings` (public base URL), `ImportSettings` (clip host; it checks query and fragment itself) | `DirectorSettingsTests`, `SpeechSettingsTests` | `http://speech.example:PORT/radio`: accepted before by both hosts; refused now |
| Existing folder (rule 6) | `bool IsExistingFolder([NotNullWhen(true)] string? path)`: absolute and existing | `SpeechSettings` (model and eSpeak data), `IsWritableFolder` | `SpeechSettingsTests` | none |
| State root (rule 6) | `bool IsWritableFolder([NotNullWhen(true)] string? path)`: the above plus the write probe (moved from `HostSettings`) | `HostSettings`, `ImportSettings` | `HostSettingsTests`, `ImportSettingsTests` | an existing folder without write permission as the import state root: accepted before; refused now |
| Exit code 78 | `SH/Hosting/ExitCodes`: `public const int ConfigurationError` (new) | `StartupExit`; `ImportApp.ConfigurationError`, which stays as a reference in the list of import exit codes | `T/ServiceDefaults/StartupExitTests`, `ImportSettingsTests` | none |

Rule 3 covers the public base URL of the speech host too. That host maps its agent, card and audio
routes at the root, so a card with a path names a URL that it does not serve; and the director's
client and readiness check drop a base path, while its downloader and the card keep it. With both
refusals the four readings give one URL, and `SpeechClient`, `SpeechReadiness` and
`AgentCardFactory` need no change.

Not settings, not changed: `HistoryCursor`, `ProgrammeIds`, `FeedReader`, `ExportReader`, the
scheme checks on a `Uri` in `FeedDefinition` and `EtiquetteSender`, and the FFmpeg path (a file).

## Batch 2: fetch rules, with F2 (rule 7)

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| `/robots.txt` | `SH/Fetch/RobotsPolicy.RobotsPath` (new) | `FetchEtiquette`, `ClipFetchPolicy` | `T/Import/ClipRobotsTests`, `T/Source/FetchEtiquetteRobotsTests` | none |
| `robots_disallowed` | `RobotsPolicy.DisallowedFailure` (new) | `FetchEtiquette`, `FetchEtiquetteRegistry`, `ClipFetchPolicy` | `T/Import/ClipFetchPolicyTests`, `T/Source/HostFetchEnclosureTests` | none |
| Text of the ignored `Crawl-delay` warning | `RobotsPolicy.InvalidCrawlDelayWarning` (new) | `FetchEtiquette`, `ClipFetchPolicy` | none today; not a contract | none |
| Rules of a read; delay with cap | `SH/Fetch/RobotsCache.Rules()` : `RobotsTxt?`; `RobotsPolicy.CrawlDelay(RobotsTxt? rules, TimeSpan floor)` : `TimeSpan` (new) | `FetchEtiquette` (floor zero), `ClipFetchPolicy` (floor 8 s) | `HostFetchFeedTests`, `ClipRobotsTests` | none |
| Stop of a 403 or 451 | `SH/Fetch/StopReasons.Of(HttpStatusCode status)` : `string?`, null for any other status (new) | `RobotsPolicy.Classify`, `FetchEtiquette` (feed, enclosure), `ClipFetchPolicy` (robots, clip) | `HostFetchFeedTests`, `ClipRobotsTests` | none |
| `Retry-After` cap | `SH/Fetch/RetryAfter.Capped(TimeSpan wait)` (new) | `RobotsPolicy.Decide`, `FetchEtiquette` ×2, `ClipFetchPolicy` | `HostFetchFeedTests` | none |
| User-Agent of an assembly; version text | `SH/Fetch/UserAgent.Format(Assembly assembly, Uri? infoUrl)`, `.VersionText(Version? version)` (`0.0.0` for null) (new) | `FetchEtiquette`, `ClipFetchPolicy`; `UserAgent.Format(Version, Uri?)`, `ImportRun` | `T/Shared/Fetch/UserAgentTests`, `ClipFetchPolicyTests` | none |
| State of a new host | `D/Source/FetchState.New(string host, DateTimeOffset now, TimeSpan interval)` (new) | `FetchEtiquette` (feed, enclosure) | `HostFetchFeedTests`, `HostFetchEnclosureTests` | none |
| Request count of a UTC day | `FetchState.ForDay(DateOnly today)` : `FetchState`, count 0 on a new day (new) | `FetchEtiquette` ×2, `FetchHealth.RequestsToday` | `HostFetchFeedTests`, `T/Mcp/StatusHealthTests` | none |
| robots.txt read due | `FetchState.IsRobotsReadDue(DateTimeOffset now)` (new) | `FetchEtiquette` ×2; the import's check of the age alone is another rule and stays | `T/Source/FetchEtiquetteTests` | none |
| `http_status` | `I/Fetch/ClipFetchPolicy.HttpStatusFailure` (made public) | `ClipFetchPolicy`, `ImportRun` | `T/Import/ImportRunTests` | none |
| Kind of a failure (rule 7) | `SH/Fetch/FetchFailureKind` { `Rule`, `Timeout`, `Transport` } and `FetchExchange.FailureKind` : `FetchFailureKind?` (new) | `FetchEtiquette.LastOutcome`, `FetchEtiquetteRegistry.DownloadEnclosureAsync`, `ClipFetchPolicy` | `T/Source/FetchLimitsTests`, `FetchEtiquetteTests` (`transport_error`), `ClipFetchPolicyTests` | a type derived from `OperationCanceledException` other than `TaskCanceledException`: before, the director counted a host failure and the import chose by the name; now `Timeout` for both |

Rule 7 in full. `EtiquetteSender` sets the kind in its exception path: any
`OperationCanceledException` is `Timeout`; `HttpRequestException` and `IOException` are `Transport`.
`FetchExchange.Fail(string failure)` and the refusal by the header check are `Rule`. `Failure`
keeps its text. For `Rule` both callers store the code. For `Transport` the director stores
`transport_error`, the import `transport`. For `Timeout` the import gives `timeout`, the enclosure
download rethrows, and a feed fetch stores `transport_error` as today. The array of sender codes in
`FetchEtiquette` and the name suffixes in `ClipFetchPolicy` are removed.

`T/Conventions/WallClockDeadlineScanTests` counts findings per file: a finding that moves out of
`FetchEtiquette.cs` or `ClipFetchPolicy.cs` changes its count there.

## Batch 3: stored audio (rule 4)

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| Speech WAV format | `C/StoredWav` (new, `public static class`): `SampleRate` 24000, `BytesPerSample` 2, `HeaderLength` 44 | `AudioStore`, `KokoroSynthesiser`, `OutputCheck`, `SilenceWav`; `TS/Support/FakeSynthesiser`, `TS/Synthesis/OutputCheckTests` | `TS/Storage/AudioStoreTests` (header) | none |
| WAV header | `StoredWav.WriteHeader(Span<byte> wav, int dataLength)` | `AudioStore.Save`, `SilenceWav` | `AudioStoreTests`, `T/Playout/PwPlayPlayerTests` | none |
| Valid stored WAV (rule 4) | `StoredWav.TryReadSeconds(string path, out double seconds)` | `AudioStore.TryGetSeconds` (still deletes), `AudioDownloader` (still logs and deletes), `StateRootPaths.ValidAudioFile` | `T/Contracts/StoredWavTests` (new; the test of `AudioDownloaderTests` that reads a file with a delete handle open moves here), `AudioStoreTests`, `T/Director/AudioDownloaderTests` | the right RIFF size with an empty `data` part, no `WAVE` mark or a wrong `data` length: accepted before by the director; refused now |
| Valid id with a valid file | `D/Storage/StateRootPaths.ValidAudioFile(string id)` : `string?` (new) | `LastGoodBulletin`, `PhraseIndex`, `PairPool` (its separate id check stays, so its logged counts do not change) | `T/News/PhraseIndexTests`, `T/News/LastGoodBulletinTests`, `T/Pairs/PairPoolTests` | rule 4 only |
| `.part` | `SH/Storage/StateRootLayout.PartExtension` (new); the copies in `StateRootPaths`, `AudioDownloader` and `ImportPaths` go | `StateRootPaths`, `AudioDownloader`, `EpisodeStore`, `ImportPaths`, `ImportRun`, `AudioStore` | `T/Storage/StateRootPathsTests`, `AudioStoreTests` | none |
| `<id>.wav` | `StateRootLayout.WavFile(string id)` over `WavExtension` (new) | `StateRootPaths`, `AudioDownloader`, `ImportPaths`, `AudioStore` | `StateRootPathsTests`, `AudioStoreTests` | none |
| Pool path | `StateRootLayout.PoolPath(string root)` (new) | `StateRootPaths`, `ImportPaths` | `StateRootPathsTests` | none |

Rule 4 in full. A stored WAV is valid when all of these hold:

1. bytes 0–3 are `RIFF` and bytes 8–11 are `WAVE`;
2. the stated RIFF size is the file length minus 8;
3. the parts from byte 12 fill the file exactly to its end (a part of odd length has one pad byte);
4. a `fmt ` part of at least 16 bytes, with a sample rate and a block align above 0, comes before
   the `data` part;
5. the `data` part is not empty. The duration is data bytes / block align / sample rate.

The 44-byte layout of the speech host is not demanded: the director checks pair clips with the same
rule, and FFmpeg writes a `LIST` part before `data`. Point 3 keeps what that layout gave: a wrong
`data` length is still refused. The import keeps `WavHeader` for its source files.

The `audio` folder of the speech host is not a contract: it is in that host's own state root, and
audio moves by id over HTTP. `AudioStore` keeps its own constant. The leading slash that
`AudioDownloader` trims from `SpeechEnvelope.AudioRoutePrefix` has no effect after rule 3; the trim
goes. Its floor for a declared length becomes `StoredWav.HeaderLength`; a shorter file was never a
valid WAV.

## Batch 4: records and names, with F3 and F5 (rule 5)

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| snake_case name of an enum value | `C/RecordJson.NameOf<TEnum>(TEnum value) where TEnum : struct, Enum` (new) | `PageRenderer`, `SpeechClient`, `StartupChecks`, `PreparationRunner`, `ImportRun` | `T/LanPage/PageStateTests`, `T/Programme/ResumeTests`, `ImportRunTests` | none |
| Pair id as text | `C/PairRecord.RefId(long pairId)` : `string`, static (new) | `PairsExecutor`, `PairSelection`, `LanPageRoutes.PageAsync`, `PairCredit.SourceUrl` | `T/Workflow/PairsExecutorTests`, `T/Import/PairCreditTests` | none |
| Programme-level record | `C/AsRunEntry.IsProgrammeLevel` with `[JsonIgnore]`; FR-001 may have added it: search first | `AsRunReader`, `CurrentProgramme`, `MuteControl`, `PlayoutService`, also the negated form | `T/Contracts/CompatibilityTests` | none |
| Units and kind of a unit (rule 5) | `C/RunningOrderUnits` (new): `enum UnitKind { Ident, News, Pairs, Podcast, SignOff }`; static `Of(RunningOrder order)` : `IReadOnlyList<RunningOrderEntry[]>` (entries by index, grouped by unit), `KindOf(IReadOnlyList<RunningOrderEntry> unit)` : `UnitKind?`, `IsPair(EntryKind kind)` : `bool` | `PlayoutService` (replaces its `Is…` tests of a unit), `PageRenderer` (`data-kind` = `RecordJson.NameOf(kind)`), `RunningOrderStore` | `T/LanPage/PageContentTests` (`data-kind` values), `T/Workflow/RunningOrderStoreTests` (new) | see below |

Rule 5 in full. The first entry that is not a link decides the kind. `KindOf` is null when there is
no such entry, or when it is a `programme` entry (as-run records only). `RunningOrderStore.ReadAsync`
checks each unit after it reads the file and throws `JsonException` when a kind is null; this is the
path of a damaged file today, for every reader: playout records `running_order_unreadable`. Inputs
on which the result changes: a unit of only a link, or one that `programme` decides (before: the
page threw, playout aired it as news); and a unit of mixed kinds, where playout now takes the first
entry that is not a link, as the page does. The running-order step writes none of these. No record
field holds a `UnitKind`.

## Batch 5: secrets and addresses

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| Fixed-time compare over SHA-256 | `SD/Authentication/SecretCompare.FixedTimeEquals(string presented, string expected)` (new, public static) | `ControlTokenAuthenticationHandler`, `LanPageSettings.SameSecret` (keeps its null case), `LanPageRoutes.SignInAsync` | `T/LanPage/SignInTests`, `T/Director/LanPageSettingsTests`, `T/ServiceDefaults/ControlTokenAuthenticationTests` | none |
| `Bearer` of the control token | `SD/Authentication/ControlTokenAuthenticationHandler.BearerScheme` (new, public); the private prefix is built from it | the handler, `DirectorApp` | `ControlTokenAuthenticationTests` | none |
| IPv4 form of a mapped address | `D/Configuration/DirectorSettings.Unmapped(IPAddress address)` (new, internal static) | `DirectorSettings` ×2, `SignInLimiter.Key` | `DirectorSettingsTests`, `T/LanPage/SignInLimiterTests` | none |

Not the same, not changed: `ModelServerHealth.BearerScheme` (the model-server key) and the compare
of a stored token hash in `LanPageAuthentication`.

## Batch 6: test support with an existing declaration

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| Agent path, audio route (the card route stays a literal in `FakeSpeechServer`: that literal is the only test pin of `SpeechReadiness.AgentCardRoute`) | `C/SpeechEnvelope.AgentPath`, `.AudioRoute` | `T/Fakes/FakeSpeechServer`; `TS/Support/SpeechCalls` (agent path) | `TS/Hosting/SpeechHostHttpTests` | none |
| `op`, `version` | `SpeechEnvelope.OpMetadataKey`, `.VersionMetadataKey` | `FakeSpeechServer`, `SpeechCalls` | recorded requests in `TS/Fixtures/replay/` | none |
| Import paths | `I/ImportPaths.Exports`, `.Log`, `.Pool` | `T/Support/ImportRig` | `ImportRunTests` (add the literal path of the pool to one full run), `T/Import/ImportLogTests` | none |
| Pair URL and credit | `I/Pool/PairCredit.SourceUrl`, `.Credit` | `T/Support/PairPoolSeed`, `T/Support/LanPageRig` | `PairCreditTests` | none |
| Text licence | `I/Exports/TextLicence.CcBy` | `PairPoolSeed`, `LanPageRig` | `T/Import/TextLicenceTests` | none |
| Id of `Select` | `D/Workflow/ProgrammeWorkflow.SelectId` | `T/Support/TestSelect` | `T/Workflow/ProgrammeWorkflowTests` | none |
| Ident, sign-off, links | `D/Workflow/RunningOrderExecutor.Ident`, `.SignOff`; `PairsLink(int count)` and `PodcastLink(string showTitle, string publisher)` become internal static | `LanPageRig`, `T/Support/StateSeed` | `T/Programme/PairsSpeechTextTests`, `T/Workflow/RunningOrderLinkTests` | none |
| Date line, attribution | `D/News/DateLine.For`, `.Attribution` | `LanPageRig`, `StateSeed` | `T/News/DateLineTests` | none |
| Model file names | `S/Assets/AssetManifest.ModelFile`, `.VoicesFile`, `.TokensFile` | `TS/Support/TestAssets`, `TS/Support/SpeechHostFactory` | `TS/Assets/AssetCheckTests` (add one test of the three hashes by literal file name) | none |
| Test WAV builder | `T/Fakes/TestClips.Build` with `StoredWav.SampleRate`; `FakeSpeechServer.BuildWav` goes | `FakeSpeechServer`, `StateSeed` and the tests that call `BuildWav` | none needed (support only) | none |
| robots.txt path, clip path | `RobotsPolicy.RobotsPath` (batch 2), `ClipFetchPolicy.ClipPath` | `T/Fakes/FakeFeedServer`, `T/Fakes/FakeClipServer` | `ClipRobotsTests`, `ClipFetchPolicyTests` | none |

`LICENSE` in `TestAssets` has no production declaration and stays a test-local constant.

## Batch 7: test support without a usable declaration

| Item | Owner (new or present) | Callers after | Pinned by | Behaviour |
|---|---|---|---|---|
| OTLP key header | `SD/Configuration/HostSettings.OtlpApiKeyHeader` (made public) | `T/Support/HostTestConfig`, `SpeechHostFactory` | `HostSettingsTests` | none |
| `Bearer` in requests | `ControlTokenAuthenticationHandler.BearerScheme` (batch 5) | `T/Support/DirectorTestHost`, `LanPageRig`, `T/Fakes/McpTestClient`, `SpeechHostFactory` | `ControlTokenAuthenticationTests` | none |
| Agent name | `C/SpeechEnvelope.AgentName` = `labradio.speech` (new); `SpeechAgent.AgentName` goes | `S`: `SpeechAgent`, `AgentCardFactory`, `Program`; `FakeSpeechServer` | `SpeechHostHttpTests` | none |
| Clip audio key | `I/Pool/PoolStore.AudioKeyOf(ReadOnlySpan<byte> wav)` : `string` (new, internal static) | `ImportRun`, `TestClips.Write` | `ImportRunTests` | none |
| Feed list keys | `D/Configuration/FeedListSettings.EntryKey(int index)`, `.EnclosureHostKey(int index, int host)` (new) | `FeedListSettings` (`Key` and messages), `DirectorTestHost`, `T/Support/ProgrammeRig` | `T/Source/FeedListSettingsTests` | none |
| Log text of the chosen pairs | `D/Workflow/PairsExecutor.ChosenLogPrefix` = `Pairs chosen` (new, internal) | `PairsExecutor`, `ProgrammeRig` | `PairsExecutorTests` | none |
| Import log names | `I/ImportLog.ClipEvent` = `clip` (new); field names from the snake_case policy with `nameof(ClipRecord.Event)`, `nameof(ClipRecord.AudioId)` | `ImportLog`, `ImportRig` | `ImportLogTests` (field names), `ClipFetchPolicyTests` (`clip`) | none |
| `data-state` | `D/LanPage/PageRenderer.StateAttribute` (new, internal) | `PageRenderer`, `LanPageRig.State` | none today: add the literal to one test in `PageStateTests` | none |
| Phase names | `D/Station/StatusPhase` with `RecordJson.NameOf` (batch 4) | `T/Support/StationRig` (signature kept) | `T/Mcp/StatusProgrammeTests` | none |

## Tests of SC-010

Each FR-022 test is written first and fails before the change.

| Rule | Input on which the copies differed | Expected | Test file |
|---|---|---|---|
| 1 whole number | `+64`, `-0` | refused; start-up names the key, exit code 78 | `SettingParserTests`; one row in `T/Director/McpSettingsTests` |
| 2 list index | `LabRadio:Director:BindAddresses:00` | start-up names the key, exit code 78 | `DirectorSettingsTests`; `EnclosureHosts:00` in `FeedListSettingsTests` |
| 3 speech base URL | a base URL with the path `/radio` | start-up names the key, exit code 78 | `DirectorSettingsTests`; `SpeechSettingsTests` for the public base URL |
| 4 stored WAV | the right RIFF size, an empty `data` part | invalid; the copy is deleted and fetched again | `StoredWavTests` (also: no `WAVE` mark; a `LIST` part is valid), `AudioDownloaderTests` |
| 5 unit kind | a unit of only a link | `JsonException`; playout records `running_order_unreadable` | `RunningOrderStoreTests`, `T/Playout/PlayoutServiceTests` |
| 6 folders | an existing import state root without write permission | the key named, exit code 78 | `ImportSettingsTests` (the test removes and restores the permission) |
| 7 fetch failure | an exception type derived from `OperationCanceledException` | kind `Timeout`; the enclosure host is not held | `T/Shared/Fetch/EtiquetteSenderTests`, `HostFetchEnclosureTests` |
| FR-023 exception | the preparation throws while the host runs on | one record `skipped`, `workflow_failed` | `T/Programme/PreparationRunnerTests` (earlier phase) |
| FR-023 host stop | the host stops during the preparation | no such record | `PreparationRunnerTests` (earlier phase) |

## Order and overlap

| Production file | Batches |
|---|---|
| `DirectorSettings.cs`, `LanPageSettings.cs` | 1, 5 |
| `HostSettings.cs`, `FeedListSettings.cs` | 1, 7 |
| `PageRenderer.cs` | 1, 4, 7 |
| `ImportRun.cs` | 2, 3, 4, 7 |
| `LanPageRoutes.cs` | 4, 5 |
| `PairsExecutor.cs` | 4, 7 |
| `ControlTokenAuthenticationHandler.cs` | 5 (7 only reads it) |

1. Batches 1 and 2 side by side: no shared file.
2. Batches 3 and 5 side by side, after 1 and 2: no shared file. Batch 3 needs the reference of `S`
   to `SH` (batch 1) and shares `ImportRun.cs` with 2; batch 5 shares two settings files with 1.
3. Batch 4 alone, after 3 and 5.
4. Batch 6, then batch 7, last: they use the members of the others and share `FakeSpeechServer`,
   `ImportRig`, `LanPageRig` and `SpeechHostFactory`.

Batches that are built side by side still commit one after the other: the format check and
`scripts/verify.sh` read the working tree, so the gate runs when no other batch has open edits.

## Texts to correct in `specs/005-mcp-station-controls/`

Both name `HtmlEncoder.Default`. The page uses `PageRenderer.s_encoder`, an encoder from
`HtmlEncoder.Create` limited to these `UnicodeRanges`: `BasicLatin`, `CjkUnifiedIdeographs`,
`Hiragana`, `Katakana`, `CjkSymbolsandPunctuation`, `HalfwidthandFullwidthForms`.

- `research.md`, R11 (LAN page), the "Rendering" bullet: name this encoder and its ranges.
- `tasks.md`, T088 (page renderer): name the range-limited encoder instead of the default one.
