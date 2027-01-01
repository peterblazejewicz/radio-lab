// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Pairs;

/// <summary>Tests for the pool reader: readable records, candidates and the read result.</summary>
public sealed class PairPoolTests : IDisposable
{
    private const string ParseSkip = "pool.jsonl: skipped 1 line(s) that do not parse.";
    private const string RuleSkip = "pool.jsonl: skipped 1 record(s) that are not readable.";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-pool-").FullName;
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggers;
    private readonly PairPool _pool;

    /// <summary>Initializes a new instance of the <see cref="PairPoolTests"/> class.</summary>
    public PairPoolTests()
    {
        this._loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));
        this._pool = new PairPool(new StateRootPaths(this._stateRoot), this._loggers.CreateLogger<PairPool>());
    }

    /// <summary>Readable records whose clips exist are candidates, in pool order.</summary>
    [Fact]
    public async Task Read_ReadableRecordsWithClips_AreCandidatesAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 20), (9000003, 1)]);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal(PoolStatus.Readable, read.Status);
        Assert.Equal([9000001L, 9000002L, 9000003L], read.Candidates.Select(p => p.PairId));
    }

    /// <summary>
    /// A line that breaks one readability rule is skipped and counted in one log line, the others stay candidates, and no log line
    /// holds the record's text.
    /// </summary>
    /// <param name="rule">The broken rule.</param>
    /// <param name="message">The log line that counts the skip.</param>
    [Theory]
    [InlineData("not json", ParseSkip)]
    [InlineData("no field", ParseSkip)]
    [InlineData("empty ja", RuleSkip)]
    [InlineData("empty en", RuleSkip)]
    [InlineData("ja_length 0", RuleSkip)]
    [InlineData("seconds 0", RuleSkip)]
    [InlineData("audio_key upper case", RuleSkip)]
    [InlineData("repeated pair_id", RuleSkip)]
    public async Task Read_LineBreaksARule_IsSkippedAndCountedAsync(string rule, string message)
    {
        // Arrange
        IReadOnlyList<PairRecord> good = await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 6)]);
        PairRecord bad = PairPoolSeed.Record(9000003, 7, good[1].AudioKey, 2);
        string line = rule switch
        {
            "not json" => "{\"pair_id\":9000003,",
            "no field" => WithoutField(bad, "en"),
            "empty ja" => Line(bad with { Ja = string.Empty }),
            "empty en" => Line(bad with { En = string.Empty }),
            "ja_length 0" => Line(bad with { JaLength = 0 }),
            "seconds 0" => Line(bad with { Seconds = 0 }),
            "audio_key upper case" => Line(bad with { AudioKey = good[1].AudioKey.ToUpperInvariant() }),
            _ => Line(bad with { PairId = 9000001, En = "Placeholder sentence repeated." }),
        };
        await PairPoolSeed.WritePoolAsync(this._stateRoot, [Line(good[0]), line, Line(good[1])]);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal(PoolStatus.Readable, read.Status);
        Assert.Equal([9000001L, 9000002L], read.Candidates.Select(p => p.PairId));
        Assert.Contains(message, this._logs.Messages);
        Assert.DoesNotContain(this._logs.Messages, m => m.Contains("Placeholder", StringComparison.Ordinal) || m.Contains('ア', StringComparison.Ordinal));
    }

    /// <summary>Unreadable record: a record without <c>en</c> is no candidate, and the other records still are.</summary>
    [Fact]
    public async Task Read_RecordWithoutEnglish_IsNoCandidateAndOthersAreAsync()
    {
        // Arrange
        IReadOnlyList<PairRecord> good = await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 6)]);
        await PairPoolSeed.WritePoolAsync(this._stateRoot, [Line(good[0]), WithoutField(PairPoolSeed.Record(9000003, 7, good[0].AudioKey, 2), "en"), Line(good[1])]);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal([9000001L, 9000002L], read.Candidates.Select(p => p.PairId));
    }

    /// <summary>Over length 20: a readable record with 21 Japanese code points is no candidate.</summary>
    [Fact]
    public async Task Read_JapaneseLength21_IsNoCandidateAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 20), (9000002, 21)]);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal(PoolStatus.Readable, read.Status);
        Assert.Equal([9000001L], read.Candidates.Select(p => p.PairId));
    }

    /// <summary>No clip: a record whose clip is missing is no candidate; the count is logged.</summary>
    [Fact]
    public async Task Read_ClipMissing_IsNoCandidateAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 6)], withoutClip: 9000002);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal([9000001L], read.Candidates.Select(p => p.PairId));
        Assert.Contains("pool.jsonl: 1 record(s) without a valid clip.", this._logs.Messages);
    }

    /// <summary>A record whose clip has a RIFF size that does not match its file length is no candidate; the count is logged.</summary>
    [Fact]
    public async Task Read_ClipWithWrongRiffSize_IsNoCandidateAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5), (9000002, 6), (9000003, 7)], wrongRiffSize: 9000001);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal([9000002L, 9000003L], read.Candidates.Select(p => p.PairId));
        Assert.Contains("pool.jsonl: 1 record(s) without a valid clip.", this._logs.Messages);
    }

    /// <summary>No pool file gives <c>Missing</c> and no candidate.</summary>
    [Fact]
    public void Read_NoFile_IsMissing()
    {
        // Arrange
        PairPool pool = this._pool;

        // Act
        PoolRead read = pool.Read();

        // Assert
        Assert.Equal((PoolStatus.Missing, 0), (read.Status, read.Candidates.Count));
    }

    /// <summary>A pool file that cannot be opened gives <c>ReadError</c> and no candidate.</summary>
    [Fact]
    public async Task Read_FileLocked_IsReadErrorAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        using FileStream locked = new(new StateRootPaths(this._stateRoot).PairPool, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal((PoolStatus.ReadError, 0), (read.Status, read.Candidates.Count));
    }

    /// <summary>A pool file that cannot be opened gives no English sentence and does not throw.</summary>
    [Fact]
    public async Task EnglishOf_FileLocked_GivesNoEntryAsync()
    {
        // Arrange
        await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]);
        using FileStream locked = new(new StateRootPaths(this._stateRoot).PairPool, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        IReadOnlyDictionary<long, string> english = this._pool.EnglishOf(new HashSet<long> { 9000001 });

        // Assert
        Assert.Empty(english);
    }

    /// <summary>The look at the clips of the candidates is no use of them, so their write times stay.</summary>
    [Fact]
    public async Task Read_CandidateWithClip_KeepsWriteTimeOfTheClipAsync()
    {
        // Arrange
        string clip = new StateRootPaths(this._stateRoot).AudioFile((await PairPoolSeed.WriteAsync(this._stateRoot, [(9000001, 5)]))[0].AudioKey);
        DateTime before = new(2026, 11, 15, 22, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(clip, before);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Single(read.Candidates);
        Assert.Equal(before, File.GetLastWriteTimeUtc(clip));
    }

    /// <summary>A pool file of which no line is readable, or an empty one, gives <c>NoReadableLine</c>.</summary>
    /// <param name="lines">The lines of the pool file.</param>
    [Theory]
    [InlineData("{\"pair_id\":9000001,", "not a record")]
    [InlineData]
    public async Task Read_NoReadableLine_IsNoReadableLineAsync(params string[] lines)
    {
        // Arrange
        await PairPoolSeed.WritePoolAsync(this._stateRoot, lines);

        // Act
        PoolRead read = this._pool.Read();

        // Assert
        Assert.Equal((PoolStatus.NoReadableLine, 0), (read.Status, read.Candidates.Count));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    private static string Line(PairRecord record) => JsonSerializer.Serialize(record, RecordJson.Options);

    private static string WithoutField(PairRecord record, string field)
    {
        JsonObject json = JsonNode.Parse(Line(record))!.AsObject();
        json.Remove(field);
        return json.ToJsonString();
    }
}
