// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.News;

/// <summary>Tests for the phrase index <c>phrases/index.json</c>.</summary>
public sealed class PhraseIndexTests : IDisposable
{
    private const string Text = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string Id = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-phrases-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// An index that parses but is incomplete (no <c>phrases</c>; a null entry for the text) counts as empty: the lookup misses, and the next update
    /// replaces it with a complete index.
    /// </summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"phrases\":{\"" + Text + "\":null}}")]
    public async Task LookupAsync_IncompleteIndex_MissesAndTheNextUpdateReplacesItAsync(string json)
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        Directory.CreateDirectory(Path.GetDirectoryName(paths.PhraseIndex)!);
        await File.WriteAllTextAsync(paths.PhraseIndex, json, TestContext.Current.CancellationToken);
        PhraseIndex index = new(paths, NullLogger<PhraseIndex>.Instance);

        // Act
        PhraseEntry? before = await index.LookupAsync(Text, TestContext.Current.CancellationToken);
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);
        PhraseEntry? after = await index.LookupAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(before);
        Assert.Equal(new PhraseEntry(Id, 3.5), after);
    }

    /// <summary>An update is stored in the contract shape and found again when its WAV is valid.</summary>
    [Fact]
    public async Task LookupAsync_UpdatedTextWithValidWav_FindsTheEntryAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        await new PhraseIndex(paths, NullLogger<PhraseIndex>.Instance).UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);

        // Act
        PhraseEntry? entry = await new PhraseIndex(paths, NullLogger<PhraseIndex>.Instance).LookupAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new PhraseEntry(Id, 3.5), entry);
        using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(this._stateRoot, "phrases", "index.json"), TestContext.Current.CancellationToken));
        JsonElement stored = file.RootElement.GetProperty("phrases").GetProperty(Text);
        Assert.Equal(Id, stored.GetProperty("id").GetString());
        Assert.Equal(3.5, stored.GetProperty("seconds").GetDouble());
    }

    /// <summary>A lookup does not count when the WAV is missing.</summary>
    [Fact]
    public async Task LookupAsync_WavMissing_FindsNothingAsync()
    {
        // Arrange
        PhraseIndex index = new(new StateRootPaths(this._stateRoot), NullLogger<PhraseIndex>.Instance);
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);

        // Act
        PhraseEntry? entry = await index.LookupAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(entry);
    }

    /// <summary>A lookup does not count when the WAV does not validate (RIFF size mismatch).</summary>
    [Fact]
    public async Task LookupAsync_WavInvalid_FindsNothingAsync()
    {
        // Arrange
        PhraseIndex index = new(new StateRootPaths(this._stateRoot), NullLogger<PhraseIndex>.Instance);
        byte[] wav = TestClips.Build(1, StoredWav.SampleRate, 12_000);
        this.WriteWav(wav[..^10]);
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);

        // Act
        PhraseEntry? entry = await index.LookupAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(entry);
    }

    /// <summary>A later update replaces the entry of the same text and keeps the others.</summary>
    [Fact]
    public async Task UpdateAsync_SecondText_KeepsBothEntriesAsync()
    {
        // Arrange
        PhraseIndex index = new(new StateRootPaths(this._stateRoot), NullLogger<PhraseIndex>.Instance);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);

        // Act
        await index.UpdateAsync("This is Lab Radio. That is the end of today's programme.", Id, 2.5, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new PhraseEntry(Id, 3.5), await index.LookupAsync(Text, TestContext.Current.CancellationToken));
        Assert.Equal(new PhraseEntry(Id, 2.5), await index.LookupAsync("This is Lab Radio. That is the end of today's programme.", TestContext.Current.CancellationToken));
    }

    private void WriteWav(byte[] bytes)
    {
        string audio = Path.Combine(this._stateRoot, "audio");
        Directory.CreateDirectory(audio);
        File.WriteAllBytes(Path.Combine(audio, Id + ".wav"), bytes);
    }
}
