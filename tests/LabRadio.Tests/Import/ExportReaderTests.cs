// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import.Exports;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the export reader: UTF-8 with a byte order mark, both line ends, skipped lines counted per file, required files.</summary>
public sealed class ExportReaderTests : IDisposable
{
    private const string JapaneseFile = "jpn_sentences.tsv";
    private const string EnglishFile = "eng_sentences.tsv";
    private const string LinksFile = "jpn-eng_links.tsv";
    private const string AudioFile = "sentences_with_audio.csv";
    private const string Cc0File = "sentences_CC0.csv";
    private const int ConfigExitCode = 78;
    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-exports-").FullName;

    /// <summary>Initializes a new instance of the <see cref="ExportReaderTests"/> class with a copy of the fixtures.</summary>
    public ExportReaderTests()
    {
        foreach (string file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tatoeba")))
        {
            File.Copy(file, Path.Combine(this._folder, Path.GetFileName(file)));
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>The first line of a file with a byte order mark and CRLF line ends is read with its id and its text, without the mark or a carriage return.</summary>
    [Fact]
    public void Read_ByteOrderMarkAndCrlf_ReadsFirstLineWhole()
    {
        // Arrange
        string folder = this._folder;

        // Act
        ExportRows rows = ExportReader.Read(folder);

        // Assert
        Assert.Equal("あいう", rows.Japanese[9000001]);
        Assert.Equal("Placeholder sentence 1.", rows.English[9100001]);
        Assert.Equal(13, rows.Japanese.Count);
        Assert.Equal(12, rows.English.Count);
    }

    /// <summary>A line with the wrong column count, and a sentence line with an empty text, is skipped and counted per file.</summary>
    [Fact]
    public void Read_MalformedLines_AreSkippedAndCountedPerFile()
    {
        // Arrange
        string folder = this._folder;

        // Act
        ExportRows rows = ExportReader.Read(folder);

        // Assert
        Dictionary<string, int> expected = new() { [JapaneseFile] = 2, [EnglishFile] = 1, [LinksFile] = 1, [AudioFile] = 1, [Cc0File] = 1 };
        Assert.Equal(expected.OrderBy(e => e.Key, StringComparer.Ordinal), rows.LinesSkipped.OrderBy(e => e.Key, StringComparer.Ordinal));
        Assert.False(rows.Japanese.ContainsKey(9000098));
        Assert.False(rows.Japanese.ContainsKey(9000099));
        Assert.Equal(12, rows.Links.Count);
        Assert.Equal(14, rows.Audio.Count);
        Assert.Equal([9000011, 9000012, 9100011], rows.Cc0!.Order());
    }

    /// <summary>An absent CC0 file is valid: the rows have no CC0 set.</summary>
    [Fact]
    public void Read_NoCc0File_IsValidWithNoCc0Set()
    {
        // Arrange
        File.Delete(Path.Combine(this._folder, Cc0File));

        // Act
        ExportRows rows = ExportReader.Read(this._folder);

        // Assert
        Assert.Null(rows.Cc0);
        Assert.Equal(13, rows.Japanese.Count);
    }

    /// <summary>A required export that is missing stops the import with exit 78 before the first request.</summary>
    /// <param name="file">The missing file.</param>
    [Theory]
    [InlineData(JapaneseFile)]
    [InlineData(EnglishFile)]
    [InlineData(LinksFile)]
    [InlineData(AudioFile)]
    public async Task Run_RequiredExportMissing_Exits78BeforeAnyRequestAsync(string file)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        File.Delete(rig.Under("import/exports/" + file));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Contains(result.Messages, m => m.Contains(file, StringComparison.Ordinal));
    }

    /// <summary>An export of which every line is skipped (a format change) stops the import with exit 78 before the first request.</summary>
    /// <param name="file">The file whose lines all have the wrong column count.</param>
    [Theory]
    [InlineData(JapaneseFile)]
    [InlineData(AudioFile)]
    [InlineData(Cc0File)]
    public async Task Run_EveryLineSkipped_Exits78BeforeAnyRequestAsync(string file)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await File.WriteAllTextAsync(rig.Under("import/exports/" + file), "9000001,jpn,placeholder\n9000002,jpn,placeholder\n", TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Contains(result.Messages, m => m.Contains(file, StringComparison.Ordinal));
    }
}
