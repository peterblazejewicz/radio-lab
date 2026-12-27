// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Contracts;

/// <summary>Round-trip tests of a pool line. The ids are invented and the texts are placeholders; the expected JSON is a literal.</summary>
public sealed class PairRecordTests
{
    private const string Ja = "invented Japanese placeholder";
    private const string En = "invented English placeholder";
    private const string AudioKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string SourceUrl = "https://tatoeba.example/en/sentences/show/9000001";
    private const string Credit = "Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR";
    private const string TextLicence = "CC BY 2.0 FR";
    private const string AudioLicence = "CC BY 4.0";
    private const string PoolLine = $$"""{"pair_id":9000001,"ja":"{{Ja}}","en":"{{En}}","en_id":9100001,"audio_id":9200001,"audio_key":"{{AudioKey}}","seconds":2.16,"ja_length":11,"source_url":"{{SourceUrl}}","credit":"{{Credit}}","text_licence":"{{TextLicence}}","audio_licence":"{{AudioLicence}}","loudness_lufs":-16,"true_peak_dbtp":-2.3}""";

    private const string Parts = """[{"text":"first","reading":"reading placeholder"},{"text":" second"}]""";

    /// <summary>A pool line round-trips with every field, and the strict reader reads it.</summary>
    [Fact]
    public void PairRecord_PoolLine_RoundTripsWithEveryField()
    {
        // Arrange
        PairRecord record = JsonSerializer.Deserialize<PairRecord>(PoolLine, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal(PoolLine, json);
        Assert.Equal(9000001, record.PairId);
        Assert.Equal(Ja, record.Ja);
        Assert.Equal(En, record.En);
        Assert.Equal(9100001, record.EnId);
        Assert.Equal(9200001, record.AudioId);
        Assert.Equal(AudioKey, record.AudioKey);
        Assert.Equal(2.16, record.Seconds);
        Assert.Equal(11, record.JaLength);
        Assert.Equal(SourceUrl, record.SourceUrl);
        Assert.Equal(Credit, record.Credit);
        Assert.Equal(TextLicence, record.TextLicence);
        Assert.Equal(AudioLicence, record.AudioLicence);
        Assert.Equal(-16, record.LoudnessLufs);
        Assert.Equal(-2.3, record.TruePeakDbtp);
    }

    /// <summary>A pool line without one required field does not read through the strict reader.</summary>
    /// <param name="field">The field left out.</param>
    [Theory]
    [InlineData("pair_id")]
    [InlineData("ja")]
    [InlineData("en")]
    [InlineData("en_id")]
    [InlineData("audio_id")]
    [InlineData("audio_key")]
    [InlineData("seconds")]
    [InlineData("ja_length")]
    [InlineData("source_url")]
    [InlineData("credit")]
    [InlineData("text_licence")]
    [InlineData("audio_licence")]
    [InlineData("loudness_lufs")]
    [InlineData("true_peak_dbtp")]
    public void PairRecord_LineWithoutField_ThrowsJsonException(string field)
    {
        // Arrange
        JsonObject line = JsonNode.Parse(PoolLine)!.AsObject();
        line.Remove(field);
        string json = line.ToJsonString();

        // Act & Assert
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PairRecord>(json, StateJson.Options));
    }

    /// <summary>The readings are the last field of a pool line, and a part without a reading has no <c>reading</c> field.</summary>
    [Fact]
    public void PairRecord_PoolLineWithReadings_RoundTripsWithReadingsLast()
    {
        // Arrange
        string line = $$"""{{PoolLine[..^1]}},"readings":{{Parts}}}""";
        PairRecord record = JsonSerializer.Deserialize<PairRecord>(line, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal(line, json);
        Assert.Equal([new ReadingPart("first", "reading placeholder"), new ReadingPart(" second")], record.Readings);
    }

    /// <summary>The texts of the parts, put together in order, are the sentence that they stand for.</summary>
    [Fact]
    public void ReadingPart_TextOf_JoinsTheTextsInOrder()
    {
        // Arrange
        ReadingPart[] parts = [new("first", "reading placeholder"), new(" second")];

        // Act
        string text = ReadingPart.TextOf(parts);

        // Assert
        Assert.Equal("first second", text);
    }
}
