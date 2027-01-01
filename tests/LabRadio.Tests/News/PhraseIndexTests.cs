// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.News;

/// <summary>Tests for the phrase index <c>phrases/index.json</c>.</summary>
public sealed class PhraseIndexTests : IDisposable
{
    private const string Text = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string Id = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string UnreadableLine = "Phrase index not readable";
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
        PhraseIndex index = new(paths, TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance);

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
        await new PhraseIndex(paths, TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance).UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);

        // Act
        PhraseEntry? entry = await new PhraseIndex(paths, TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance).LookupAsync(Text, TestContext.Current.CancellationToken);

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
        PhraseIndex index = new(new StateRootPaths(this._stateRoot), TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance);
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
        PhraseIndex index = new(new StateRootPaths(this._stateRoot), TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance);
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
        PhraseIndex index = new(new StateRootPaths(this._stateRoot), TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);

        // Act
        await index.UpdateAsync("This is Lab Radio. That is the end of today's programme.", Id, 2.5, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new PhraseEntry(Id, 3.5), await index.LookupAsync(Text, TestContext.Current.CancellationToken));
        Assert.Equal(new PhraseEntry(Id, 2.5), await index.LookupAsync("This is Lab Radio. That is the end of today's programme.", TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// An update and a lookup that start while another update has the index wait for it, so no entry is lost. The file cannot be read at
    /// first: every read before the first update has written would be a line in the log, and only the one of that update is there.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_UpdateAndLookupStartInTheMiddle_BothReadWhatItWroteAsync()
    {
        // Arrange
        const string SecondText = "This is Lab Radio. That is the end of today's programme.";
        StateRootPaths paths = new(this._stateRoot);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        Directory.CreateDirectory(Path.GetDirectoryName(paths.PhraseIndex)!);
        await File.WriteAllTextAsync(paths.PhraseIndex, "{", TestContext.Current.CancellationToken);
        int unreadable = 0;
        Task? update = null;
        Task<PhraseEntry?>? lookup = null;
        PhraseIndex? index = null;
        index = new PhraseIndex(paths, TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), new LineLogger<PhraseIndex>(UnreadableLine, () =>
        {
            if (Interlocked.Increment(ref unreadable) == 1)
            {
                update = index!.UpdateAsync(SecondText, Id, 2.5, TestContext.Current.CancellationToken);
                lookup = index.LookupAsync(Text, TestContext.Current.CancellationToken);
            }
        }));

        // Act
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);
        await update!.ConfigureAwait(true);
        PhraseEntry? found = await lookup!.ConfigureAwait(true);

        // Assert
        Assert.Equal(1, unreadable);
        Assert.Equal(new PhraseEntry(Id, 3.5), found);
        Assert.Equal(new PhraseEntry(Id, 3.5), await index.LookupAsync(Text, TestContext.Current.CancellationToken));
        Assert.Equal(new PhraseEntry(Id, 2.5), await index.LookupAsync(SecondText, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// An update and a lookup whose caller gives up while another update has the index end then, and the update writes nothing. The next
    /// update is stored after them, and after an update and a lookup that could not read the file.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_AfterCancelledAndFailedCalls_StoresNextTextAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        Directory.CreateDirectory(Path.GetDirectoryName(paths.PhraseIndex)!);
        await File.WriteAllTextAsync(paths.PhraseIndex, "{", TestContext.Current.CancellationToken);
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int unreadable = 0;
        Task? update = null;
        Task? lookup = null;
        PhraseIndex? index = null;
        index = new PhraseIndex(paths, TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System), new LineLogger<PhraseIndex>(UnreadableLine, () =>
        {
            if (Interlocked.Increment(ref unreadable) == 1)
            {
                update = index!.UpdateAsync("given up", Id, 1, caller.Token);
                lookup = index.LookupAsync("given up", caller.Token);
                caller.Cancel();
                Task.WaitAny([update], TestContext.Current.CancellationToken);
                Task.WaitAny([lookup], TestContext.Current.CancellationToken);
            }
        }));

        // Act
        await index.UpdateAsync("first", Id, 2, TestContext.Current.CancellationToken);
        Exception? cancelledUpdate = await Record.ExceptionAsync(() => update!);
        Exception? cancelledLookup = await Record.ExceptionAsync(() => lookup!);
        Exception? failedUpdate;
        Exception? failedLookup;
        using (new FileStream(paths.PhraseIndex, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            failedUpdate = await Record.ExceptionAsync(() => index.UpdateAsync("failed", Id, 3, TestContext.Current.CancellationToken));
            failedLookup = await Record.ExceptionAsync(() => index.LookupAsync("first", TestContext.Current.CancellationToken));
        }

        await index.UpdateAsync("last", Id, 4, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledUpdate);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledLookup);
        Assert.IsType<IOException>(failedUpdate);
        Assert.IsType<IOException>(failedLookup);
        using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(paths.PhraseIndex, TestContext.Current.CancellationToken));
        Assert.Equal(["first", "last"], file.RootElement.GetProperty("phrases").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>A lookup that finds the text is a use of its file, so it sets the write time; an update is none.</summary>
    [Fact]
    public async Task LookupAsync_Hit_SetsWriteTimeOfTheFileAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        this.WriteWav(TestClips.Build(1, StoredWav.SampleRate, 12_000));
        DateTime before = new(2026, 11, 15, 22, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(paths.AudioFile(Id), before);
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero));
        PhraseIndex index = new(paths, TestSettings.CreateSpeechFiles(this._stateRoot, time), NullLogger<PhraseIndex>.Instance);

        // Act
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);
        DateTime afterUpdate = File.GetLastWriteTimeUtc(paths.AudioFile(Id));
        await index.LookupAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(before, afterUpdate);
        Assert.Equal(new DateTime(2026, 12, 15, 22, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(paths.AudioFile(Id)));
    }

    /// <summary>The read of the audio ids waits for an update that is on its way, so it does not see the damaged index that the update replaces.</summary>
    [Fact]
    public async Task AudioIdsOfAsync_DuringAnUpdate_WaitsForItAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.PhraseIndex)!);
        await File.WriteAllTextAsync(paths.PhraseIndex, "{", TestContext.Current.CancellationToken);
        Task<IReadOnlyList<string>>? read = null;
        PhraseIndex? index = null;
        index = new PhraseIndex(
            paths,
            TestSettings.CreateSpeechFiles(this._stateRoot, TimeProvider.System),
            new LineLogger<PhraseIndex>(UnreadableLine, () => read = index!.AudioIdsOfAsync(["not in the index", Text], TestContext.Current.CancellationToken)));

        // Act
        await index.UpdateAsync(Text, Id, 3.5, TestContext.Current.CancellationToken);
        IReadOnlyList<string> ids = await read!.ConfigureAwait(true);

        // Assert
        Assert.Equal([Id], ids);
    }

    private void WriteWav(byte[] bytes)
    {
        string audio = Path.Combine(this._stateRoot, "audio");
        Directory.CreateDirectory(audio);
        File.WriteAllBytes(Path.Combine(audio, Id + ".wav"), bytes);
    }
}
