// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>
/// A playout service over a fresh state root, the valid test settings and a fake clock, for the playout, hard-out, restart and
/// shutdown tests. The player is a <see cref="ScriptedAudioPlayer"/>, or the PipeWire player over a fake
/// process runner.
/// </summary>
internal sealed class PlayoutRig : IDisposable
{
    /// <summary>The block of the standard running order; in the timetable of the rig it is the only one of its day and ends at 22:00.</summary>
    public const string ProgrammeId = "2026-12-15T0700";

    /// <summary>The programme start of the standard running order.</summary>
    public static readonly DateTimeOffset StartAt = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);

    private static readonly Uri s_speechPlaceholder = new("http://127.0.0.1:18081/");

    private readonly Dictionary<string, string?> _values;
    private readonly bool _ownsStateRoot;
    private readonly LoggerFactory _loggers;
    private readonly EpisodeStore _episodes;
    private readonly PhraseIndex _phrases;
    private readonly StationPhrases _stationPhrases;

    /// <summary>The errors that playout only logs, such as a failed write of a record; they name the cause when a test fails for want of a record.</summary>
    private readonly ListLoggerProvider _playoutErrors = new(LogLevel.Error);

    private PlayoutRig(string stateRoot, TrackingTimeProvider time, Dictionary<string, string?> values, IProcessRunner? runner, bool ownsStateRoot)
    {
        this.StateRoot = stateRoot;
        this.Time = time;
        this._values = values;
        this._loggers = new LoggerFactory([this.Errors, this.Warnings]);
        this._ownsStateRoot = ownsStateRoot;
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        DirectorSettings director = new();
        Assert.Empty(director.Populate(configuration));
        PlayoutSettings playout = new();
        Assert.Empty(playout.Populate(configuration));
        this.Clock = new ProgrammeClock(TestSettings.Programme(configuration));
        this.Timetable = new Timetable(TestSettings.Timetable(configuration), this.Clock);
        this.Paths = new StateRootPaths(stateRoot);
        this.Index = new AsRunIndex(this.Paths, time, this._loggers.CreateLogger<AsRunIndex>());
        NewsroomStatus newsroom = new(PersonaCards.Load(), time, this._loggers.CreateLogger<NewsroomStatus>());
        this.Newsroom = new NewsroomChanges(newsroom);
        this.Log = new AsRunLog(this.Paths, this.Index, newsroom, time);
        this.Scripted = new ScriptedAudioPlayer(time, director.Margin);
        IAudioPlayer player = runner is null
            ? this.Scripted
            : new PwPlayPlayer(runner, this.Paths.Audio, director.Sink, director.Margin, director.SinkControlTimeout, time, this._loggers.CreateLogger<PwPlayPlayer>());
        this.Control = new BroadcastControl(this.Timetable, TestSettings.FeedList(configuration, time), this.Paths, time, this._loggers.CreateLogger<BroadcastControl>());
        this.Mute = new MuteControl(
            this.Control,
            this.Timetable,
            this.Clock,
            player,
            new MuteStore(this.Paths, this._loggers.CreateLogger<MuteStore>()),
            time,
            this._loggers.CreateLogger<MuteControl>());
        RunningOrderStore orders = new(this.Paths);
        this.Reservations = new Reservations(this.Paths, orders, this.Index, this.Timetable, this.Control, time, this._loggers.CreateLogger<Reservations>());
        IOptions<FeedListSettings> feeds = TestSettings.FeedList(configuration, time);
        this._episodes = TestSettings.CreateEpisodeStore(stateRoot, this._loggers.CreateLogger<EpisodeStore>());
        this._phrases = new PhraseIndex(this.Paths, TestSettings.CreateSpeechFiles(stateRoot, time), this._loggers.CreateLogger<PhraseIndex>());

        // No service: a call of the speech host fails the test.
        this._stationPhrases = new StationPhrases(this._phrases, newsroom, new ServiceCollection().BuildServiceProvider(), feeds, Options.Create(director), time, this._loggers.CreateLogger<StationPhrases>());
        this.Filler = new GapFiller(
            orders,
            this.Reservations,
            this._episodes,
            new PairPool(this.Paths, this._loggers.CreateLogger<PairPool>()),
            this.Index,
            this._stationPhrases,
            feeds,
            Options.Create(director),
            TestSettings.Programme(configuration),
            Options.Create(playout));
        SilenceRecorder silences = new(this.Index, this.Log, this.Timetable, this.Clock, this.Control, this.Paths, time, this._loggers.CreateLogger<SilenceRecorder>());
        this.Player = new BlockPlayer(
            player,
            orders,
            this.Log,
            this.Index,
            this.Paths,
            Options.Create(director),
            Options.Create(playout),
            time,
            this.Control,
            this.Mute,
            newsroom,
            this.Reservations,
            this.Filler,
            silences,
            id => this.IsPreparing(id),
            new LoggerFactory([this._playoutErrors]).CreateLogger<BlockPlayer>());
        this.Service = new PlayoutService(
            this.Player,
            orders,
            this.Index,
            this.Timetable,
            this.Control,
            this.Mute,
            silences,
            Options.Create(playout),
            time,
            this._loggers.CreateLogger<PlayoutService>());
    }

    /// <summary>Gets the programme clock.</summary>
    public ProgrammeClock Clock { get; }

    /// <summary>Gets the blocks of a day.</summary>
    public Timetable Timetable { get; }

    /// <summary>Gets what may air: the blocks of the timetable, or a development run.</summary>
    public BroadcastControl Control { get; }

    /// <summary>Gets or sets whether the preparation of a block runs, by its id, which playout asks for a written running order; by default none does.</summary>
    public Func<string, bool> IsPreparing { get; set; } = _ => false;

    /// <summary>Gets the mute control of the service.</summary>
    public MuteControl Mute { get; }

    /// <summary>Gets every change of the states of the personas, those of records that a test writes through <see cref="Log"/> included.</summary>
    public NewsroomChanges Newsroom { get; }

    /// <summary>Gets the error lines of the playout loop, of the mute control and of its file, and of the recorder of silences.</summary>
    public ListLoggerProvider Errors { get; } = new(LogLevel.Error);

    /// <summary>Gets the error lines of the player of the blocks, among them those of the filler.</summary>
    public IReadOnlyList<string> PlayoutErrors => [.. this._playoutErrors.Messages];

    /// <summary>Gets the warning and error lines of the playout loop, of the mute control, of its file, of the as-run index, of the recorder of silences and of the PipeWire player.</summary>
    public ListLoggerProvider Warnings { get; } = new(LogLevel.Warning);

    /// <summary>Gets the state root folder (deleted on dispose by the rig that owns it).</summary>
    public string StateRoot { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the state-root paths.</summary>
    public StateRootPaths Paths { get; }

    /// <summary>Gets the index of the as-run log.</summary>
    public AsRunIndex Index { get; }

    /// <summary>Gets the as-run log service, also for records of an earlier session.</summary>
    public AsRunLog Log { get; }

    /// <summary>Gets the scripted player; unused when the rig plays through a process runner.</summary>
    public ScriptedAudioPlayer Scripted { get; }

    /// <summary>Gets what the blocks hold.</summary>
    public Reservations Reservations { get; }

    /// <summary>Gets the filler of the gaps. A new state root has no fill: a test that wants some seeds episodes, pairs and phrases.</summary>
    public GapFiller Filler { get; }

    /// <summary>Gets the player of one block.</summary>
    public BlockPlayer Player { get; }

    /// <summary>Gets the playout service: the loop from block to block.</summary>
    public PlayoutService Service { get; }

    /// <summary>Creates a rig. Its timetable has one block for each day, from 07:00 to 22:00.</summary>
    /// <param name="now">The fake time at the start.</param>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <param name="runner">A fake process runner: the rig then plays through the PipeWire player.</param>
    /// <returns>The rig.</returns>
    public static PlayoutRig Create(DateTimeOffset now, Action<Dictionary<string, string?>>? adjust = null, IProcessRunner? runner = null)
    {
        string stateRoot = Directory.CreateTempSubdirectory("labradio-playout-").FullName;
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speechPlaceholder);
        DirectorTestHost.AddDayBlock(values);
        adjust?.Invoke(values);
        return new PlayoutRig(stateRoot, new TrackingTimeProvider(now), values, runner, ownsStateRoot: true);
    }

    /// <summary>
    /// Writes a timetable of blocks with sentence pairs in the place of the one block of the day; the first start is that of the on-air
    /// hours too.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="onAirEnd">The end of the on-air hours, <c>HH:mm</c>.</param>
    /// <param name="starts">The starts of the blocks, <c>HH:mm</c>; none for an empty timetable.</param>
    public static void SetBlocks(IDictionary<string, string?> values, string onAirEnd, params string[] starts)
    {
        foreach (string key in values.Keys.Where(k => k.StartsWith(TimetableSettings.TimetableKey, StringComparison.Ordinal)).ToList())
        {
            values.Remove(key);
        }

        if (starts.Length == 0)
        {
            values[TimetableSettings.TimetableKey] = string.Empty;
            return;
        }

        values[ProgrammeSettings.OnAirStartKey] = starts[0];
        values[ProgrammeSettings.OnAirEndKey] = onAirEnd;
        for (int i = 0; i < starts.Length; i++)
        {
            DirectorTestHost.AddBlock(values, i, new TimetableEntry(TimeOnly.ParseExact(starts[i], "HH:mm", CultureInfo.InvariantCulture), News: false, Pairs: true, [DirectorTestHost.PodcastShow.Id], Repeats: null));
        }
    }

    /// <summary>A development run of one block.</summary>
    /// <param name="id">The id of the block.</param>
    /// <param name="start">Its start; null for 07:00.</param>
    /// <param name="length">Its length; null for the 15 hours to 22:00.</param>
    /// <returns>The run.</returns>
    public static DevelopmentRun Run(string id, DateTimeOffset? start = null, TimeSpan? length = null)
    {
        DateTimeOffset startAt = start ?? StartAt;
        TimeSpan lasts = length ?? TimeSpan.FromHours(15);
        return new DevelopmentRun(startAt, (int)lasts.TotalMinutes, FeedId: null, [new RunBlock(id, startAt, startAt + lasts)]);
    }

    /// <summary>Pauses the broadcast and starts a development run in the pause.</summary>
    /// <param name="control">What may go on air; no work of the broadcast goes on.</param>
    /// <param name="run">The run.</param>
    /// <returns>A task that completes when the run is on.</returns>
    public static async Task StartRunAsync(BroadcastControl control, DevelopmentRun run)
    {
        await control.PauseAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.NotNull(await control.TryStartRunAsync(() => Task.FromResult(run), TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Creates a rig over the same state root and settings, as a restart of the director host finds them, with a new clock, player and
    /// service; the state root stays owned by this rig.
    /// </summary>
    /// <param name="now">The fake time of the restart.</param>
    /// <param name="adjust">Changes to the configuration values, such as another timetable.</param>
    /// <returns>The rig after the restart.</returns>
    public PlayoutRig Restart(DateTimeOffset now, Action<Dictionary<string, string?>>? adjust = null)
    {
        Dictionary<string, string?> values = new(this._values);
        adjust?.Invoke(values);
        return new PlayoutRig(this.StateRoot, new TrackingTimeProvider(now), values, runner: null, ownsStateRoot: false);
    }

    /// <summary>
    /// Creates a rig as <see cref="Restart"/> does, over a copy of the state root as it is on disk now, so this rig's session, held in
    /// a play for example, cannot write into the root of the new one; the new rig owns the copy.
    /// </summary>
    /// <param name="now">The fake time of the restart.</param>
    /// <returns>The rig after the restart.</returns>
    public PlayoutRig RestartOnCopy(DateTimeOffset now) =>
        new(StateRootCopy.Create(this.StateRoot), new TrackingTimeProvider(now), this._values, runner: null, ownsStateRoot: true);

    /// <summary>
    /// The standard running order: the ident (unit 0); the date line, the attribution and the first item (unit 1); two further
    /// items (units 2 and 3); the sign-off (unit 4). Seconds 3, 2, 2, 10, 10, 10, 3; every gap 0.5 s except 0 on the last entry.
    /// </summary>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="gainDb">The gain of every entry.</param>
    /// <param name="gaps">The gap after each entry, in seconds; null for the standard gaps.</param>
    /// <returns>The running order.</returns>
    public static RunningOrder Order(DateTimeOffset hardOutAt, double gainDb = 0, double[]? gaps = null)
    {
        (int Unit, EntryKind Kind, double Seconds)[] shape =
        [
            (0, EntryKind.Ident, 3),
            (1, EntryKind.DateLine, 2),
            (1, EntryKind.Attribution, 2),
            (1, EntryKind.NewsItem, 10),
            (2, EntryKind.NewsItem, 10),
            (3, EntryKind.NewsItem, 10),
            (4, EntryKind.SignOff, 3),
        ];
        RunningOrderEntry[] entries = [.. shape.Select((s, i) => Entry(i, s.Unit, s.Kind, s.Seconds, gaps?[i] ?? (i == shape.Length - 1 ? 0 : 0.5), gainDb))];
        return new RunningOrder(ProgrammeId, StartAt, hardOutAt, entries);
    }

    /// <summary>
    /// A running order with a podcast unit: the ident (unit 0, 3 s); the date line, the attribution and an item (unit 1: 2, 2 and
    /// <paramref name="itemSeconds"/>); the link and the episode (unit 2: 4 s and <paramref name="episodeSeconds"/>); the sign-off
    /// (unit 3, 3 s). Every gap 0.5 s except 0 on the last entry; the episode at -12 dB, every other entry at -6 dB.
    /// </summary>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="itemSeconds">The length of the news item.</param>
    /// <param name="episodeSeconds">The length of the episode.</param>
    /// <returns>The running order.</returns>
    public static RunningOrder NewsAndPodcast(DateTimeOffset hardOutAt, double itemSeconds, double episodeSeconds) =>
        new(
            ProgrammeId,
            StartAt,
            hardOutAt,
            [
                Entry(0, 0, EntryKind.Ident, 3, 0.5, -6),
                Entry(1, 1, EntryKind.DateLine, 2, 0.5, -6),
                Entry(2, 1, EntryKind.Attribution, 2, 0.5, -6),
                Entry(3, 1, EntryKind.NewsItem, itemSeconds, 0.5, -6),
                Entry(4, 2, EntryKind.Link, 4, 0.5, -6),
                Entry(5, 2, EntryKind.Episode, episodeSeconds, 0.5, -12),
                Entry(6, 3, EntryKind.SignOff, 3, 0, -6),
            ]);

    /// <summary>
    /// A running order whose only content is a pairs unit: the ident (unit 0); a link and two pairs, each Japanese, the pair pause,
    /// English (unit 1); the sign-off (unit 2). Entries 0 to 6.
    /// </summary>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="daysBefore">The whole days by which the start and the hard out come earlier.</param>
    /// <returns>The running order.</returns>
    public static RunningOrder TwoPairs(DateTimeOffset hardOutAt, string programmeId = ProgrammeId, int daysBefore = 0) =>
        new(
            programmeId,
            StartAt.AddDays(-daysBefore),
            hardOutAt.AddDays(-daysBefore),
            [
                Entry(0, 0, EntryKind.Ident, 3, 0.5),
                Entry(1, 1, EntryKind.Link, 4, 0.5),
                Entry(2, 1, EntryKind.PairJapanese, 2, 3),
                Entry(3, 1, EntryKind.PairEnglish, 2, 0.5),
                Entry(4, 1, EntryKind.PairJapanese, 2, 3),
                Entry(5, 1, EntryKind.PairEnglish, 2, 0.5),
                Entry(6, 2, EntryKind.SignOff, 3, 0),
            ]);

    /// <summary>
    /// A running order whose only content is a podcast unit: the ident (unit 0, 3 s); the link and the episode (unit 1:
    /// <paramref name="linkSeconds"/> and <paramref name="episodeSeconds"/>); the sign-off (unit 2, 3 s). Every gap 0.5 s except 0 on
    /// the last entry.
    /// </summary>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="linkSeconds">The length of the link.</param>
    /// <param name="episodeSeconds">The length of the episode.</param>
    /// <returns>The running order.</returns>
    public static RunningOrder LinkAndEpisode(DateTimeOffset hardOutAt, double linkSeconds, double episodeSeconds) =>
        new(
            ProgrammeId,
            StartAt,
            hardOutAt,
            [
                Entry(0, 0, EntryKind.Ident, 3, 0.5),
                Entry(1, 1, EntryKind.Link, linkSeconds, 0.5),
                Entry(2, 1, EntryKind.Episode, episodeSeconds, 0.5),
                Entry(3, 2, EntryKind.SignOff, 3, 0),
            ]);

    /// <summary>One running-order entry; its audio key is its index digit 64 times.</summary>
    /// <param name="index">The index.</param>
    /// <param name="unit">The unit.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="seconds">The length.</param>
    /// <param name="gapAfter">The gap after it.</param>
    /// <param name="gainDb">The gain.</param>
    /// <returns>The entry.</returns>
    public static RunningOrderEntry Entry(int index, int unit, EntryKind kind, double seconds, double gapAfter, double gainDb = 0) =>
        new(
            index,
            unit,
            kind,
            new string((char)('0' + index), 64),
            seconds,
            gapAfter,
            gainDb,
            "Entry " + index + ".",
            kind == EntryKind.NewsItem ? DirectorTestHost.MainichiSourceName : null,
            kind == EntryKind.NewsItem ? ["https://news.example/" + index] : []);

    /// <summary>Gets the audio file of an entry in the rig's state root.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The path.</returns>
    public string AudioOf(RunningOrderEntry entry) => this.Paths.AudioFile(entry.AudioKey);

    /// <summary>Writes the <c>ended</c> record, <c>played</c>, of each of the first <paramref name="count"/> entries.</summary>
    /// <param name="order">The running order.</param>
    /// <param name="count">The number of entries.</param>
    /// <returns>A task that completes when the records are written.</returns>
    public async Task RecordPlayedAsync(RunningOrder order, int count)
    {
        foreach (RunningOrderEntry entry in order.Entries.Take(count))
        {
            await this.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes the running-order file.</summary>
    /// <param name="order">The running order.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public Task WriteAsync(RunningOrder order) => new RunningOrderStore(this.Paths).WriteAsync(order, TestContext.Current.CancellationToken);

    /// <summary>Writes a running-order file that is not JSON.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public async Task WriteUnreadableOrderAsync(string programmeId = ProgrammeId)
    {
        await this.WriteAsync(Order(StartAt + TimeSpan.FromHours(1)) with { ProgrammeId = programmeId }).ConfigureAwait(false);
        await File.WriteAllTextAsync(this.Paths.RunningOrder(programmeId), "not json", TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Plays one block to the hard out of its running order, advancing each timer that the player creates.</summary>
    /// <param name="programmeId">The block.</param>
    /// <returns>The due times of the timers that the player waited on, in order.</returns>
    public Task<IReadOnlyList<TimeSpan>> AirAsync(string programmeId = ProgrammeId) => this.Time.AdvanceTimersUntilAsync(this.PlayAsync(programmeId));

    /// <summary>
    /// Plays one block to the hard out of its running order; to 22:00 when that cannot be read. It is the last one of its day when the running
    /// order has a sign-off. One that has passed gets its last records.
    /// </summary>
    /// <param name="programmeId">The block.</param>
    /// <returns>A task that completes when the player has finished with the block.</returns>
    public async Task PlayAsync(string programmeId = ProgrammeId)
    {
        RunningOrder? order = null;
        try
        {
            order = await new RunningOrderStore(this.Paths).ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // The player gives such a block its record.
        }

        DateTimeOffset start = order?.StartAt ?? StartAt;
        DateTimeOffset end = order?.HardOutAt ?? StartAt.AddHours(15);
        Block block = new(programmeId, this.Clock.LocalDay(start), start, end, News: false, Pairs: true, [], Repeats: null, Last: order?.Entries.Any(e => e.Kind == EntryKind.SignOff) ?? false);
        await (this.Time.GetUtcNow() < end
            ? this.Player.PlayAsync(block, start, TestContext.Current.CancellationToken)
            : this.Player.CloseAsync(programmeId, end, TestContext.Current.CancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Starts playout, runs it until it is idle, and stops it.</summary>
    /// <param name="blockEnd">The end of the block during which it gets idle.</param>
    /// <returns>A task that completes when playout has stopped.</returns>
    public async Task RunUntilIdleAsync(DateTimeOffset blockEnd)
    {
        await this.Service.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        await this.AdvanceUntilIdleAsync(blockEnd).ConfigureAwait(false);
        await this.Service.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Advances each timer of the started playout until it has nothing to play and waits for the end of the block of that moment; that
    /// timer is not advanced.
    /// </summary>
    /// <param name="blockEnd">The end of that block.</param>
    /// <returns>A task that completes when playout is idle.</returns>
    public Task AdvanceUntilIdleAsync(DateTimeOffset blockEnd) => this.Time.AdvanceTimersToAsync(blockEnd, this.Service.ExecuteTask!);

    /// <summary>Gets the <c>ended</c> records of a programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The records, in file order.</returns>
    public IReadOnlyList<AsRunEntry> Records(string programmeId = ProgrammeId) =>
        [.. this.AllRecords(programmeId).Where(r => r.Event == AsRunEvent.Ended)];

    /// <summary>Gets every as-run record of a programme, whatever its event.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The records, in file order.</returns>
    public IReadOnlyList<AsRunEntry> AllRecords(string programmeId = ProgrammeId) => this.Index.RecordsOf(programmeId);

    /// <inheritdoc/>
    public void Dispose()
    {
        // The dispose only cancels playout, and a record is written to its end: a file of the state root can still be open.
        Task playout = this.Service.ExecuteTask ?? Task.CompletedTask;
        this.Service.Dispose();
        playout.ContinueWith(_ => { }, TaskScheduler.Default).Wait(TestContext.Current.CancellationToken);
        this._loggers.Dispose();
        this._stationPhrases.Dispose();
        this._phrases.Dispose();
        this._episodes.Dispose();
        this.Reservations.Dispose();
        this.Control.Dispose();
        this.Log.Dispose();
        this.Time.Dispose();
        if (this._ownsStateRoot)
        {
            try
            {
                Directory.Delete(this.StateRoot, recursive: true);
            }
            catch (IOException ex)
            {
                // This error hides the one that ended the test, so it carries what playout logged.
                throw new IOException($"{ex.Message} Errors of playout: {string.Join(" | ", this._playoutErrors.Messages)}", ex);
            }
        }
    }
}
