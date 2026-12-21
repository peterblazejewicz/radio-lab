// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// The replay seed of the workstation replay run: invented items in the item store and one replay record per
/// item, keyed as the <c>replay</c> writer client looks them up. The explicit case seeds the state root of the environment.
/// </summary>
public sealed class ReplaySeedTests : IDisposable
{
    private const string ModelFile = "test-model.gguf";

    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    /// <summary>The temporary state root of the non-explicit case; the explicit case seeds the environment's state root.</summary>
    private string? _stateRoot;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this._stateRoot is not null)
        {
            Directory.Delete(this._stateRoot, recursive: true);
        }
    }

    /// <summary>Each seeded item is in the item store, fetched now, and its replay key reads back a brief that passes the gate.</summary>
    [Fact]
    public async Task SeedAsync_TemporaryStateRoot_EachItemKeyReadsBackAPassingBriefAsync()
    {
        // Arrange
        this._stateRoot = Directory.CreateTempSubdirectory("labradio-seed-").FullName;
        StateRootPaths paths = new(this._stateRoot);
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();

        // Act
        IReadOnlyList<FeedItem> seeded = await ReplaySeed.SeedAsync(this._stateRoot, ModelFile, s_now, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3, seeded.Count);
        IReadOnlyList<FeedItem> stored = await TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_now), NullLogger<ItemStore>.Instance).LatestItemsAsync(DirectorTestHost.MainichiFeedId, TestContext.Current.CancellationToken);
        Assert.Equal(seeded, stored);
        Assert.All(stored, item => Assert.Equal(s_now, item.FetchedAt));
        IReadOnlyDictionary<string, ReplayRecord> records = new ReplayCorpus(paths, NullLogger<ReplayCorpus>.Instance).Load();
        Assert.Equal(3, records.Count);
        Assert.All(seeded, item =>
        {
            string input = WriterInput.Build(item, prompt).UserMessage;
            ReplayRecord record = records[ReplayCorpus.Key(WriterPrompt.Sha256, input, ModelFile)];
            Assert.Equal(input, record.Input);
            Assert.Equal(ModelFile, record.ModelFile);
            Assert.Null(record.Reasoning);
            Assert.Equal(GateVerdict.Pass, TestGate.Check(record.Response, item.Title).Verdict);
        });
    }

    /// <summary>
    /// Seeds the state root of <c>LabRadio__StateRoot</c> for the model file of <c>LabRadio__Writer__ModelFile</c>.
    /// Run only on request: <c>dotnet test --project tests/LabRadio.Tests -- --filter-method *SeedAsync_EnvironmentStateRoot* --explicit only</c>.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task SeedAsync_EnvironmentStateRoot_WritesItemsAndCorpusAsync()
    {
        // Arrange
        string stateRoot = ReplaySeed.FromEnvironment(HostSettings.StateRootKey);
        string modelFile = ReplaySeed.FromEnvironment(WriterSettings.ModelFileKey);

        // Act
        IReadOnlyList<FeedItem> seeded = await ReplaySeed.SeedAsync(stateRoot, modelFile, TimeProvider.System.GetUtcNow(), TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyDictionary<string, ReplayRecord> records = new ReplayCorpus(new StateRootPaths(stateRoot), NullLogger<ReplayCorpus>.Instance).Load();
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();
        Assert.All(seeded, item => Assert.True(records.ContainsKey(ReplayCorpus.Key(WriterPrompt.Sha256, WriterInput.Build(item, prompt).UserMessage, modelFile))));
    }
}
