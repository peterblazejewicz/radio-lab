// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Continuity;

/// <summary>
/// Tests for the fixed phrases of the station, in a director with a speech server: which ones there are, that they are made in the
/// background, at the start and when one is missing, and that a question for one never waits for the speech host.
/// </summary>
public sealed class StationPhrasesTests : IAsyncLifetime
{
    private const string Ident = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string SignOff = "This is Lab Radio. That is the end of today's programme.";
    private const string LostSpeechLine = "A fixed phrase was not made";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);

    /// <summary>The time from a failed try to the next one.</summary>
    private static readonly TimeSpan s_retryWait = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Every fixed phrase of the feed list of these tests: two news feeds, a dated show, which has no link here, a lasting show and the
    /// feed of Japanese headlines.
    /// </summary>
    private static readonly string[] s_phrases =
    [
        Ident,
        SignOff,
        "And now, Title of show-a, from Publisher of show-a.",
        "Now, one sentence in Japanese.",
        "Now, two sentences in Japanese.",
        "Now, three sentences in Japanese.",
        "Now, four sentences in Japanese.",
        "Now, five sentences in Japanese.",
        "From The Mainichi.",
        "From nippon.com.",
        "From Japanese headlines of The Mainichi, translated by a language model.",
    ];

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-phrases-").FullName;
    private readonly TrackingTimeProvider _time = new(s_now);
    private FakeSpeechServer _server = null!;

    /// <inheritdoc/>
    public async ValueTask InitializeAsync() => this._server = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this._server.Dispose();
        this._time.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The list has every phrase once, with the announcement of each story behind the links of the shows, and no link of a dated show, whose
    /// episodes air only as planned.
    /// </summary>
    [Fact]
    public void TextsOf_FeedListOfTheTests_ListsEachPhrase()
    {
        // Arrange
        IReadOnlyList<FeedDefinition> feeds = TestSettings.FeedList(TestSettings.Configuration(this._stateRoot, AddFeeds), this._time).Value.Feeds;

        // Act
        IReadOnlyList<string> texts = StationPhrases.TextsOf(feeds, []);
        IReadOnlyList<string> withStories = StationPhrases.TextsOf(feeds, [StoriesSeed.Record(1, "key-1", 100), StoriesSeed.Record(2, "key-2", 100)]);

        // Assert
        Assert.Equal(s_phrases, texts);
        Assert.Equal(
            [.. s_phrases[..3], "And now, Placeholder story 1, a story in Japanese.", "And now, Placeholder story 2, a story in Japanese.", .. s_phrases[3..]],
            withStories);
    }

    /// <summary>After a start with nothing stored every fixed phrase is made once, with no question for one, and then has a recording.</summary>
    [Fact]
    public async Task ExecuteAsync_NothingStored_MakesEachFixedPhraseOnceAsync()
    {
        // Arrange
        using DirectorTestHost host = await this.StartAsync();

        // Act
        await this._server.WaitForCallsAsync(s_phrases.Length, TestContext.Current.CancellationToken);
        List<PhraseEntry> recordings = [];
        foreach (string text in s_phrases)
        {
            recordings.Add(await MadeAsync(host, text));
        }

        // Assert
        Assert.Equal(s_phrases.Order(StringComparer.Ordinal), this._server.Calls.Select(c => c.Text).Order(StringComparer.Ordinal));
        Assert.All(recordings, recording => Assert.Equal(0.5, recording.Seconds));
        Assert.Equal(s_phrases.Length, recordings.Select(r => r.Id).Distinct().Count());
    }

    /// <summary>
    /// The announcement of a story is made in the background: at the start when the story is in the list by then, and for one that comes
    /// into the list later at the first question for it.
    /// </summary>
    /// <param name="isThereAtTheStart">Whether the list has the story at the start.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_StoryInTheList_MakesItsAnnouncementAsync(bool isThereAtTheStart)
    {
        // Arrange
        if (isThereAtTheStart)
        {
            await StoriesSeed.WriteAsync(this._stateRoot, 100);
        }

        using DirectorTestHost host = await this.StartAsync();
        await this._server.WaitForCallsAsync(s_phrases.Length + (isThereAtTheStart ? 1 : 0), TestContext.Current.CancellationToken);
        if (!isThereAtTheStart)
        {
            await StoriesSeed.WriteAsync(this._stateRoot, 100);
        }

        // Act
        PhraseEntry made = await MadeAsync(host, StoriesSeed.FirstLink);

        // Assert
        Assert.Equal(0.5, made.Seconds);
        Assert.Equal(s_phrases.Append(StoriesSeed.FirstLink).Order(StringComparer.Ordinal), this._server.Calls.Select(c => c.Text).Order(StringComparer.Ordinal));
    }

    /// <summary>A phrase that an earlier run stored is not made again.</summary>
    [Fact]
    public async Task ExecuteAsync_SomeStored_MakesOnlyTheMissingOnesAsync()
    {
        // Arrange
        await StateSeed.PhraseAsync(this._stateRoot, Ident);
        await StateSeed.PhraseAsync(this._stateRoot, s_phrases[2]);

        // Act
        using DirectorTestHost host = await this.StartAsync();
        foreach (string text in s_phrases)
        {
            await MadeAsync(host, text);
        }

        // Assert
        Assert.Equal(
            s_phrases.Except([Ident, s_phrases[2]]).Order(StringComparer.Ordinal),
            this._server.Calls.Select(c => c.Text).Order(StringComparer.Ordinal));
    }

    /// <summary>The host is up while the speech host has not answered the first call, and a question for the phrase gets nothing at once.</summary>
    [Fact]
    public async Task StartAsync_SpeechHostHangs_HostIsUpAndAPhraseIsMissingAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Hang);

        // Act
        using DirectorTestHost host = await this.StartAsync();
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        PhraseEntry? found = await FindAsync(host, Ident);

        // Assert
        Assert.Null(found);
        Assert.Equal([Ident], this._server.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// A speech host that fails gets one call for each wait, whatever is asked meanwhile, and the outage leaves one line in the log; when
    /// it answers again, every phrase is made.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SpeechHostFails_TriesAgainAfterEachWaitWithOneLineAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Crash, SpeechStep.Crash, SpeechStep.Crash);

        // Act
        using DirectorTestHost host = await this.StartAsync();
        List<int> calls = [];
        for (int outage = 0; outage < 3; outage++)
        {
            await this._time.WaitForTimerAsync(s_retryWait, TestContext.Current.CancellationToken);
            await FindAsync(host, Ident);
            calls.Add(this._server.Calls.Count);
            this._time.Advance(s_retryWait);
        }

        foreach (string text in s_phrases)
        {
            await MadeAsync(host, text);
        }

        // Assert
        Assert.Equal([1, 2, 3], calls);
        Assert.Equal(s_phrases.Length + 3, this._server.Calls.Count);
        Assert.Single(host.Logs.Messages, m => m.StartsWith(LostSpeechLine, StringComparison.Ordinal));
    }

    /// <summary>A second outage after a phrase was made leaves a line of its own.</summary>
    [Fact]
    public async Task ExecuteAsync_SpeechHostFailsAgain_LeavesASecondLineAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Crash, SpeechStep.Success, SpeechStep.Crash);

        // Act
        using DirectorTestHost host = await this.StartAsync();
        await this._time.AdvanceTimerAsync(s_retryWait);
        await this._time.WaitForTimerAsync(s_retryWait, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, host.Logs.Messages.Count(m => m.StartsWith(LostSpeechLine, StringComparison.Ordinal)));
    }

    /// <summary>A phrase whose recording cannot be noted in the index is made again after the wait; the host goes on.</summary>
    [Fact]
    public async Task ExecuteAsync_IndexCannotBeWritten_TriesAgainAsync()
    {
        // Arrange: a folder in the place of the index.
        string index = new StateRootPaths(this._stateRoot).PhraseIndex;
        Directory.CreateDirectory(index);

        // Act
        using DirectorTestHost host = await this.StartAsync();
        await this._time.WaitForTimerAsync(s_retryWait, TestContext.Current.CancellationToken);
        Directory.Delete(index);
        this._time.Advance(s_retryWait);
        PhraseEntry made = await MadeAsync(host, Ident);

        // Assert
        Assert.Equal(0.5, made.Seconds);
        Assert.Single(host.Logs.Messages, m => m.StartsWith(LostSpeechLine, StringComparison.Ordinal));
        Assert.Equal(TaskStatus.WaitingForActivation, host.Services.GetRequiredService<StationPhrases>().ExecuteTask!.Status);
    }

    /// <summary>
    /// A recording longer than a segment may be is not used, and the phrase does not keep the others back: it is tried again after them.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RecordingOverTheLimit_MakesTheOthersFirstAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.SuccessWithRawSeconds(61));

        // Act
        using DirectorTestHost host = await this.StartAsync();
        await this._time.WaitForTimerAsync(s_retryWait, TestContext.Current.CancellationToken);
        PhraseEntry? refused = await FindAsync(host, Ident);
        this._time.Advance(s_retryWait);
        PhraseEntry made = await MadeAsync(host, Ident);

        // Assert
        Assert.Null(refused);
        Assert.Equal(0.5, made.Seconds);
        Assert.Equal(s_phrases.Length + 1, this._server.Calls.Count);
        Assert.Equal((Ident, Ident), (this._server.Calls[0].Text, this._server.Calls[^1].Text));
    }

    /// <summary>A stored recording longer than a segment may be counts as missing for the work in the background too: it is made again.</summary>
    [Fact]
    public async Task ExecuteAsync_StoredRecordingOverTheLimit_IsMadeAgainAsync()
    {
        // Arrange
        string id = await StateSeed.PhraseAsync(this._stateRoot, Ident);
        using DirectorTestHost host = await this.StartAsync(inBackground: false);
        await host.Services.GetRequiredService<PhraseIndex>().UpdateAsync(Ident, id, 61, TestContext.Current.CancellationToken);

        // Act
        await host.Services.GetRequiredService<StationPhrases>().StartAsync(TestContext.Current.CancellationToken);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Ident, this._server.Calls[0].Text);
    }

    /// <summary>A phrase whose file is gone or damaged gives nothing at once, is made again in the background and then has a recording.</summary>
    /// <param name="damaged">Whether the file is damaged; else it is gone.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAsync_FileLost_GivesNothingAndHasItMadeAsync(bool damaged)
    {
        // Arrange: every phrase is stored, so the look of the start marks the file of the last one as used and reads no file after it.
        StateRootPaths paths = new(this._stateRoot);
        Dictionary<string, string> files = [];
        foreach (string text in s_phrases)
        {
            files[text] = paths.AudioFile(await StateSeed.PhraseAsync(this._stateRoot, text));
            File.SetLastWriteTimeUtc(files[text], s_now.AddDays(-20).UtcDateTime);
        }

        using DirectorTestHost host = await this.StartAsync();
        await Eventually.HoldsAsync(() => File.GetLastWriteTimeUtc(files[s_phrases[^1]]) == s_now.UtcDateTime);
        if (damaged)
        {
            await File.WriteAllBytesAsync(files[SignOff], [1, 2, 3], TestContext.Current.CancellationToken);
        }
        else
        {
            File.Delete(files[SignOff]);
        }

        // Act
        PhraseEntry? lost = await FindAsync(host, SignOff);
        await MadeAsync(host, SignOff);

        // Assert
        Assert.Null(lost);
        Assert.Equal([SignOff], this._server.Calls.Select(c => c.Text));
    }

    /// <summary>A stored phrase is given with its length and counts as used now; the question makes no call to the speech host.</summary>
    [Fact]
    public async Task FindAsync_FileThere_GivesItAndUsesItAsync()
    {
        // Arrange
        string id = await StateSeed.PhraseAsync(this._stateRoot, Ident);
        string file = new StateRootPaths(this._stateRoot).AudioFile(id);
        File.SetLastWriteTimeUtc(file, s_now.AddDays(-20).UtcDateTime);
        using DirectorTestHost host = await this.StartAsync(inBackground: false);

        // Act
        PhraseEntry? found = await FindAsync(host, Ident);

        // Assert
        Assert.Equal(new PhraseEntry(id, 2.5), found);
        Assert.Equal(s_now.UtcDateTime, File.GetLastWriteTimeUtc(file));
        Assert.Empty(this._server.Calls);
    }

    /// <summary>A stored phrase that is longer than a segment may be gives nothing.</summary>
    /// <param name="seconds">The stored length; the limit of the test configuration is 60 s.</param>
    /// <param name="given">Whether it is given.</param>
    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task FindAsync_StoredLength_IsGivenUpToTheLimitAsync(double seconds, bool given)
    {
        // Arrange
        string id = await StateSeed.PhraseAsync(this._stateRoot, Ident);
        using DirectorTestHost host = await this.StartAsync(inBackground: false);
        await host.Services.GetRequiredService<PhraseIndex>().UpdateAsync(Ident, id, seconds, TestContext.Current.CancellationToken);

        // Act
        PhraseEntry? found = await FindAsync(host, Ident);

        // Assert
        Assert.Equal(given, found is not null);
        Assert.Empty(this._server.Calls);
    }

    private static Task<PhraseEntry?> FindAsync(DirectorTestHost host, string text) =>
        host.Services.GetRequiredService<StationPhrases>().FindAsync(text, TestContext.Current.CancellationToken);

    /// <summary>Waits until a phrase has a recording.</summary>
    private static async Task<PhraseEntry> MadeAsync(DirectorTestHost host, string text)
    {
        PhraseEntry? made = null;
        await Eventually.HoldsAsync(async () => (made = await FindAsync(host, text).ConfigureAwait(false)) is not null).ConfigureAwait(false);
        return made!;
    }

    /// <summary>Adds a lasting show and the feed of Japanese headlines to the feed list of the test configuration.</summary>
    private static void AddFeeds(Dictionary<string, string?> values)
    {
        DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null });
        DirectorTestHost.AddJapaneseFeed(values, 4);
    }

    /// <summary>Starts a director whose feed list has two news feeds, a dated show, a lasting show and the feed of Japanese headlines.</summary>
    /// <param name="inBackground">Whether the phrases are made in the background.</param>
    private Task<DirectorTestHost> StartAsync(bool inBackground = true)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, this._server.BaseUrl);
        AddFeeds(values);
        return DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), this._time, builder =>
        {
            if (inBackground)
            {
                builder.Services.AddHostedService(sp => sp.GetRequiredService<StationPhrases>());
            }
        });
    }
}
