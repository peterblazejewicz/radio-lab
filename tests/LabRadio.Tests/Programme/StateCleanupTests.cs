// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Stories;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the clean-up of the state root: what goes, and above all what stays.</summary>
public sealed class StateCleanupTests : IDisposable
{
    private const string Utc = "Etc/UTC";
    private const string ShowA = "show-a";
    private const string ShowB = "show-b";

    /// <summary>The end of the on-air hours of a day.</summary>
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_day = TimeSpan.FromDays(1);
    private static readonly string[] s_blockFolders = ["programmes", "running-orders"];

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-cleanup-").FullName;
    private readonly StateRootPaths _paths;
    private readonly TrackingTimeProvider _time = new(s_now);
    private readonly ListLoggerProvider _logs = new(LogLevel.Warning);
    private readonly ListLoggerProvider _allLogs = new();
    private readonly ILoggerFactory _loggers;
    private int _records;

    /// <summary>Initializes a new instance of the <see cref="StateCleanupTests"/> class.</summary>
    public StateCleanupTests()
    {
        this._paths = new StateRootPaths(this._stateRoot);
        this._loggers = LoggerFactory.Create(b => b.AddProvider(this._logs).AddProvider(this._allLogs));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        this._time.Dispose();

        // A director test host deletes its state root itself.
        if (Directory.Exists(this._stateRoot))
        {
            Directory.Delete(this._stateRoot, recursive: true);
        }
    }

    /// <summary>
    /// A station that ran for 40 days, after an earlier build: no checkpoints are left; the files of a block are there for 7 days after its
    /// end, and longer while it is unfinished; of the speech files only those are left that something needs or that were used in the last
    /// 30 days; no file that is needed is missing; every pair clip, every story and the whole as-run log are there.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_FortyDaysOfBlocks_LeavesWhatIsRecentOrNeededAsync()
    {
        // Arrange
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 20), (9000003, 60)]);
        foreach (PairRecord pair in pairs)
        {
            this.SetUsed(pair.AudioKey, s_now.AddDays(-100));
        }

        string ident = await StateSeed.PhraseAsync(this._stateRoot, "This is Lab Radio calling, read by Kokoro, a synthetic voice.");
        string signOff = await StateSeed.PhraseAsync(this._stateRoot, "This is Lab Radio. That is the end of today's programme.");
        string otherPhrase = await StateSeed.PhraseAsync(this._stateRoot, "A phrase of an earlier build.");
        LastGoodBulletin bulletin = await StateSeed.BulletinAsync(this._stateRoot, s_now);
        foreach (string id in new[] { ident, signOff, otherPhrase }.Concat(bulletin.Entries.Select(e => e.AudioKey)))
        {
            this.SetUsed(id, s_now);
        }

        await this.WriteBlockAsync("2026-12-14", s_now - s_day, this.Speech("2026-12-14", s_now - s_day));
        await this.EndAsync("2026-12-14");
        await this.WriteBlockAsync("2026-12-14.1", s_now - s_day, this.Speech("2026-12-14.1", s_now - s_day));
        await this.EndAsync("2026-12-14.1");
        string leadIn = this.Put("audio/lead-in-16800.wav", s_now.AddDays(-100));
        string[] stories = [.. (await StoriesSeed.WriteAsync(this._stateRoot, 100, 200)).Select(s => this._paths.StoryFile(s.AudioKey)), this._paths.Stories];
        foreach (string file in stories)
        {
            File.SetLastWriteTimeUtc(file, s_now.AddDays(-100).UtcDateTime);
        }

        using StateCleanup cleanup = this.Create();
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Act: the block of day 5 at 10:00 never ends, and no preparation of the last block of every tenth day succeeds.
        for (int day = 1; day <= 40; day++)
        {
            await this._time.WaitForTimerAsync(s_day, TestContext.Current.CancellationToken);
            await this.BroadcastAsync(s_now.AddDays(day - 1).AddHours(8), unfinished: day == 5, failed: day % 10 == 0, pairs[day % 2].AudioKey);
            this._time.Advance(TimeSpan.FromHours(8));
        }

        await this._time.WaitForTimerAsync(s_day, TestContext.Current.CancellationToken);
        await cleanup.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        string[] starts = ["T0600", "T1000", "T1400"];
        string[] lastDays = [.. Enumerable.Range(34, 7).SelectMany(day => starts.Select(start => DayId(day) + start))];
        string[] keptBlocks = ["2026-12-20T1000", "2027-01-17T1400", .. lastDays];
        Assert.Empty(Directory.GetDirectories(this._paths.Checkpoints));
        Assert.Equal(keptBlocks, this.BlocksOnDisk());

        string[] recent = [.. Enumerable.Range(11, 30).SelectMany(day => starts.Where(start => day % 10 != 0 || start != "T1400").Select(start => DayId(day) + start))];
        string[] expectedAudio =
        [
            ident,
            signOff,
            .. bulletin.Entries.Select(e => e.AudioKey),
            .. pairs.Select(p => p.AudioKey),
            .. recent.Append("2026-12-20T1000").SelectMany(id => new[] { Key(id), Key(id + " fill") }),
        ];
        Assert.Equal([.. expectedAudio.Order(StringComparer.Ordinal)], this.SpeechOnDisk());
        foreach (string file in Directory.EnumerateFiles(this._paths.RunningOrders))
        {
            RunningOrder? order = await AtomicFile.ReadJsonAsync<RunningOrder>(file, TestContext.Current.CancellationToken);
            Assert.All(order!.Entries, e => Assert.True(File.Exists(this._paths.AudioFile(e.AudioKey))));
        }

        Assert.True(File.Exists(leadIn));
        Assert.All(stories, file => Assert.True(File.Exists(file)));
        Assert.Equal(this._records, File.ReadLines(this._paths.AsRun).Count());
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>The files of an ended block stay for exactly 7 days after the hard out of its running order, whatever the timetable says.</summary>
    [Fact]
    public async Task CleanUpAsync_EndedBlock_StaysForSevenDaysAfterItsHardOutAsync()
    {
        // Arrange
        await this.WriteBlockAsync("2026-12-08T1400", s_now.AddDays(-7).AddHours(1));
        await this.EndAsync("2026-12-08T1400");
        using StateCleanup cleanup = this.Create();

        // Act
        this._time.Advance(TimeSpan.FromHours(1));
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        string[] atSevenDays = this.BlockFiles();
        this._time.Advance(TimeSpan.FromSeconds(1));
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            ["programmes/2026-12-08T1400.preparation.json", "programmes/2026-12-08T1400.segments.json", "running-orders/2026-12-08T1400.fill.json", "running-orders/2026-12-08T1400.json"],
            atSevenDays);
        Assert.Empty(this.BlockFiles());
    }

    /// <summary>Of ids that start with the same date only the files of the ended one go.</summary>
    /// <param name="ended">The id that ended.</param>
    [Theory]
    [InlineData("2026-12-01")]
    [InlineData("2026-12-01.1")]
    [InlineData("2026-12-01.11")]
    [InlineData("2026-12-01T1000")]
    public async Task CleanUpAsync_IdsWithTheSameDate_RemovesOnlyTheEndedOneAsync(string ended)
    {
        // Arrange
        string[] ids = ["2026-12-01", "2026-12-01.1", "2026-12-01.11", "2026-12-01T1000"];
        foreach (string id in ids)
        {
            await this.WriteBlockAsync(id, s_now.AddDays(-14));
        }

        await this.EndAsync(ended);
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ids.Where(id => id != ended), this.BlocksOnDisk());
        Assert.Equal(12, this.BlockFiles().Length);
    }

    /// <summary>
    /// A block with a running order that has not ended by the as-run log keeps its files, however old it is. One whose last record is more
    /// than 8 days old gets no more records, so it counts as ended.
    /// </summary>
    /// <param name="daysAgo">The days since the hard out and the records.</param>
    /// <param name="recorded">How many of the two entries have an <c>ended</c> record.</param>
    /// <param name="stays">Whether the files stay.</param>
    [Theory]
    [InlineData(40, 0, true)]
    [InlineData(7.5, 1, true)]
    [InlineData(7.5, 2, false)]
    [InlineData(9, 1, false)]
    public async Task CleanUpAsync_BlockWithOpenEntries_StaysUntilItEndsAsync(double daysAgo, int recorded, bool stays)
    {
        // Arrange
        const string Id = "2026-11-01T0600";
        await this.WriteBlockAsync(Id, s_now.AddDays(-daysAgo), Key("first"), Key("second"));
        await this.EndAsync(Id, recorded);
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(stays ? [Id] : [], this.BlocksOnDisk());
    }

    /// <summary>
    /// What a block without a running order left goes 7 days after its end in the timetable. For an id that the timetable does not have, a
    /// date of an earlier build or a development run, that is the end of the on-air hours of the day.
    /// </summary>
    /// <param name="zone">The programme time zone.</param>
    /// <param name="id">The programme id.</param>
    /// <param name="end">The expected end in UTC.</param>
    [Theory]
    [InlineData(Utc, "2026-12-01T0600", "2026-12-01T10:00")]
    [InlineData(Utc, "2026-12-01T0700", "2026-12-01T22:00")]
    [InlineData(Utc, "2026-12-01", "2026-12-01T22:00")]
    [InlineData(Utc, "2026-12-01.2", "2026-12-01T22:00")]
    [InlineData("Asia/Tokyo", "2026-12-01T0600", "2026-12-01T01:00")]
    [InlineData("Asia/Tokyo", "2026-12-01", "2026-12-02T13:00")]
    [InlineData("America/New_York", "2026-12-01", "2026-12-02T03:00")]
    public async Task CleanUpAsync_BlockWithoutRunningOrder_StaysForSevenDaysAfterItsPlannedEndAsync(string zone, string id, string end)
    {
        // Arrange
        this.Put($"programmes/{id}.preparation.json", s_now);
        this.Put($"programmes/{id}.segments.json", s_now);
        this.Put($"running-orders/{id}.fill.json", s_now);
        FakeTimeProvider time = new(DateTimeOffset.Parse(end + "Z", CultureInfo.InvariantCulture).AddDays(7));
        using StateCleanup cleanup = this.Create(time, zone);

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        int atSevenDays = this.BlockFiles().Length;
        time.Advance(TimeSpan.FromSeconds(1));
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3, atSevenDays);
        Assert.Empty(this.BlockFiles());
    }

    /// <summary>
    /// A running order that cannot be read is not removed for that: it goes as every other one does, once a record ends the block and its
    /// planned end is more than 7 days ago.
    /// </summary>
    /// <param name="id">The id of the block; its planned end is 10:00.</param>
    /// <param name="recorded">Whether the as-run log says that the block ended.</param>
    /// <param name="stays">Whether the files stay.</param>
    [Theory]
    [InlineData("2026-12-08T0600", true, false)]
    [InlineData("2026-12-08T0600", false, true)]
    [InlineData("2026-12-09T0600", true, true)]
    public async Task CleanUpAsync_UnreadableRunningOrder_GoesByRecordAndPlannedEndAsync(string id, bool recorded, bool stays)
    {
        // Arrange
        await this.WriteBlockAsync(id, s_now);
        await File.WriteAllTextAsync(this._paths.RunningOrder(id), "{\"programme_id\":", TestContext.Current.CancellationToken);
        if (recorded)
        {
            await this.SkipAsync(id, s_now.AddDays(-7));
        }

        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(stays ? [id] : [], this.BlocksOnDisk());
    }

    /// <summary>
    /// Checkpoints go with all their files once the block ended, today's last block and development run included; those of a block that has
    /// time left stay, and so does a folder that has no programme id as its name. A block that left nothing else is no fault: only the missing
    /// pool is in the log.
    /// </summary>
    [Fact]
    public async Task CleanUpAsync_CheckpointsOfEndedBlock_AreRemovedAsync()
    {
        // Arrange
        foreach (string folder in new[] { "2026-12-01", "2026-12-15.1", "2026-12-15T1000", "2026-12-15T1400", "2026-12-16T0600", "notes" })
        {
            this.Put($"checkpoints/{folder}/1.json", s_now);
            this.Put($"checkpoints/{folder}/choices.json", s_now);
        }

        FakeTimeProvider time = new(s_now.AddSeconds(-1));
        using StateCleanup cleanup = this.Create(time);

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        string[] beforeTheEnd = this.CheckpointFolders();
        time.Advance(TimeSpan.FromSeconds(1));
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["2026-12-15.1", "2026-12-15T1400", "2026-12-16T0600", "notes"], beforeTheEnd);
        Assert.Equal(["2026-12-16T0600", "notes"], this.CheckpointFolders());
        Assert.Equal(2, this._logs.Messages.Count);
        Assert.All(this._logs.Messages, m => Assert.Contains("pairs/pool.jsonl", m, StringComparison.Ordinal));
    }

    /// <summary>A file whose name is not one of those of a block stays, also when its name starts with the id of an ended block.</summary>
    [Fact]
    public async Task CleanUpAsync_NamesThatAreNoneOfABlock_StayAsync()
    {
        // Arrange
        await this.WriteBlockAsync("2026-12-01", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01");
        string[] others =
        [
            "gate/gate-results.jsonl",
            "phrases/2026-12-01.json",
            "programmes/2026-12-01.json",
            "programmes/2026-12-01.other.json",
            "programmes/notes.segments.json",
            "running-orders/2026-12-01 (2).json",
            "running-orders/2026-12-01.json.bak",
            "running-orders/2026-12-01.segments.json",
            "running-orders/notes.json",
        ];
        foreach (string other in others)
        {
            this.Put(other, s_now.AddDays(-100));
        }

        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(others, other => Assert.True(File.Exists(Path.Combine(this._stateRoot, other)), other));
        Assert.Equal(7, this.BlockFiles().Length);
    }

    /// <summary>
    /// While the as-run log cannot be read, no block with a running order counts as ended, so its files stay; everything else goes on, and
    /// the next clean-up removes them.
    /// </summary>
    [Fact]
    public async Task CleanUpAsync_AsRunLogLocked_KeepsBlocksWithRunningOrderAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        await this.WriteBlockAsync("2026-12-01T0600", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01T0600");
        this.Put("programmes/2026-12-01T1000.segments.json", s_now);
        string speech = this.Speech("unused", s_now.AddDays(-31));
        using StateCleanup cleanup = this.Create();

        // Act
        using (new FileStream(this._paths.AsRun, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        }

        string[] whileLocked = this.BlocksOnDisk();
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["2026-12-01T0600"], whileLocked);
        Assert.False(File.Exists(this._paths.AudioFile(speech)));
        Assert.Contains(nameof(IOException), Assert.Single(this._logs.Messages), StringComparison.Ordinal);
        Assert.Empty(this.BlockFiles());
    }

    /// <summary>A file that cannot be removed is logged by type, and every other file goes.</summary>
    [Fact]
    public async Task CleanUpAsync_FileCannotBeRemoved_IsLoggedAndTheRestGoesAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        foreach (string id in new[] { "2026-12-01T0600", "2026-12-01T1000" })
        {
            await this.WriteBlockAsync(id, s_now.AddDays(-14));
            await this.EndAsync(id);
        }

        string speech = this.Speech("unused", s_now.AddDays(-31));
        using StateCleanup cleanup = this.Create();

        // Act: an open file cannot be deleted on Windows; elsewhere the folder refuses it for each of its four files.
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = new(this._paths.Segments("2026-12-01T0600"), FileMode.Open, FileAccess.Read, FileShare.Read);
            await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            string folder = Path.Combine(this._stateRoot, "programmes");
            UnixFileMode mode = File.GetUnixFileMode(folder);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
            File.SetUnixFileMode(folder, mode);
        }

        // Assert
        string[] left = this.BlockFiles();
        Assert.Contains("programmes/2026-12-01T0600.segments.json", left);
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 4, left.Length);
        Assert.DoesNotContain(left, file => file.StartsWith("running-orders/", StringComparison.Ordinal));
        Assert.False(File.Exists(this._paths.AudioFile(speech)));
        Assert.Equal(left.Length, this._logs.Messages.Count);
        Assert.All(this._logs.Messages, m => Assert.Matches("IOException|UnauthorizedAccessException", m));
        Assert.Equal(
            OperatingSystem.IsWindows() ? ["Old files of 2026-12-01T1000 removed."] : [],
            this._allLogs.Messages.Where(m => m.StartsWith("Old files", StringComparison.Ordinal)));
    }

    /// <summary>The mute that the director of an earlier build kept goes; another file beside it stays.</summary>
    [Fact]
    public async Task CleanUpAsync_MuteFileOfAnEarlierBuild_IsRemovedAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        string mute = this.Put("playout/mute.json", s_now, """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T06:40:00+00:00"}""");
        string other = this.Put("playout/other.json", s_now);
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(mute));
        Assert.True(File.Exists(other));
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>A block whose checkpoints cannot be removed is not said to be removed.</summary>
    [Fact]
    public async Task CleanUpAsync_CheckpointsCannotBeRemoved_DoesNotSayRemovedAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        await this.WriteBlockAsync("2026-12-01T0600", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01T0600");
        string folder = this._paths.ProgrammeCheckpoints("2026-12-01T0600");
        string file = this.Put("checkpoints/2026-12-01T0600/0-left.json", s_now);
        using StateCleanup cleanup = this.Create();

        // Act: an open file cannot be deleted on Windows; elsewhere its folder refuses it.
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            UnixFileMode mode = File.GetUnixFileMode(folder);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
            File.SetUnixFileMode(folder, mode);
        }

        // Assert
        Assert.DoesNotContain(this._allLogs.Messages, m => m.StartsWith("Old files", StringComparison.Ordinal));
        Assert.Contains("2026-12-01T0600", Assert.Single(this._logs.Messages), StringComparison.Ordinal);
    }

    /// <summary>A speech file stays until it was not used for more than 30 days.</summary>
    [Fact]
    public async Task CleanUpAsync_UnusedSpeechFile_StaysForThirtyDaysAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        string speech = this.Speech("unused", s_now.AddDays(-30));
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        bool atThirtyDays = File.Exists(this._paths.AudioFile(speech));
        this._time.Advance(TimeSpan.FromSeconds(1));
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(atThirtyDays);
        Assert.False(File.Exists(this._paths.AudioFile(speech)));
    }

    /// <summary>What went is in the log: the id of each block and the number of speech files, never the text of one.</summary>
    [Fact]
    public async Task CleanUpAsync_FilesRemoved_AreInTheLogAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        await this.WriteBlockAsync("2026-12-01T0600", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01T0600");
        await this.WriteBlockAsync("2026-12-14T0600", s_now.AddDays(-1));
        await this.EndAsync("2026-12-14T0600");
        this.Speech("one", s_now.AddDays(-31));
        this.Speech("two", s_now.AddDays(-31));
        this.Speech("used", s_now);
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["Old files of 2026-12-01T0600 removed.", "2 unused speech file(s) removed."], this._allLogs.Messages);
    }

    /// <summary>A file that something needs stays, however long it was not used.</summary>
    /// <param name="neededBy">What needs the file.</param>
    [Theory]
    [InlineData("running order of a block to come")]
    [InlineData("fill order")]
    [InlineData("last good bulletin")]
    [InlineData("ident")]
    [InlineData("sign-off")]
    [InlineData("link of a lasting show")]
    [InlineData("announcement of a story")]
    [InlineData("pool")]
    [InlineData("pool, above the level")]
    [InlineData("pool, pair without English")]
    public async Task CleanUpAsync_NeededFile_StaysAsync(string neededBy)
    {
        // Arrange
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 60), (9000003, 5)]);
        await PairPoolSeed.WritePoolAsync(
            this._stateRoot,
            new[] { pairs[0], pairs[1], pairs[2] with { En = string.Empty } }.Select(p => JsonSerializer.Serialize(p, RecordJson.Options)));
        string unused = this.Speech("unused", s_now.AddDays(-31));
        string needed;
        switch (neededBy)
        {
            case "running order of a block to come":
                needed = this.Speech(neededBy, s_now);
                await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-16T0600", s_now.AddHours(12), needed));
                break;
            case "fill order":
                needed = this.Speech(neededBy, s_now);
                await this.WriteFillAsync("2026-12-15T1400", s_now, needed);
                break;
            case "last good bulletin":
                needed = (await StateSeed.BulletinAsync(this._stateRoot, s_now)).Entries[1].AudioKey;
                break;
            case "ident":
                needed = await StateSeed.PhraseAsync(this._stateRoot, "This is Lab Radio calling, read by Kokoro, a synthetic voice.");
                break;
            case "sign-off":
                needed = await StateSeed.PhraseAsync(this._stateRoot, "This is Lab Radio. That is the end of today's programme.");
                break;
            case "link of a lasting show":
                needed = await StateSeed.PhraseAsync(this._stateRoot, "And now, Title of show-a, from Publisher of show-a.");
                break;
            case "announcement of a story":
                await StoriesSeed.WriteAsync(this._stateRoot, 100);
                needed = await StateSeed.PhraseAsync(this._stateRoot, StoriesSeed.FirstLink);
                break;
            default:
                needed = pairs[neededBy == "pool" ? 0 : neededBy == "pool, above the level" ? 1 : 2].AudioKey;
                break;
        }

        this.SetUsed(needed, s_now.AddDays(-100));
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(this._paths.AudioFile(needed)));
        Assert.False(File.Exists(this._paths.AudioFile(unused)));
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>A running order that goes needs its speech files no more, so they go in the same clean-up; a pair clip that it names stays.</summary>
    [Fact]
    public async Task CleanUpAsync_RunningOrderGoes_ItsSpeechGoesWithItAsync()
    {
        // Arrange
        string clip = (await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]))[0].AudioKey;
        this.SetUsed(clip, s_now.AddDays(-31));
        string speech = this.Speech("of the block", s_now.AddDays(-31));
        await this.WriteBlockAsync("2026-11-14T0600", s_now.AddDays(-31), speech, clip);
        await this.EndAsync("2026-11-14T0600");
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([clip], this.SpeechOnDisk());
    }

    /// <summary>
    /// While one of the files that say what is needed cannot be read, no audio file goes, because it could be one of the needed ones; the
    /// log names the file, and the files of ended blocks still go.
    /// </summary>
    /// <param name="fault">What is wrong.</param>
    /// <param name="file">The file that the log names.</param>
    [Theory]
    [InlineData("missing", "pairs/pool.jsonl")]
    [InlineData("empty", "pairs/pool.jsonl")]
    [InlineData("one damaged line", "pairs/pool.jsonl")]
    [InlineData("locked", "pairs/pool.jsonl")]
    [InlineData("damaged", "running-orders/2026-12-15T1400.json")]
    [InlineData("damaged", "running-orders/2026-12-15T1400.fill.json")]
    [InlineData("damaged", "news/last-good-bulletin.json")]
    [InlineData("damaged", "phrases/index.json")]
    public async Task CleanUpAsync_SourceOfTheNeededFilesUnreadable_KeepsEveryAudioFileAsync(string fault, string file)
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        string speech = this.Speech("unused", s_now.AddDays(-31));
        await this.WriteBlockAsync("2026-12-01T0600", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01T0600");
        string path = Path.Combine(this._stateRoot, file);
        switch (fault)
        {
            case "missing":
                File.Delete(path);
                break;
            case "empty":
                await File.WriteAllTextAsync(path, string.Empty, TestContext.Current.CancellationToken);
                break;
            case "one damaged line":
                await File.AppendAllTextAsync(path, "{\"pair_id\":9000002,\n", TestContext.Current.CancellationToken);
                break;
            case "damaged":
                this.Put(file, s_now, "{");
                break;
        }

        using StateCleanup cleanup = this.Create();

        // Act
        using (fault == "locked" ? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.True(File.Exists(this._paths.AudioFile(speech)));
        Assert.Contains(file, Assert.Single(this._logs.Messages), StringComparison.Ordinal);
        Assert.False(File.Exists(this._paths.RunningOrder("2026-12-01T0600")));
    }

    /// <summary>A file of the audio folder that does not have the name of a speech file stays.</summary>
    [Fact]
    public async Task CleanUpAsync_AudioFolderNamesThatAreNoSpeech_StayAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        string[] others = ["lead-in-16800.wav", "notes.wav", new string('A', 64) + ".wav", new string('b', 63) + ".wav", new string('c', 64) + ".part", new string('d', 64) + ".wav.tmp"];
        foreach (string other in others)
        {
            this.Put("audio/" + other, s_now.AddDays(-100));
        }

        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(others, other => Assert.True(File.Exists(Path.Combine(this._paths.Audio, other)), other));
    }

    /// <summary>A state root that has nothing yet is no fault but the missing pool.</summary>
    [Fact]
    public async Task CleanUpAsync_EmptyStateRoot_LogsOnlyThePoolAsync()
    {
        // Arrange
        using StateCleanup cleanup = this.Create();

        // Act
        await cleanup.CleanUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("pairs/pool.jsonl", Assert.Single(this._logs.Messages), StringComparison.Ordinal);
    }

    /// <summary>The clean-up runs at the start and then at each end of the on-air hours, and at no other time.</summary>
    /// <param name="start">The time of the start.</param>
    /// <param name="hours">The hours from the start to the next end of the on-air hours.</param>
    [Theory]
    [InlineData("2026-12-15T12:00", 10)]
    [InlineData("2026-12-15T22:00", 24)]
    [InlineData("2026-12-15T23:00", 23)]
    [InlineData("2026-12-16T01:00", 21)]
    public async Task ExecuteAsync_StartAndEachEndOfTheOnAirHours_CleansUpAsync(string start, int hours)
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        using TrackingTimeProvider time = new(DateTimeOffset.Parse(start + "Z", CultureInfo.InvariantCulture));
        using StateCleanup cleanup = this.Create(time);
        TimeSpan toTheEnd = TimeSpan.FromHours(hours);

        // Act
        string atStart = this.Speech("at the start", s_now.AddDays(-100));
        await cleanup.StartAsync(TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(toTheEnd, TestContext.Current.CancellationToken);
        bool leftAtStart = File.Exists(this._paths.AudioFile(atStart));

        string atEnd = this.Speech("at the end", s_now.AddDays(-100));
        time.Advance(toTheEnd - TimeSpan.FromSeconds(1));
        bool leftBeforeTheEnd = File.Exists(this._paths.AudioFile(atEnd));
        time.Advance(TimeSpan.FromSeconds(1));
        await time.WaitForTimerAsync(s_day, TestContext.Current.CancellationToken);
        bool leftAtTheEnd = File.Exists(this._paths.AudioFile(atEnd));

        string nextDay = this.Speech("the next day", s_now.AddDays(-100));
        time.Advance(s_day);
        await time.WaitForTimerAsync(s_day, TestContext.Current.CancellationToken);
        await cleanup.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(leftAtStart);
        Assert.True(leftBeforeTheEnd);
        Assert.False(leftAtTheEnd);
        Assert.False(File.Exists(this._paths.AudioFile(nextDay)));
        Assert.True(cleanup.ExecuteTask!.IsCompletedSuccessfully);
    }

    /// <summary>The start of the service returns while the first clean-up is still at its beginning, so it holds up no other service.</summary>
    [Fact]
    public async Task StartAsync_CleanUpNotDone_ReturnsAsync()
    {
        // Arrange
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using ManualResetEventSlim release = new();
        using ThreadLocal<bool> starting = new();
        bool inStart = false;
        ActingTime time = new(s_now)
        {
            AtNextRead = () =>
            {
                inStart = starting.Value;
                if (!inStart)
                {
                    release.Wait(cancellationToken);
                }
            },
        };
        using StateCleanup cleanup = this.Create(time);

        // Act
        starting.Value = true;
        Task started = cleanup.StartAsync(cancellationToken);
        starting.Value = false;
        bool returned = started.IsCompletedSuccessfully;
        release.Set();
        await started.ConfigureAwait(true);
        await cleanup.StopAsync(cancellationToken);

        // Assert
        Assert.True(returned);
        Assert.False(inStart);
    }

    /// <summary>A clean-up that the stop of the host cuts is no fault, so it leaves no line.</summary>
    [Fact]
    public async Task CleanUpAsync_HostStops_LogsNothingAsync()
    {
        // Arrange
        await this.WriteBlockAsync("2026-12-01T0600", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01T0600");
        using StateCleanup cleanup = this.Create();

        // Act
        Exception? cut = await Record.ExceptionAsync(() => cleanup.CleanUpAsync(new CancellationToken(canceled: true)));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(cut);
        Assert.Empty(this._logs.Messages);
        Assert.Equal(4, this.BlockFiles().Length);
    }

    /// <summary>A folder that cannot be listed ends that clean-up, not the service: the next one runs.</summary>
    [Fact]
    public async Task ExecuteAsync_FolderCannotBeListed_CleansUpTheNextDayAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        await this.WriteBlockAsync("2026-12-01T0600", s_now.AddDays(-14));
        await this.EndAsync("2026-12-01T0600");
        using StateCleanup cleanup = this.Create();

        // Act
        using (DeniedAccess.To(this._paths.RunningOrders, DeniedRight.ListFolder))
        {
            Assert.SkipWhen(DeniedAccess.CanList(this._paths.RunningOrders), "This account lists the folder despite the removed permission (root, or the backup privilege of an elevated Git Bash).");
            await cleanup.StartAsync(TestContext.Current.CancellationToken);
            await this._time.WaitForTimerAsync(s_day, TestContext.Current.CancellationToken);
        }

        int leftAtStart = this.BlockFiles().Length;
        this._time.Advance(s_day);
        await this._time.WaitForTimerAsync(s_day, TestContext.Current.CancellationToken);
        await cleanup.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(4, leftAtStart);
        Assert.Contains(nameof(UnauthorizedAccessException), Assert.Single(this._logs.Messages), StringComparison.Ordinal);
        Assert.Empty(this.BlockFiles());
    }

    /// <summary>With the services of the director the clean-up runs when the host starts.</summary>
    [Fact]
    public async Task AddDirector_HostStarts_CleansUpAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        string speech = this.Speech("unused", s_now.AddDays(-31));
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, new Uri("http://127.0.0.1:18081/"));

        // Act
        using DirectorTestHost host = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), new FakeTimeProvider(s_now), b => b.Services.AddHostedService<StateCleanup>());
        await Eventually.HoldsAsync(() => host.Logs.Messages.Any(m => m.EndsWith(" unused speech file(s) removed.", StringComparison.Ordinal)));

        // Assert: the lock of the speech files works only when every user has the same instance.
        Assert.False(File.Exists(this._paths.AudioFile(speech)));
        Assert.Same(host.Services.GetRequiredService<SpeechFiles>(), host.Services.GetRequiredService<SpeechFiles>());
    }

    /// <summary>The audio id of a text of the tests.</summary>
    private static string Key(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The broadcast day that is some days after the day of the start, as the first part of an id.</summary>
    private static string DayId(int day) => s_now.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static RunningOrder Order(string id, DateTimeOffset hardOutAt, params string[] audioKeys) =>
        new(id, hardOutAt.AddHours(-4), hardOutAt, [.. audioKeys.Select((key, index) => PlayoutRig.Entry(index, 0, EntryKind.NewsItem, 3, 0.5) with { AudioKey = key })]);

    private StateCleanup Create(TimeProvider? time = null, string zone = Utc)
    {
        time ??= this._time;
        IConfiguration configuration = TestSettings.Configuration(this._stateRoot, values =>
        {
            values[ProgrammeSettings.TimeZoneKey] = zone;
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(ShowA) with { Kind = ShowKind.Lasting, MaxItemAge = null });
            DirectorTestHost.AddShow(values, 4, DirectorTestHost.Show(ShowB) with { Kind = ShowKind.Lasting, MaxItemAge = null });
            DirectorTestHost.AddRepeatDay(values, new TimeOnly(10, 0), [ShowA], [ShowB]);
        });
        ProgrammeClock clock = new(TestSettings.Programme(configuration));
        SpeechFiles speech = TestSettings.CreateSpeechFiles(this._stateRoot, time);
        return new StateCleanup(
            this._paths,
            new AsRunIndex(this._paths, time, NullLogger<AsRunIndex>.Instance),
            new LastGoodBulletinStore(this._paths, TestSettings.Director(configuration), NullLogger<LastGoodBulletinStore>.Instance),
            new PhraseIndex(this._paths, speech, NullLogger<PhraseIndex>.Instance),
            TestSettings.FeedList(configuration, this._time),
            new StoryStore(this._paths, NullLogger<StoryStore>.Instance),
            new PairPool(this._paths, NullLogger<PairPool>.Instance),
            speech,
            new Timetable(TestSettings.Timetable(configuration), clock),
            clock,
            time,
            this._loggers.CreateLogger<StateCleanup>());
    }

    /// <summary>
    /// The three blocks of a day as a running station leaves them: each uses the stored ident and stores one speech file for its running
    /// order and one for its fill order; the clock goes from the start of the first block to that of the last one.
    /// </summary>
    /// <param name="firstStart">The start of the first block; the clock goes there first.</param>
    /// <param name="unfinished">Whether the second block has no records.</param>
    /// <param name="failed">Whether the last block has no running order and leaves its checkpoints.</param>
    /// <param name="clip">The pair clip of each block.</param>
    private async Task BroadcastAsync(DateTimeOffset firstStart, bool unfinished, bool failed, string clip)
    {
        SpeechFiles speech = TestSettings.CreateSpeechFiles(this._stateRoot, this._time);
        using PhraseIndex phrases = new(this._paths, speech, NullLogger<PhraseIndex>.Instance);
        DateTimeOffset[] times = [firstStart, firstStart.AddHours(4), firstStart.AddHours(8), firstStart.AddHours(16)];
        for (int block = 0; block < 3; block++)
        {
            this._time.Advance(times[block] - this._time.GetUtcNow());
            string id = times[block].ToString("yyyy-MM-dd'T'HHmm", CultureInfo.InvariantCulture);
            if (failed && block == 2)
            {
                this.Put($"checkpoints/{id}/1.json", times[block]);
                this.Put($"checkpoints/{id}/choices.json", times[block]);
                this.Put($"programmes/{id}.preparation.json", times[block]);
                this.Put($"programmes/{id}.segments.json", times[block]);
                await this.SkipAsync(id, times[block]).ConfigureAwait(false);
                continue;
            }

            PhraseEntry? ident = await phrases.LookupAsync("This is Lab Radio calling, read by Kokoro, a synthetic voice.", TestContext.Current.CancellationToken).ConfigureAwait(false);
            string news = this.Speech(id, times[block]);
            await this.WriteBlockAsync(id, times[block + 1], ident!.Id, news, clip).ConfigureAwait(false);
            await this.WriteFillAsync(id, times[block + 1], this.Speech(id + " fill", times[block])).ConfigureAwait(false);
            if (!unfinished || block != 1)
            {
                await this.EndAsync(id).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Writes the four files of a block; the fill order is empty.</summary>
    private async Task WriteBlockAsync(string id, DateTimeOffset hardOutAt, params string[] audioKeys)
    {
        await StateSeed.RunningOrderAsync(this._stateRoot, Order(id, hardOutAt, audioKeys.Length > 0 ? audioKeys : [Key(id)])).ConfigureAwait(false);
        await this.WriteFillAsync(id, hardOutAt).ConfigureAwait(false);
        this.Put($"programmes/{id}.preparation.json", hardOutAt);
        this.Put($"programmes/{id}.segments.json", hardOutAt);
    }

    private Task WriteFillAsync(string id, DateTimeOffset hardOutAt, params string[] audioKeys) =>
        AtomicFile.WriteJsonAsync(Path.Combine(this._stateRoot, "running-orders", id + ".fill.json"), Order(id, hardOutAt, audioKeys), TestContext.Current.CancellationToken);

    /// <summary>Records the first entries of a block as ended, at its hard out; every entry when no number is given.</summary>
    private async Task EndAsync(string id, int entries = int.MaxValue)
    {
        RunningOrder? order = await AtomicFile.ReadJsonAsync<RunningOrder>(this._paths.RunningOrder(id), TestContext.Current.CancellationToken).ConfigureAwait(false);
        foreach (RunningOrderEntry entry in order!.Entries.Take(entries))
        {
            await this.RecordAsync(new AsRunEntry(id, entry.Index, AsRunEvent.Ended, entry.Kind, entry.RefIds, order.StartAt, order.HardOutAt, AsRunOutcome.Played, Reason: null)).ConfigureAwait(false);
        }
    }

    /// <summary>Records that a whole block was skipped.</summary>
    private Task SkipAsync(string id, DateTimeOffset at) =>
        this.RecordAsync(new AsRunEntry(id, EntryIndex: null, AsRunEvent.Ended, EntryKind.Programme, [], at, at, AsRunOutcome.Skipped, AsRunReason.PreparationFailed));

    private Task RecordAsync(AsRunEntry record)
    {
        this._records++;
        return JsonLines.AppendAsync(this._paths.AsRun, record, TestContext.Current.CancellationToken);
    }

    /// <summary>Writes a speech file that was last used at a time.</summary>
    /// <returns>The audio id.</returns>
    private string Speech(string text, DateTimeOffset usedAt)
    {
        string id = Key(text);
        Directory.CreateDirectory(this._paths.Audio);
        File.WriteAllBytes(this._paths.AudioFile(id), TestClips.Build(1, StoredWav.SampleRate, 10));
        this.SetUsed(id, usedAt);
        return id;
    }

    private void SetUsed(string id, DateTimeOffset at) => File.SetLastWriteTimeUtc(this._paths.AudioFile(id), at.UtcDateTime);

    /// <summary>Writes a file by its path below the state root.</summary>
    /// <returns>The path.</returns>
    private string Put(string file, DateTimeOffset written, string content = "{}")
    {
        string path = Path.Combine(this._stateRoot, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, written.UtcDateTime);
        return path;
    }

    /// <summary>The files of the running orders and of the programmes, below the state root, in ordinal order.</summary>
    private string[] BlockFiles() =>
    [
        .. s_blockFolders
            .Select(folder => Path.Combine(this._stateRoot, folder))
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateFiles)
            .Select(this._paths.Relative)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The ids that a file of the running orders or of the programmes has, in ordinal order.</summary>
    private string[] BlocksOnDisk() =>
        [.. this.BlockFiles().Select(file => Path.GetFileName(file).Replace(".fill.json", null).Replace(".preparation.json", null).Replace(".segments.json", null).Replace(".json", null)).Distinct().Order(StringComparer.Ordinal)];

    private string[] CheckpointFolders() => [.. Directory.EnumerateDirectories(this._paths.Checkpoints).Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal)];

    /// <summary>The ids of the speech files and pair clips, in ordinal order.</summary>
    private string[] SpeechOnDisk() =>
        [.. Directory.EnumerateFiles(this._paths.Audio).Select(file => Path.GetFileNameWithoutExtension(file)).Where(SpeechEnvelopeCodec.IsValidId).Order(StringComparer.Ordinal)];
}
