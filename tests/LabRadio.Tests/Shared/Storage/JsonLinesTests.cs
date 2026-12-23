// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Shared.Storage;

/// <summary>Tests for the JSON and JSONL rules of the state root.</summary>
public sealed class JsonLinesTests : IDisposable
{
    private const string BriefLine = """{"item_id":"https://news.example/articles/1","text":"An invented brief."}""";
    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-jsonl-").FullName;
    private readonly ListLoggerProvider _logs = new();

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>A JSON file with an unknown field is read; the field is ignored.</summary>
    [Fact]
    public async Task ReadJsonAsync_UnknownField_IsReadAndFieldIgnoredAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "brief.json");
        await File.WriteAllTextAsync(path, """{"item_id":"a","text":"b","added_later":{"x":1}}""", TestContext.Current.CancellationToken);

        // Act
        Brief? brief = await AtomicFile.ReadJsonAsync<Brief>(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Brief("a", "b"), brief);
    }

    /// <summary>A missing JSON file reads as null.</summary>
    [Fact]
    public async Task ReadJsonAsync_MissingFile_GivesNullAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "absent.json");

        // Act
        Brief? brief = await AtomicFile.ReadJsonAsync<Brief>(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(brief);
    }

    /// <summary>A JSONL record with an unknown field is read; the field is ignored.</summary>
    [Fact]
    public void Read_RecordWithUnknownField_IsRead()
    {
        // Arrange
        string path = Path.Combine(this._folder, "records.jsonl");
        File.WriteAllText(path, """{"item_id":"a","text":"b","added_later":true}""" + "\n");

        // Act
        IReadOnlyList<Brief> records = JsonLines.Read<Brief>(path, this.Logger());

        // Assert
        Assert.Equal(new Brief("a", "b"), Assert.Single(records));
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>An append writes one JSON object and <c>\n</c>, readable at once by another reader.</summary>
    [Fact]
    public async Task AppendAsync_OneRecord_WritesOneObjectAndNewLineAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "sub", "records.jsonl");

        // Act
        await JsonLines.AppendAsync(path, new Brief("https://news.example/articles/1", "An invented brief."), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(BriefLine + "\n", await File.ReadAllTextAsync(path, Encoding.UTF8, TestContext.Current.CancellationToken));
    }

    /// <summary>Two appends give two lines in order.</summary>
    [Fact]
    public async Task AppendAsync_TwoRecords_GivesTwoLinesInOrderAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "records.jsonl");

        // Act
        await JsonLines.AppendAsync(path, new Brief("a", "first"), TestContext.Current.CancellationToken);
        await JsonLines.AppendAsync(path, new Brief("b", "second"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([new Brief("a", "first"), new Brief("b", "second")], JsonLines.Read<Brief>(path, this.Logger()));
    }

    /// <summary>A file that does not end with <c>\n</c> (a torn last line) gets <c>\n</c> before the next record.</summary>
    [Fact]
    public async Task AppendAsync_FileWithoutFinalNewLine_WritesNewLineFirstAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "records.jsonl");
        const string Torn = """{"item_id":"a","te""";
        await File.WriteAllTextAsync(path, Torn, TestContext.Current.CancellationToken);

        // Act
        await JsonLines.AppendAsync(path, new Brief("https://news.example/articles/1", "An invented brief."), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Torn + "\n" + BriefLine + "\n", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(new Brief("https://news.example/articles/1", "An invented brief."), Assert.Single(JsonLines.Read<Brief>(path, this.Logger())));
    }

    /// <summary>A line that does not parse is skipped and counted in one log line that does not hold its content.</summary>
    [Fact]
    public void Read_LineThatDoesNotParse_IsSkippedCountedAndNotLogged()
    {
        // Arrange
        string path = Path.Combine(this._folder, "records.jsonl");
        File.WriteAllText(path, """{"item_id":"a","text":"b"}""" + "\nnot json secret-content\n" + """{"item_id":"c","text":"d"}""" + "\n");

        // Act
        IReadOnlyList<Brief> records = JsonLines.Read<Brief>(path, this.Logger());

        // Assert
        Assert.Equal([new Brief("a", "b"), new Brief("c", "d")], records);
        string line = Assert.Single(this._logs.Messages);
        Assert.Contains("1 line", line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-content", line, StringComparison.Ordinal);
    }

    /// <summary>A line with a missing required field is skipped and counted, as a line that does not parse.</summary>
    [Fact]
    public void Read_LineWithMissingRequiredField_IsSkippedAndCounted()
    {
        // Arrange
        string path = Path.Combine(this._folder, "records.jsonl");
        File.WriteAllText(path, """{"item_id":"a","text":"b"}""" + "\n" + """{"item_id":"c"}""" + "\n");

        // Act
        IReadOnlyList<Brief> records = JsonLines.Read<Brief>(path, this.Logger());

        // Assert
        Assert.Equal(new Brief("a", "b"), Assert.Single(records));
        Assert.Contains("1 line", Assert.Single(this._logs.Messages), StringComparison.Ordinal);
    }

    /// <summary>A missing JSONL file reads as no records.</summary>
    [Fact]
    public void Read_MissingFile_GivesNoRecords()
    {
        // Arrange
        string path = Path.Combine(this._folder, "absent.jsonl");

        // Act
        IReadOnlyList<Brief> records = JsonLines.Read<Brief>(path, this.Logger());

        // Assert
        Assert.Empty(records);
    }

    /// <summary>The counted read returns the records and the number of skipped lines: two for a file with two bad lines.</summary>
    [Fact]
    public void ReadCounted_TwoBadLines_ReturnsRecordsAndTwoSkipped()
    {
        // Arrange
        string path = Path.Combine(this._folder, "records.jsonl");
        File.WriteAllText(path, """{"item_id":"a","text":"b"}""" + "\nnot json\n" + """{"item_id":"c"}""" + "\n" + """{"item_id":"d","text":"e"}""" + "\n");

        // Act
        (IReadOnlyList<Brief> records, int skipped) = JsonLines.ReadCounted<Brief>(path, this.Logger());

        // Assert
        Assert.Equal([new Brief("a", "b"), new Brief("d", "e")], records);
        Assert.Equal(2, skipped);
    }

    /// <summary>A missing file reads as no records and no skipped line.</summary>
    [Fact]
    public void ReadCounted_MissingFile_GivesNoRecordsAndZeroSkipped()
    {
        // Arrange
        string path = Path.Combine(this._folder, "absent.jsonl");

        // Act
        (IReadOnlyList<Brief> records, int skipped) = JsonLines.ReadCounted<Brief>(path, this.Logger());

        // Assert
        Assert.Empty(records);
        Assert.Equal(0, skipped);
    }

    /// <summary>A whole-file write gives one JSON object and <c>\n</c> per record, in order, and leaves no temporary file.</summary>
    [Fact]
    public async Task WriteAllAsync_TwoRecords_WritesOneObjectAndNewLineEachAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "sub", "pool.jsonl");
        Brief[] records = [new Brief("https://news.example/articles/1", "An invented brief."), new Brief("b", "c")];

        // Act
        await JsonLines.WriteAllAsync(path, records, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(BriefLine + "\n" + """{"item_id":"b","text":"c"}""" + "\n", await File.ReadAllTextAsync(path, Encoding.UTF8, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(path + ".tmp"));
    }

    /// <summary>A whole-file write replaces the old file; a write cut before the rename leaves the old file whole.</summary>
    [Fact]
    public async Task WriteAllAsync_CutBeforeRename_LeavesOldFileWholeAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, "pool.jsonl");
        await JsonLines.WriteAllAsync(path, [new Brief("a", "b")], TestContext.Current.CancellationToken);
        string old = await File.ReadAllTextAsync(path, Encoding.UTF8, TestContext.Current.CancellationToken);

        // Act
        IOException ex = await Assert.ThrowsAsync<IOException>(() => JsonLines.WriteAllAsync(path, Cut(), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal("cut", ex.Message);
        Assert.Equal(old, await File.ReadAllTextAsync(path, Encoding.UTF8, TestContext.Current.CancellationToken));
    }

    private static IEnumerable<Brief> Cut()
    {
        yield return new Brief("c", "d");
        throw new IOException("cut");
    }

    private ILogger Logger() => this._logs.CreateLogger(nameof(JsonLinesTests));
}
