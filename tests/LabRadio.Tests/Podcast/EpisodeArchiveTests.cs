// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the archive of episode files: which files make room for a download and in which order, which files stay, and which files of
/// dated shows go without need for room. The episode size limit is 1 MiB, the storage limit 4 MiB and each stored file 512 KiB, unless a
/// test says otherwise, so eight files fill the archive. The day has three blocks, at 06:00, 10:00 and 14:00; the last one repeats the first.
/// </summary>
public sealed class EpisodeArchiveTests : IDisposable
{
    private const int FileBytes = 512 * 1024;
    private const int EpisodeBytes = 1024 * 1024;
    private const long MaxBytes = 4 * 1024 * 1024;

    /// <summary>A storage limit of five files.</summary>
    private const long LoweredMaxBytes = 5 * 512 * 1024;
    private const int Frames = 4;
    private const string EnclosurePath1 = "/episodes/1.mp3";
    private const string DatedFeedId = "radio-podcast-en";
    private const string GoneFeedId = "show-gone";
    private const string ProgrammeId = "2026-12-15";
    private const string RemovedPrefix = "Episode file removed: ";
    private const string FirstId = "2026-12-15T0600";
    private const string RepeatId = "2026-12-15T1400";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly Uri s_enclosure = new("https://media.example/episodes/1.mp3");
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");

    /// <summary>A window that holds 10 s after the fit allowance of 180 s: the meter's default 60 s and feed seconds of 60 s do not fit.</summary>
    private static readonly PrepareProgramme s_shortWindow = ProgrammeRig.Window(hardOutAt: new DateTimeOffset(2026, 12, 15, 7, 3, 10, TimeSpan.Zero));

    /// <summary>The end of a block that holds 60 s after the fit allowance of 180 s: one episode of these tests.</summary>
    private static readonly DateTimeOffset s_oneEpisodeEnd = new(2026, 12, 15, 7, 4, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-archive-").FullName;
    private readonly StateRootPaths _paths;
    private readonly EpisodeStore _store;
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly Reservations _reservations;
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggers;

    /// <summary>Initializes a new instance of the <see cref="EpisodeArchiveTests"/> class.</summary>
    public EpisodeArchiveTests()
    {
        this._paths = new StateRootPaths(this._stateRoot);
        this._store = TestSettings.CreateEpisodeStore(this._stateRoot, NullLogger<EpisodeStore>.Instance);
        this._loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));
        this._reservations = TestSettings.CreateReservations(this._stateRoot, this._time, values =>
        {
            DirectorTestHost.AddShow(values, 3, s_showA);
            DirectorTestHost.AddRepeatDay(values, new TimeOnly(10, 0), [s_showA.Id], [s_showA.Id]);
        });
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._reservations.Dispose();
        this._store.Dispose();
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>
    /// A full archive makes room for one file at a time: the aired files go by their last airing, the longest ago first, over all lasting
    /// shows, and no more files than needed. The total stays within the limit after each removal, with the part file, and after its commit.
    /// </summary>
    [Fact]
    public async Task MakeRoomAsync_AiredFiles_RemovesTheLongestAgoFirstAsync()
    {
        // Arrange
        EpisodeRecord[] a = [this.Stored(1), this.Stored(2), this.Stored(3), this.Stored(4)];
        EpisodeRecord[] b = [this.Stored(5), this.Stored(6), this.Stored(7), this.Stored(8)];
        await this.SeedAsync(s_showA.Id, a);
        await this.SeedAsync(s_showB.Id, b);
        await this.PlayedAsync(s_showB.Id, b[1], daysAgo: 8);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 5);
        await this.PlayedAsync(s_showB.Id, b[0], daysAgo: 7);
        await this.PlayedAsync(s_showB.Id, b[1], daysAgo: 2);
        EpisodeArchive archive = this.Archive();
        List<EpisodeRecord> expected = [.. a, .. b];

        foreach ((EpisodeRecord goes, int number) in new[] { (b[0], 11), (a[0], 12), (b[1], 13) })
        {
            // Act
            bool made = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(made);
            expected.Remove(goes);
            Assert.Equal(Names(expected), this.EpisodeFiles());
            Assert.Equal(MaxBytes - FileBytes, this.TotalBytes());
            string part = this._paths.EpisodePart(new string('a', 64));
            await File.WriteAllBytesAsync(part, new byte[FileBytes], TestContext.Current.CancellationToken);
            Assert.Equal(MaxBytes, this.TotalBytes());
            File.Delete(part);
            EpisodeRecord added = this.Stored(number);
            expected.Add(added);
            await this.SeedAsync(s_showA.Id, [.. a, .. expected.Where(e => !a.Contains(e) && !b.Contains(e))]);
            Assert.Equal(MaxBytes, this.TotalBytes());
        }
    }

    /// <summary>A part file on disk counts in the used size, so one more file goes than without it; the part file stays and is no episode.</summary>
    [Fact]
    public async Task MakeRoomAsync_PartFile_CountsInTheUsedSizeAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 7).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 3);
        await this.PlayedAsync(s_showA.Id, a[1], daysAgo: 2);
        string part = this._paths.EpisodePart(new string('a', 64));
        await File.WriteAllBytesAsync(part, new byte[FileBytes], TestContext.Current.CancellationToken);

        // Act
        EpisodeArchive archive = this.Archive();
        bool made = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(made);
        Assert.Equal([.. Names(a[1..]).Append(Path.GetFileName(part)).Order(StringComparer.Ordinal)], this.EpisodeFiles());
        Assert.Equal((MaxBytes - FileBytes, 6), archive.ReadUsage());
    }

    /// <summary>
    /// The files of episodes of configured shows that have not aired stay, also when the play failed once, when only a development run
    /// played them, or when the same id aired under another feed: with nothing else to remove there is no room.
    /// </summary>
    [Fact]
    public async Task MakeRoomAsync_NotAired_StaysAndGivesNoRoomAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 1, AsRunOutcome.Failed);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-14.1", s_now.AddDays(-1), s_showA.Id, a[1].EpisodeId);
        await this.PlayedAsync(s_showB.Id, a[2], daysAgo: 1);

        // Act
        bool made = await this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(made);
        Assert.Equal(Names(a), this.EpisodeFiles());
        Assert.Equal(MaxBytes, this.TotalBytes());
        Assert.Equal(["No room for a download: 4194304 of 4194304 bytes used, 0 can be removed, 524288 needed."], this._logs.Messages);
    }

    /// <summary>
    /// When the files that may go do not make enough room, none of them goes: their removal is final and would not help.
    /// </summary>
    [Fact]
    public async Task MakeRoomAsync_NotEnoughToRemove_RemovesNothingAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 1);

        // Act
        bool made = await this.Archive().MakeRoomAsync(EpisodeBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(made);
        Assert.Equal(Names(a), this.EpisodeFiles());
        Assert.Equal(["No room for a download: 4194304 of 4194304 bytes used, 524288 can be removed, 1048576 needed."], this._logs.Messages);
    }

    /// <summary>
    /// The longest-ago aired file stays while a running order names it whose programme has not ended, a development run included, and
    /// goes first once that programme has ended: by a record of each entry or by a programme-level record.
    /// </summary>
    /// <param name="programmeId">The programme of the running order.</param>
    /// <param name="end">What ended the programme; empty for a programme that has not ended.</param>
    [Theory]
    [InlineData(ProgrammeId, "")]
    [InlineData("2026-12-15.1", "")]
    [InlineData(ProgrammeId, "one entry")]
    [InlineData(ProgrammeId, "episode")]
    [InlineData(ProgrammeId, "entries")]
    [InlineData(ProgrammeId, "programme")]
    public async Task MakeRoomAsync_NamedByARunningOrder_StaysUntilTheProgrammeEndedAsync(string programmeId, string end)
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 9);
        await this.PlayedAsync(s_showA.Id, a[1], daysAgo: 2);
        await this.WriteOrderAsync(programmeId, a[0]);
        await this.EndAsync(programmeId, end);
        bool ended = end is "entries" or "programme";

        // Act
        bool made = await this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(made);
        Assert.Equal(Names(a.Where(e => e != a[ended ? 0 : 1])), this.EpisodeFiles());
        Assert.Equal(MaxBytes - FileBytes, this.TotalBytes());
    }

    /// <summary>
    /// A file that the running order of an unfinished programme names stays also when its dated episode is over the age limit by now, or
    /// aired in an earlier programme, while a newer file of the show is stored; it goes after the end of the programme.
    /// </summary>
    /// <param name="aired">Whether the episode aired; else it is too old.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveDatedAsync_NamedByARunningOrder_StaysUntilTheProgrammeEndedAsync(bool aired)
    {
        // Arrange
        EpisodeRecord older = this.Stored(1, aired ? s_now : s_now.AddHours(-6));
        EpisodeRecord newer = this.Stored(2);
        await this.SeedAsync(DatedFeedId, older, newer);
        if (aired)
        {
            await this.PlayedAsync(DatedFeedId, older, daysAgo: 1);
        }

        await this.WriteOrderAsync(ProgrammeId, older);
        EpisodeArchive archive = this.Archive();

        // Act
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        List<string> before = this.EpisodeFiles();
        await this.EndAsync(ProgrammeId, "programme");
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Names([older, newer]), before);
        Assert.Equal(Names([newer]), this.EpisodeFiles());
    }

    /// <summary>
    /// The episode that the first block of the day has aired stays until the end of its repeat, also after the repeat has begun and has
    /// not chosen its episodes yet, although it aired before two others. The first of these was a fill of the block, which the repeat does
    /// not take, and the second one is of a block without a repeat, so both go in its place.
    /// </summary>
    /// <param name="hour">The hour of now.</param>
    /// <param name="hasBegun">Whether the repeat has begun.</param>
    /// <param name="goes">The numbers of the two files that go.</param>
    [Theory]
    [InlineData(13, false, new[] { 2, 3 })]
    [InlineData(21, true, new[] { 2, 3 })]
    [InlineData(22, true, new[] { 1, 2 })]
    public async Task MakeRoomAsync_EpisodeOfABlockWithARepeat_StaysUntilTheRepeatEndsAsync(int hour, bool hasBegun, int[] goes)
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        RunningOrder first = new(
            FirstId,
            s_now,
            s_now.AddHours(3),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Episode, 60, 0.5) with { AudioKey = a[0].Sha256!, RefIds = [a[0].EpisodeId], FeedId = s_showA.Id },
                PlayoutRig.Entry(2, 2, EntryKind.Episode, 60, 0) with { AudioKey = a[1].Sha256!, RefIds = [a[1].EpisodeId], FeedId = s_showA.Id, Fill = true },
            ]);
        RunningOrder second = first with
        {
            ProgrammeId = "2026-12-15T1000",
            Entries = [first.Entries[0], first.Entries[1] with { AudioKey = a[2].Sha256!, RefIds = [a[2].EpisodeId] }],
        };
        using AsRunLog log = this.Log();
        foreach (RunningOrder order in new[] { first, second })
        {
            await new RunningOrderStore(this._paths).WriteAsync(order, TestContext.Current.CancellationToken);
            foreach (RunningOrderEntry entry in order.Entries)
            {
                this._time.Advance(TimeSpan.FromMinutes(1));
                await log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
            }
        }

        if (hasBegun)
        {
            RunningOrder repeat = first with { ProgrammeId = RepeatId };
            await log.RecordStartedAsync(repeat, repeat.Entries[0], TestContext.Current.CancellationToken);
        }

        this._time.SetUtcNow(new DateTimeOffset(2026, 12, 15, hour, 0, 0, TimeSpan.Zero));

        // Act
        bool made = await this.Archive().MakeRoomAsync(2 * FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(made);
        Assert.Equal(Names(a.Where((_, i) => !goes.Contains(i + 1))), this.EpisodeFiles());
    }

    /// <summary>
    /// The file of an episode that playout has taken as fill stays until that entry has ended, although its block still has the episode
    /// then. No other record ends the entry: its start, the end of another episode, of one with the same id in another show, or of the same
    /// one in another block.
    /// </summary>
    /// <param name="record">The record in the log.</param>
    /// <param name="goes">Whether the file goes.</param>
    [Theory]
    [InlineData("none", false)]
    [InlineData("started", false)]
    [InlineData("other episode", false)]
    [InlineData("other show", false)]
    [InlineData("other block", false)]
    [InlineData("ended", true)]
    public async Task MakeRoomAsync_FillOfABlockOnAir_StaysUntilItsEntryEndedAsync(string record, bool goes)
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 9);
        Block block = ProgrammeRig.Window(programmeId: FirstId).Block;
        RunningOrderEntry entry = PlayoutRig.Entry(0, 0, EntryKind.Episode, 60, 0) with { AudioKey = a[0].Sha256!, RefIds = [a[0].EpisodeId], FeedId = s_showA.Id, Fill = true };
        RunningOrder? fill = await this._reservations.AddFillAsync(
            block,
            async _ => await new RunningOrderStore(this._paths).AddFillAsync(block, [[entry]], TestContext.Current.CancellationToken).ConfigureAwait(false),
            TestContext.Current.CancellationToken);
        using AsRunLog log = this.Log();
        if (record == "started")
        {
            await log.RecordStartedAsync(fill!, fill!.Entries[0], TestContext.Current.CancellationToken);
        }
        else if (record != "none")
        {
            RunningOrderEntry ended = record switch
            {
                "other episode" => fill!.Entries[0] with { RefIds = [a[1].EpisodeId] },
                "other show" => fill!.Entries[0] with { FeedId = s_showB.Id },
                _ => fill!.Entries[0],
            };
            await log.RecordEntryAsync(record == "other block" ? fill with { ProgrammeId = RepeatId } : fill, ended, AsRunOutcome.Failed, AsRunReason.PlayerFailed, TestContext.Current.CancellationToken);
        }

        // Act
        bool made = await this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        HeldChoices held = await this._reservations.ReadAsync(block.BroadcastDay, held => Task.FromResult(held), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(goes, made);
        Assert.Equal(Names(goes ? a[1..] : a), this.EpisodeFiles());
        Assert.Equal([new HeldEpisode(FirstId, new ChosenEpisode(s_showA.Id, a[0].EpisodeId))], held.Episodes);
    }

    /// <summary>
    /// What a preparation has chosen stays until it is free: an episode of a lasting show that aired longest ago, and one of a dated show
    /// that has aired, which else goes without need for room.
    /// </summary>
    [Fact]
    public async Task Archive_ChosenByAPreparation_StaysUntilItIsFreeAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 7).Select(n => this.Stored(n))];
        EpisodeRecord dated = this.Stored(8);
        await this.SeedAsync(s_showA.Id, a);
        await this.SeedAsync(DatedFeedId, dated);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 9);
        await this.PlayedAsync(DatedFeedId, dated, daysAgo: 1);
        await this.ChooseAsync(new ChosenEpisode(s_showA.Id, a[0].EpisodeId), new ChosenEpisode(DatedFeedId, dated.EpisodeId));
        EpisodeArchive archive = this.Archive();

        // Act
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool madeBefore = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        List<string> before = this.EpisodeFiles();
        await this._reservations.ReleaseAsync(RepeatId);
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool madeAfter = await archive.MakeRoomAsync(2 * FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((false, true), (madeBefore, madeAfter));
        Assert.Equal(Names([.. a, dated]), before);
        Assert.Equal(Names(a[1..]), this.EpisodeFiles());
    }

    /// <summary>
    /// Between the end of a download and the write of its record the file has no record: a file that no record names stays while a chosen
    /// episode was requested and has no file. It goes when the chosen episode was not requested yet or has its file, and when the episode
    /// without a file is one that nobody has chosen, because it was lost.
    /// </summary>
    /// <param name="isRequested">Whether the episode without a file was requested.</param>
    /// <param name="chosen">The number of the chosen episode; number 1 is the one without a file.</param>
    /// <param name="made">Whether the file goes and makes room.</param>
    [Theory]
    [InlineData(true, 1, false)]
    [InlineData(false, 1, true)]
    [InlineData(true, 2, true)]
    public async Task MakeRoomAsync_FileWithoutARecord_StaysDuringADownloadAsync(bool isRequested, int chosen, bool made)
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, [a[0] with { Sha256 = null, Seconds = null, RequestedAt = isRequested ? s_now : null }, .. a[1..]]);
        await this.ChooseAsync(new ChosenEpisode(s_showA.Id, a[chosen - 1].EpisodeId));

        // Act
        bool result = await this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(made, result);
        Assert.Equal(Names(made ? a[1..] : a), this.EpisodeFiles());
    }

    /// <summary>A removal that comes in the middle of a choice waits for it, so the episode that the choice takes stays.</summary>
    [Fact]
    public async Task MakeRoomAsync_InTheMiddleOfAChoice_KeepsWhatItTakesAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 9);
        await this.PlayedAsync(s_showA.Id, a[1], daysAgo: 2);
        TaskCompletionSource choosing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource decided = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task choice = this._reservations.ChooseAsync(
            ProgrammeRig.Window(programmeId: RepeatId).Block,
            async (_, own) =>
            {
                choosing.SetResult();
                await decided.Task.ConfigureAwait(false);
                return (own with { Episodes = [new ChosenEpisode(s_showA.Id, a[0].EpisodeId)] }, true);
            },
            TestContext.Current.CancellationToken);
        await choosing.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        Task<bool> removal = this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        decided.SetResult();
        await choice.ConfigureAwait(true);
        bool made = await removal.ConfigureAwait(true);

        // Assert
        Assert.True(made);
        Assert.Equal(Names(a.Where(e => e != a[1])), this.EpisodeFiles());
    }

    /// <summary>The stored episode that the present preparation falls back to stays, although it aired longest ago: the next one goes.</summary>
    [Fact]
    public async Task MakeRoomAsync_KeptFile_StaysAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 9);
        await this.PlayedAsync(s_showA.Id, a[1], daysAgo: 2);

        // Act
        bool made = await this.Archive().MakeRoomAsync(FileBytes, a[0].Sha256, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(made);
        Assert.Equal(Names(a.Where(e => e != a[1])), this.EpisodeFiles());
    }

    /// <summary>
    /// The order of removal: a file that no record names, those of a show that is not configured, aired or not, an episode that failed in
    /// two scheduled programmes, then the aired ones. Each removal is logged with its reason and the used size after it.
    /// </summary>
    [Fact]
    [Skill("keep_archive", typeof(EpisodeArchive))]
    public async Task MakeRoomAsync_EveryKindOfFile_GoesInOrderWithItsReasonAsync()
    {
        // Arrange
        EpisodeRecord aired = this.Stored(1);
        EpisodeRecord failed = this.Stored(2);
        EpisodeRecord gone = this.Stored(3);
        EpisodeRecord stays = this.Stored(4);
        string unnamed = this.Stored(5).Sha256!;
        await this.SeedAsync(s_showA.Id, aired, failed, stays);
        await this.SeedAsync(GoneFeedId, gone);
        await this.PlayedAsync(s_showA.Id, aired, daysAgo: 30);
        await this.PlayedAsync(s_showA.Id, failed, daysAgo: 20);
        await this.PlayedAsync(s_showA.Id, failed, daysAgo: 3, AsRunOutcome.Failed);
        await this.PlayedAsync(s_showA.Id, failed, daysAgo: 2, AsRunOutcome.Failed);
        EpisodeArchive archive = this.Archive();
        List<long> totals = [];

        // Act
        for (int files = 4; files <= 7; files++)
        {
            Assert.True(await archive.MakeRoomAsync(files * FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken));
            totals.Add(this.TotalBytes());
        }

        // Assert
        Assert.Equal([4 * FileBytes, 3 * FileBytes, 2 * FileBytes, FileBytes], totals);
        Assert.Equal(Names([stays]), this.EpisodeFiles());
        Assert.Equal(
            [
                RemovedPrefix + unnamed + ", no_record, 2097152 bytes used after it.",
                RemovedPrefix + gone.Sha256 + ", show_not_configured, 1572864 bytes used after it.",
                RemovedPrefix + failed.Sha256 + ", play_failed, 1048576 bytes used after it.",
                RemovedPrefix + aired.Sha256 + ", aired, 524288 bytes used after it.",
            ],
            this._logs.Messages);
    }

    /// <summary>
    /// With the limit lowered below the used size no download gets room and none of the files goes for it. The trim, a call for 0 bytes,
    /// removes the longest-ago aired files until the limit holds.
    /// </summary>
    [Fact]
    public async Task MakeRoomAsync_LoweredLimit_OnlyTheTrimRemovesAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        for (int i = 0; i < 6; i++)
        {
            await this.PlayedAsync(s_showA.Id, a[i], daysAgo: 9 - i);
        }

        EpisodeArchive archive = this.Archive(LoweredMaxBytes);

        // Act
        bool before = await archive.MakeRoomAsync(EpisodeBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        List<string> filesBefore = this.EpisodeFiles();
        bool trimmed = await archive.MakeRoomAsync(0, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        List<string> filesTrimmed = this.EpisodeFiles();
        long total = this.TotalBytes();
        bool after = await archive.MakeRoomAsync(EpisodeBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((false, true, true), (before, trimmed, after));
        Assert.Equal(Names(a), filesBefore);
        Assert.Equal(Names(a[3..]), filesTrimmed);
        Assert.Equal(LoweredMaxBytes, total);
        Assert.Equal(Names(a[5..]), this.EpisodeFiles());
    }

    /// <summary>A trim to a lowered limit that protected files do not allow removes what may go and logs that only protected files are left.</summary>
    [Fact]
    public async Task MakeRoomAsync_LoweredLimitWithProtectedFiles_RemovesTheOthersAndLogsAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 2);

        // Act
        bool made = await this.Archive(LoweredMaxBytes).MakeRoomAsync(0, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(made);
        Assert.Equal(Names(a[1..]), this.EpisodeFiles());
        Assert.Equal("Archive over its limit: 3670016 of 2621440 bytes used, and only protected files are left.", this._logs.Messages.Last());
    }

    /// <summary>
    /// A file with two records of two shows stays while one of them has not aired, also when the other show is not configured. When both
    /// aired it goes at its later airing, after a file that aired between the two.
    /// </summary>
    /// <param name="otherShow">The show of the second record.</param>
    /// <param name="otherAired">Whether its episode aired, 3 days ago; that of the first show aired 9 days ago.</param>
    /// <param name="files">The files that go before there is no room.</param>
    [Theory]
    [InlineData("show-b", false, 1)]
    [InlineData("show-b", true, 2)]
    [InlineData(GoneFeedId, false, 2)]
    public async Task MakeRoomAsync_FileOfTwoRecords_GoesWhenEachMayGoAsync(string otherShow, bool otherAired, int files)
    {
        // Arrange
        EpisodeRecord shared = this.Stored(1);
        EpisodeRecord between = this.Stored(2);
        EpisodeRecord[] fresh = [.. Enumerable.Range(3, 6).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, [shared, between, .. fresh]);
        await this.SeedAsync(otherShow, shared);
        await this.PlayedAsync(s_showA.Id, shared, daysAgo: otherShow == GoneFeedId ? 4 : 9);
        await this.PlayedAsync(s_showA.Id, between, daysAgo: 6);
        if (otherAired)
        {
            await this.PlayedAsync(otherShow, shared, daysAgo: 3);
        }

        EpisodeArchive archive = this.Archive();

        // Act
        bool one = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        List<string> afterOne = this.EpisodeFiles();
        long totalAfterOne = this.TotalBytes();
        bool two = await archive.MakeRoomAsync(2 * FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((true, files == 2), (one, two));
        Assert.Equal(Names([shared, .. fresh]), afterOne);
        Assert.Equal(MaxBytes - FileBytes, totalAfterOne);
        Assert.Equal(Names(files == 2 ? fresh : [shared, .. fresh]), this.EpisodeFiles());
        Assert.Equal(MaxBytes - (files * FileBytes), this.TotalBytes());
    }

    /// <summary>
    /// The file of a dated episode goes after its airing with no need for room, also when the record of the airing has no feed id, and one
    /// over the age limit of 6 h goes too; one at the limit stays. The aired files of a lasting show and of a show that is not configured,
    /// an old file of a lasting show and a file that no record names stay.
    /// </summary>
    [Fact]
    public async Task RemoveDatedAsync_AiredOrTooOld_RemovesOnlyTheseAsync()
    {
        // Arrange
        EpisodeRecord aired = this.Stored(1);
        EpisodeRecord tooOld = this.Stored(2, s_now.AddHours(-5).AddSeconds(-1));
        EpisodeRecord atTheLimit = this.Stored(3, s_now.AddHours(-5));
        EpisodeRecord lastingAired = this.Stored(4);
        EpisodeRecord lastingOld = this.Stored(5, s_now.AddDays(-400));
        EpisodeRecord gone = this.Stored(6);
        EpisodeRecord unnamed = this.Stored(7);
        await this.SeedAsync(DatedFeedId, aired, tooOld, atTheLimit);
        await this.SeedAsync(s_showA.Id, lastingAired, lastingOld);
        await this.SeedAsync(GoneFeedId, gone);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-14", s_now.AddDays(-1), feedId: null, aired.EpisodeId);
        await this.PlayedAsync(s_showA.Id, lastingAired, daysAgo: 2);
        await this.PlayedAsync(GoneFeedId, gone, daysAgo: 3);

        // Act
        await this.Archive().RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Names([atTheLimit, lastingAired, lastingOld, gone, unnamed]), this.EpisodeFiles());
        Assert.Equal(5 * FileBytes, this.TotalBytes());
        Assert.Equal(
            [
                .. new[] { aired.Sha256 + ", dated_aired, ", tooOld.Sha256 + ", dated_too_old, " }.Order(StringComparer.Ordinal),
            ],
            this._logs.Messages.Select(m => m[RemovedPrefix.Length..(m.LastIndexOf(", ", StringComparison.Ordinal) + 2)]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The files of a dated show that have not aired stay beside a newer stored one: also after one failed play, after a play in a
    /// development run, and when a lasting show has a record of the same file that keeps it in the archive.
    /// </summary>
    [Fact]
    public async Task RemoveDatedAsync_NotDone_StaysAsync()
    {
        // Arrange
        EpisodeRecord[] dated = [.. Enumerable.Range(1, 4).Select(n => this.Stored(n))];
        await this.SeedAsync(DatedFeedId, dated);
        await this.SeedAsync(s_showA.Id, dated[2]);
        await this.PlayedAsync(DatedFeedId, dated[0], daysAgo: 1, AsRunOutcome.Failed);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-14.1", s_now.AddDays(-1), DatedFeedId, dated[1].EpisodeId);
        await this.PlayedAsync(DatedFeedId, dated[2], daysAgo: 1);
        await this.PlayedAsync(s_showA.Id, dated[2], daysAgo: 1);

        // Act
        await this.Archive().RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Names(dated), this.EpisodeFiles());
    }

    /// <summary>
    /// A running order that cannot be read, of a programme with no programme-level record, stops every removal and every download, also
    /// when there is room, and is named in the log. With the programme-level record the archive works again.
    /// </summary>
    /// <param name="text">The content of the running-order file.</param>
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Archive_UnreadableRunningOrder_StopsRemovalsAndDownloadsAsync(string text)
    {
        // Arrange
        EpisodeRecord aired = this.Stored(1);
        EpisodeRecord datedAired = this.Stored(2);
        await this.SeedAsync(s_showA.Id, aired);
        await this.SeedAsync(DatedFeedId, datedAired);
        await this.PlayedAsync(s_showA.Id, aired, daysAgo: 2);
        await this.PlayedAsync(DatedFeedId, datedAired, daysAgo: 1);
        Directory.CreateDirectory(this._paths.RunningOrders);
        await File.WriteAllTextAsync(this._paths.RunningOrder(ProgrammeId), text, TestContext.Current.CancellationToken);
        EpisodeArchive archive = this.Archive();

        // Act
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool withRoom = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool withoutRoom = await archive.MakeRoomAsync(7 * FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        List<string> before = this.EpisodeFiles();
        List<string> lines = [.. this._logs.Messages];
        await this.EndAsync(ProgrammeId, "programme");
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool afterTheRecord = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((false, false, true), (withRoom, withoutRoom, afterTheRecord));
        Assert.Equal(Names([aired, datedAired]), before);
        Assert.Equal(Names([aired]), this.EpisodeFiles());
        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.Equal("Running order of 2026-12-15 is unreadable: no episode file is removed and no download starts.", l));
    }

    /// <summary>
    /// A programme ends less than a day after its start, so the running order of a day two or more UTC days ago, of a scheduled programme
    /// or a development run, counts as ended without a record: an unreadable one stops nothing, and an unfinished one protects nothing. One
    /// day ago each still does.
    /// </summary>
    /// <param name="programmeId">The programme of the running order; today is 2026-12-15.</param>
    /// <param name="readable">Whether the running order can be read.</param>
    /// <param name="made">Whether there is room.</param>
    /// <param name="goes">The number of the file that goes; null for none.</param>
    [Theory]
    [InlineData("2026-12-14", false, false, null)]
    [InlineData("2026-12-13", false, true, 1)]
    [InlineData("2026-12-14.1", false, false, null)]
    [InlineData("2026-12-13.1", false, true, 1)]
    [InlineData("2026-12-14", true, true, 2)]
    [InlineData("2026-12-13", true, true, 1)]
    [InlineData("2026-12-14.1", true, true, 2)]
    [InlineData("2026-12-13.1", true, true, 1)]
    public async Task MakeRoomAsync_RunningOrderOfAnEarlierDay_CountsUpToOneDayBackAsync(string programmeId, bool readable, bool made, int? goes)
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 9);
        await this.PlayedAsync(s_showA.Id, a[1], daysAgo: 8);
        await this.WriteOrderAsync(programmeId, a[0]);
        if (!readable)
        {
            await File.WriteAllTextAsync(this._paths.RunningOrder(programmeId), "{", TestContext.Current.CancellationToken);
        }

        // Act
        bool result = await this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(made, result);
        Assert.Equal(Names(a.Where((_, i) => i + 1 != goes)), this.EpisodeFiles());
    }

    /// <summary>
    /// With no dated show in the feed list a record of an airing without a feed id counts for no show: the episode of a lasting show with
    /// the same id has not aired, so its file stays.
    /// </summary>
    [Fact]
    public async Task MakeRoomAsync_AiredWithoutFeedIdAndNoDatedShow_StaysAsync()
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, a);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-14", s_now.AddDays(-1), feedId: null, a[0].EpisodeId);

        // Act
        bool made = await this.Archive(lastShow: Lasting("show-c")).MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(made);
        Assert.Equal(Names(a), this.EpisodeFiles());
    }

    /// <summary>
    /// While the store of a show cannot be read, a configured one or not, a file that no other record names stays, because it can be its
    /// own; the aired files of the other shows still make room.
    /// </summary>
    /// <param name="feedId">The show with the unreadable store.</param>
    /// <param name="isLocked">Whether the store is held open; else it is malformed.</param>
    [Theory]
    [InlineData("show-b", false)]
    [InlineData(GoneFeedId, false)]
    [InlineData("show-b", true)]
    [InlineData(GoneFeedId, true)]
    public async Task MakeRoomAsync_UnreadableStore_KeepsTheFilesThatNoRecordNamesAsync(string feedId, bool isLocked)
    {
        // Arrange
        EpisodeRecord[] a = [.. Enumerable.Range(1, 7).Select(n => this.Stored(n))];
        EpisodeRecord unnamed = this.Stored(8);
        await this.SeedAsync(s_showA.Id, a);
        await this.PlayedAsync(s_showA.Id, a[0], daysAgo: 2);
        await this.SeedAsync(feedId);
        string store = this._paths.EpisodeStore(feedId);
        if (!isLocked)
        {
            await File.WriteAllTextAsync(store, "{", TestContext.Current.CancellationToken);
        }

        using FileStream? held = isLocked ? new(store, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        EpisodeArchive archive = this.Archive();

        // Act
        bool one = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool two = await archive.MakeRoomAsync(2 * FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((true, false), (one, two));
        Assert.Equal(Names([.. a[1..], unnamed]), this.EpisodeFiles());
        Assert.Equal(MaxBytes - FileBytes, this.TotalBytes());
    }

    /// <summary>
    /// The folder of a show, configured or not, that cannot be listed is not a show without a store: its files would look like files that no
    /// record names, so nothing is removed and no download starts.
    /// </summary>
    /// <param name="feedId">The feed id of the show.</param>
    [Theory]
    [InlineData("show-b")]
    [InlineData(GoneFeedId)]
    public async Task MakeRoomAsync_ShowFolderUnreadable_RemovesNothingAsync(string feedId)
    {
        // Arrange
        EpisodeRecord[] episodes = [.. Enumerable.Range(1, 8).Select(n => this.Stored(n))];
        await this.SeedAsync(s_showA.Id, episodes[..4]);
        await this.SeedAsync(feedId, episodes[4..]);
        await this.PlayedAsync(s_showA.Id, episodes[0], daysAgo: 9);
        string folder = Path.GetDirectoryName(this._paths.EpisodeStore(feedId))!;
        using DeniedAccess denied = DeniedAccess.To(folder, DeniedRight.ListFolder);
        Assert.SkipWhen(DeniedAccess.CanList(folder), "This account lists the folder despite the removed permission (root, or the backup privilege of an elevated Git Bash).");

        // Act
        bool made = await this.Archive().MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(made);
        Assert.Equal(Names(episodes), this.EpisodeFiles());
        Assert.Equal(["Episode archive not read or changed (UnauthorizedAccessException): no download starts."], this._logs.Messages);
    }

    /// <summary>
    /// The as-run log or a running order that cannot be opened stops every removal and every download, with one warning for each call that
    /// names the exception type only.
    /// </summary>
    /// <param name="locked">The file that another handle holds.</param>
    [Theory]
    [InlineData("log")]
    [InlineData("order")]
    public async Task Archive_LockedFile_StopsRemovalsAndDownloadsAsync(string locked)
    {
        // Arrange
        EpisodeRecord aired = this.Stored(1);
        await this.SeedAsync(DatedFeedId, aired);
        await this.PlayedAsync(DatedFeedId, aired, daysAgo: 1);
        await this.WriteOrderAsync(ProgrammeId, aired);
        string path = locked == "log" ? this._paths.AsRun : this._paths.RunningOrder(ProgrammeId);
        using FileStream handle = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        EpisodeArchive archive = this.Archive();

        // Act
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool made = await archive.MakeRoomAsync(FileBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(made);
        Assert.Equal(Names([aired]), this.EpisodeFiles());
        Assert.Equal(2, this._logs.Messages.Count);
        Assert.All(this._logs.Messages, m => Assert.Equal("Episode archive not read or changed (IOException): no download starts.", m));
    }

    /// <summary>An archive with no folder yet has room, and there is nothing to remove.</summary>
    [Fact]
    public async Task Archive_NoEpisodeYet_HasRoomAsync()
    {
        // Arrange
        EpisodeArchive archive = this.Archive();

        // Act
        await archive.RemoveDatedAsync(TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool made = await archive.MakeRoomAsync(EpisodeBytes, keptSha256: null, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(made);
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>
    /// With no room for an episode of the size limit the candidate sends no request, although the feed states a small size: with nothing
    /// tried the podcast is omitted with <c>no_episode</c>, the refusal is logged once for the two episodes, and no file goes.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NoRoom_SendsNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        EpisodeRecord tooLong = Stored(rig.Host.StateRoot, 9, ProgrammeRig.Now.AddDays(-3), 3 * FileBytes) with { Seconds = 100000 };
        EpisodeRecord first = rig.Episode(1, show: s_showA) with { FeedBytes = 5 };
        EpisodeRecord second = rig.Episode(2, show: s_showA) with { FeedBytes = 5 };
        await EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, s_showA.Id, tooLong, first, second);

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow());

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoEpisode), (result.Status, result.Reason));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.All(await rig.StoredEpisodesAsync(s_showA.Id), e => Assert.Equal(e.EpisodeId == tooLong.EpisodeId, e.RequestedAt is not null));
        Assert.Equal(3 * FileBytes, TotalBytes(rig.Host.StateRoot));
        Assert.Equal(
            ["No room for a download: 1572864 of 2097152 bytes used, 0 can be removed, 1048576 needed."],
            rig.Host.Logs.Messages.Where(m => m.StartsWith("No room", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The candidate makes room for an episode of the size limit before the request, whatever the feed states: the feed states 5 bytes, the
    /// body has the size limit, the longest-ago aired file stays as the replay for a failed download, and the total holds the limit when the request arrives, with the complete part file, and at the end.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FullArchive_MakesRoomBeforeTheRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        EpisodeRecord[] aired = [.. Enumerable.Range(6, 4).Select(n => Stored(rig.Host.StateRoot, n, ProgrammeRig.Now.AddDays(-3), FileBytes))];
        await EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, s_showA.Id, [.. aired, rig.Episode(1, show: s_showA) with { FeedBytes = 5 }]);
        for (int i = 0; i < aired.Length; i++)
        {
            DateTimeOffset at = ProgrammeRig.Now.AddDays(-9 + i);
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), at, s_showA.Id, aired[i].EpisodeId);
        }

        TaskCompletionSource reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource rest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] body = GeneratedMp3.RandomBytes(EpisodeBytes);
        rig.Enclosures.Script(EnclosurePath1, new ClipAnswer(Body: body, Hold: reply.Task, HoldBody: rest.Task, BodyBeforeHold: EpisodeBytes - 1));

        // Act
        Task<SegmentResult> run = rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_oneEpisodeEnd));
        await rig.Enclosures.WaitForRequestsAsync(2);
        long atTheRequest = TotalBytes(rig.Host.StateRoot);
        reply.SetResult();
        rest.SetResult();
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal((SegmentStatus.Ready, GeneratedMp3.Sha256(body)), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Equal(EpisodeBytes, atTheRequest);
        Assert.Equal(2 * EpisodeBytes, TotalBytes(rig.Host.StateRoot));
        Assert.Equal(new[] { aired[0], aired[3] }.Select(e => e.Sha256).Append(GeneratedMp3.Sha256(body)).Order(StringComparer.Ordinal), FilesOf(rig.Host.StateRoot).Select(Path.GetFileNameWithoutExtension));
    }

    /// <summary>
    /// The stored episode that a run falls back to, the replay of a scheduled programme or the next episode of a development run, stays
    /// while room is made for a download before it, although it aired longest ago: the download fails and the run plays the stored file.
    /// With that file damaged, the next one stays in its place.
    /// </summary>
    /// <param name="programmeId">The programme.</param>
    /// <param name="isDamaged">Whether the file of the longest-ago airing is damaged.</param>
    /// <param name="played">The index of the episode that plays.</param>
    [Theory]
    [InlineData(ProgrammeId, false, 3)]
    [InlineData("2026-12-15.1", false, 3)]
    [InlineData(ProgrammeId, true, 2)]
    public async Task HandleAsync_DownloadFails_StillHasTheStoredEpisodeAsync(string programmeId, bool isDamaged, int played)
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        EpisodeRecord[] aired = [.. Enumerable.Range(6, 4).Select(n => Stored(rig.Host.StateRoot, n, ProgrammeRig.Now.AddDays(n - 20), FileBytes))];
        await EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, s_showA.Id, [.. aired, rig.Episode(1, show: s_showA)]);
        for (int i = 0; i < aired.Length; i++)
        {
            DateTimeOffset at = ProgrammeRig.Now.AddDays(-2 - i);
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), at, s_showA.Id, aired[i].EpisodeId);
        }

        if (isDamaged)
        {
            await File.WriteAllBytesAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeFile(aired[3].Sha256!), new byte[FileBytes], TestContext.Current.CancellationToken);
        }

        rig.Enclosures.Script(EnclosurePath1, ClipAnswer.Status(404));

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(programmeId, s_oneEpisodeEnd));

        // Assert
        Assert.Equal((SegmentStatus.Ready, aired[played].Sha256), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath1));
        Assert.Equal(new[] { aired[0], aired[played] }.Select(e => e.Sha256).Order(StringComparer.Ordinal), FilesOf(rig.Host.StateRoot).Select(Path.GetFileNameWithoutExtension));
    }

    /// <summary>
    /// With the newest stored record aired in a scheduled programme, the older stored file stays and the candidate
    /// chooses it: ready with its SHA-256 and 0 enclosure requests.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewestStoredAired_ChoosesTheOlderStoredFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord older = rig.Episode(1, storedFrames: Frames);
        EpisodeRecord aired = rig.Episode(2, storedFrames: Frames, tag: "aired") with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30) };
        await rig.SeedEpisodesAsync(older, aired);
        await EpisodeStoreSeed.AsRunAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), aired.EpisodeId);

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, older.Sha256), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// With the newest record spent, the older stored file stays and the candidate chooses it: ready with its
    /// SHA-256 and 0 enclosure requests.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewestSpent_ChoosesTheOlderStoredFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord older = rig.Episode(1, storedFrames: Frames);
        EpisodeRecord spent = rig.Episode(2) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30), RequestedAt = ProgrammeRig.Now.AddMinutes(-30) };
        await rig.SeedEpisodesAsync(older, spent);

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, older.Sha256), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A downloaded file kept after <c>episode_too_long</c> stays at the next candidate start when a newer record with no file has
    /// arrived; that newer episode is too long on its feed seconds and gets no request, so this run tried none.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TooLongFileAndNewerRecordWithNoFile_KeepsTheFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, feedSeconds: null));
        rig.Enclosures.Script(EnclosurePath1, ClipAnswer.Bytes(GeneratedMp3.Build(Frames)));
        SegmentResult first = await rig.CandidateAsync(s_shortWindow);
        EpisodeRecord tooLong = Assert.Single(await rig.StoredEpisodesAsync());
        await rig.SeedEpisodesAsync(tooLong, rig.Episode(2) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30) });

        // Act
        SegmentResult next = await rig.CandidateAsync(s_shortWindow);

        // Assert
        Assert.Equal((SegmentReason?)SegmentReason.EpisodeTooLong, first.Reason);
        Assert.Equal((SegmentReason?)SegmentReason.NoEpisode, next.Reason);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", tooLong.Sha256 + ".mp3")));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath1));
        Assert.Empty(rig.Enclosures.RequestsTo("/episodes/2.mp3"));
    }

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>Starts a rig with one lasting show, an episode size limit of 1 MiB and a storage limit of 2 MiB.</summary>
    private static Task<ProgrammeRig> StartRigAsync() =>
        ProgrammeRig.StartAsync(values =>
        {
            DirectorTestHost.AddShow(values, 3, s_showA);
            values["LabRadio:Podcast:MaxEnclosureBytes"] = "1048576";
            values["LabRadio:Archive:MaxBytes"] = "2097152";
        });

    /// <summary>A numbered episode with a stored file of its own of a given size, fetched at a time and published 1 h before it.</summary>
    private static EpisodeRecord Stored(string stateRoot, int number, DateTimeOffset fetchedAt, int length)
    {
        byte[] bytes = new byte[length];
        Encoding.ASCII.GetBytes("episode " + number, bytes);
        string sha256 = GeneratedMp3.Sha256(bytes);
        StateRootPaths paths = new(stateRoot);
        Directory.CreateDirectory(paths.Episodes);
        File.WriteAllBytes(paths.EpisodeFile(sha256), bytes);
        return EpisodeStoreSeed.Episode(stateRoot, number, s_enclosure, fetchedAt) with { RequestedAt = fetchedAt, Sha256 = sha256, Seconds = 60 };
    }

    /// <summary>The names of the files of these episodes, in ordinal order.</summary>
    private static List<string> Names(IEnumerable<EpisodeRecord> episodes) => [.. episodes.Select(e => e.Sha256 + ".mp3").Order(StringComparer.Ordinal)];

    private static List<string> FilesOf(string stateRoot) =>
        [.. Directory.EnumerateFiles(Path.Combine(stateRoot, "episodes")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <summary>The bytes of all files in the episodes folder, part files included.</summary>
    private static long TotalBytes(string stateRoot) => Directory.EnumerateFiles(Path.Combine(stateRoot, "episodes")).Sum(f => new FileInfo(f).Length);

    private EpisodeRecord Stored(int number, DateTimeOffset? fetchedAt = null) => Stored(this._stateRoot, number, fetchedAt ?? s_now, FileBytes);

    private Task SeedAsync(string feedId, params EpisodeRecord[] episodes) => EpisodeStoreSeed.WriteShowAsync(this._stateRoot, feedId, episodes);

    /// <summary>Writes the end of an episode in the scheduled programme of an earlier day.</summary>
    private Task PlayedAsync(string feedId, EpisodeRecord episode, int daysAgo, AsRunOutcome outcome = AsRunOutcome.Played)
    {
        DateTimeOffset at = s_now.AddDays(-daysAgo);
        return EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), at, feedId, episode.EpisodeId, outcome);
    }

    /// <summary>Writes a running order of the ident and an episode.</summary>
    private Task WriteOrderAsync(string programmeId, EpisodeRecord episode)
    {
        RunningOrder order = new(
            programmeId,
            s_now.AddMinutes(15),
            s_now.AddHours(15),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Episode, 60, 0) with { AudioKey = episode.Sha256!, RefIds = [episode.EpisodeId] },
            ]);
        return new RunningOrderStore(this._paths).WriteAsync(order, TestContext.Current.CancellationToken);
    }

    /// <summary>Writes the records of a programme: of its first entry, of its episode, of both entries, or one of the programme level; none for an empty text.</summary>
    private async Task EndAsync(string programmeId, string end)
    {
        using AsRunLog log = this.Log();
        if (end == "programme")
        {
            await log.RecordProgrammeSkipAsync(programmeId, s_now, AsRunReason.HardOut, TestContext.Current.CancellationToken).ConfigureAwait(false);
            return;
        }

        RunningOrder? order = await new RunningOrderStore(this._paths).ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        foreach (RunningOrderEntry entry in order!.Entries.Where(e => end == "entries" || end == (e.Kind == EntryKind.Episode ? "episode" : "one entry")))
        {
            await log.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, AsRunReason.HardOut, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private AsRunLog Log() =>
        new(this._paths, new AsRunIndex(this._paths, this._time, NullLogger<AsRunIndex>.Instance), TestSettings.CreateNewsroomStatus(this._time), this._time);

    /// <summary>Lets the preparation of the last block of the day, which no other block repeats, choose these episodes.</summary>
    private Task<bool> ChooseAsync(params ChosenEpisode[] episodes) =>
        this._reservations.ChooseAsync(
            ProgrammeRig.Window(programmeId: RepeatId).Block,
            (_, own) => Task.FromResult((own with { Episodes = episodes }, true)),
            TestContext.Current.CancellationToken);

    /// <summary>The archive of the two lasting shows and, after them in the feed list, the dated show or another one.</summary>
    private EpisodeArchive Archive(long maxBytes = MaxBytes, FeedDefinition? lastShow = null)
    {
        IConfiguration configuration = TestSettings.Configuration(this._stateRoot, values =>
        {
            DirectorTestHost.AddShow(values, 2, s_showA);
            DirectorTestHost.AddShow(values, 3, s_showB);
            DirectorTestHost.AddShow(values, 4, lastShow ?? DirectorTestHost.PodcastShow);
            values[PodcastSettings.MaxEnclosureBytesKey] = EpisodeBytes.ToString(CultureInfo.InvariantCulture);
            values[ArchiveSettings.MaxBytesKey] = maxBytes.ToString(CultureInfo.InvariantCulture);
        });
        ArchiveSettings settings = new();
        Assert.Empty(settings.Populate(configuration));
        return new EpisodeArchive(
            this._store,
            new RunningOrderStore(this._paths),
            new AsRunIndex(this._paths, this._time, NullLogger<AsRunIndex>.Instance),
            this._reservations,
            new ProgrammeClock(TestSettings.Programme(configuration)),
            TestSettings.FeedList(configuration, this._time),
            Options.Create(settings),
            this._time,
            this._loggers.CreateLogger<EpisodeArchive>());
    }

    private List<string> EpisodeFiles() => FilesOf(this._stateRoot);

    private long TotalBytes() => TotalBytes(this._stateRoot);
}
