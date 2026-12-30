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
}
