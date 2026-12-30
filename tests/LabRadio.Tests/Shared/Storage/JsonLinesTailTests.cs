// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Shared.Storage;

/// <summary>Tests for the reader that takes only what was added to a JSONL file since its last read.</summary>
public sealed class JsonLinesTailTests : IDisposable
{
    private const string LineA = """{"item_id":"a","text":"first"}""" + "\n";
    private const string LineB = """{"item_id":"b","text":"second"}""" + "\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-tail-").FullName;
    private readonly ListLoggerProvider _logs = new();
    private readonly List<string> _given = [];
    private readonly string _path;
    private readonly JsonLinesTail<Brief> _tail;

    /// <summary>Initializes a new instance of the <see cref="JsonLinesTailTests"/> class.</summary>
    public JsonLinesTailTests()
    {
        this._path = Path.Combine(this._folder, "records.jsonl");
        this._tail = new JsonLinesTail<Brief>(this._path, this._logs.CreateLogger(nameof(JsonLinesTailTests)));
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>The first read gives the whole file; each later one gives only what was added, and is no complete read.</summary>
    [Fact]
    public async Task Read_RecordsAddedBetweenReads_GivesEachRecordOnceAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this._path, LineA + LineB, TestContext.Current.CancellationToken);

        // Act
        this.Read();
        this.Read();
        await JsonLines.AppendAsync(this._path, new Brief("c", "third"), TestContext.Current.CancellationToken);
        this.Read();
        await JsonLines.AppendAsync(this._path, new Brief("d", "fourth"), TestContext.Current.CancellationToken);
        this.Read();

        // Assert
        Assert.Equal(["a:first", "b:second", "c:third", "d:fourth"], this._given);
        Assert.Equal(1, this._tail.CompleteReads);
    }

    /// <summary>A line without its end is left for the read that finds the end; then it is given whole and nothing was skipped.</summary>
    [Fact]
    public async Task Read_UnfinishedLine_IsGivenOnceItHasItsEndAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this._path, LineA + LineB[..^9], TestContext.Current.CancellationToken);
        this.Read();
        string[] cut = [.. this._given];
        await File.AppendAllTextAsync(this._path, LineB[^9..^1], TestContext.Current.CancellationToken);
        this.Read();
        string[] withoutLineBreak = [.. this._given];

        // Act
        await File.AppendAllTextAsync(this._path, "\n", TestContext.Current.CancellationToken);
        this.Read();

        // Assert
        Assert.Equal(["a:first"], cut);
        Assert.Equal(["a:first"], withoutLineBreak);
        Assert.Equal(["a:first", "b:second"], this._given);
        Assert.Equal(0, this._tail.SkippedLines);
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>A torn line is not taken while it has no end; the next append ends it, and then it is one skipped line, counted once.</summary>
    [Fact]
    public async Task Read_TornLineEndedByTheNextAppend_IsSkippedOnceAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this._path, """{"item_id":"a","te""", TestContext.Current.CancellationToken);
        this.Read();
        (int Skipped, int CompleteReads) torn = (this._tail.SkippedLines, this._tail.CompleteReads);

        // Act
        await JsonLines.AppendAsync(this._path, new Brief("b", "second"), TestContext.Current.CancellationToken);
        this.Read();
        this.Read();

        // Assert
        Assert.Equal((0, 0), torn);
        Assert.Equal(["b:second"], this._given);
        Assert.Equal((1, 1), (this._tail.SkippedLines, this._tail.CompleteReads));
        Assert.Equal("records.jsonl: skipped 1 line(s) that do not parse.", Assert.Single(this._logs.Messages));
    }

    /// <summary>
    /// A line that does not parse, one with a missing field and one with a null field are skipped and counted, and blank lines are passed
    /// over, as in a read of the whole file; each read logs its new ones in one line without their content.
    /// </summary>
    [Fact]
    public async Task Read_LinesThatCannotBeRead_AreSkippedAsInAWholeReadAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(
            this._path,
            LineA + "not json secret-content\n\n  \r\n" + """{"item_id":"x"}""" + "\n" + """{"item_id":"y","text":null}""" + "\n" + LineB,
            TestContext.Current.CancellationToken);

        // Act
        this.Read();
        await File.AppendAllTextAsync(this._path, "{more secret-content\n", TestContext.Current.CancellationToken);
        this.Read();
        this.Read();
        (IReadOnlyList<Brief> whole, int skipped) = JsonLines.ReadCounted<Brief>(this._path, new ListLoggerProvider().CreateLogger(nameof(JsonLinesTailTests)));

        // Assert
        Assert.Equal(["a:first", "b:second"], this._given);
        Assert.Equal(4, this._tail.SkippedLines);
        Assert.Equal(["records.jsonl: skipped 3 line(s) that do not parse.", "records.jsonl: skipped 1 line(s) that do not parse."], this._logs.Messages);
        Assert.Equal((this._given.Count, this._tail.SkippedLines), (whole.Count, skipped));
    }

    /// <summary>A file that got shorter is read again from the start, skipped lines too, and the reader is told before the first record.</summary>
    [Fact]
    public async Task Read_FileThatGotShorter_StartsAgainAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this._path, "not json\n" + LineA + LineB, TestContext.Current.CancellationToken);
        this.Read();

        // Act
        await File.WriteAllTextAsync(this._path, LineB, TestContext.Current.CancellationToken);
        this.Read();
        this.Read();

        // Assert
        Assert.Equal(["a:first", "b:second", "again", "b:second"], this._given);
        Assert.Equal((0, 2), (this._tail.SkippedLines, this._tail.CompleteReads));
    }

    /// <summary>A missing file gives nothing and is no complete read; one that is gone after a read starts the facts again.</summary>
    [Fact]
    public async Task Read_MissingFile_GivesNothingAndStartsAgainOnceAsync()
    {
        // Arrange
        this.Read();
        (int Given, int CompleteReads) missing = (this._given.Count, this._tail.CompleteReads);
        await File.WriteAllTextAsync(this._path, LineA, TestContext.Current.CancellationToken);
        this.Read();

        // Act
        File.Delete(this._path);
        this.Read();
        this.Read();

        // Assert
        Assert.Equal((0, 0), missing);
        Assert.Equal(["a:first", "again"], this._given);
        Assert.Equal(1, this._tail.CompleteReads);
    }

    /// <summary>A file that the writer holds open for the next record can be read.</summary>
    [Fact]
    public async Task Read_FileOpenForWriting_IsReadAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this._path, LineA, TestContext.Current.CancellationToken);
        using FileStream writer = new(this._path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        // Act
        this.Read();

        // Assert
        Assert.Equal(["a:first"], this._given);
    }

    /// <summary>
    /// A file much longer than one piece of the read, with one line that alone is longer than a piece and with characters of three bytes on
    /// the edges of the pieces, is given record by record and unchanged.
    /// </summary>
    [Fact]
    public async Task Read_FileOfManyPieces_GivesEveryRecordUnchangedAsync()
    {
        // Arrange
        (string Id, string Text)[] records = [.. Enumerable.Range(0, 2_000).Select(i => ("item-" + i, new string('あ', i == 1_000 ? 100_000 : 40 + (i % 7))))];
        await File.WriteAllLinesAsync(this._path, records.Select(r => $$"""{"item_id":"{{r.Id}}","text":"{{r.Text}}"}"""), TestContext.Current.CancellationToken);

        // Act
        this.Read();

        // Assert
        Assert.Equal(records.Select(r => r.Id + ":" + r.Text), this._given);
        Assert.Equal((0, 1), (this._tail.SkippedLines, this._tail.CompleteReads));
    }

    private void Read() => this._tail.Read(() => this._given.Add("again"), r => this._given.Add(r.ItemId + ":" + r.Text));
}
