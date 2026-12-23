// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.ObjectModel;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the core of the episode store <c>source/&lt;feed-id&gt;/episodes.json</c> and its episode files.</summary>
public sealed class EpisodeStoreTests : IDisposable
{
    private const string FeedId = "podcast-a";
    private const string SourceFolder = "source";
    private const string StoreFile = "episodes.json";
    private const string StorePath = "source/podcast-a/episodes.json";
    private const string EpisodesFolder = "episodes";
    private const string FirstId = "https://podcast.example/episodes/0001";
    private const string SecondId = "https://podcast.example/episodes/0002";
    private const string FirstUrl = "https://media.example/audio/0001.mp3";
    private const string FirstUrlHash = "e2eb9007a1e5e1c92d57d5ab5cf81d2ac06b5ce268fe823d7c3bcc98f9e46815";
    private const string Sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string EpisodeFileName = Sha256 + ".mp3";
    private const string PartFileName = FirstUrlHash + ".part";
    private const string RequestedAtField = "requested_at";
    private const string Sha256Field = "sha256";
    private const string RequestedText = "2026-12-20T06:41:00+00:00";
    private const string TempPattern = "*.tmp";
    private const string ShowTitle = "<show title>";
    private const string CreditLine = "<credit line>";
    private const string Publisher = "https://podcast.example/";
    private const string MpegType = "audio/mpeg";
    private const string SecondUrl = "https://media.example/audio/0002.mp3";
    private const string Query = "token=secret-value";
    private const string NotHttpsCheck = "not_https";
    private const string TypeNotMpegCheck = "type_not_mpeg";
    private const string HostNotConfiguredCheck = "host_not_configured";
    private const string HasUserInfoCheck = "has_user_info";
    private const string PortNotDefaultCheck = "port_not_default";
    private const string NoEnclosureCheck = "no_enclosure";
    private const string EnclosureHost = "media.example";
    private const string OtherHost = "other.example";
    private const string UserInfo = "guest";
    private const string NewTitle = "<new title>";
    private const int FeedSecondsOfFirst = 659;
    private const int NewFeedSeconds = 700;
    private static readonly DateOnly s_terms = new(2026, 12, 13);
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 20, 5, 50, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_published = new(2026, 12, 20, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_laterFetch = new(2026, 12, 21, 5, 50, 0, TimeSpan.Zero);

    private const string ContractJson = $$"""
        {"episodes":[
         {"episode_id":"https://podcast.example/episodes/0001","show":"<show title>","title":"<episode title>",
          "enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,
          "published_at":"2026-12-20T05:00:00+00:00","fetched_at":"2026-12-20T05:50:00+00:00",
          "credit":"<credit line>","publisher_link":"https://podcast.example/",
          "terms_checked_on":"2026-12-13","requested_at":"2026-12-20T06:41:00+00:00",
          "sha256":"{{Sha256}}","seconds":659.3}
        ]}
        """;

    private const string UnrequestedJson = """
        {"episodes":[
         {"episode_id":"https://podcast.example/episodes/0001","show":"<show title>","title":"<episode title>",
          "enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,"published_at":null,
          "fetched_at":"2026-12-20T05:50:00+00:00","credit":"<credit line>","publisher_link":"https://podcast.example/",
          "terms_checked_on":"2026-12-13","requested_at":null,"sha256":null,"seconds":null},
         {"episode_id":"https://podcast.example/episodes/0002","show":"<show title>","title":"<second title>",
          "enclosure_url":"https://media.example/audio/0002.mp3","feed_seconds":null,"published_at":null,
          "fetched_at":"2026-12-20T05:50:00+00:00","credit":"<credit line>","publisher_link":"https://podcast.example/",
          "terms_checked_on":"2026-12-13","requested_at":null,"sha256":null,"seconds":null}
        ]}
        """;

    private const string TruncatedJson = """{"episodes":[""";

    private const string WithoutTitleJson = """{"episodes":[{"episode_id":"https://podcast.example/episodes/0001","show":"<show title>","enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,"published_at":null,"fetched_at":"2026-12-20T05:50:00+00:00","credit":"<credit line>","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-13"}]}""";

    private const string ShaWithoutSecondsJson = $$"""{"episodes":[{"episode_id":"https://podcast.example/episodes/0001","show":"<show title>","title":"<episode title>","enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,"published_at":null,"fetched_at":"2026-12-20T05:50:00+00:00","credit":"<credit line>","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-13","requested_at":"2026-12-20T06:41:00+00:00","sha256":"{{Sha256}}","seconds":null}]}""";

    private const string SecondsWithoutShaJson = """{"episodes":[{"episode_id":"https://podcast.example/episodes/0001","show":"<show title>","title":"<episode title>","enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,"published_at":null,"fetched_at":"2026-12-20T05:50:00+00:00","credit":"<credit line>","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-13","requested_at":"2026-12-20T06:41:00+00:00","sha256":null,"seconds":659.3}]}""";

    private static readonly DateTimeOffset s_requested = new(2026, 12, 20, 6, 41, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-episodes-").FullName;
    private readonly ListLoggerProvider _errors = new();
    private readonly ILoggerFactory _loggers;

    /// <summary>Initializes a new instance of the <see cref="EpisodeStoreTests"/> class.</summary>
    public EpisodeStoreTests() => this._loggers = LoggerFactory.Create(b => b.AddProvider(this._errors).SetMinimumLevel(LogLevel.Warning));

    private string Folder => Path.Combine(this._stateRoot, SourceFolder, FeedId);

    private string Episodes => Path.Combine(this._stateRoot, EpisodesFolder);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>A feed with no store file has no episodes.</summary>
    [Fact]
    public async Task ReadAsync_NoStoreFile_IsEmptyAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();

        // Act
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync(FeedId, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(episodes);
        Assert.Empty(episodes);
    }

    /// <summary>The literal store file of the state-root contract reads with every field.</summary>
    [Fact]
    public async Task ReadAsync_ContractFile_ReadsTheRecordAsync()
    {
        // Arrange
        await this.WriteStoreAsync(ContractJson);
        using EpisodeStore store = this.CreateStore();

        // Act
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync(FeedId, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(episodes);
        EpisodeRecord record = Assert.Single(episodes);
        EpisodeRecord expected = new(
            FirstId,
            "<show title>",
            "<episode title>",
            FirstUrl,
            659,
            new DateTimeOffset(2026, 12, 20, 5, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 20, 5, 50, 0, TimeSpan.Zero),
            "<credit line>",
            "https://podcast.example/",
            new DateOnly(2026, 12, 13),
            s_requested,
            Sha256,
            659.3);
        Assert.Equal(expected, record);
        Assert.Empty(this._errors.Messages);
    }

    /// <summary>
    /// A truncated file, a record without a required field, and a record with only one of <c>sha256</c> and <c>seconds</c> each read
    /// as unreadable, with one error that names the relative path; the file stays in place with its bytes and nothing is renamed aside.
    /// </summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData(TruncatedJson)]
    [InlineData(WithoutTitleJson)]
    [InlineData(ShaWithoutSecondsJson)]
    [InlineData(SecondsWithoutShaJson)]
    public async Task ReadAsync_UnreadableStore_IsNullAndKeepsTheFileAsync(string json)
    {
        // Arrange
        await this.WriteStoreAsync(json);
        using EpisodeStore store = this.CreateStore();

        // Act
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync(FeedId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(episodes);
        await this.AssertKeptAsync(json);
    }

    /// <summary>A write to an unreadable store throws, writes nothing and keeps the file as it is.</summary>
    [Fact]
    public async Task MarkRequestedAsync_UnreadableStore_ThrowsAndKeepsTheFileAsync()
    {
        // Arrange
        await this.WriteStoreAsync(TruncatedJson);
        using EpisodeStore store = this.CreateStore();

        // Act
        Task act = store.MarkRequestedAsync(FeedId, FirstId, s_requested, TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<JsonException>(() => act);
        await this.AssertKeptAsync(TruncatedJson);
    }

    /// <summary>A write for an episode id that the store does not hold throws and writes nothing.</summary>
    [Fact]
    public async Task MarkRequestedAsync_UnknownEpisode_ThrowsAndWritesNothingAsync()
    {
        // Arrange
        await this.WriteStoreAsync(UnrequestedJson);
        using EpisodeStore store = this.CreateStore();

        // Act
        Task act = store.MarkRequestedAsync(FeedId, "https://podcast.example/episodes/9999", s_requested, TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => act);
        Assert.Equal(UnrequestedJson, await File.ReadAllTextAsync(Path.Combine(this.Folder, StoreFile), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Setting <c>requested_at</c> has written the whole file when the call returns: the episode holds the time, the other episode is
    /// unchanged, and no temporary file stays.
    /// </summary>
    [Fact]
    public async Task MarkRequestedAsync_StoredEpisode_WritesTheWholeFileBeforeItReturnsAsync()
    {
        // Arrange
        await this.WriteStoreAsync(UnrequestedJson);
        using EpisodeStore store = this.CreateStore();

        // Act
        await store.MarkRequestedAsync(FeedId, FirstId, s_requested, TestContext.Current.CancellationToken);

        // Assert
        JsonElement[] episodes = await this.ReadRawAsync();
        Assert.Equal([FirstId, SecondId], episodes.Select(e => e.GetProperty("episode_id").GetString()));
        Assert.Equal(RequestedText, episodes[0].GetProperty(RequestedAtField).GetString());
        Assert.Equal(JsonValueKind.Null, episodes[0].GetProperty(Sha256Field).ValueKind);
        Assert.Equal(JsonValueKind.Null, episodes[1].GetProperty(RequestedAtField).ValueKind);
        Assert.Equal("<second title>", episodes[1].GetProperty("title").GetString());
        Assert.Empty(Directory.GetFiles(this.Folder, TempPattern));
    }

    /// <summary>Setting the stored file writes both <c>sha256</c> and <c>seconds</c> and keeps <c>requested_at</c>.</summary>
    [Fact]
    public async Task MarkStoredAsync_RequestedEpisode_WritesShaAndSecondsAsync()
    {
        // Arrange
        await this.WriteStoreAsync(UnrequestedJson);
        using EpisodeStore store = this.CreateStore();
        await store.MarkRequestedAsync(FeedId, FirstId, s_requested, TestContext.Current.CancellationToken);

        // Act
        await store.MarkStoredAsync(FeedId, FirstId, Sha256, 659.3, TestContext.Current.CancellationToken);

        // Assert
        JsonElement[] episodes = await this.ReadRawAsync();
        Assert.Equal(Sha256, episodes[0].GetProperty(Sha256Field).GetString());
        Assert.Equal(659.3, episodes[0].GetProperty("seconds").GetDouble());
        Assert.Equal(RequestedText, episodes[0].GetProperty(RequestedAtField).GetString());
        Assert.Equal(JsonValueKind.Null, episodes[1].GetProperty(Sha256Field).ValueKind);
        Assert.Empty(Directory.GetFiles(this.Folder, TempPattern));
    }

    /// <summary>
    /// Eight writes that start at once, one per episode, all land: each write reads and replaces the whole file under the store's one
    /// lock. Limit: the order of the writes is not controlled, so without the lock this test fails only on a run where two writes
    /// overlap.
    /// </summary>
    [Fact]
    public async Task MarkRequestedAsync_ConcurrentWrites_KeepEveryWriteAsync()
    {
        // Arrange
        string[] ids = [.. Enumerable.Range(1, 8).Select(n => "https://podcast.example/episodes/" + n.ToString("D4", System.Globalization.CultureInfo.InvariantCulture))];
        string records = string.Join(',', ids.Select(id => $$"""{"episode_id":"{{id}}","show":"<show title>","title":"<episode title>","enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":null,"published_at":null,"fetched_at":"2026-12-20T05:50:00+00:00","credit":"<credit line>","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-13"}"""));
        await this.WriteStoreAsync("""{"episodes":[""" + records + "]}");
        using EpisodeStore store = this.CreateStore();
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Act
        await Task.WhenAll(ids.Select(id => Task.Run(() => store.MarkRequestedAsync(FeedId, id, s_requested, ct), ct)));

        // Assert
        JsonElement[] episodes = await this.ReadRawAsync();
        Assert.All(episodes, e => Assert.Equal(RequestedText, e.GetProperty(RequestedAtField).GetString()));
        Assert.Equal(8, episodes.Length);
        Assert.Empty(Directory.GetFiles(this.Folder, TempPattern));
    }

    /// <summary>The download sink is the part file named by the SHA-256 of the enclosure URL in the episodes folder.</summary>
    [Fact]
    public void OpenPart_EnclosureUrl_IsThePartFileNamedByTheUrlHash()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();

        // Act
        string name;
        using (FileStream sink = store.OpenPart(FirstUrl))
        {
            name = sink.Name;
        }

        // Assert
        Assert.Equal("episodes/" + PartFileName, Path.GetRelativePath(this._stateRoot, name).Replace('\\', '/'));
        Assert.True(File.Exists(name));
    }

    /// <summary>A commit renames the part file to the episode file named by its SHA-256; the part is gone.</summary>
    [Fact]
    public async Task CommitPart_NoEpisodeFile_RenamesThePartAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        await this.WritePartAsync(store, [1, 2, 3]);

        // Act
        store.CommitPart(FirstUrl, Sha256);

        // Assert
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(this.Episodes, EpisodeFileName), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(this.Episodes, PartFileName)));
    }

    /// <summary>A commit whose episode file exists with the same content deletes the part and leaves the episode file untouched.</summary>
    [Fact]
    public async Task CommitPart_EpisodeFileWithTheSameContent_DeletesThePartAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        string target = Path.Combine(this.Episodes, EpisodeFileName);
        Directory.CreateDirectory(this.Episodes);
        await File.WriteAllBytesAsync(target, [1, 2, 3], TestContext.Current.CancellationToken);
        DateTime written = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(target, written);
        await this.WritePartAsync(store, [1, 2, 3]);

        // Act
        store.CommitPart(FirstUrl, Sha256);

        // Assert
        Assert.False(File.Exists(Path.Combine(this.Episodes, PartFileName)));
        Assert.Equal(written, File.GetLastWriteTimeUtc(target));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    /// <summary>A discard deletes the part file of the enclosure URL.</summary>
    [Fact]
    public async Task DiscardPart_PartFile_IsDeletedAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        await this.WritePartAsync(store, [1]);

        // Act
        store.DiscardPart(FirstUrl);

        // Assert
        Assert.Empty(Directory.GetFiles(this.Episodes));
    }

    /// <summary>A delete removes the named episode file and keeps the others.</summary>
    [Fact]
    public async Task DeleteEpisodeFile_NamedFile_IsDeletedAndOthersStayAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        Directory.CreateDirectory(this.Episodes);
        string named = Path.Combine(this.Episodes, EpisodeFileName);
        string other = Path.Combine(this.Episodes, new string('f', 64) + ".mp3");
        await File.WriteAllBytesAsync(named, [1], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(other, [1], TestContext.Current.CancellationToken);

        // Act
        store.DeleteEpisodeFile(Sha256);

        // Assert
        Assert.False(File.Exists(named));
        Assert.True(File.Exists(other));
    }

    /// <summary>A valid enclosure is stored as an episode keyed by the item id, with the feed seconds, the date and the fetch time.</summary>
    [Fact]
    public async Task MergeAsync_ValidEnclosure_StoresTheEpisodeAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        FeedDocument document = Document((FirstId, FirstUrl, MpegType, FeedSecondsOfFirst));

        // Act
        bool merged = await store.MergeAsync(Feed(), document, s_fetched, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(merged);
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync(FeedId, TestContext.Current.CancellationToken);
        EpisodeRecord expected = new(FirstId, ShowTitle, "title " + FirstId, FirstUrl, FeedSecondsOfFirst, s_published, s_fetched, CreditLine, Publisher, s_terms);
        Assert.Equal([expected], episodes);
        Assert.Empty(this._errors.Messages);
    }

    /// <summary>The type is compared case-insensitively and its parameters are ignored.</summary>
    /// <param name="type">The enclosure type.</param>
    [Theory]
    [InlineData("AUDIO/MPEG")]
    [InlineData("audio/mpeg; charset=binary")]
    public async Task MergeAsync_TypeWithCaseOrParameters_StoresTheEpisodeAsync(string type)
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();

        // Act
        await store.MergeAsync(Feed(), Document((FirstId, FirstUrl, type, null)), s_fetched, TestContext.Current.CancellationToken);

        // Assert
        EpisodeRecord record = Assert.Single(await store.ReadAsync(FeedId, TestContext.Current.CancellationToken) ?? []);
        Assert.Equal(FirstId, record.EpisodeId);
        Assert.Null(record.FeedSeconds);
        Assert.Empty(this._errors.Messages);
    }

    /// <summary>
    /// An enclosure that is not HTTPS, not <c>audio/mpeg</c>, with user info, on a port other than the HTTPS default or on a host that is
    /// not configured is skipped and logged with its check and its host, never its user info or query string; the other item of the read
    /// is still stored.
    /// </summary>
    /// <param name="url">The enclosure URL.</param>
    /// <param name="type">The enclosure type.</param>
    /// <param name="check">The expected check name.</param>
    /// <param name="host">The expected logged host.</param>
    [Theory]
    [InlineData("http://media.example/audio/0001.mp3?" + Query, MpegType, NotHttpsCheck, EnclosureHost)]
    [InlineData("https://media.example/audio/0001.mp3?" + Query, "audio/mp4", TypeNotMpegCheck, EnclosureHost)]
    [InlineData("https://media.example/audio/0001.mp3?" + Query, null, TypeNotMpegCheck, EnclosureHost)]
    [InlineData("https://other.example/audio/0001.mp3?" + Query, MpegType, HostNotConfiguredCheck, OtherHost)]
    [InlineData("https://media.example.other.example/audio/0001.mp3?" + Query, MpegType, HostNotConfiguredCheck, "media.example.other.example")]
    [InlineData("https://" + UserInfo + "@media.example/audio/0001.mp3?" + Query, MpegType, HasUserInfoCheck, EnclosureHost)]
    [InlineData("https://media.example:8443/audio/0001.mp3?" + Query, MpegType, PortNotDefaultCheck, EnclosureHost)]
    public async Task MergeAsync_FailedCheck_SkipsAndLogsTheCheckAndHostAsync(string url, string? type, string check, string host)
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        FeedDocument document = Document((FirstId, url, type, null), (SecondId, SecondUrl, MpegType, null));

        // Act
        await store.MergeAsync(Feed(), document, s_fetched, TestContext.Current.CancellationToken);

        // Assert
        EpisodeRecord record = Assert.Single(await store.ReadAsync(FeedId, TestContext.Current.CancellationToken) ?? []);
        Assert.Equal(SecondId, record.EpisodeId);
        string line = Assert.Single(this._errors.Messages);
        Assert.Contains(check, line, StringComparison.Ordinal);
        Assert.Contains(host, line, StringComparison.Ordinal);
        Assert.DoesNotContain(Query, line, StringComparison.Ordinal);
        Assert.DoesNotContain(UserInfo, line, StringComparison.Ordinal);
    }

    /// <summary>An item that was skipped for its URL is stored when a later read of the feed gives a URL that passes the checks.</summary>
    [Fact]
    public async Task MergeAsync_UrlCorrectedByALaterRead_StoresTheEpisodeAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        await store.MergeAsync(Feed(), Document((FirstId, "https://media.example:8443/audio/0001.mp3", MpegType, null)), s_fetched, TestContext.Current.CancellationToken);

        // Act
        await store.MergeAsync(Feed(), Document((FirstId, FirstUrl, MpegType, null)), s_laterFetch, TestContext.Current.CancellationToken);

        // Assert
        EpisodeRecord record = Assert.Single(await store.ReadAsync(FeedId, TestContext.Current.CancellationToken) ?? []);
        Assert.Equal((FirstUrl, s_laterFetch), (record.EnclosureUrl, record.FetchedAt));
    }

    /// <summary>An item with no enclosure is skipped and logged as <c>no_enclosure</c>.</summary>
    [Fact]
    public async Task MergeAsync_ItemWithoutEnclosure_SkipsAndLogsNoEnclosureAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        FeedDocument document = new([Item(FirstId)], TimeSpan.Zero, ReadOnlyDictionary<string, FeedEnclosure>.Empty);

        // Act
        await store.MergeAsync(Feed(), document, s_fetched, TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.NotNull(episodes);
        Assert.Empty(episodes);
        Assert.Contains(NoEnclosureCheck, Assert.Single(this._errors.Messages), StringComparison.Ordinal);
    }

    /// <summary>The host match is exact: a configured host in upper case does not match the lower-case host of the URL.</summary>
    [Fact]
    public async Task MergeAsync_ConfiguredHostInUpperCase_SkipsAsHostNotConfiguredAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        FeedDefinition feed = Feed() with { EnclosureHosts = ["MEDIA.example"] };

        // Act
        await store.MergeAsync(feed, Document((FirstId, FirstUrl, MpegType, null)), s_fetched, TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.NotNull(episodes);
        Assert.Empty(episodes);
        Assert.Contains(HostNotConfiguredCheck, Assert.Single(this._errors.Messages), StringComparison.Ordinal);
    }

    /// <summary>The show, credit, publisher link and terms date come from the feed configuration.</summary>
    [Fact]
    public async Task MergeAsync_ConfiguredFields_ComeFromTheFeedDefinitionAsync()
    {
        // Arrange
        using EpisodeStore store = this.CreateStore();
        FeedDefinition feed = Feed() with { ShowTitle = "<configured show>", Credit = "<configured credit>", PublisherLink = new Uri("https://configured.example/show"), TermsCheckedOn = new DateOnly(2026, 11, 1) };

        // Act
        await store.MergeAsync(feed, Document((FirstId, FirstUrl, MpegType, null)), s_fetched, TestContext.Current.CancellationToken);

        // Assert
        EpisodeRecord record = Assert.Single(await store.ReadAsync(FeedId, TestContext.Current.CancellationToken) ?? []);
        Assert.Equal("<configured show>", record.Show);
        Assert.Equal("<configured credit>", record.Credit);
        Assert.Equal("https://configured.example/show", record.PublisherLink);
        Assert.Equal(new DateOnly(2026, 11, 1), record.TermsCheckedOn);
    }

    /// <summary>A later read refreshes only the title and the feed seconds; the marks, the URL and the first fetch time stay.</summary>
    [Fact]
    public async Task MergeAsync_KnownEpisode_RefreshesOnlyTitleAndFeedSecondsAsync()
    {
        // Arrange
        await this.WriteStoreAsync(ContractJson);
        using EpisodeStore store = this.CreateStore();
        FeedDocument document = Document(NewTitle, (FirstId, SecondUrl, MpegType, NewFeedSeconds));

        // Act
        await store.MergeAsync(Feed(), document, s_laterFetch, TestContext.Current.CancellationToken);

        // Assert
        EpisodeRecord record = Assert.Single(await store.ReadAsync(FeedId, TestContext.Current.CancellationToken) ?? []);
        EpisodeRecord expected = new(FirstId, ShowTitle, NewTitle, FirstUrl, NewFeedSeconds, s_published, s_fetched, CreditLine, Publisher, s_terms, s_requested, Sha256, 659.3);
        Assert.Equal(expected, record);
    }

    /// <summary>A read that changes no stored episode writes nothing: the store file keeps its bytes.</summary>
    [Fact]
    public async Task MergeAsync_UnchangedRead_WritesNothingAsync()
    {
        // Arrange
        await this.WriteStoreAsync(ContractJson);
        using EpisodeStore store = this.CreateStore();
        FeedDocument document = Document("<episode title>", (FirstId, FirstUrl, MpegType, FeedSecondsOfFirst));

        // Act
        bool merged = await store.MergeAsync(Feed(), document, s_laterFetch, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(merged);
        Assert.Equal(ContractJson, await File.ReadAllTextAsync(Path.Combine(this.Folder, StoreFile), TestContext.Current.CancellationToken));
    }

    /// <summary>An unreadable store stops the merge with one log line and the file keeps its bytes.</summary>
    [Fact]
    public async Task MergeAsync_UnreadableStore_StopsAndKeepsTheFileAsync()
    {
        // Arrange
        await this.WriteStoreAsync(TruncatedJson);
        using EpisodeStore store = this.CreateStore();

        // Act
        bool merged = await store.MergeAsync(Feed(), Document((FirstId, FirstUrl, MpegType, null)), s_fetched, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(merged);
        await this.AssertKeptAsync(TruncatedJson);
    }

    private static FeedDefinition Feed() => new()
    {
        Id = FeedId,
        Url = new Uri("https://podcast.example/feed.xml"),
        SourceName = "Example Radio",
        Role = FeedRole.Podcast,
        MaxItemAge = TimeSpan.FromHours(6),
        FetchLead = TimeSpan.FromMinutes(30),
        EnclosureHosts = [EnclosureHost],
        ShowTitle = ShowTitle,
        Publisher = "Example Publisher",
        Credit = CreditLine,
        PublisherLink = new Uri(Publisher),
        TermsCheckedOn = s_terms,
    };

    private static FeedItem Item(string id, string title = "") => new(id, FeedId, "Example Radio", title.Length == 0 ? "title " + id : title, string.Empty, s_published, s_fetched, id);

    private static FeedDocument Document(params (string Id, string Url, string? Type, int? Seconds)[] entries) => Document(string.Empty, entries);

    private static FeedDocument Document(string title, params (string Id, string Url, string? Type, int? Seconds)[] entries) => new(
        [.. entries.Select(e => Item(e.Id, title))],
        TimeSpan.Zero,
        entries.ToDictionary(e => e.Id, e => new FeedEnclosure(e.Url, e.Type, null, e.Seconds), StringComparer.Ordinal));

    private EpisodeStore CreateStore() => new(new StateRootPaths(this._stateRoot), this._loggers.CreateLogger<EpisodeStore>());

    private async Task WriteStoreAsync(string json)
    {
        Directory.CreateDirectory(this.Folder);
        await File.WriteAllTextAsync(Path.Combine(this.Folder, StoreFile), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private async Task WritePartAsync(EpisodeStore store, byte[] bytes)
    {
        FileStream sink = store.OpenPart(FirstUrl);
        await using (sink.ConfigureAwait(false))
        {
            await sink.WriteAsync(bytes, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<JsonElement[]> ReadRawAsync()
    {
        string json = await File.ReadAllTextAsync(Path.Combine(this.Folder, StoreFile), TestContext.Current.CancellationToken).ConfigureAwait(false);
        using JsonDocument file = JsonDocument.Parse(json);
        return [.. file.RootElement.GetProperty("episodes").EnumerateArray().Select(e => e.Clone())];
    }

    /// <summary>The store file holds its original bytes, it is the only file of the folder, and one error names the relative path only.</summary>
    private async Task AssertKeptAsync(string json)
    {
        string kept = Assert.Single(Directory.GetFiles(this.Folder));
        Assert.Equal(StoreFile, Path.GetFileName(kept));
        Assert.Equal(json, await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken).ConfigureAwait(false));
        string error = Assert.Single(this._errors.Messages);
        Assert.Contains(StorePath, error, StringComparison.Ordinal);
        Assert.DoesNotContain(this._stateRoot, error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(json, error, StringComparison.Ordinal);
    }
}
