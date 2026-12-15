// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the programme and clock settings (FR-036, FR-039, SC-017; contracts/configuration.md "programme and clocks").</summary>
public sealed class ProgrammeSettingsTests : IDisposable
{
    private const string TimeZoneKey = "LabRadio:Programme:TimeZone";
    private const string OnAirStartKey = "LabRadio:Programme:OnAirStart";
    private const string OnAirEndKey = "LabRadio:Programme:OnAirEnd";
    private const string SlotTimeKey = "LabRadio:Programme:SlotTime";
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const string NewsBudgetKey = "LabRadio:Programme:NewsBudget";
    private const string RunningOrderBudgetKey = "LabRadio:Programme:RunningOrderBudget";
    private const string MinimumLengthKey = "LabRadio:Programme:MinimumLength";
    private const string EntryGapKey = "LabRadio:Programme:EntryGap";
    private const string SyncWaitKey = "LabRadio:Clock:SyncWait";
    private const string SyncPollIntervalKey = "LabRadio:Clock:SyncPollInterval";
    private const string HealthWaitKey = "LabRadio:Writer:HealthWait";
    private const string CallBudgetKey = "LabRadio:Speech:CallBudget";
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
    [InlineData(SlotTimeKey)]
    [InlineData(PreparationLeadKey)]
    [InlineData(NewsBudgetKey)]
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
    [InlineData(SlotTimeKey, "7am-local")]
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

    /// <summary>Each broken cross-check of contracts/configuration.md stops start-up and names the key.</summary>
    /// <param name="namedKey">The key the line must name.</param>
    /// <param name="changes">The changed values, <c>key=value</c> pairs separated by <c>;</c>.</param>
    [Theory]
    [InlineData(OnAirEndKey, OnAirEndKey + "=06:00")]
    [InlineData(SlotTimeKey, SlotTimeKey + "=05:59")]
    [InlineData(SlotTimeKey, SlotTimeKey + "=21:59")]
    [InlineData(NewsBudgetKey, NewsBudgetKey + "=00:01:00;" + HealthWaitKey + "=00:01:00")]
    [InlineData(RunningOrderBudgetKey, RunningOrderBudgetKey + "=00:00:30;" + CallBudgetKey + "=00:00:30")]
    [InlineData(SyncPollIntervalKey, SyncWaitKey + "=00:00:05;" + SyncPollIntervalKey + "=00:00:05")]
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

    /// <summary>A preparation lead equal to the news budget plus the running-order budget breaks the budget-sum invariant (FR-036).</summary>
    [Fact]
    public async Task Start_PreparationLeadEqualToBudgetSum_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PreparationLeadKey] = "00:13:00";
        values[NewsBudgetKey] = "00:10:00";
        values[RunningOrderBudgetKey] = "00:03:00";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(PreparationLeadKey, Assert.Single(errors), StringComparison.Ordinal);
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
                v[SlotTimeKey] = "06:00";
                v[OnAirEndKey] = "06:10";
                v[MinimumLengthKey] = "00:10:00";
                v[PreparationLeadKey] = "00:13:00.001";
                v[NewsBudgetKey] = "00:10:00";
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
        Assert.Equal(new TimeOnly(6, 10), settings.OnAirEnd);
        Assert.Equal(new TimeOnly(6, 0), settings.SlotTime);
        Assert.Equal(TimeSpan.FromMinutes(10), settings.MinimumLength);
        Assert.Equal(TimeSpan.FromMilliseconds((13 * 60 * 1000) + 1), settings.PreparationLead);
        Assert.Equal(TimeSpan.FromMinutes(10), settings.NewsBudget);
        Assert.Equal(TimeSpan.FromMinutes(3), settings.RunningOrderBudget);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.EntryGap);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.SyncWait);
        Assert.Equal(TimeSpan.FromSeconds(1), settings.SyncPollInterval);
    }

    private static void Apply(Dictionary<string, string?> values, string changes)
    {
        foreach (string pair in changes.Split(';'))
        {
            string[] parts = pair.Split('=', 2);
            values[parts[0]] = parts[1];
        }
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
