// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Stories;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// The dry run of the timetable: a report of the next 7 broadcast days with the episodes that each block would play, the time that nothing
/// fills and the requests that this needs. It takes one block after the other, each at the moment at which its preparation starts, and
/// chooses with the functions of the radio. The stores and the as-run log are read once; what a block takes is added to the copies in
/// memory. It changes no file and sends no request, so it can run beside a director that uses the same state root.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="director">The director settings: the lead-in and the play margin.</param>
/// <param name="programme">The programme settings: the on-air hours, the preparation lead and the gaps.</param>
/// <param name="feeds">The feed list: the shows, and the hosts that get requests.</param>
/// <param name="entries">The timetable.</param>
/// <param name="podcast">The podcast settings: the fit allowance and the size cap.</param>
/// <param name="playout">The playout settings.</param>
/// <param name="time">The clock, read once at the start.</param>
internal sealed class DryRun(
    StateRootPaths paths,
    IOptions<DirectorSettings> director,
    IOptions<ProgrammeSettings> programme,
    IOptions<FeedListSettings> feeds,
    IOptions<TimetableSettings> entries,
    IOptions<PodcastSettings> podcast,
    IOptions<PlayoutSettings> playout,
    TimeProvider time)
{
    /// <summary>The command-line argument that starts a dry run in the place of the radio.</summary>
    public const string Argument = "--dry-run";

    /// <summary>The number of broadcast days in the report.</summary>
    private const int Days = 7;

    /// <summary>The least hours of stored episodes that have not aired with which the timetable may go on air.</summary>
    private const int MinStockHours = 21;

    /// <summary>The reported kind of an episode that a block takes from the block that it repeats.</summary>
    private const string RepeatKind = "repeat";

    /// <summary>What the report does not know or leaves out.</summary>
    private static readonly string[] s_limits =
    [
        "An episode without a stated length counts with the median length of its show.",
        "The hops of a redirect are not known before a download: a host that sends on to others counts once, the others do not count.",
        "New episodes that appear later are not known.",
        "A new episode counts as one request also when its file is stored: the stock then downloads another one in its place.",
        "The most downloads of a preparation and of a day are not applied.",
        "News, planned sentence pairs, the ident, links and the sign-off have no length here: their time counts as fill or as time without content. Pairs in the fill have no English sentence.",
        "Blocks before the first day of the report are left out: only the episodes that they hold now count as aired.",
    ];

    private readonly List<string> _report = [];

    /// <summary>The lasting shows whose store can be read, with their episodes. An episode that a block would have downloaded is a stored one from then on.</summary>
    private readonly List<ShowEpisodes> _shows = [];

    /// <summary>The SHA-256 of each episode file that is there; for one that a block would have downloaded the episode id stands in for it.</summary>
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);

    /// <summary>The airings of the as-run log, then also those of the report.</summary>
    private readonly List<EpisodeAiring> _airings = [];

    /// <summary>The airings of each pair, likewise.</summary>
    private readonly Dictionary<string, int> _pairAirings = new(StringComparer.Ordinal);

    /// <summary>The last start of each story, likewise.</summary>
    private readonly Dictionary<string, DateTimeOffset> _storyStarts = new(StringComparer.Ordinal);

    /// <summary>The blocks of the report so far.</summary>
    private readonly List<WalkedBlock> _walked = [];

    /// <summary>The new episodes by the UTC day of their preparation and the host of their address.</summary>
    private readonly Dictionary<(DateOnly Day, string Host), int> _downloads = [];

    /// <summary>Checks the settings as the start of the radio does, and writes the report.</summary>
    /// <param name="configuration">The configuration of the radio.</param>
    /// <param name="time">The clock.</param>
    /// <param name="output">Takes the report.</param>
    /// <param name="errors">Takes the settings that are missing or invalid.</param>
    /// <returns>The exit code: 0, also when the report has a miss, or that of a wrong setting.</returns>
    public static async Task<int> RunAsync(IConfiguration configuration, TimeProvider time, TextWriter output, TextWriter errors)
    {
        List<string> failures = [];
        HostSettings host = Read<HostSettings>(s => s.PopulateReadOnly(configuration)).Value;
        IOptions<DirectorSettings> director = Read<DirectorSettings>(s => s.Populate(configuration));
        IOptions<ProgrammeSettings> programme = Read<ProgrammeSettings>(s => s.Populate(configuration));
        IOptions<FeedListSettings> feeds = Read<FeedListSettings>(s => s.Populate(configuration, time));
        IOptions<TimetableSettings> entries = Read<TimetableSettings>(s => s.Populate(configuration));
        IOptions<PodcastSettings> podcast = Read<PodcastSettings>(s => s.Populate(configuration));
        IOptions<PlayoutSettings> playout = Read<PlayoutSettings>(s => s.Populate(configuration));

        // Not used here, but the radio does not start when one of them is wrong.
        _ = Read<FeedSettings>(s => s.Populate(configuration));
        _ = Read<ArchiveSettings>(s => s.Populate(configuration));
        _ = Read<WriterClientSettings>(s => s.Populate(configuration));
        _ = Read<LanPageSettings>(s => s.Populate(configuration));
        _ = Read<ReadOnlyTokenSettings>(s => s.Populate(configuration));
        foreach (string failure in failures)
        {
            await errors.WriteLineAsync(failure).ConfigureAwait(false);
        }

        if (failures.Count > 0)
        {
            return ExitCodes.ConfigurationError;
        }

        DryRun run = new(new StateRootPaths(host.StateRoot), director, programme, feeds, entries, podcast, playout, time);
        await run.ReportAsync().ConfigureAwait(false);
        foreach (string line in run._report)
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }

        return 0;

        IOptions<TSettings> Read<TSettings>(Func<TSettings, IReadOnlyList<string>> populate)
            where TSettings : class, new()
        {
            TSettings settings = new();
            failures.AddRange(populate(settings));
            return Options.Create(settings);
        }
    }

    /// <summary>The episodes, the pairs and the stories of some units.</summary>
    private static Choices NamedBy(IEnumerable<WalkedUnit> units) =>
        RunningOrderExecutor.NamedBy(new Choices([], [], [], [], Downloads: 0), [.. units.SelectMany(u => u.Entries)]);

    private static double? MedianOf(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? null : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private static string PartsOf(Block block) =>
        string.Join(',', new[] { block.News ? "news" : null, block.Pairs ? "pairs" : null, block.Repeats is { } source ? RepeatKind + ":" + source : null }.Concat(block.Shows).OfType<string>());

    private static string Text(TimeSpan length) => length.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

    /// <summary>Adds one line to the report.</summary>
    private void Add(FormattableString line) => this._report.Add(line.ToString(CultureInfo.InvariantCulture));

    /// <summary>Reads the state root, takes the blocks of the days one after the other and makes the lines of the report.</summary>
    private async Task ReportAsync()
    {
        ProgrammeClock clock = new(programme);
        Timetable timetable = new(entries, clock);
        if (timetable.IsEmpty)
        {
            this.Add($"note timetable=empty");
        }

        if (!File.Exists(paths.AsRun))
        {
            this.Add($"note as_run_log=missing");
        }

        // A record without a feed id is one of a dated show, and no block names a dated show.
        AsRunIndex asRun = new(paths, time, NullLogger<AsRunIndex>.Instance);
        try
        {
            this._airings.AddRange(asRun.EpisodeAirings(unnamedFeedId: null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Add($"note as_run_log=unreadable");

            // A state root that is a file has no log, so this index is that of an empty one.
            asRun = new(new StateRootPaths(paths.AsRun), time, NullLogger<AsRunIndex>.Instance);
        }

        PoolRead pool = new PairPool(paths, NullLogger<PairPool>.Instance).Read();
        if (pool.Status != PoolStatus.Readable)
        {
            this.Add($"note pair_pool={(pool.Status == PoolStatus.Missing ? "missing" : "unreadable")}");
        }

        if (pool.WithoutClip > 0)
        {
            this.Add($"note pair_clips_missing={pool.WithoutClip}");
        }

        await this.ReadShowsAsync().ConfigureAwait(false);

        foreach ((string pair, int count) in asRun.PairAirings(scheduledOnly: true))
        {
            this._pairAirings.Add(pair, count);
        }

        foreach ((string story, IReadOnlyList<DateTimeOffset> starts) in asRun.StoryStarts())
        {
            this._storyStarts.Add(story, starts.Max());
        }

        double stockSeconds = this._shows.Sum(s => StockEpisodes.Of(s.Show, s.Episodes!, this._airings, this._files.Contains).Sum(e => e.Seconds!.Value));

        // What a block of now holds has aired before the first block of the report.
        DateTimeOffset now = time.GetUtcNow();
        DateOnly today = clock.LocalDay(now);
        using BroadcastControl control = new(timetable, feeds, paths, time, NullLogger<BroadcastControl>.Instance);
        using Reservations reservations = new(paths, new RunningOrderStore(paths), asRun, timetable, control, time, NullLogger<Reservations>.Instance);
        HeldChoices held = await reservations.ReadAsync(today, Task.FromResult, CancellationToken.None).ConfigureAwait(false);
        foreach (HeldEpisode episode in held.Episodes)
        {
            this.AddAiring(episode.Episode, now);
        }

        foreach (string story in held.Stories)
        {
            this._storyStarts[story] = now;
        }

        DateOnly first = this.FirstPreparation(clock, today) > now ? today : today.AddDays(1);
        DateOnly last = first.AddDays(Days - 1);
        FillMaterial material = new(this._shows, this._airings, asRun.PlayedFeedIds(unnamedFeedId: null), new StoryStore(paths, NullLogger<StoryStore>.Instance).Read(), this._storyStarts, pool.Candidates, this._pairAirings);
        for (DateOnly day = first; day <= last; day = day.AddDays(1))
        {
            IReadOnlyList<Block> blocks = timetable.BlocksOf(day);
            foreach (Block block in blocks)
            {
                await this.WalkAsync(block, blocks, material).ConfigureAwait(false);
            }

            WalkedBlock[] walked = [.. this._walked.Where(w => w.Block.BroadcastDay == day)];
            WalkedUnit[] units = [.. walked.SelectMany(w => w.Units)];
            this.Add($"day date={day:O} new_hours={units.Where(u => u.IsNew).Sum(u => u.Length.TotalHours):F1} replayed_hours={units.Where(u => !u.IsNew).Sum(u => u.Length.TotalHours):F1} missing_hours={walked.Sum(w => w.WithoutContent.TotalHours):F1}");
        }

        this.AddRequests(DateOnly.FromDateTime(this.FirstPreparation(clock, first).UtcDateTime), DateOnly.FromDateTime(clock.Day(last).HardOutAt.UtcDateTime), stockSeconds);
        this._report.AddRange(s_limits.Select(limit => "limit " + limit));
    }

    /// <summary>The start of the first preparation of a day.</summary>
    private DateTimeOffset FirstPreparation(ProgrammeClock clock, DateOnly day) => clock.Day(day).OnAirStartAt - programme.Value.PreparationLead;

    /// <summary>
    /// Reads the stores of the lasting shows, with a line for each one that is not as it should be. An episode without a length gets the
    /// median of its show; when no episode of a show has a length, these episodes are left out.
    /// </summary>
    private async Task ReadShowsAsync()
    {
        using EpisodeStore store = new(paths, podcast, NullLogger<EpisodeStore>.Instance);
        foreach (FeedDefinition show in feeds.Value.Feeds.Where(f => f.Kind == ShowKind.Lasting))
        {
            if (await store.TryReadAsync(show.Id, CancellationToken.None).ConfigureAwait(false) is not { } episodes)
            {
                this.Add($"note show={show.Id} episode_store=unreadable");
                continue;
            }

            if (!File.Exists(paths.EpisodeStore(show.Id)))
            {
                this.Add($"note show={show.Id} episode_store=missing");
            }

            string[] files = [.. episodes.Select(e => e.Sha256).OfType<string>()];
            string[] present = [.. files.Where(store.IsStored)];
            this._files.UnionWith(present);
            if (present.Length < files.Length)
            {
                this.Add($"note show={show.Id} episode_files_missing={files.Length - present.Length}");
            }

            double[] lengths = [.. episodes.Select(e => e.Seconds ?? e.FeedSeconds).OfType<double>()];
            if (lengths.Length < episodes.Count)
            {
                double? median = MedianOf(lengths);
                this.Add($"note show={show.Id} episodes_without_length={episodes.Count - lengths.Length} median={(median is { } seconds ? Text(TimeSpan.FromSeconds(seconds)) : "none")}");
                episodes = [.. episodes.Select(e => e with { FeedSeconds = e.FeedSeconds ?? (int?)median }).Where(e => e.FeedSeconds is not null)];
            }

            this._shows.Add(new ShowEpisodes(show, episodes));
        }
    }

    /// <summary>Chooses the episodes and the fill of one block at the start of its preparation, and adds its lines.</summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of its day.</param>
    /// <param name="material">What there is to choose from: the copies in memory.</param>
    private async Task WalkAsync(Block block, IReadOnlyList<Block> blocks, FillMaterial material)
    {
        DateTimeOffset now = block.PlannedStart - programme.Value.PreparationLead;

        // A block holds what it has taken until it ends. No other block takes that, so its airings can be known before it ends.
        WalkedBlock[] holders = [.. this._walked.Where(w => w.Block.End > now)];
        Choices taken = NamedBy(holders.SelectMany(w => w.Units));
        HeldChoices held = new(
            new HashSet<string>(),
            taken.Pairs.ToHashSet(StringComparer.Ordinal),
            [.. holders.SelectMany(w => NamedBy(w.Units).Episodes, (w, episode) => new HeldEpisode(w.Block.Id, episode))],
            taken.Stories.ToHashSet(StringComparer.Ordinal),
            [.. blocks.Select(b => this.EpisodesOf(b, now))]);

        List<WalkedUnit> units = [];
        List<FormattableString> episodeLines = [];
        DateTimeOffset at = block.PlannedStart;
        bool leadInDue = true;
        bool isFromShows = false;
        while (true)
        {
            IReadOnlyList<EpisodeCandidate> candidates;
            (candidates, _, isFromShows) = EpisodeChoice.Next(
                block,
                namedFeedId: null,
                material.Shows,
                material.Airings,
                material.PlayedFeedIds,
                [.. held.Episodes.Select(h => h.Episode)],
                NamedBy(units).Episodes,
                held.Day,
                now,
                EpisodeChoice.TimeLeft(block, podcast.Value.FitAllowance, programme.Value.EntryGap, [.. units.Select(u => u.Entries[0].Seconds)]),
                podcast.Value.MaxEnclosureBytes,
                this._files.Contains,
                mayTry: _ => true,
                isFromShows);
            if (candidates.Count == 0)
            {
                break;
            }

            (FeedDefinition show, EpisodeRecord episode, bool isStored, bool isReplay) = candidates[0];
            if (!isStored)
            {
                episode = this.Store(show, episode);
            }

            string kind = block.Repeats is not null && !isFromShows ? RepeatKind : isReplay ? PodcastCandidateExecutor.ReplayKind : PodcastCandidateExecutor.NewKind;
            RunningOrderEntry entry = new(0, 0, EntryKind.Episode, episode.Sha256!, episode.Seconds!.Value, programme.Value.EntryGap.TotalSeconds, 0, string.Empty, null, [episode.EpisodeId], FeedId: show.Id);
            Pass([entry], isNew: kind == PodcastCandidateExecutor.NewKind);
            episodeLines.Add($"episode block={block.Id} show={show.Id} length={Text(TimeSpan.FromSeconds(entry.Seconds))} kind={kind} id={episode.EpisodeId}");
        }

        // Without recordings: the ident, the links and the sign-off have no length here.
        FillChoice fill = new(director, programme, playout, (sha256, _) => Task.FromResult(this._files.Contains(sha256)), (_, _) => Task.FromResult<PhraseEntry?>(null));
        while (await fill.ChooseAsync(new FillGap(block, block.End - at, leadInDue, IsLate: false, HasIdentPlayed: true), material, held, NamedBy(units), CancellationToken.None).ConfigureAwait(false) is { } piece)
        {
            Pass(piece, isNew: piece.Any(e => e is { Kind: EntryKind.Episode, Replay: false }));
        }

        WalkedBlock walked = new(block, units, block.End - at);
        this._walked.Add(walked);
        this.AddAirings(units);
        TimeSpan filled = TimeSpan.FromTicks(units.Where(u => u.IsFill).Sum(u => u.Length.Ticks));
        this.Add($"block id={block.Id} start={block.PlannedStart:yyyy-MM-ddTHH:mm:ssZ} length={Text(block.End - block.PlannedStart)} parts={PartsOf(block)} fill={Text(filled)} no_content={Text(walked.WithoutContent)}");
        episodeLines.ForEach(this.Add);

        void Pass(IReadOnlyList<RunningOrderEntry> entriesOfUnit, bool isNew)
        {
            DateTimeOffset start = at;
            (at, leadInDue) = UnitFit.After(at, block.End, entriesOfUnit, leadInDue, director.Value.LeadIn, director.Value.Margin, playout.Value.IdleGapLimit);
            WalkedUnit unit = new(entriesOfUnit, isNew, start, at);
            units.Add(unit);
            if (isNew)
            {
                this.CountDownload(NamedBy([unit]).Episodes[0], now);
            }
        }
    }

    private void AddAirings(IReadOnlyList<WalkedUnit> units)
    {
        foreach (WalkedUnit unit in units)
        {
            foreach (ChosenEpisode episode in NamedBy([unit]).Episodes)
            {
                this.AddAiring(episode, unit.EndAt);
            }

            foreach (string story in NamedBy([unit]).Stories)
            {
                this._storyStarts[story] = unit.StartAt;
            }
        }

        foreach (string pair in NamedBy(units).Pairs)
        {
            this._pairAirings[pair] = this._pairAirings.GetValueOrDefault(pair) + 1;
        }
    }

    private void AddAiring(ChosenEpisode episode, DateTimeOffset at)
    {
        EpisodeAiring airing = this._airings.Find(a => a.FeedId == episode.FeedId && a.EpisodeId == episode.EpisodeId)
            ?? new EpisodeAiring(episode.FeedId, episode.EpisodeId, LastPlayedAt: null, FailedProgrammes: 0, LastFailedAt: null);
        this._airings.Remove(airing);
        this._airings.Add(airing with { LastPlayedAt = at });
    }

    /// <summary>What a block of the day does with its episodes and stories at a moment, as the as-run log and the running orders would tell it.</summary>
    private BlockEpisodes EpisodesOf(Block block, DateTimeOffset now)
    {
        IReadOnlyList<WalkedUnit> units = this._walked.Find(w => w.Block.Id == block.Id)?.Units ?? [];
        return new BlockEpisodes(
            block,
            [.. units.Where(u => u.StartAt <= now).SelectMany(u => u.Entries, (u, e) => new AsRunEntry(block.Id, e.Index, AsRunEvent.Started, e.Kind, e.RefIds, u.StartAt, u.StartAt, null, null, e.FeedId))],
            NamedBy(units).Episodes,
            NamedBy(units.Where(u => !u.IsFill)).Episodes);
    }

    /// <summary>Makes a new episode a stored one with the length that its feed states, as its download would.</summary>
    private EpisodeRecord Store(FeedDefinition show, EpisodeRecord episode)
    {
        EpisodeRecord stored = episode with { Sha256 = episode.EpisodeId, Seconds = episode.FeedSeconds };
        int index = this._shows.FindIndex(s => s.Show.Id == show.Id);
        this._shows[index] = new ShowEpisodes(show, [.. this._shows[index].Episodes!.Select(e => e.EpisodeId == episode.EpisodeId ? stored : e)]);
        this._files.Add(stored.Sha256);
        return stored;
    }

    private void CountDownload(ChosenEpisode chosen, DateTimeOffset now)
    {
        EpisodeRecord episode = this._shows.First(s => s.Show.Id == chosen.FeedId).Episodes!.First(e => e.EpisodeId == chosen.EpisodeId);
        (DateOnly Day, string Host) key = (DateOnly.FromDateTime(now.UtcDateTime), new Uri(episode.EnclosureUrl).Host);
        this._downloads[key] = this._downloads.GetValueOrDefault(key) + 1;
    }

    /// <summary>Adds the requests of each UTC day to each host, then the stock, the highest number of requests and both limits.</summary>
    private void AddRequests(DateOnly first, DateOnly last, double stockSeconds)
    {
        // robots.txt is one request of the day for each host.
        int newsBlocks = entries.Value.Entries.Count(e => e.News);
        Dictionary<string, int> ofFeeds = feeds.Value.Feeds
            .GroupBy(f => f.Url.Host, StringComparer.Ordinal)
            .ToDictionary(h => h.Key, h => 1 + h.Sum(f => FeedListSettings.RequestsOfADay(f, newsBlocks)), StringComparer.Ordinal);
        (DateOnly Day, string Host, int Count) highest = default;
        for (DateOnly day = first; day <= last; day = day.AddDays(1))
        {
            Dictionary<string, int> requests = new(ofFeeds, StringComparer.Ordinal);
            foreach (((DateOnly _, string host), int count) in this._downloads.Where(d => d.Key.Day == day))
            {
                requests[host] = requests.GetValueOrDefault(host, 1) + count;
            }

            foreach ((string host, int count) in requests.OrderBy(r => r.Key, StringComparer.Ordinal))
            {
                this.Add($"requests utc_day={day:O} host={host} count={count}");
                highest = count > highest.Count ? (day, host, count) : highest;
            }
        }

        // Rounded down, so that less than the limit never reads as the limit.
        this.Add($"stock not_aired_hours={Math.Floor(stockSeconds / 360) / 10:F1}");
        this.Add($"highest_requests utc_day={highest.Day:O} host={highest.Host} count={highest.Count}");
        this.Add($"gate part=stock result={ResultOf(stockSeconds >= TimeSpan.FromHours(MinStockHours).TotalSeconds)} at_least_hours={MinStockHours:F1}");
        this.Add($"gate part=requests result={ResultOf(highest.Count <= FetchEtiquette.DailyRequestCap)} at_most={FetchEtiquette.DailyRequestCap}");

        static string ResultOf(bool isMet) => isMet ? "pass" : "miss";
    }

    /// <summary>A unit that a block of the report plays.</summary>
    /// <param name="Entries">Its entries.</param>
    /// <param name="IsNew">Whether it is an episode that has not aired.</param>
    /// <param name="StartAt">Its start.</param>
    /// <param name="EndAt">Its end, the gap after it included.</param>
    private sealed record WalkedUnit(IReadOnlyList<RunningOrderEntry> Entries, bool IsNew, DateTimeOffset StartAt, DateTimeOffset EndAt)
    {
        /// <summary>Gets the time that it takes of the block.</summary>
        public TimeSpan Length => this.EndAt - this.StartAt;

        /// <summary>Gets a value indicating whether it is fill.</summary>
        public bool IsFill => this.Entries[0].Fill;
    }

    /// <summary>A block of the report with what it plays.</summary>
    /// <param name="Block">The block.</param>
    /// <param name="Units">Its units, in the order of air.</param>
    /// <param name="WithoutContent">The time at its end that nothing fills.</param>
    private sealed record WalkedBlock(Block Block, IReadOnlyList<WalkedUnit> Units, TimeSpan WithoutContent);
}
