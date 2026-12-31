// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Startup;

/// <summary>
/// Start-up fails on each missing podcast, archive, programme, LAN page and read-only token setting, on a positive podcast gain, a
/// broken budget sum, an interval on the podcast feed, an address of the translator that does not fit the feed list and a timetable that
/// is missing or has a fault.
/// </summary>
public sealed class SettingsStartupTests : IDisposable
{
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const string NewsBudgetKey = "LabRadio:Programme:NewsBudget";
    private const string LastGoodBudgetKey = "LabRadio:Programme:LastGoodBudget";
    private const string PairsBudgetKey = "LabRadio:Programme:PairsBudget";
    private const string PodcastBudgetKey = "LabRadio:Programme:PodcastBudget";
    private const string RunningOrderBudgetKey = "LabRadio:Programme:RunningOrderBudget";
    private const string PodcastGainKey = "LabRadio:Playback:Gain:Podcast";
    private const string PodcastIntervalKey = "LabRadio:Feeds:2:Interval";
    private const string QuestionLifetimeKey = "LabRadio:Question:Lifetime";
    private const string QuestionSweepIntervalKey = "LabRadio:Question:SweepInterval";
    private const string HistoryMaxPageSizeKey = "LabRadio:Mcp:HistoryMaxPageSize";
    private const string SinkControlTimeoutKey = "LabRadio:Playback:SinkControlTimeout";
    private const string TranslatorBaseUrlKey = "LabRadio:Translator:BaseUrl";
    private const string TimetableKey = "LabRadio:Timetable";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-settings-startup-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each new setting missing stops start-up with exit 78 and one line that names it.</summary>
    /// <param name="removed">The key removed, with every key below it.</param>
    /// <param name="namedKey">The key the line must name.</param>
    [Theory]
    [InlineData("LabRadio:Feeds", "LabRadio:Feeds:0")]
    [InlineData("LabRadio:Feeds:2:EnclosureHosts", "LabRadio:Feeds:2:EnclosureHosts")]
    [InlineData("LabRadio:Podcast:MaxEnclosureBytes", "LabRadio:Podcast:MaxEnclosureBytes")]
    [InlineData("LabRadio:Podcast:EnclosureRedirectLimit", "LabRadio:Podcast:EnclosureRedirectLimit")]
    [InlineData(PodcastBudgetKey, PodcastBudgetKey)]
    [InlineData(PodcastGainKey, PodcastGainKey)]
    [InlineData("LabRadio:Feeds:2:MaxItemAge", "LabRadio:Feeds:2:MaxItemAge")]
    [InlineData("LabRadio:Feeds:2:Kind", "LabRadio:Feeds:2:Kind")]
    [InlineData("LabRadio:Feeds:2:Gain", "LabRadio:Feeds:2:Gain")]
    [InlineData("LabRadio:Podcast:MaxEpisodesPerShow", "LabRadio:Podcast:MaxEpisodesPerShow")]
    [InlineData("LabRadio:Archive:MaxBytes", "LabRadio:Archive:MaxBytes")]
    [InlineData("LabRadio:Archive:StockHours", "LabRadio:Archive:StockHours")]
    [InlineData("LabRadio:Archive:StockDownloadsPerDay", "LabRadio:Archive:StockDownloadsPerDay")]
    [InlineData("LabRadio:Podcast:FitAllowance", "LabRadio:Podcast:FitAllowance")]
    [InlineData("LabRadio:Feeds:2:FetchLead", "LabRadio:Feeds:2:FetchLead")]
    [InlineData("LabRadio:Feeds:1:Enabled", "LabRadio:Feeds:1:Enabled")]
    [InlineData("LabRadio:Feeds:2:ShowTitle", "LabRadio:Feeds:2:ShowTitle")]
    [InlineData("LabRadio:Feeds:2:Publisher", "LabRadio:Feeds:2:Publisher")]
    [InlineData("LabRadio:Feeds:2:Credit", "LabRadio:Feeds:2:Credit")]
    [InlineData("LabRadio:Feeds:2:PublisherLink", "LabRadio:Feeds:2:PublisherLink")]
    [InlineData("LabRadio:Feeds:2:TermsCheckedOn", "LabRadio:Feeds:2:TermsCheckedOn")]
    [InlineData("LabRadio:Feed:JoinWindow", "LabRadio:Feed:JoinWindow")]
    public async Task Start_EachNewSettingMissing_Exits78AndNamesKeyAsync(string removed, string namedKey)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        foreach (string key in values.Keys.Where(k => k == removed || k.StartsWith(removed + ":", StringComparison.Ordinal)).ToList())
        {
            values.Remove(key);
        }

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(namedKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>Each required key of the LAN page and the read-only token missing stops start-up with exit 78 and one line that names it.</summary>
    /// <param name="removed">The key removed.</param>
    [Theory]
    [InlineData("LabRadio:LanPage:Token")]
    [InlineData("LabRadio:LanPage:CookieLifetime")]
    [InlineData("LabRadio:LanPage:SignInAttempts")]
    [InlineData("LabRadio:LanPage:SignInWindow")]
    [InlineData("LabRadio:ReadOnlyToken")]
    public async Task Start_EachLanPageOrReadOnlyTokenSettingMissing_Exits78AndNamesKeyAsync(string removed)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(removed);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(removed, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A positive podcast gain stops start-up and names the key.</summary>
    [Fact]
    public async Task Start_PositivePodcastGain_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PodcastGainKey] = "1";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(PodcastGainKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>
    /// A preparation lead below or equal to the news budget, the last-good-bulletin budget, the larger branch budget and the running-order
    /// budget together stops start-up.
    /// </summary>
    /// <param name="pairsBudget">The pairs budget.</param>
    /// <param name="preparationLead">The preparation lead.</param>
    [Theory]
    [InlineData("00:02:00", "00:15:00")]
    [InlineData("00:02:00", "00:18:10")]
    [InlineData("00:04:00", "00:19:10")]
    public async Task Start_PreparationLeadNotAboveBudgetSum_Exits78AndNamesKeyAsync(string pairsBudget, string preparationLead)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        SetBudgets(values, pairsBudget, preparationLead);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(PreparationLeadKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>
    /// A preparation lead one second above the news budget, the last-good-bulletin budget, the larger branch budget and the running-order
    /// budget together starts.
    /// </summary>
    /// <param name="pairsBudget">The pairs budget.</param>
    /// <param name="preparationLead">The preparation lead.</param>
    /// <param name="expectedSeconds">The expected preparation lead in seconds.</param>
    [Theory]
    [InlineData("00:02:00", "00:18:11", (18 * 60) + 11)]
    [InlineData("00:04:00", "00:19:11", (19 * 60) + 11)]
    public async Task Start_PreparationLeadAboveBudgetSum_StartsAsync(string pairsBudget, string preparationLead, int expectedSeconds)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => SetBudgets(v, pairsBudget, preparationLead)).ConfigureAwait(true);

        // Act
        ProgrammeSettings settings = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), settings.PreparationLead);
    }

    /// <summary>The start values of the shows, the sizes and the budgets are valid together.</summary>
    [Fact]
    public async Task Start_StartValuesOfTheShows_AreValidTogetherAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                SetBudgets(v, pairsBudget: "00:04:00", preparationLead: "00:40:00");
                v[PodcastBudgetKey] = "00:15:00";
                v["LabRadio:Feed:MaxBodyBytes"] = "16777216";
                v["LabRadio:Podcast:MaxEnclosureBytes"] = "134217728";
                v["LabRadio:Podcast:MaxEpisodesPerShow"] = "1000";
                v["LabRadio:Feeds:2:Kind"] = "dated";
                v["LabRadio:Feeds:2:Gain"] = "0";
                DirectorTestHost.AddShow(v, 3, DirectorTestHost.Show("lasting-show"));
                v["LabRadio:Feeds:3:Kind"] = "lasting";
                v["LabRadio:Feeds:3:Gain"] = "0";
                v.Remove("LabRadio:Feeds:3:MaxItemAge");
            }).ConfigureAwait(true);

        // Act
        PodcastSettings podcast = host.Services.GetRequiredService<IOptions<PodcastSettings>>().Value;
        ProgrammeSettings programme = host.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value;
        FeedSettings feed = host.Services.GetRequiredService<IOptions<FeedSettings>>().Value;
        IEnumerable<string> feedIds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds.Select(f => f.Id);

        // Assert
        Assert.Equal(134217728, podcast.MaxEnclosureBytes);
        Assert.Equal(1000, podcast.MaxEpisodesPerShow);
        Assert.Equal(TimeSpan.FromMinutes(15), programme.PodcastBudget);
        Assert.Equal(TimeSpan.FromMinutes(40), programme.PreparationLead);
        Assert.Equal(16777216, feed.MaxBodyBytes);
        Assert.Equal(["mainichi-en", "nippon-en", "radio-podcast-en", "lasting-show"], feedIds);
    }

    /// <summary>An interval set on the podcast feed stops start-up and names the key.</summary>
    [Fact]
    public async Task Start_IntervalOnPodcastFeed_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PodcastIntervalKey] = "1.00:00:00";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(PodcastIntervalKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The settings of the old question, MCP server and mute are not needed: without them the host starts.</summary>
    [Fact]
    public async Task Start_WithoutOldSettings_StartsAsync()
    {
        // Arrange & Act
        Exception? failure = await Record.ExceptionAsync(async () =>
        {
            using DirectorTestHost host = await DirectorTestHost.StartAsync(
                s_speech,
                new FakeAudioPlayer(),
                adjust: v =>
                {
                    v.Remove(QuestionLifetimeKey);
                    v.Remove(QuestionSweepIntervalKey);
                    v.Remove(HistoryMaxPageSizeKey);
                    v.Remove(SinkControlTimeoutKey);
                }).ConfigureAwait(true);
        });

        // Assert
        Assert.Null(failure);
    }

    /// <summary>A value that is left in the environment for an old setting has no effect, valid or not.</summary>
    /// <param name="key">The old key.</param>
    /// <param name="value">The value.</param>
    [Theory]
    [InlineData(QuestionLifetimeKey, "00:05:00")]
    [InlineData(QuestionLifetimeKey, "not-a-duration")]
    [InlineData(QuestionSweepIntervalKey, "00:00:05")]
    [InlineData(QuestionSweepIntervalKey, "00:01:00.001")]
    [InlineData(HistoryMaxPageSizeKey, "100")]
    [InlineData(HistoryMaxPageSizeKey, "0")]
    [InlineData(SinkControlTimeoutKey, "00:00:05")]
    [InlineData(SinkControlTimeoutKey, "not-a-duration")]
    public async Task Start_OldSettingLeftOver_StartsAsync(string key, string value)
    {
        // Arrange & Act
        Exception? failure = await Record.ExceptionAsync(async () =>
        {
            using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer(), adjust: v => v[key] = value).ConfigureAwait(true);
        });

        // Assert
        Assert.Null(failure);
    }

    /// <summary>
    /// With the feed of Japanese headlines the address of the translator missing or invalid, and without that feed the address set, stops
    /// start-up with exit 78 and one line that names the key, never the value.
    /// </summary>
    /// <param name="japaneseFeed">Whether the feed list has the feed of Japanese headlines.</param>
    /// <param name="value">The address; null for none.</param>
    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "")]
    [InlineData(true, "http://translator.example/path")]
    [InlineData(true, "http://user:placeholder@translator/")]
    [InlineData(false, "http://translator.example/")]
    public async Task Start_TranslatorAddressDoesNotFitTheFeedList_Exits78AndNamesOnlyKeyAsync(bool japaneseFeed, string? value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        if (japaneseFeed)
        {
            DirectorTestHost.AddJapaneseFeed(values, 3);
        }

        values[TranslatorBaseUrlKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TranslatorBaseUrlKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("translator.example", line, StringComparison.Ordinal);
    }

    /// <summary>Without the feed of Japanese headlines an empty address of the translator counts as none.</summary>
    [Fact]
    public async Task Start_EmptyTranslatorAddressWithoutJapaneseFeed_StartsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech, new FakeAudioPlayer(), adjust: v => v[TranslatorBaseUrlKey] = string.Empty).ConfigureAwait(true);

        // Act
        WriterClientSettings settings = host.Services.GetRequiredService<IOptions<WriterClientSettings>>().Value;

        // Assert
        Assert.Null(settings.TranslatorBaseUrl);
    }

    /// <summary>With the feed of Japanese headlines and the address of the translator the host starts.</summary>
    [Fact]
    public async Task Start_JapaneseFeedWithTranslatorAddress_StartsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                DirectorTestHost.AddJapaneseFeed(v, 3);
                v[TranslatorBaseUrlKey] = "http://translator.example";
            }).ConfigureAwait(true);

        // Act
        WriterClientSettings settings = host.Services.GetRequiredService<IOptions<WriterClientSettings>>().Value;

        // Assert
        Assert.Equal(new Uri("http://translator.example/"), settings.TranslatorBaseUrl);
    }

    /// <summary>
    /// In the environment, a timetable that is set to an empty text starts the host, and one that is not set stops start-up with exit 78 and
    /// one line that names the key.
    /// </summary>
    /// <param name="isSet">Whether the variable of the timetable is there, with an empty text.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Start_TimetableFromTheEnvironment_StartsWhenEmptyAndStopsWhenMissingAsync(bool isSet)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(TimetableKey);
        string prefix = $"TEST_{Guid.NewGuid():N}_";
        Environment.SetEnvironmentVariable(prefix + "LabRadio__Timetable", isSet ? string.Empty : null);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(
            values,
            builder => builder.Configuration.AddEnvironmentVariables(prefix));
        Environment.SetEnvironmentVariable(prefix + "LabRadio__Timetable", null);

        // Assert
        Assert.Equal(isSet ? 0 : ConfigExitCode, exitCode);
        Assert.Equal(isSet ? 0 : 1, errors.Count);
        Assert.All(errors, line => Assert.Contains(TimetableKey, line, StringComparison.Ordinal));
    }

    /// <summary>A host with a timetable starts, and its blocks are those of the timetable.</summary>
    [Fact]
    public async Task Start_TimetableWithABlockAndItsRepeat_GivesTheBlocksOfADayAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                DirectorTestHost.AddShow(v, 3, DirectorTestHost.Show("lasting-show") with { Kind = ShowKind.Lasting, MaxItemAge = null });
                DirectorTestHost.AddBlock(v, 0, new TimetableEntry(new TimeOnly(6, 0), News: true, Pairs: true, ["lasting-show"], Repeats: null));
                DirectorTestHost.AddBlock(v, 1, new TimetableEntry(new TimeOnly(14, 0), News: false, Pairs: true, [], Repeats: new TimeOnly(6, 0)));
            }).ConfigureAwait(true);

        // Act
        IReadOnlyList<Block> blocks = host.Services.GetRequiredService<Timetable>().BlocksOf(new DateOnly(2026, 12, 15));

        // Assert
        Assert.Equal(["2026-12-15T0600", "2026-12-15T1400"], blocks.Select(b => b.Id));
    }

    private static void SetBudgets(IDictionary<string, string?> values, string pairsBudget, string preparationLead)
    {
        values[NewsBudgetKey] = "00:10:00";
        values[LastGoodBudgetKey] = "00:00:10";
        values[PairsBudgetKey] = pairsBudget;
        values[PodcastBudgetKey] = "00:03:00";
        values[RunningOrderBudgetKey] = "00:05:00";
        values[PreparationLeadKey] = preparationLead;
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
