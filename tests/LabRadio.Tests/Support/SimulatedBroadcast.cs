// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>
/// A broadcast day on a fake clock with every service of the director that works by the clock: the feeds, the preparations, the phrases,
/// the stock of episodes, the clean-up and playout. The clock moves from one due time to the next one, and only while the work of all these
/// waits for it, so no work is cut because the clock ran ahead of it. Only the clean-up and the later looks of the phrases have no such
/// wait, because nothing of theirs is due at a time. A play waits on the clock for its length.
/// </summary>
internal sealed class SimulatedBroadcast : IDisposable
{
    private static readonly DateOnly s_day = new(2026, 12, 15);

    /// <summary>The time between two touches of the file of the entry on air, which is no wait of playout for something to do.</summary>
    private static readonly TimeSpan s_touchInterval = TimeSpan.FromSeconds(10);

    /// <summary>The work between the last step of a preparation and the end that it tells, of which no timer and no signal tells.</summary>
    private const string EndOfAPreparation = "the end of a preparation";

    private readonly Stack<ProgrammeRig> _hosts = new();
    private readonly List<ScriptedAudioPlayer> _players = [];
    private readonly Dictionary<string, (string Text, DateTimeOffset At)> _written = [];

    private SimulatedBroadcast()
    {
    }

    /// <summary>Gets the host of the last start.</summary>
    public ProgrammeRig Host => this._hosts.Peek();

    /// <summary>Gets the player of the last start.</summary>
    public ScriptedAudioPlayer Player => this._players[^1];

    /// <summary>Gets the blocks of the day.</summary>
    public IReadOnlyList<Block> Blocks => this.Host.Services.GetRequiredService<Timetable>().BlocksOf(s_day);

    /// <summary>Gets the records of the last host.</summary>
    public AsRunIndex AsRun => this.Host.Services.GetRequiredService<AsRunIndex>();

    /// <summary>A time of the day.</summary>
    /// <param name="hour">The hour.</param>
    /// <param name="minute">The minute.</param>
    /// <returns>The time.</returns>
    public static DateTimeOffset At(int hour, int minute = 0) => new(s_day, new TimeOnly(hour, minute), TimeSpan.Zero);

    /// <summary>Starts the director.</summary>
    /// <param name="now">The time of the start.</param>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <param name="content">What there is to air.</param>
    /// <param name="configure">More changes to the builder of every host.</param>
    /// <returns>The broadcast, with every phrase of the station spoken.</returns>
    public static async Task<SimulatedBroadcast> StartAsync(
        DateTimeOffset now,
        Action<IDictionary<string, string?>> adjust,
        BroadcastContent content,
        Action<WebApplicationBuilder>? configure = null)
    {
        SimulatedBroadcast broadcast = new();
        try
        {
            broadcast._hosts.Push(await ProgrammeRig.StartAsync(adjust, broadcast.Configure + configure, now, meter: content.Meter, seed: content.SeedAsync).ConfigureAwait(false));
            broadcast.Host.Model.Script(BroadcastContent.Briefs);
            await broadcast.SettleAtStartAsync().ConfigureAwait(false);
            return broadcast;
        }
        catch
        {
            broadcast.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Kills the director where it is and starts the next one on a copy of its state root. The killed one keeps its own root, clock and
    /// player, and does nothing more, because its clock stands still.
    /// </summary>
    /// <param name="now">The time of the start.</param>
    /// <returns>A task that completes when the new director waits for the clock.</returns>
    public async Task RestartAsync(DateTimeOffset now)
    {
        this._hosts.Push(await this.Host.RestartOnCopyAsync(now).ConfigureAwait(false));
        await this.SettleAtStartAsync().ConfigureAwait(false);
    }

    /// <summary>Moves the clock on, from one due time to the next one, and waits at each for the work that begins there.</summary>
    /// <param name="until">The time at which the clock stops.</param>
    /// <returns>A task that completes when all work waits for the clock there.</returns>
    public async Task RunToAsync(DateTimeOffset until)
    {
        TrackingTimeProvider time = this.Host.Time;
        while (true)
        {
            await this.SettleAsync().ConfigureAwait(false);
            long left = until.UtcTicks - time.GetTimestamp();
            if (left <= 0)
            {
                return;
            }

            long due = time.Running.Where(t => !IsTouch(t)).Min(t => t.DueAt!.Value) - time.GetTimestamp();
            time.Advance(TimeSpan.FromTicks(Math.Min(due, left)));
        }
    }

    /// <summary>What the day left behind, for its checks.</summary>
    /// <returns>The state.</returns>
    public DayLeft Left()
    {
        StateRootPaths paths = new(this.Host.Host.StateRoot);
        (IReadOnlyList<AsRunEntry> records, int unreadable) = LabRadio.Shared.Storage.JsonLines.ReadCounted<AsRunEntry>(paths.AsRun, NullLogger.Instance);
        ILookup<bool, string> isFill = Directory.GetFiles(Path.Combine(this.Host.Host.StateRoot, "running-orders"))
            .ToLookup(f => f.EndsWith(".fill.json", StringComparison.Ordinal), File.ReadAllText);
        string[] stocked = [.. this._hosts.SelectMany(h => h.Host.Logs.Messages).Where(m => m.StartsWith("Episode for the stock:", StringComparison.Ordinal))];
        List<string> requested =
        [
            .. this.Host.Enclosures.Requests.Where(r => r.Path.StartsWith(ProgrammeRig.EnclosurePathPrefix, StringComparison.Ordinal))
                .Select(r => EpisodeStoreSeed.EpisodeIdOrigin + Path.GetFileNameWithoutExtension(r.Path)),
        ];

        // Each line of the stock stands for one request of its own; every other request is one of a preparation.
        foreach (string line in stocked)
        {
            int index = requested.FindIndex(id => line.Contains(id + ";", StringComparison.Ordinal));
            if (index >= 0)
            {
                requested.RemoveAt(index);
            }
        }

        return new DayLeft(
            [.. this.Blocks.Select(b => b.Id)],
            [.. isFill[false]],
            [.. isFill[true]],
            [.. this._written.Values],
            [.. records.Where(r => r.ProgrammeId.StartsWith("2026-12-15T", StringComparison.Ordinal))],
            unreadable,
            [],
            requested,
            [.. this._players.SelectMany(p => p.Plays).Select(p => Path.GetFileNameWithoutExtension(p.Path))])
        {
            Repeats = this.Blocks.Where(b => b.Repeats is not null).ToDictionary(b => b.Id, b => b.Repeats!),
        };
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        while (this._hosts.TryPop(out ProgrammeRig? host))
        {
            host.Dispose();
        }
    }

    /// <summary>Whether a timer is that of the next touch of the file of the entry on air.</summary>
    private static bool IsTouch(RunningTimer timer) => timer.Owner == nameof(PlayoutService) && timer.DueTime == s_touchInterval;

    /// <summary>Adds the services that work by the clock and the player to a host, and names the timers of those that always have one.</summary>
    private void Configure(WebApplicationBuilder builder)
    {
        TrackingTimeProvider time = (TrackingTimeProvider)builder.Services.Last(s => s.ServiceType == typeof(TimeProvider)).ImplementationInstance!;
        ScriptedAudioPlayer player = new(time, TimeSpan.FromSeconds(5)) { Unscripted = _ => ScriptedResult.Timed };
        this._players.Add(player);
        IServiceCollection services = builder.Services;
        services.AddSingleton<IAudioPlayer>(player);

        // Without a jitter each fetch is due at a whole millisecond, as a timer is; else its loop turns until the clock moves on.
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<FetchEtiquetteRegistry>(sp, new FixedRandom(0.5)));
        ServiceDescriptor playout = services.Single(s => s.ServiceType == typeof(IHostedService) && s.ImplementationFactory is Func<IServiceProvider, PlayoutService>);
        services[services.IndexOf(playout)] = ServiceDescriptor.Singleton<IHostedService>(sp =>
        {
            time.WakeOf = () => sp.GetRequiredService<BroadcastControl>().Changed;
            return new Named(sp.GetRequiredService<PlayoutService>(), time);
        });
        services.AddSingleton<IHostedService>(sp => new Named(ActivatorUtilities.CreateInstance<FeedSourceService>(sp), time));
        services.AddSingleton<IHostedService>(sp => new Named(ActivatorUtilities.CreateInstance<PreparationScheduler>(sp), time));
        services.AddHostedService(sp => sp.GetRequiredService<StationPhrases>());
        services.AddSingleton<EpisodeStock>();
        services.AddSingleton<IHostedService>(sp => new Named(ActivatorUtilities.CreateInstance<StockLooks>(sp), time));
        services.AddHostedService<StateCleanup>();
    }

    /// <summary>Waits until every phrase of the station is spoken, then as <see cref="SettleAsync"/>.</summary>
    private async Task SettleAtStartAsync()
    {
        StationPhrases phrases = this.Host.Services.GetRequiredService<StationPhrases>();
        foreach (string text in StationPhrases.TextsOf(this.Host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds, []))
        {
            await Eventually.HoldsAsync(async () => await phrases.FindAsync(text, TestContext.Current.CancellationToken).ConfigureAwait(false) is not null).ConfigureAwait(false);
        }

        await this.SettleAsync().ConfigureAwait(false);
    }

    /// <summary>Waits until all work of the director waits for the clock; then keeps the running orders that are new.</summary>
    private async Task SettleAsync()
    {
        TrackingTimeProvider time = this.Host.Time;
        BroadcastControl control = this.Host.Services.GetRequiredService<BroadcastControl>();
        while (true)
        {
            // Both taken before the look: each step towards the wait for the clock sets or ends a timer, or is the end of a preparation.
            Task timers = time.Changed;
            Task ended = control.Changed;
            if (this.Working() is not { } work)
            {
                break;
            }

            if (work == EndOfAPreparation)
            {
                await Eventually.HoldsAsync(() => this.Working() != EndOfAPreparation).ConfigureAwait(false);
                continue;
            }

            try
            {
                await Task.WhenAny(timers, ended).WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw new OperationCanceledException($"At {time.GetUtcNow():O} the clock waited for {work}.");
            }
        }

        foreach (Block block in this.Blocks.Where(b => !this._written.ContainsKey(b.Id)))
        {
            string path = Path.Combine(this.Host.Host.StateRoot, "running-orders", block.Id + ".json");
            if (File.Exists(path))
            {
                this._written.Add(block.Id, (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken).ConfigureAwait(false), time.GetUtcNow()));
            }
        }
    }

    /// <summary>
    /// What does not wait for the clock; null when everything does. The scheduler of the preparations waits for the time of the next one, but
    /// for the end of one when all places are taken. A preparation that waits for the download of another one counts as at work, so a day
    /// cannot have two that want one at the same time. Playout that a change wakes has its old wait until it runs: were the clock to move
    /// then, playout would take the time that is left before the move and wait for it after the move. A day has no pause.
    /// </summary>
    private string? Working()
    {
        IServiceProvider services = this.Host.Services;
        IReadOnlyList<RunningTimer> timers = this.Host.Time.Running;
        ILookup<string?, RunningTimer> waits = timers.Where(t => !t.IsLimit && !IsTouch(t)).ToLookup(t => t.Owner);
        if (timers.FirstOrDefault(t => t.DueAt is not { } at || at <= this.Host.Time.GetTimestamp()) is { } due)
        {
            // Another thread that has just set a timer can run what is due for the one that moves the clock: it still has to, or it has since the
            // list was taken, and then the timer has no due time any more.
            return $"what {due.Owner} does after {due.DueTime}";
        }

        if (timers.FirstOrDefault(limit => limit.IsLimit && !timers.Any(t => !t.IsLimit && t.IsUnder(limit))) is { } busy)
        {
            return $"work of {busy.Owner} under a limit of {busy.DueTime}";
        }

        Func<string, bool> isPreparing = services.GetRequiredService<Func<string, bool>>();
        string[] preparing = [.. this.Blocks.Select(b => b.Id).Where(isPreparing)];
        return !waits[nameof(PlayoutService)].Any() ? "playout"
            : !waits[nameof(StockLooks)].Any() ? "the stock"
            : waits[nameof(FeedSourceService)].Count() < services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds.Count ? "the feeds"
            : timers.Count(t => t.IsLimit && t.IsOutermost && t.Owner == nameof(PreparationScheduler)) < preparing.Length ? "the preparation of " + string.Join(", ", preparing)
            : preparing.Length < PreparationScheduler.Places && !waits[nameof(PreparationScheduler)].Any(t => t.IsOutermost) ? "the start of the next preparation"
            : preparing.Length == 0 && !HasEveryPreparationEnded() ? EndOfAPreparation
            : waits[nameof(PlayoutService)].Any(t => t.Wake?.IsCompleted == true) ? "the look of playout after a change"
            : null;

        // A block is no longer in preparation shortly before playout is told so, but the stock may begin a turn only after that.
        bool HasEveryPreparationEnded()
        {
            BroadcastControl control = services.GetRequiredService<BroadcastControl>();
            if (!control.TryBegin(BroadcastWork.Download))
            {
                return false;
            }

            control.End(BroadcastWork.Download);
            return true;
        }
    }

    /// <summary>
    /// The looks at the stock of episodes, each a minute after the one before it. The timer of the service itself runs on during a look, so
    /// it does not tell whether one goes on.
    /// </summary>
    /// <param name="stock">The stock.</param>
    /// <param name="time">The clock.</param>
    private sealed class StockLooks(EpisodeStock stock, TimeProvider time) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken).ConfigureAwait(false);
                await stock.LookAsync(stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>A service of the host whose timers have the name of its type.</summary>
    /// <param name="service">The service.</param>
    /// <param name="time">The clock.</param>
    private sealed class Named(BackgroundService service, TrackingTimeProvider time) : IHostedService, IDisposable
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            // The name ends with this method; the work that the service starts keeps it.
            time.Owner = service.GetType().Name;
            await service.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        public Task StopAsync(CancellationToken cancellationToken) => service.StopAsync(cancellationToken);

        public void Dispose() => service.Dispose();
    }
}
