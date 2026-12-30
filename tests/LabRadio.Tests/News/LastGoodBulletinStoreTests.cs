// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.News;

/// <summary>Tests for the last good bulletin store <c>news/last-good-bulletin.json</c>.</summary>
public sealed class LastGoodBulletinStoreTests : IDisposable
{
    private const string Key = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-last-good-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A bulletin written and read back keeps every field; the file has the contract names and no temporary file stays.</summary>
    [Fact]
    public async Task WriteAsync_Bulletin_ReadsBackWithEveryFieldAsync()
    {
        // Arrange
        LastGoodBulletinStore store = new(new StateRootPaths(this._stateRoot), TestSettings.Director(TestSettings.Configuration(this._stateRoot)), TestSettings.CreateNewsroomStatus(TimeProvider.System), NullLogger<LastGoodBulletinStore>.Instance);
        LastGoodBulletin bulletin = new(
            new DateTimeOffset(2026, 12, 15, 6, 50, 0, TimeSpan.Zero),
            "2026-12-15",
            "Here is the news from Japan of Tuesday, December fifteenth.",
            "The Mainichi",
            ["The ferry adds a late run."],
            ["https://feed.example/a"],
            [
                new SegmentEntry(EntryKind.DateLine, Key, 3.5, "Here is the news from Japan of Tuesday, December fifteenth.", null, []),
                new SegmentEntry(EntryKind.Attribution, Key, 1.5, "From The Mainichi.", null, []),
                new SegmentEntry(EntryKind.NewsItem, Key, 4.25, "The ferry adds a late run.", "The Mainichi", ["https://feed.example/a"]),
            ]);

        // Act
        await store.WriteAsync(bulletin, TestContext.Current.CancellationToken);
        LastGoodBulletin? read = await store.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(read);
        Assert.Equal(bulletin.BuildTime, read.BuildTime);
        Assert.Equal(bulletin.ProgrammeId, read.ProgrammeId);
        Assert.Equal(bulletin.DateLine, read.DateLine);
        Assert.Equal(bulletin.Source, read.Source);
        Assert.Equal(bulletin.EnglishText, read.EnglishText);
        Assert.Equal(bulletin.RefIds, read.RefIds);
        Assert.Equal(3, read.Entries.Count);
        Assert.Equal(bulletin.Entries[2].RefIds, read.Entries[2].RefIds);
        Assert.Equal(bulletin.Entries[2] with { RefIds = [] }, read.Entries[2] with { RefIds = [] });
        string folder = Path.Combine(this._stateRoot, "news");
        using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "last-good-bulletin.json"), TestContext.Current.CancellationToken));
        string[] names = [.. file.RootElement.EnumerateObject().Select(p => p.Name)];
        Assert.Equal(["build_time", "programme_id", "date_line", "source", "english_text", "ref_ids", "entries"], names);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    /// <summary>No file gives no bulletin.</summary>
    [Fact]
    public async Task ReadAsync_NoFile_GivesNullAsync()
    {
        // Arrange
        LastGoodBulletinStore store = new(new StateRootPaths(this._stateRoot), TestSettings.Director(TestSettings.Configuration(this._stateRoot)), TestSettings.CreateNewsroomStatus(TimeProvider.System), NullLogger<LastGoodBulletinStore>.Instance);

        // Act
        LastGoodBulletin? read = await store.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(read);
    }

    /// <summary>
    /// A write and a read that start in the middle of another write wait for it: both writes end well, and the read gives a whole new
    /// bulletin, never the one from before.
    /// </summary>
    [Fact]
    public async Task WriteAsync_WriteAndReadStartInTheMiddle_WaitForItAsync()
    {
        // Arrange
        LastGoodBulletinStore store = this.CreateStore();
        await store.WriteAsync(Bulletin("2026-12-14", []), TestContext.Current.CancellationToken);
        Task? write = null;
        Task<LastGoodBulletin?>? read = null;
        LastGoodBulletin first = Bulletin("2026-12-15", new ListThatRuns(() =>
        {
            write = store.WriteAsync(Bulletin("2026-12-16", ["The second text."]), TestContext.Current.CancellationToken);
            read = store.ReadAsync(TestContext.Current.CancellationToken);
        }) { "The first text." });

        // Act
        await store.WriteAsync(first, TestContext.Current.CancellationToken);
        await write!.ConfigureAwait(true);
        LastGoodBulletin? meanwhile = await read!.ConfigureAwait(true);
        LastGoodBulletin? last = await store.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(meanwhile!.ProgrammeId, (string[])["2026-12-15", "2026-12-16"]);
        Assert.Equal("2026-12-16", last!.ProgrammeId);
        Assert.Equal(["The second text."], last.EnglishText);
    }

    /// <summary>
    /// After a bulletin that could not be written and a file that could not be read, the next bulletin is written. A write and a read whose
    /// caller gives up in the middle of it end then, and the bulletin stays whole.
    /// </summary>
    [Fact]
    public async Task WriteAsync_AfterFailedAndCancelledCalls_WritesNextBulletinAsync()
    {
        // Arrange
        LastGoodBulletinStore store = this.CreateStore();
        string folder = Path.Combine(this._stateRoot, "news");
        Directory.CreateDirectory(folder);
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task? write = null;
        Task? read = null;
        LastGoodBulletin next = Bulletin("2026-12-16", new ListThatRuns(() =>
        {
            write = store.WriteAsync(Bulletin("2026-12-17", []), caller.Token);
            read = store.ReadAsync(caller.Token);
            caller.Cancel();
            Task.WaitAny([write], TestContext.Current.CancellationToken);
            Task.WaitAny([read], TestContext.Current.CancellationToken);
        }) { "The next text." });

        // Act
        Exception? failedWrite;
        using (new FileStream(Path.Combine(folder, "last-good-bulletin.json.tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            failedWrite = await Record.ExceptionAsync(() => store.WriteAsync(Bulletin("2026-12-15", []), TestContext.Current.CancellationToken));
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "last-good-bulletin.json"), "{", TestContext.Current.CancellationToken);
        Exception? failedRead = await Record.ExceptionAsync(() => store.ReadAsync(TestContext.Current.CancellationToken));
        await store.WriteAsync(next, TestContext.Current.CancellationToken);
        Exception? cancelledWrite = await Record.ExceptionAsync(() => write!);
        Exception? cancelledRead = await Record.ExceptionAsync(() => read!);

        // Assert
        Assert.IsType<IOException>(failedWrite);
        Assert.IsType<JsonException>(failedRead);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledWrite);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledRead);
        Assert.Equal("2026-12-16", (await store.ReadAsync(TestContext.Current.CancellationToken))?.ProgrammeId);
    }

    private static LastGoodBulletin Bulletin(string programmeId, IReadOnlyList<string> texts) =>
        new(new DateTimeOffset(2026, 12, 15, 6, 50, 0, TimeSpan.Zero), programmeId, "A date line.", "Example News", texts, [], []);

    private LastGoodBulletinStore CreateStore() => new(
        new StateRootPaths(this._stateRoot),
        TestSettings.Director(TestSettings.Configuration(this._stateRoot)),
        TestSettings.CreateNewsroomStatus(TimeProvider.System),
        NullLogger<LastGoodBulletinStore>.Instance);

    /// <summary>A list that runs an action when the store writes it, which is in the middle of the file.</summary>
    private sealed class ListThatRuns(Action action) : List<string>, IEnumerable<string>
    {
        IEnumerator<string> IEnumerable<string>.GetEnumerator()
        {
            action();
            return this.GetEnumerator();
        }
    }
}
