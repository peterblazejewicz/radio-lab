// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.News;

/// <summary>Tests for the one last-good-bulletin function, and for the loader that keeps out a bulletin that has aired.</summary>
public sealed class LastGoodBulletinTests : IDisposable
{
    private const string StoredDateLine = "Here is the news from Japan of Sunday, December thirteenth.";
    private const string LoaderId = "last-good-bulletin";
    private const string FirstItem = "https://feed.example/old";
    private const string SecondItem = "https://feed.example/old-2";
    private const string RefusedLine = "The last good bulletin does not air: one of its items has aired or is held by another block.";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-last-good-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A bulletin 47 h old, and one exactly 48 h old, counted from its build, is the fallback: its own entries, its own
    /// date line first, and the fresh-news failure as the reason.
    /// </summary>
    /// <param name="hours">The age of the bulletin in hours.</param>
    [Theory]
    [InlineData(47)]
    [InlineData(48)]
    public async Task ResolveAsync_BulletinAtMost48HoursOld_GivesFallbackWithItsOwnDateLineAsync(int hours)
    {
        // Arrange
        LastGoodBulletin bulletin = await this.StoreAsync(s_now - TimeSpan.FromHours(hours));

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.WriterUnavailable, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentKind.News, result.Kind);
        Assert.Equal(SegmentStatus.Fallback, result.Status);
        Assert.Equal(SegmentReason.WriterUnavailable, result.Reason);
        Assert.Equal(bulletin.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
        Assert.Equal(StoredDateLine, result.Entries[0].DisplayText);
    }

    /// <summary>A bulletin 49 h old gives omitted with the fresh-news failure as the reason.</summary>
    [Fact]
    public async Task ResolveAsync_Bulletin49HoursOld_GivesOmittedAsync()
    {
        // Arrange
        await this.StoreAsync(s_now - TimeSpan.FromHours(49));

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.NoItems, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []), result with { Entries = [] });
        Assert.Empty(result.Entries);
    }

    /// <summary>A fresh bulletin with one WAV missing, or one WAV with a wrong RIFF size, gives omitted.</summary>
    /// <param name="truncate">Whether the WAV is cut instead of deleted.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_OneWavMissingOrBroken_GivesOmittedAsync(bool truncate)
    {
        // Arrange
        LastGoodBulletin bulletin = await this.StoreAsync(s_now - TimeSpan.FromHours(1));
        string wav = new StateRootPaths(this._stateRoot).AudioFile(bulletin.Entries[2].AudioKey);
        if (truncate)
        {
            byte[] bytes = await File.ReadAllBytesAsync(wav, TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(wav, bytes[..^2], TestContext.Current.CancellationToken);
        }
        else
        {
            File.Delete(wav);
        }

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.SpeechUnavailable, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.SpeechUnavailable, result.Reason);
        Assert.Empty(result.Entries);
    }

    /// <summary>An entry whose audio key is not a valid audio id (upper-case hexadecimal) gives omitted, even with a valid WAV under that name.</summary>
    [Fact]
    public async Task ResolveAsync_EntryKeyNotAnAudioId_GivesOmittedAsync()
    {
        // Arrange
        LastGoodBulletin stored = await this.StoreAsync(s_now - TimeSpan.FromHours(1));
        StateRootPaths paths = new(this._stateRoot);
        string key = new('D', 64);
        File.Copy(paths.AudioFile(stored.Entries[2].AudioKey), paths.AudioFile(key), overwrite: true);
        LastGoodBulletin bulletin = stored with { Entries = [stored.Entries[0], stored.Entries[1], stored.Entries[2] with { AudioKey = key }] };
        await this.Store().WriteAsync(bulletin, TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.WriterUnavailable, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Empty(result.Entries);
    }

    /// <summary>
    /// A fresh bulletin with valid WAVs and one item entry of 0 s, or above the segment limit of 60 s (stored before the limit was
    /// lowered), gives omitted with the fresh-news failure as the reason and leaves the stored file byte for byte unchanged.
    /// </summary>
    /// <param name="seconds">The seconds of the item entry.</param>
    [Theory]
    [InlineData(61)]
    [InlineData(0)]
    public async Task ResolveAsync_EntrySecondsOutOfRange_GivesOmittedAndLeavesTheFileUnchangedAsync(double seconds)
    {
        // Arrange
        await this.StoreItemSecondsAsync(seconds);
        string path = new StateRootPaths(this._stateRoot).LastGoodBulletin;
        byte[] before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.WriterUnavailable, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.WriterUnavailable, []), result with { Entries = [] });
        Assert.Empty(result.Entries);
        Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    /// <summary>The same bulletin with every entry at most the segment limit of 60 s is the fallback.</summary>
    [Fact]
    public async Task ResolveAsync_EveryEntryAtMostSegmentLimit_GivesFallbackAsync()
    {
        // Arrange
        LastGoodBulletin bulletin = await this.StoreItemSecondsAsync(60);

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.WriterUnavailable, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Fallback, result.Status);
        Assert.Equal(SegmentReason.WriterUnavailable, result.Reason);
        Assert.Equal(bulletin.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
        Assert.Equal(60, result.Entries[2].Seconds);
    }

    /// <summary>
    /// A file that parses but is incomplete (only a build time; or a null entry) is unusable: omitted with the fresh-news reason, not an
    /// exception.
    /// </summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData("""{"build_time":"2026-12-15T05:45:00+00:00"}""")]
    [InlineData("""{"build_time":"2026-12-15T05:45:00+00:00","programme_id":"2026-12-15","date_line":"A date line.","source":"The Mainichi","english_text":[],"ref_ids":[],"entries":[null]}""")]
    public async Task ResolveAsync_IncompleteFile_GivesOmittedAsync(string json)
    {
        // Arrange
        string path = new StateRootPaths(this._stateRoot).LastGoodBulletin;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.WriterUnavailable, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.WriterUnavailable, []), result with { Entries = [] });
        Assert.Empty(result.Entries);
    }

    /// <summary>No stored bulletin, or a file that does not parse, gives omitted.</summary>
    /// <param name="unreadable">Whether a broken file is stored.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_NoBulletinOrUnreadableFile_GivesOmittedAsync(bool unreadable)
    {
        // Arrange
        if (unreadable)
        {
            string path = new StateRootPaths(this._stateRoot).LastGoodBulletin;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "{ not json", TestContext.Current.CancellationToken);
        }

        // Act
        SegmentResult result = await this.Store().ResolveAsync(SegmentReason.AllItemsDropped, s_now, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.AllItemsDropped, result.Reason);
    }

    /// <summary>
    /// A run without fresh news (speech not ready) ends omitted in the news executor and, in the loader, as the fallback with a fresh
    /// stored bulletin and omitted with one 49 h old; both leave the stored bulletin byte for byte unchanged, and only the first one writes down
    /// what its block holds.
    /// </summary>
    /// <param name="hours">The age of the stored bulletin in hours.</param>
    /// <param name="status">The expected segment status of the loader.</param>
    [Theory]
    [InlineData(1, SegmentStatus.Fallback)]
    [InlineData(49, SegmentStatus.Omitted)]
    public async Task HandleAsync_FallbackOrOmittedRun_LeavesTheStoredBulletinUnchangedAsync(int hours, SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(hours));
        string path = new StateRootPaths(rig.Host.StateRoot).LastGoodBulletin;
        byte[] before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        FakeWorkflowContext context = new(ProgrammeRig.Window(speechReady: false));

        // Act
        SegmentResult news = await rig.Create<NewsExecutor>("news").HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId),
            context,
            TestContext.Current.CancellationToken);
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.SpeechUnavailable), (news.Status, news.Reason));
        Assert.Equal(status, result.Status);
        Assert.Equal(SegmentReason.SpeechUnavailable, result.Reason);
        Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(status == SegmentStatus.Fallback, File.Exists(Path.Combine(rig.Host.StateRoot, "checkpoints", "2026-12-15", "choices.json")));
        Assert.DoesNotContain(RefusedLine, rig.Host.Logs.Messages);
    }

    /// <summary>
    /// A bulletin airs only when none of its items has aired; one item is enough to keep it out, and one log line without its text says so. The
    /// play of a development run is no airing, and a development run may use a bulletin that has aired, as it may use every aired item.
    /// </summary>
    /// <param name="playedIn">The programme that played the second of its two items; null for none.</param>
    /// <param name="programmeId">The id of the programme without fresh news.</param>
    /// <param name="status">The expected segment status.</param>
    [Theory]
    [Skill("last_good_bulletin", typeof(LastGoodBulletinExecutor))]
    [InlineData("2026-12-14T1200", "2026-12-15T0700", SegmentStatus.Omitted)]
    [InlineData(null, "2026-12-15T0700", SegmentStatus.Fallback)]
    [InlineData("2026-12-14.1", "2026-12-15T0700", SegmentStatus.Fallback)]
    [InlineData("2026-12-14T1200", "2026-12-15.1", SegmentStatus.Fallback)]
    public async Task HandleAsync_BulletinWithAPlayedItem_AirsOnlyWhenItHasNotAiredAsync(string? playedIn, string programmeId, SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StoreTwoItemsAsync(rig);
        if (playedIn is not null)
        {
            await StateSeed.PlayedItemAsync(rig.Host.StateRoot, playedIn, SecondItem, ProgrammeRig.Now.AddHours(-18));
        }

        // Act
        SegmentResult result = await LoadAsync(rig, programmeId);

        // Assert
        Assert.Equal((status, SegmentReason.WriterUnavailable), (result.Status, result.Reason));
        Assert.Equal(status == SegmentStatus.Fallback ? 4 : 0, result.Entries.Count);
        Assert.Equal(status == SegmentStatus.Fallback ? 0 : 1, rig.Host.Logs.Messages.Count(m => m == RefusedLine));
    }

    /// <summary>
    /// A bulletin with an item that another block holds does not air, in a development run either, and one log line says so. The items that the
    /// block itself chose and could not write are no obstacle.
    /// </summary>
    /// <param name="holder">The id of the block that holds the second of its two items.</param>
    /// <param name="programmeId">The id of the programme without fresh news.</param>
    /// <param name="status">The expected segment status.</param>
    [Theory]
    [InlineData("2026-12-15T1200", "2026-12-15T0700", SegmentStatus.Omitted)]
    [InlineData("2026-12-15T1200", "2026-12-15.1", SegmentStatus.Omitted)]
    [InlineData("2026-12-15T0700", "2026-12-15T0700", SegmentStatus.Fallback)]
    public async Task HandleAsync_BulletinWithAHeldItem_AirsOnlyWhenTheBlockHoldsItAsync(string holder, string programmeId, SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StoreTwoItemsAsync(rig);
        await rig.Services.GetRequiredService<Reservations>().ChooseAsync(
            ProgrammeRig.Window(programmeId: holder).Block, (_, own) => Task.FromResult((own with { Items = [SecondItem] }, true)), TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await LoadAsync(rig, programmeId);

        // Assert
        Assert.Equal((status, SegmentReason.WriterUnavailable), (result.Status, result.Reason));
        Assert.Equal(status == SegmentStatus.Fallback ? 0 : 1, rig.Host.Logs.Messages.Count(m => m == RefusedLine));
    }

    /// <summary>
    /// The block holds the items of the bulletin that it airs, beside what its other steps chose: another block without fresh news gets no
    /// bulletin, and the block itself gets it again when the step runs again.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BulletinAirs_ItsItemsAreHeldForTheBlockAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StoreTwoItemsAsync(rig);
        Reservations reservations = rig.Services.GetRequiredService<Reservations>();
        Block block = ProgrammeRig.Window(programmeId: "2026-12-15T0700").Block;
        await reservations.ChooseAsync(
            block, (_, own) => Task.FromResult((own with { Items = [SecondItem, "https://feed.example/new"], Pairs = ["9000001"], Downloads = 1 }, true)), TestContext.Current.CancellationToken);

        // Act
        SegmentResult first = await LoadAsync(rig, "2026-12-15T0700");
        SegmentResult other = await LoadAsync(rig, "2026-12-15T1200");
        SegmentResult again = await LoadAsync(rig, "2026-12-15T0700");
        Choices own = await reservations.ChooseAsync(block, (_, own) => Task.FromResult((own, own)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([SegmentStatus.Fallback, SegmentStatus.Omitted, SegmentStatus.Fallback], new[] { first, other, again }.Select(r => r.Status));
        Assert.Equal([SecondItem, "https://feed.example/new", FirstItem], own.Items);
        Assert.Equal(["9000001"], own.Pairs);
        Assert.Equal(1, own.Downloads);
    }

    /// <summary>
    /// The items of the bulletin cannot be held, because a folder lies at the path of the choice file: the bulletin does not air, so that no
    /// other block airs it too.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ItemsCannotBeHeld_GivesOmittedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StoreTwoItemsAsync(rig);
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, "checkpoints", "2026-12-15T0700", "choices.json"));

        // Act
        SegmentResult result = await LoadAsync(rig, "2026-12-15T0700");

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.WriterUnavailable), (result.Status, result.Reason));
        Assert.Contains(rig.Host.Logs.Messages, m => m.StartsWith("Last good bulletin loader failed (", StringComparison.Ordinal));
    }

    /// <summary>
    /// The loader passes on the result of a block without news at once, although a bulletin is stored: no budget starts and no persona works.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsNotPlanned_IsPassedOnAtOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[ProgrammeSettings.LastGoodBudgetKey] = "00:00:31");
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        SegmentResult news = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NotPlanned, []);

        // Act
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(news, result);
        Assert.False(rig.Time.HasTimer(TimeSpan.FromSeconds(31)));
        rig.Host.Newsroom.AssertOthersWaited();
    }

    /// <summary>
    /// A ready scheduled nippon.com bulletin is stored with its source, and in a later run whose fresh news fails the loader airs it with its own
    /// date line and the attribution "From nippon.com.", although that run was given the first feed's items.
    /// </summary>
    [Fact]
    [Skill("last_good_bulletin", typeof(LastGoodBulletinExecutor))]
    public async Task HandleAsync_NipponBulletinStoredThenFallback_KeepsItsDateLineAndAttributionAsync()
    {
        // Arrange
        const string DateLine = "Here is the news from Japan of Tuesday, December fifteenth.";
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        SegmentResult ready = await rig.Create<NewsExecutor>("news").HandleAsync(
            new SelectedItems([ProgrammeRig.NipponItem("a", "Hall opens")], DirectorTestHost.NipponFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        FakeWorkflowContext context = new(ProgrammeRig.Window(speechReady: false, programmeId: "2026-12-16"));

        // Act
        SegmentResult news = await rig.Create<NewsExecutor>("news").HandleAsync(
            new SelectedItems([ProgrammeRig.Item("b", "Dock opens")], DirectorTestHost.MainichiFeedId),
            context,
            TestContext.Current.CancellationToken);
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, context, TestContext.Current.CancellationToken);

        // Assert
        LastGoodBulletin? stored = await rig.Services.GetRequiredService<LastGoodBulletinStore>().ReadAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(("nippon.com", DateLine), (stored.Source, stored.DateLine));
        Assert.Equal(SegmentStatus.Ready, ready.Status);
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.SpeechUnavailable), (news.Status, news.Reason));
        Assert.Equal((SegmentStatus.Fallback, SegmentReason.SpeechUnavailable), (result.Status, result.Reason));
        Assert.Equal([DateLine, "From nippon.com.", "The hall opens."], result.Entries.Select(e => e.DisplayText));
        Assert.Equal(ready.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
    }

    /// <summary>
    /// A stored bulletin with items from Japanese airs as the fallback with their phrase; it keeps the texts and the ids of the items of
    /// both languages.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BulletinWithItemsFromJapaneseThenFallback_KeepsThePhraseAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Reply("The library reopens."));
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("A library reopens."));
        SegmentResult ready = await rig.Create<NewsExecutor>("news").HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId) { FromJapanese = [ProgrammeRig.JapaneseItem("b", "図書館が再開")] },
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);
        FakeWorkflowContext context = new(ProgrammeRig.Window(speechReady: false, programmeId: "2026-12-16"));

        // Act
        SegmentResult news = await rig.Create<NewsExecutor>("news").HandleAsync(new SelectedItems([], null), context, TestContext.Current.CancellationToken);
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, context, TestContext.Current.CancellationToken);

        // Assert
        LastGoodBulletin stored = (await rig.Services.GetRequiredService<LastGoodBulletinStore>().ReadAsync(TestContext.Current.CancellationToken))!;
        Assert.Equal(["The hall opens.", "The library reopens."], stored.EnglishText);
        Assert.Equal(["https://feed.example/a", "https://feed.example/b"], stored.RefIds);
        Assert.Equal((SegmentStatus.Fallback, SegmentReason.SpeechUnavailable), (result.Status, result.Reason));
        Assert.Equal(
            [
                "Here is the news from Japan of Tuesday, December fifteenth.",
                "From The Mainichi.",
                "The hall opens.",
                "From Japanese headlines of The Mainichi, translated by a language model.",
                "The library reopens.",
            ],
            result.Entries.Select(e => e.DisplayText));
        Assert.Equal(ready.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
    }

    /// <summary>Runs the loader for a programme whose news failed because the writer was not there.</summary>
    private static Task<SegmentResult> LoadAsync(ProgrammeRig rig, string programmeId) =>
        rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(
            new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.WriterUnavailable, []),
            new FakeWorkflowContext(ProgrammeRig.Window(programmeId: programmeId)),
            TestContext.Current.CancellationToken).AsTask();

    /// <summary>Stores a bulletin 1 h old of four entries, of which two are items.</summary>
    private static async Task StoreTwoItemsAsync(ProgrammeRig rig)
    {
        LastGoodBulletin stored = await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1)).ConfigureAwait(false);
        await rig.Services.GetRequiredService<LastGoodBulletinStore>().WriteAsync(
            stored with { RefIds = [FirstItem, SecondItem], Entries = [.. stored.Entries, stored.Entries[^1] with { RefIds = [SecondItem] }] },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private Task<LastGoodBulletin> StoreAsync(DateTimeOffset buildTime) => StateSeed.BulletinAsync(this._stateRoot, buildTime);

    /// <summary>Stores a bulletin 1 h old with valid WAVs whose item entry has the given seconds.</summary>
    private async Task<LastGoodBulletin> StoreItemSecondsAsync(double seconds)
    {
        LastGoodBulletin stored = await this.StoreAsync(s_now - TimeSpan.FromHours(1)).ConfigureAwait(false);
        LastGoodBulletin bulletin = stored with { Entries = [stored.Entries[0], stored.Entries[1], stored.Entries[2] with { Seconds = seconds }] };
        await this.Store().WriteAsync(bulletin, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return bulletin;
    }

    /// <summary>The store under a segment limit of 60 s.</summary>
    private LastGoodBulletinStore Store() => new(
        new StateRootPaths(this._stateRoot),
        TestSettings.Director(TestSettings.Configuration(this._stateRoot, change: values => values[DirectorSettings.SegmentLimitKey] = "00:01:00")),
        NullLogger<LastGoodBulletinStore>.Instance);
}
