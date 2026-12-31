// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Recorded selections: hand-written inputs of <c>Select</c>, each with the feed, the items, the headlines and the log line that it gives.
/// The files are a record: a change of the code that needs a changed file changes what goes on air.
/// </summary>
public sealed class RecordedSelectionTests : IDisposable
{
    private static readonly string s_folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "selections");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-recorded-selection-").FullName;
    private readonly ListLoggerProvider _logs = new();

    /// <summary>Gets the names of the recorded files.</summary>
    public static TheoryData<string> Names => [.. Directory.GetFiles(s_folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public void Dispose()
    {
        this._logs.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>No recorded file is missing and none is added unseen.</summary>
    [Fact]
    public void Names_Folder_HoldsTwentyFiles()
    {
        // Arrange & Act
        int files = Names.Count;

        // Assert
        Assert.Equal(20, files);
    }

    /// <summary>
    /// The stores, the fetch states and the as-run records of a file give its recorded result. The feed list is the valid test list with
    /// the feed of Japanese headlines, and with the feed settings of the file.
    /// </summary>
    /// <param name="name">The file name.</param>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task HandleAsync_RecordedInput_GivesTheRecordedResultAsync(string name)
    {
        // Arrange
        RecordedSelection recorded = JsonSerializer.Deserialize<RecordedSelection>(
            await File.ReadAllTextAsync(Path.Combine(s_folder, name), TestContext.Current.CancellationToken), StateJson.Options)!;
        StateRootPaths paths = new(this._stateRoot);
        foreach ((string feedId, IReadOnlyList<FeedItem> items) in recorded.Stores)
        {
            await AtomicFile.WriteJsonAsync(paths.Items(feedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);
        }

        foreach (FetchState state in recorded.FetchStates)
        {
            await new FetchStateStore(paths).WriteAsync(state, TestContext.Current.CancellationToken);
        }

        await JsonLines.WriteAllAsync(paths.AsRun, recorded.AsRun, TestContext.Current.CancellationToken);
        using FileStream? held = recorded.LockedStore is { } locked ? new(paths.Items(locked), FileMode.Open, FileAccess.Read, FileShare.None) : null;
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));
        SelectExecutor select = TestSelect.Create(
            this._stateRoot,
            new FakeTimeProvider(recorded.Now),
            values =>
            {
                DirectorTestHost.AddJapaneseFeed(values, 3);
                foreach ((string key, string value) in recorded.FeedSettings)
                {
                    values[key] = value;
                }
            },
            loggers.CreateLogger<SelectExecutor>());
        PrepareProgramme message = new(
            new Block(
                recorded.ProgrammeId,
                DateOnly.FromDateTime(recorded.Now.UtcDateTime),
                recorded.Now.AddMinutes(15),
                recorded.Now.AddHours(12),
                News: true,
                Pairs: true,
                [],
                Repeats: null,
                Last: true),
            SpeechReady: true);

        // Act
        SelectedItems selected = await select.HandleAsync(message, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(recorded.Result.FeedId, selected.FeedId);
        Assert.Equal(recorded.Result.ItemIds, selected.Items.Select(i => i.ItemId));
        Assert.Equal(recorded.Result.HeadlineIds, selected.FromJapanese.Select(i => i.ItemId));
        Assert.Equal(recorded.Result.LogLine, Assert.Single(this._logs.Messages, m => m.StartsWith("Select chose ", StringComparison.Ordinal)));
    }

    /// <summary>One recorded file. Its field <c>covers</c> is for the reader and is not read here.</summary>
    /// <param name="ProgrammeId">The programme id; that of a development run has a sequence number.</param>
    /// <param name="Now">The time of the clock.</param>
    /// <param name="FeedSettings">The configuration values that differ from the test feed list, by key.</param>
    /// <param name="Stores">The stored items by feed id, in store order; a feed without an entry has no store.</param>
    /// <param name="FetchStates">The fetch states of the feed hosts; a host without one has none.</param>
    /// <param name="AsRun">The as-run records, in file order.</param>
    /// <param name="LockedStore">The id of the feed whose store another handle holds, so that it cannot be opened; null for none.</param>
    /// <param name="Result">The recorded result.</param>
    private sealed record RecordedSelection(
        string ProgrammeId,
        DateTimeOffset Now,
        IReadOnlyDictionary<string, string> FeedSettings,
        IReadOnlyDictionary<string, IReadOnlyList<FeedItem>> Stores,
        IReadOnlyList<FetchState> FetchStates,
        IReadOnlyList<AsRunEntry> AsRun,
        string? LockedStore,
        RecordedResult Result);

    /// <summary>The recorded result.</summary>
    /// <param name="FeedId">The id of the chosen news feed; null for an empty selection.</param>
    /// <param name="ItemIds">The ids of the items, in order.</param>
    /// <param name="HeadlineIds">The ids of the Japanese headlines, in order.</param>
    /// <param name="LogLine">The log line that names the chosen feed.</param>
    private sealed record RecordedResult(string? FeedId, IReadOnlyList<string> ItemIds, IReadOnlyList<string> HeadlineIds, string LogLine);
}
