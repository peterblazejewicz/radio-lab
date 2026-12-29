// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Globalization;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Startup;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Startup;

/// <summary>Tests for the start-up checks: the persona cards, the clock-sync wait and the episode meter probe.</summary>
public sealed class StartupChecksTests : IDisposable
{
    private const string FailurePrefix = "Start-up check failed";
    private const string BulletinFile = "bulletin.json";
    private const string SyncWaitKey = "LabRadio:Clock:SyncWait";
    private const string SyncPollIntervalKey = "LabRadio:Clock:SyncPollInterval";
    private const string SyncWait = "00:00:20";
    private const string SyncPollInterval = "00:00:05";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private static readonly DateTimeOffset s_boot = new(2026, 12, 15, 5, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_poll = TimeSpan.ParseExact(SyncPollInterval, "c", CultureInfo.InvariantCulture);
    private static readonly TimeSpan s_syncWait = TimeSpan.ParseExact(SyncWait, "c", CultureInfo.InvariantCulture);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-startup-checks-").FullName;
    private readonly TrackingTimeProvider _time = new(s_boot);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>A clock still unsynchronised after the sync wait stops start-up with a check failure that names the key.</summary>
    [Fact]
    public async Task StartAsync_ClockUnsynchronisedPastSyncWait_ThrowsCheckFailureNamingKeyAsync()
    {
        // Arrange
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script([.. Enumerable.Repeat(TimeSyncStatus.Unsynchronised, 10)]);
        StartupChecks checks = this.Create(probe);

        // Act
        Task start = checks.StartAsync(TestContext.Current.CancellationToken);
        await this.AdvancePollsUntilAsync(start, s_syncWait);

        // Assert
        StartupCheckException ex = await Assert.ThrowsAsync<StartupCheckException>(() => start);
        Assert.Contains(SyncWaitKey, ex.Message, StringComparison.Ordinal);
        Assert.Equal(5, probe.Calls.Count);
        Assert.Equal(s_boot.AddSeconds(20), probe.Calls[^1]);
    }

    /// <summary>A probe that never completes is cut at the sync wait, and start-up stops with a check failure that names the key.</summary>
    [Fact]
    public async Task StartAsync_ProbeNeverCompletes_ThrowsCheckFailureAtSyncWaitAsync()
    {
        // Arrange
        HangingProbe probe = new();
        StartupChecks checks = this.Create(probe);

        // Act
        Task start = checks.StartAsync(TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(s_syncWait);

        // Assert
        StartupCheckException ex = await Assert.ThrowsAsync<StartupCheckException>(() => start);
        Assert.Contains(SyncWaitKey, ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, probe.Calls);
        Assert.Equal(s_boot.AddSeconds(20), this._time.GetUtcNow());
    }

    /// <summary>With the OS seam set to Linux, the registered clock-sync probe is the <c>timedatectl</c> probe.</summary>
    [Fact]
    public void AddDirector_OnLinux_RegistersTimedatectlProbe()
    {
        // Arrange
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(DirectorTestHost.ValidConfig(this._stateRoot, s_speech));

        // Act
        builder.AddDirector(isLinux: true);

        // Assert
        ServiceDescriptor probe = Assert.Single(builder.Services, d => d.ServiceType == typeof(ITimeSyncProbe));
        Assert.Equal(typeof(TimedatectlTimeSyncProbe), probe.ImplementationType);
    }

    /// <summary>With the OS seam set to another OS, the registered clock-sync probe is the unchecked probe.</summary>
    [Fact]
    public void AddDirector_OnOtherOs_RegistersUncheckedProbe()
    {
        // Arrange
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(DirectorTestHost.ValidConfig(this._stateRoot, s_speech));

        // Act
        builder.AddDirector(isLinux: false);

        // Assert
        ServiceDescriptor probe = Assert.Single(builder.Services, d => d.ServiceType == typeof(ITimeSyncProbe));
        Assert.Equal(typeof(UncheckedTimeSyncProbe), probe.ImplementationType);
    }

    /// <summary>A clock that becomes synchronised within the bound lets start-up go on.</summary>
    [Fact]
    public async Task StartAsync_ClockSynchronisedWithinBound_CompletesAsync()
    {
        // Arrange
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script(TimeSyncStatus.Unsynchronised, TimeSyncStatus.Unsynchronised, TimeSyncStatus.Synchronised);
        StartupChecks checks = this.Create(probe);

        // Act
        Task start = checks.StartAsync(TestContext.Current.CancellationToken);
        await this.AdvancePollsUntilAsync(start, s_syncWait);

        // Assert
        await start.ConfigureAwait(true);
        Assert.Equal(3, probe.Calls.Count);
    }

    /// <summary>A forward step of the wall clock during the wait neither ends it nor cuts the probe; the next synchronised probe passes.</summary>
    [Fact]
    public async Task StartAsync_WallClockStepsForwardThenSynchronised_CompletesAsync()
    {
        // Arrange
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script(TimeSyncStatus.Unsynchronised, TimeSyncStatus.Unsynchronised, TimeSyncStatus.Synchronised);
        StartupChecks checks = this.Create(probe);
        long started = this._time.GetTimestamp();

        // Act
        Task start = checks.StartAsync(TestContext.Current.CancellationToken);
        await this.AdvancePollsWithWallStepUntilAsync(start, new TimeSpan(7, 40, 0));

        // Assert
        await start.ConfigureAwait(true);
        Assert.Equal(3, probe.Calls.Count);
        Assert.Equal(TimeSpan.FromSeconds(10), this._time.GetElapsedTime(started));
    }

    /// <summary>A backward step of the wall clock during the wait does not lengthen it: a clock never synchronised fails at the sync wait.</summary>
    [Fact]
    public async Task StartAsync_WallClockStepsBackwardNeverSynchronised_ThrowsCheckFailureAtSyncWaitAsync()
    {
        // Arrange
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script([.. Enumerable.Repeat(TimeSyncStatus.Unsynchronised, 10)]);
        StartupChecks checks = this.Create(probe);
        long started = this._time.GetTimestamp();

        // Act
        Task start = checks.StartAsync(TestContext.Current.CancellationToken);
        await this.AdvancePollsWithWallStepUntilAsync(start, TimeSpan.FromHours(-1));

        // Assert
        StartupCheckException ex = await Assert.ThrowsAsync<StartupCheckException>(() => start);
        Assert.Contains(SyncWaitKey, ex.Message, StringComparison.Ordinal);
        Assert.Equal(5, probe.Calls.Count);
        Assert.Equal(TimeSpan.FromSeconds(20), this._time.GetElapsedTime(started));
    }

    /// <summary>The probe is polled every sync poll interval.</summary>
    [Fact]
    public async Task StartAsync_UnsynchronisedClock_ProbesEverySyncPollIntervalAsync()
    {
        // Arrange
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script(TimeSyncStatus.Unsynchronised, TimeSyncStatus.Unsynchronised, TimeSyncStatus.Unsynchronised);
        StartupChecks checks = this.Create(probe);

        // Act
        Task start = checks.StartAsync(TestContext.Current.CancellationToken);
        await this.AdvancePollsUntilAsync(start, s_syncWait);

        // Assert
        await start.ConfigureAwait(true);
        Assert.Equal([s_boot, s_boot.AddSeconds(5), s_boot.AddSeconds(10), s_boot.AddSeconds(15)], probe.Calls);
    }

    /// <summary>The unchecked probe logs "not checked" with the OS name, and start-up goes on.</summary>
    [Fact]
    public async Task StartAsync_UncheckedProbe_LogsNotCheckedWithOsNameAndCompletesAsync()
    {
        // Arrange
        ListLoggerProvider logs = new();
        using ILoggerFactory factory = LoggerFactory.Create(logging => logging.AddProvider(logs));
        UncheckedTimeSyncProbe probe = new(factory.CreateLogger<UncheckedTimeSyncProbe>());
        StartupChecks checks = this.Create(probe);
        string os = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "other";

        // Act
        await checks.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        string line = Assert.Single(logs.Messages);
        Assert.Contains("not checked", line, StringComparison.Ordinal);
        Assert.Contains(os, line, StringComparison.Ordinal);
    }

    /// <summary>In the host, the checks finish before any other director hosted service starts.</summary>
    [Fact]
    public async Task Start_Host_ChecksFinishBeforeOtherHostedServicesStartAsync()
    {
        // Arrange
        ConcurrentQueue<string> order = new();
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script(TimeSyncStatus.Unsynchronised);
        Task<DirectorTestHost> starting = DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            this._time,
            adjust: values =>
            {
                values[SyncWaitKey] = SyncWait;
                values[SyncPollIntervalKey] = SyncPollInterval;
            },
            configure: builder =>
            {
                builder.Services.AddSingleton<ITimeSyncProbe>(new RecordingProbe(probe, order));
                builder.Services.AddHostedService(_ => new RecordingService(order));
            });

        // Act
        await this.AdvancePollsUntilAsync(starting, s_syncWait);
        using DirectorTestHost host = await starting.ConfigureAwait(true);

        // Assert
        Assert.Equal(["probe Unsynchronised", "probe Synchronised", "service"], order);
    }

    /// <summary>Through the start-up exit, a clock never synchronised ends the director with exit code 78 and names the key.</summary>
    [Fact]
    public async Task RunStartup_ClockNeverSynchronised_Exits78AndNamesKeyAsync()
    {
        // Arrange
        FakeTimeSyncProbe probe = new(this._time);
        probe.Script([.. Enumerable.Repeat(TimeSyncStatus.Unsynchronised, 100)]);
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values[SyncWaitKey] = SyncWait;
        values[SyncPollIntervalKey] = SyncPollInterval;

        // Act
        Task<(int ExitCode, IReadOnlyCollection<string> Errors)> run = DirectorTestHost.RunStartupAsync(values, builder =>
        {
            builder.Services.AddSingleton<TimeProvider>(this._time);
            builder.Services.AddSingleton<ITimeSyncProbe>(probe);
        });
        await this.AdvancePollsUntilAsync(run, s_syncWait);
        (int exitCode, IReadOnlyCollection<string> errors) = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(errors, line => line.StartsWith(FailurePrefix, StringComparison.Ordinal) && line.Contains(SyncWaitKey, StringComparison.Ordinal));
    }

    /// <summary>A missing persona card ends the director with exit code 78 and one line that names the card.</summary>
    [Fact]
    public async Task RunStartup_MissingPersonaCard_Exits78AndNamesTheCardAsync()
    {
        // Arrange
        PersonaCards cards = PersonaCards.FromFiles(PersonaCards.EmbeddedFiles().Where(f => f.Name != BulletinFile));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await this.RunWithCardsAsync(cards);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Equal(
            FailurePrefix + ": Card bulletin: the card is missing.",
            Assert.Single(errors, line => line.StartsWith(FailurePrefix, StringComparison.Ordinal)));
    }

    /// <summary>Persona cards that are not valid end the director with exit code 78 and one line that names each card and field.</summary>
    [Fact]
    public async Task RunStartup_InvalidPersonaCards_Exits78AndNamesEachCardAndFieldAsync()
    {
        // Arrange
        PersonaCards cards = PersonaCards.FromFiles(PersonaCards.EmbeddedFiles().Select(f => f.Name switch
        {
            BulletinFile => (f.Name, f.Text.Replace("\"mechanical\"", "\"human\"", StringComparison.Ordinal)),
            "voice.json" => (f.Name, f.Text.Replace("\"number\": 9", "\"number\": 99", StringComparison.Ordinal)),
            _ => f,
        }));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await this.RunWithCardsAsync(cards);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Equal(
            FailurePrefix + ": Card bulletin: kind: is not a known value. Card voice: number: is not the number of a persona.",
            Assert.Single(errors, line => line.StartsWith(FailurePrefix, StringComparison.Ordinal)));
    }

    /// <summary>
    /// With an unavailable episode meter, start-up writes one log line that names the
    /// meter as unavailable, and the host starts; an available meter gives one line that says so.
    /// </summary>
    /// <param name="available">Whether the meter is available.</param>
    /// <param name="line">The expected log line.</param>
    [Theory]
    [InlineData(false, "Episode meter FakeEpisodeMeter (libsndfile.so.1) not available: the podcast is omitted, episode_unreadable, before any request.")]
    [InlineData(true, "Episode meter FakeEpisodeMeter (libsndfile.so.1) available.")]
    public async Task Start_EpisodeMeter_LogsOneLineAndHostStartsAsync(bool available, string line)
    {
        // Arrange
        FakeEpisodeMeter meter = new(available);

        // Act
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer(), this._time, configure: builder =>
        {
            builder.Services.RemoveAll<IEpisodeMeter>();
            builder.Services.AddSingleton<IEpisodeMeter>(meter);
        });

        // Assert
        Assert.Equal([line], host.Logs.Messages.Where(m => m.StartsWith("Episode meter", StringComparison.Ordinal)));
        Assert.True(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.IsCancellationRequested);
    }

    /// <summary>
    /// Advances the clock one sync poll at a time until <paramref name="work"/> completes. Each probe is cut at the time left to the
    /// sync wait, so each poll first creates that cut timer and then the poll timer; the clock moves only after both exist. When the
    /// work completes, the pending wait for the next poll is cancelled, so it takes no timer that the host creates later. More polls
    /// than the sync wait holds fail the test.
    /// </summary>
    /// <param name="work">The start-up under test.</param>
    /// <param name="syncWait">The configured sync wait: the cut timer of the first probe.</param>
    /// <returns>A task that completes when the work completes.</returns>
    private async Task AdvancePollsUntilAsync(Task work, TimeSpan syncWait)
    {
        int maxPolls = (int)(syncWait / s_poll);
        using CancellationTokenSource pending = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int polls = 0;
        for (TimeSpan left = syncWait; ; left -= s_poll)
        {
            Assert.True(polls <= maxPolls, $"The start-up made more than {maxPolls} sync polls.");
            Task poll = this.WaitForPollAsync(left, pending.Token);
            if (await Task.WhenAny(work, poll).ConfigureAwait(false) == work)
            {
                await pending.CancelAsync().ConfigureAwait(false);
                try
                {
                    await poll.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested)
                {
                }

                return;
            }

            this._time.Advance(s_poll);
            polls++;
        }
    }

    /// <summary>
    /// Advances the clock one sync poll at a time until <paramref name="work"/> completes, and steps the wall clock by
    /// <paramref name="wallStep"/> during the first poll interval. Each poll creates the cut timer of its probe and then the poll timer;
    /// both are taken by count, not by due time, because a cut measured on the wall clock changes with the step. The clock moves only
    /// after both exist. More polls than the sync wait holds fail the test, so a wait that a backward step lengthens ends on its own.
    /// </summary>
    /// <param name="work">The start-up under test.</param>
    /// <param name="wallStep">The step of the wall clock; negative steps backward.</param>
    /// <returns>A task that completes when the work completes.</returns>
    private async Task AdvancePollsWithWallStepUntilAsync(Task work, TimeSpan wallStep)
    {
        int maxPolls = (int)(s_syncWait / s_poll);
        using CancellationTokenSource pending = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        for (int polls = 0; ; polls++)
        {
            Assert.True(polls <= maxPolls, $"The start-up made more than {maxPolls} sync polls.");
            Task poll = this._time.WaitForTimersAsync(2, pending.Token);
            if (await Task.WhenAny(work, poll).ConfigureAwait(false) == work)
            {
                await pending.CancelAsync().ConfigureAwait(false);
                try
                {
                    await poll.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested)
                {
                }

                return;
            }

            if (polls == 0)
            {
                this._time.StepWallClock(wallStep);
            }

            this._time.Advance(s_poll);
        }
    }

    /// <summary>Waits for the cut timer of one probe and then for the poll timer after it.</summary>
    private async Task WaitForPollAsync(TimeSpan left, CancellationToken cancellationToken)
    {
        await this._time.WaitForTimerAsync(left, cancellationToken).ConfigureAwait(false);
        await this._time.WaitForTimerAsync(s_poll, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the start of the director with other persona cards.</summary>
    private Task<(int ExitCode, IReadOnlyCollection<string> Errors)> RunWithCardsAsync(PersonaCards cards) =>
        DirectorTestHost.RunStartupAsync(DirectorTestHost.ValidConfig(this._stateRoot, s_speech), builder => builder.Services.AddSingleton(cards));

    private StartupChecks Create(ITimeSyncProbe probe)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values[SyncWaitKey] = SyncWait;
        values[SyncPollIntervalKey] = SyncPollInterval;
        ProgrammeSettings settings = new();
        Assert.Empty(settings.Populate(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
        return new StartupChecks(probe, Options.Create(settings), PersonaCards.Load(), GateData.Load(), GateData.LoadWireCredits(), new FakeEpisodeMeter(), this._time, NullLogger<StartupChecks>.Instance);
    }

    /// <summary>A probe that never completes until its token is cancelled.</summary>
    private sealed class HangingProbe : ITimeSyncProbe
    {
        private int _calls;

        public int Calls => Volatile.Read(ref this._calls);

        public async Task<TimeSyncStatus> ProbeAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._calls);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return TimeSyncStatus.Synchronised;
        }
    }

    /// <summary>Wraps a probe and records each answer in the shared order.</summary>
    private sealed class RecordingProbe(FakeTimeSyncProbe inner, ConcurrentQueue<string> order) : ITimeSyncProbe
    {
        public async Task<TimeSyncStatus> ProbeAsync(CancellationToken cancellationToken)
        {
            TimeSyncStatus status = await inner.ProbeAsync(cancellationToken).ConfigureAwait(false);
            order.Enqueue($"probe {status}");
            return status;
        }
    }

    /// <summary>A hosted service registered after the director's own; it records its start in the shared order.</summary>
    private sealed class RecordingService(ConcurrentQueue<string> order) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            order.Enqueue("service");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
