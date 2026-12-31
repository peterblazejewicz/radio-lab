// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Stories;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Stories;

/// <summary>
/// Tests for the list of the recorded stories: what a line gives, and that a line, a repeated id or a recording that cannot be used costs one
/// story and one line in the log, never another story.
/// </summary>
public sealed class StoryStoreTests : IDisposable
{
    private const string OneLeftOut = "stories.jsonl: 1 story line(s) left out.";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-stories-").FullName;
    private readonly ListLoggerProvider _logs = new();
    private readonly LoggerFactory _loggers;

    /// <summary>Initializes a new instance of the <see cref="StoryStoreTests"/> class.</summary>
    public StoryStoreTests() => this._loggers = new LoggerFactory([this._logs]);

    private string List => Path.Combine(this._stateRoot, "stories", "stories.jsonl");

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>Each line of the list gives a story with the eight fields of its line; the recording lies beside the list, by its audio key.</summary>
    [Fact]
    public async Task Read_LinesOfTheList_GivesTheStoriesInOrderAsync()
    {
        // Arrange
        string first = this.Recording(1);
        string second = this.Recording(2);
        await File.WriteAllTextAsync(
            this.List,
            $$"""
            {"id":"story-01","title":"ちいさなはなし","title_en":"A small tale","audio_key":"{{first}}","seconds":151.3,"source":"https://recordings.example/1","credit":"Example Recordings","licence":"Public domain"}
            {"id":"story-02","title":"ながいはなし","title_en":"A long tale","audio_key":"{{second}}","seconds":600,"source":"https://recordings.example/2","credit":"Example Recordings","licence":"CC BY 4.0"}

            """,
            TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Equal(
            [
                new StoryRecord("story-01", "ちいさなはなし", "A small tale", first, 151.3, "https://recordings.example/1", "Example Recordings", "Public domain"),
                new StoryRecord("story-02", "ながいはなし", "A long tale", second, 600, "https://recordings.example/2", "Example Recordings", "CC BY 4.0"),
            ],
            stories);
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>A line whose field is missing, null or empty is left out, with one line in the log, and the story after it stays.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">Its value; null for a null, and "missing" for no field.</param>
    [Theory]
    [InlineData("id", "missing")]
    [InlineData("id", "")]
    [InlineData("title", "missing")]
    [InlineData("title", null)]
    [InlineData("title", " ")]
    [InlineData("title_en", "missing")]
    [InlineData("title_en", "")]
    [InlineData("audio_key", "missing")]
    [InlineData("audio_key", "../story")]
    [InlineData("seconds", "missing")]
    [InlineData("seconds", 0)]
    [InlineData("source", "missing")]
    [InlineData("source", "")]
    [InlineData("credit", "missing")]
    [InlineData("credit", "")]
    [InlineData("licence", "missing")]
    [InlineData("licence", "")]
    public async Task Read_FieldMissingOrEmpty_LeavesTheStoryOutAsync(string field, object? value)
    {
        // Arrange
        StoryRecord[] written = await StoriesSeed.WriteAsync(this._stateRoot, 100, 200);
        File.Copy(new StateRootPaths(this._stateRoot).StoryFile(written[0].AudioKey), Path.Combine(this._stateRoot, "stories", "story.wav"));
        string[] lines = await File.ReadAllLinesAsync(this.List, TestContext.Current.CancellationToken);
        JsonObject first = JsonNode.Parse(lines[0])!.AsObject();
        first.Remove(field);
        if (value is not "missing")
        {
            first.Add(field, value is int number ? number : (string?)value);
        }

        await File.WriteAllLinesAsync(this.List, [first.ToJsonString(), lines[1]], TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Equal(["story-2"], stories.Select(s => s.Id));
        Assert.Equal([OneLeftOut], this._logs.Messages);
    }

    /// <summary>Of two lines with the same id the first one gives the story.</summary>
    [Fact]
    public async Task Read_RepeatedId_KeepsTheFirstAsync()
    {
        // Arrange
        await StoriesSeed.WriteAsync(this._stateRoot, 100, 200);
        string list = await File.ReadAllTextAsync(this.List, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(this.List, list.Replace("story-2", "story-1", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Equal([("story-1", 100)], stories.Select(s => (s.Id, s.Seconds)));
        Assert.Equal([OneLeftOut], this._logs.Messages);
    }

    /// <summary>A story whose recording is missing, cut off or cannot be read is left out; the other one stays.</summary>
    /// <param name="fault">What is with the recording.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("a folder")]
    [InlineData("cut off")]
    [InlineData("not readable")]
    public async Task Read_RecordingMissingOrDamaged_LeavesTheStoryOutAsync(string fault)
    {
        // Arrange
        StoryRecord[] written = await StoriesSeed.WriteAsync(this._stateRoot, 100, 200);
        string recording = new StateRootPaths(this._stateRoot).StoryFile(written[0].AudioKey);
        byte[] wav = await File.ReadAllBytesAsync(recording, TestContext.Current.CancellationToken);
        if (fault is "missing" or "a folder")
        {
            File.Delete(recording);
            if (fault == "a folder")
            {
                Directory.CreateDirectory(recording);
            }
        }
        else if (fault == "cut off")
        {
            await File.WriteAllBytesAsync(recording, wav[..^1], TestContext.Current.CancellationToken);
        }

        using FileStream? used = fault == "not readable" ? new FileStream(recording, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Equal(["story-2"], stories.Select(s => s.Id));
        Assert.Equal([OneLeftOut], this._logs.Messages);
    }

    /// <summary>
    /// Several faults in one read are one line in the log, with their number and without a title. A repeated id is one of them also when the
    /// recording of the first line with it is missing.
    /// </summary>
    [Fact]
    public async Task Read_SeveralFaults_LogsOneLineAsync()
    {
        // Arrange
        StoryRecord[] written = await StoriesSeed.WriteAsync(this._stateRoot, 100, 200, 300);
        File.Delete(new StateRootPaths(this._stateRoot).StoryFile(written[0].AudioKey));
        string[] lines = await File.ReadAllLinesAsync(this.List, TestContext.Current.CancellationToken);
        await File.AppendAllLinesAsync(this.List, ["no record", lines[1].Replace("story-2", "story-1", StringComparison.Ordinal)], TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Equal(["story-2", "story-3"], stories.Select(s => s.Id));
        Assert.Equal(["stories.jsonl: 3 story line(s) left out."], this._logs.Messages);
    }

    /// <summary>Without a list there is no story and nothing to log: a radio has no stories until they are imported.</summary>
    [Fact]
    public void Read_NoList_GivesNothing()
    {
        // Arrange
        this.Recording(1);

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Empty(stories);
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>A list that cannot be read gives no story and one line in the log, so that it does not cost the other fill.</summary>
    [Fact]
    public async Task Read_ListNotReadable_GivesNothingAsync()
    {
        // Arrange
        await StoriesSeed.WriteAsync(this._stateRoot, 100);
        using FileStream used = new(this.List, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        IReadOnlyList<StoryRecord> stories = this.Read();

        // Assert
        Assert.Empty(stories);
        Assert.Equal(["stories.jsonl: read failed (IOException)."], this._logs.Messages);
    }

    private IReadOnlyList<StoryRecord> Read() => new StoryStore(new StateRootPaths(this._stateRoot), this._loggers.CreateLogger<StoryStore>()).Read();

    /// <summary>Writes a recording of some samples into the folder of the stories.</summary>
    private string Recording(int samples) => TestClips.Write(Path.Combine(this._stateRoot, "stories", "audio"), channels: 1, PairPoolSeed.SampleRate, samples);
}
