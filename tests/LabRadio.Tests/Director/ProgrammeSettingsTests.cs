// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the programme and clock settings.</summary>
public sealed class ProgrammeSettingsTests : IDisposable
{
    private const string TimeZoneKey = "LabRadio:Programme:TimeZone";
    private const string OnAirStartKey = "LabRadio:Programme:OnAirStart";
    private const string OnAirEndKey = "LabRadio:Programme:OnAirEnd";
    private const string SlotTimeKey = "LabRadio:Programme:SlotTime";
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const string NewsBudgetKey = "LabRadio:Programme:NewsBudget";
    private const string LastGoodBudgetKey = "LabRadio:Programme:LastGoodBudget";
    private const string RunningOrderBudgetKey = "LabRadio:Programme:RunningOrderBudget";
    private const string MinimumLengthKey = "LabRadio:Programme:MinimumLength";
    private const string EntryGapKey = "LabRadio:Programme:EntryGap";
    private const string PairsBudgetKey = "LabRadio:Programme:PairsBudget";
    private const string PairPauseKey = "LabRadio:Programme:PairPause";
    private const string SyncWaitKey = "LabRadio:Clock:SyncWait";
    private const string SyncPollIntervalKey = "LabRadio:Clock:SyncPollInterval";
    private const string HealthWaitKey = "LabRadio:Writer:HealthWait";
    private const string CallBudgetKey = "LabRadio:Speech:CallBudget";
    private const string PodcastBudgetKey = "LabRadio:Programme:PodcastBudget";
    private const string RequestTimeoutKey = "LabRadio:Feed:RequestTimeout";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-programme-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each required key missing stops start-up with exit 78 and one line that names it.</summary>
    [Theory]
    [InlineData(TimeZoneKey)]
    [InlineData(OnAirStartKey)]
    [InlineData(OnAirEndKey)]
    [InlineData(PreparationLeadKey)]
    [InlineData(NewsBudgetKey)]
    [InlineData(LastGoodBudgetKey)]
    [InlineData(RunningOrderBudgetKey)]
    [InlineData(MinimumLengthKey)]
    [InlineData(EntryGapKey)]
    [InlineData(SyncWaitKey)]
    [InlineData(SyncPollIntervalKey)]
    public async Task Start_EachKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>Each invalid value stops start-up with exit 78 and one line that names the key, never the value.</summary>
    [Theory]
    [InlineData(TimeZoneKey, "Nope/Not-A-Zone")]
    [InlineData(TimeZoneKey, "")]
    [InlineData(OnAirStartKey, "6:00")]
    [InlineData(OnAirStartKey, "24:00")]
    [InlineData(OnAirStartKey, "06:00:00")]
    [InlineData(OnAirStartKey, "not-a-time")]
    [InlineData(OnAirEndKey, "25:00")]
    [InlineData(PreparationLeadKey, "00:00:59")]
    [InlineData(PreparationLeadKey, "02:00:01")]
    [InlineData(PreparationLeadKey, "not-a-duration")]
    [InlineData(NewsBudgetKey, "00:00:29")]
    [InlineData(NewsBudgetKey, "01:00:01")]
    [InlineData(RunningOrderBudgetKey, "00:00:09")]
    [InlineData(RunningOrderBudgetKey, "00:30:01")]
    [InlineData(MinimumLengthKey, "00:00:09")]
    [InlineData(MinimumLengthKey, "00:30:01")]
    [InlineData(EntryGapKey, "-00:00:01")]
    [InlineData(EntryGapKey, "00:00:05.001")]
    [InlineData(SyncWaitKey, "00:00:00.5")]
    [InlineData(SyncWaitKey, "00:30:01")]
    [InlineData(SyncPollIntervalKey, "00:00:00.5")]
    [InlineData(SyncPollIntervalKey, "00:01:01")]
    public async Task Start_EachInvalidValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        if (value.Length > 0)
        {
            Assert.DoesNotContain(value, line, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The start time of the one programme of the earlier builds, still set, stops start-up with exit 78 and one line that names its key, never
    /// the value: the timetable gives the starts now, and a time that nothing reads would mislead.
    /// </summary>
    /// <param name="value">The value of the old setting; also an empty one counts as set.</param>
    [Theory]
    [InlineData("07:00")]
    [InlineData("7am-local")]
    [InlineData("")]
    public async Task Start_SlotTimeStillSet_Exits78AndNamesOnlyKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SlotTimeKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(SlotTimeKey, line, StringComparison.Ordinal);
        if (value.Length > 0)
        {
            Assert.DoesNotContain(value, line, StringComparison.Ordinal);
        }
    }

    /// <summary>A Windows time-zone id is refused even where the OS resolves it.</summary>
    [Fact]
    public async Task Start_WindowsZoneId_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[TimeZoneKey] = "Tokyo Standard Time";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TimeZoneKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("Tokyo Standard Time", line, StringComparison.Ordinal);
    }

    /// <summary>Each broken cross-check of the configuration stops start-up and names the key.</summary>
    /// <param name="namedKey">The key the line must name.</param>
    /// <param name="changes">The changed values, <c>key=value</c> pairs separated by <c>;</c>.</param>
    [Theory]
    [InlineData(OnAirEndKey, OnAirEndKey + "=06:00")]
    [InlineData(NewsBudgetKey, NewsBudgetKey + "=00:01:00;" + HealthWaitKey + "=00:01:00")]
    [InlineData(RunningOrderBudgetKey, RunningOrderBudgetKey + "=00:00:30;" + CallBudgetKey + "=00:00:30")]
    [InlineData(SyncPollIntervalKey, SyncWaitKey + "=00:00:05;" + SyncPollIntervalKey + "=00:00:05")]
    [InlineData(MinimumLengthKey, PreparationLeadKey + "=00:16:00;" + MinimumLengthKey + "=00:08:01")]
    public async Task Start_BrokenCrossCheck_Exits78AndNamesKeyAsync(string namedKey, string changes)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        Apply(values, changes);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(namedKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A missing pairs budget stops start-up with exit 78 and one line that names the key, never a value.</summary>
    [Fact]
    public async Task Start_PairsBudgetMissing_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(PairsBudgetKey);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(PairsBudgetKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A missing pair pause stops start-up with exit 78 and one line that names the key, never a value.</summary>
    [Fact]
    public async Task Start_PairPauseMissing_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(PairPauseKey);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(PairPauseKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>
    /// A preparation lead equal to the news, last-good-bulletin, larger branch and running-order budgets together does not cover them:
    /// exit 78 and one line that names every key of the rule.
    /// </summary>
    [Fact]
    public async Task Start_PreparationLeadEqualToBudgetSum_Exits78AndNamesEveryKeyOfTheRuleAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PreparationLeadKey] = "00:15:10";
        values[NewsBudgetKey] = "00:10:00";
        values[LastGoodBudgetKey] = "00:00:10";
        values[PairsBudgetKey] = "00:02:00";
        values[RunningOrderBudgetKey] = "00:03:00";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.All(
            [PreparationLeadKey, NewsBudgetKey, LastGoodBudgetKey, PairsBudgetKey, PodcastBudgetKey, RunningOrderBudgetKey],
            key => Assert.Contains(key, line, StringComparison.Ordinal));
    }

    /// <summary>A preparation lead one second above the news, last-good-bulletin, pairs and running-order budgets together starts.</summary>
    [Fact]
    public async Task Start_PreparationLeadAboveBudgetSum_StartsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[PreparationLeadKey] = "00:15:11";
                v[NewsBudgetKey] = "00:10:00";
                v[LastGoodBudgetKey] = "00:00:10";
                v[PairsBudgetKey] = "00:02:00";
                v[RunningOrderBudgetKey] = "00:03:00";
            }).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds((15 * 60) + 11), settings.PreparationLead);
    }

    /// <summary>A minimum length of exactly half of the preparation lead starts.</summary>
    [Fact]
    public async Task Start_MinimumLengthOfHalfThePreparationLead_StartsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => Apply(v, PreparationLeadKey + "=00:16:00;" + MinimumLengthKey + "=00:08:00")).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(8), settings.MinimumLength);
    }

    /// <summary>Each pairs value out of its range, or a pairs budget not above the speech call budget, stops start-up and names the key.</summary>
    [Theory]
    [InlineData(PairsBudgetKey, "00:00:29")]
    [InlineData(PairsBudgetKey, "00:30:01")]
    [InlineData(PairsBudgetKey, "00:00:30")]
    [InlineData(PairPauseKey, "00:00:10.001")]
    [InlineData(PairPauseKey, "3")]
    public async Task Start_InvalidPairsValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The range limits of the pairs budget and the pair pause are accepted and read.</summary>
    /// <param name="changes">The changed values, <c>key=value</c> pairs separated by <c>;</c>.</param>
    /// <param name="pairsBudgetSeconds">The expected pairs budget in seconds.</param>
    /// <param name="pairPauseSeconds">The expected pair pause in seconds.</param>
    [Theory]
    [InlineData(PairsBudgetKey + "=00:00:30;" + CallBudgetKey + "=00:00:20;" + PairPauseKey + "=00:00:00", 30, 0)]
    [InlineData(PairsBudgetKey + "=00:30:00;" + PreparationLeadKey + "=01:00:00;" + PairPauseKey + "=00:00:10", 1800, 10)]
    public async Task Start_PairsLimitValues_AreAcceptedAndReadAsync(string changes, int pairsBudgetSeconds, int pairPauseSeconds)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => Apply(v, changes)).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(pairsBudgetSeconds), settings.PairsBudget);
        Assert.Equal(TimeSpan.FromSeconds(pairPauseSeconds), settings.PairPause);
    }

    /// <summary>A podcast budget out of its range, or not above the feed request timeout, stops start-up and names the key, never the value.</summary>
    /// <param name="value">The invalid podcast budget; the test host's request timeout is 30 s.</param>
    [Theory]
    [InlineData("00:00:29")]
    [InlineData("00:30:01")]
    [InlineData("00:00:30")]
    public async Task Start_InvalidPodcastBudget_Exits78AndNamesOnlyKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PodcastBudgetKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(PodcastBudgetKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The range limits of the podcast budget are accepted and read.</summary>
    /// <param name="changes">The changed values, <c>key=value</c> pairs separated by <c>;</c>.</param>
    /// <param name="podcastBudgetSeconds">The expected podcast budget in seconds.</param>
    [Theory]
    [InlineData(PodcastBudgetKey + "=00:00:30;" + RequestTimeoutKey + "=00:00:29", 30)]
    [InlineData(PodcastBudgetKey + "=00:30:00;" + PreparationLeadKey + "=01:00:00", 30 * 60)]
    public async Task Start_PodcastBudgetLimits_AreAcceptedAndReadAsync(string changes, int podcastBudgetSeconds)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => Apply(v, changes)).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(podcastBudgetSeconds), settings.PodcastBudget);
    }

    /// <summary>
    /// A last-good-bulletin budget out of its range stops start-up and names the key, never the value; the preparation lead covers it, so
    /// the range alone refuses it.
    /// </summary>
    /// <param name="value">The invalid budget.</param>
    [Theory]
    [InlineData("00:00:00")]
    [InlineData("00:01:01")]
    public async Task Start_InvalidLastGoodBudget_Exits78AndNamesOnlyKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PreparationLeadKey] = "01:00:00";
        values[LastGoodBudgetKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(LastGoodBudgetKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The range limits of the last-good-bulletin budget are accepted and read.</summary>
    /// <param name="value">The budget.</param>
    /// <param name="expectedSeconds">The expected budget in seconds.</param>
    [Theory]
    [InlineData("00:00:01", 1)]
    [InlineData("00:01:00", 60)]
    public async Task Start_LastGoodBudgetLimits_AreAcceptedAndReadAsync(string value, int expectedSeconds)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[PreparationLeadKey] = "01:00:00";
                v[LastGoodBudgetKey] = value;
            }).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), settings.LastGoodBudget);
    }

    /// <summary>The boundary values of every check are accepted and read.</summary>
    [Fact]
    public async Task Start_BoundaryValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[TimeZoneKey] = "Asia/Tokyo";
                v[OnAirStartKey] = "06:00";
                v[OnAirEndKey] = "06:07";
                v[MinimumLengthKey] = "00:07:00";
                v[PreparationLeadKey] = "00:15:10.001";
                v[NewsBudgetKey] = "00:10:00";
                v[LastGoodBudgetKey] = "00:00:10";
                v[PairsBudgetKey] = "00:02:00";
                v[RunningOrderBudgetKey] = "00:03:00";
                v[HealthWaitKey] = "00:09:59.999";
                v[EntryGapKey] = "00:00:05";
                v[SyncWaitKey] = "00:00:02";
                v[SyncPollIntervalKey] = "00:00:01";
            }).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal("Asia/Tokyo", settings.TimeZone.Id);
        Assert.Equal(new TimeOnly(6, 0), settings.OnAirStart);
        Assert.Equal(new TimeOnly(6, 7), settings.OnAirEnd);
        Assert.Equal(TimeSpan.FromMinutes(7), settings.MinimumLength);
        Assert.Equal(TimeSpan.FromMilliseconds((15 * 60 * 1000) + 10001), settings.PreparationLead);
        Assert.Equal(TimeSpan.FromMinutes(10), settings.NewsBudget);
        Assert.Equal(TimeSpan.FromMinutes(3), settings.RunningOrderBudget);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.EntryGap);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.SyncWait);
        Assert.Equal(TimeSpan.FromSeconds(1), settings.SyncPollInterval);
    }

    private static void Apply(IDictionary<string, string?> values, string changes)
    {
        foreach (string pair in changes.Split(';'))
        {
            string[] parts = pair.Split('=', 2);
            values[parts[0]] = parts[1];
        }
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
