// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the refresh of the pool by a later run: keep, refresh, add and remove.</summary>
public sealed class PoolStoreTests
{
    private const string Robots = "/robots.txt";
    private const string Exports = "import/exports/";

    /// <summary>Parts that join to the sentence of the first fixture pair; the reading is a placeholder.</summary>
    private static readonly ReadingPart[] s_readings = [new("あ", "reading placeholder"), new("いう")];

    /// <summary>A stored pair whose recording licence is CC BY-ND 4.0 in newer exports leaves the pool.</summary>
    [Fact]
    public async Task Run_LicenceNoLongerAllowed_RemovesThePairAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        string audio = rig.Under(Exports + "sentences_with_audio.csv");
        string text = await File.ReadAllTextAsync(audio, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            audio,
            text.Replace("9000001\t9200001\t<contributor>\tCC BY 4.0", "9000001\t9200001\t<contributor>\tCC BY-ND 4.0", StringComparison.Ordinal),
            TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.DoesNotContain(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal(6, rig.Pool().Count);
        Assert.Equal(1, Assert.Single(result.Events("run_ended")).GetProperty("removed").GetInt32());
        Assert.Equal(6, Assert.Single(result.Events("run_ended")).GetProperty("kept").GetInt32());
    }

    /// <summary>
    /// A stored pair that the join now gives another audio id leaves the pool and its new recording is fetched, so the credit never
    /// names the new recording's contributor for the old WAV.
    /// </summary>
    [Fact]
    public async Task Run_AudioIdChanged_ReplacesTheRecordAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        PairRecord before = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        int requests = rig.Server.Requests.Count;
        string audio = rig.Under(Exports + "sentences_with_audio.csv");
        string text = await File.ReadAllTextAsync(audio, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(audio, text.Replace("9000001\t9200001\t<contributor>\t", "9000001\t9200097\t<other contributor>\t", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        PairRecord after = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal(9200097, after.AudioId);
        Assert.NotEqual(before.AudioKey, after.AudioKey);
        Assert.Contains("; audio: <other contributor>, CC BY 4.0, loudness-normalised;", after.Credit, StringComparison.Ordinal);
        Assert.DoesNotContain("<other contributor>", before.Credit, StringComparison.Ordinal);
        Assert.Equal([Robots, "/audio/download/9200097"], rig.Server.Requests.Skip(requests).Select(r => r.Path));
        Assert.Equal(1, Assert.Single(result.Events("run_ended")).GetProperty("removed").GetInt32());
    }

    /// <summary>
    /// A later run keeps a stored pair that still passes the join and whose WAV exists, with no request for it, refreshes its text,
    /// licence and credit fields from the exports, and adds a new pair.
    /// </summary>
    [Fact]
    public async Task Run_LaterRun_KeepsRefreshesAndAddsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        PairRecord before = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        int requests = rig.Server.Requests.Count;
        CancellationToken cancel = TestContext.Current.CancellationToken;
        string english = rig.Under(Exports + "eng_sentences.tsv");
        await File.WriteAllTextAsync(english, (await File.ReadAllTextAsync(english, cancel)).Replace("Placeholder sentence 1.", "Placeholder sentence 1 refreshed.", StringComparison.Ordinal), cancel);
        await File.AppendAllTextAsync(rig.Under(Exports + "sentences_CC0.csv"), "9000001\tjpn\tあいう\t2026-01-02 00:00:00\n9100001\teng\tPlaceholder sentence 1 refreshed.\t2026-01-02 00:00:00\n", cancel);
        await File.AppendAllTextAsync(rig.Under(Exports + "jpn_sentences.tsv"), "9000014\tjpn\tえお\r\n", cancel);
        await File.AppendAllTextAsync(english, "9100014\teng\tPlaceholder sentence 14.\n", cancel);
        await File.AppendAllTextAsync(rig.Under(Exports + "jpn-eng_links.tsv"), "9000014\t9100014\n", cancel);
        await File.AppendAllTextAsync(rig.Under(Exports + "sentences_with_audio.csv"), "9000014\t9200014\t<contributor>\tCC BY 4.0\t\n", cancel);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        PairRecord after = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal("Placeholder sentence 1 refreshed.", after.En);
        Assert.Equal("CC0 1.0", after.TextLicence);
        Assert.EndsWith("; text: CC0 1.0", after.Credit, StringComparison.Ordinal);
        Assert.Equal(before.AudioKey, after.AudioKey);
        Assert.Equal(before.LoudnessLufs, after.LoudnessLufs);
        Assert.Contains(rig.Pool(), r => r.PairId == 9000014);
        Assert.Equal([Robots, "/audio/download/9200014"], rig.Server.Requests.Skip(requests).Select(r => r.Path));
        Assert.Equal(1, Assert.Single(result.Events("run_ended")).GetProperty("added").GetInt32());
        Assert.Equal(7, Assert.Single(result.Events("run_ended")).GetProperty("kept").GetInt32());
    }

    /// <summary>
    /// A later run keeps the readings of a pair with an equal sentence, while its English is refreshed; a pair without readings
    /// still has none.
    /// </summary>
    [Fact]
    public async Task Run_EqualSentence_KeepsTheReadingsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        await AddReadingsAsync(rig);
        await ReplaceAsync(rig, "eng_sentences.tsv", "Placeholder sentence 1.", "Placeholder sentence 1 refreshed.");

        // Act
        await rig.RunAsync();

        // Assert
        PairRecord after = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal("Placeholder sentence 1 refreshed.", after.En);
        Assert.Equal(s_readings, after.Readings);
        Assert.All(rig.Pool().Where(r => r.PairId != 9000001), r => Assert.Null(r.Readings));
    }

    /// <summary>A pair with an equal sentence and another recording, stored in the same run, keeps its readings.</summary>
    [Fact]
    public async Task Run_EqualSentenceWithAnotherRecording_KeepsTheReadingsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        await AddReadingsAsync(rig);
        await ReplaceAsync(rig, "sentences_with_audio.csv", "9000001\t9200001\t", "9000001\t9200097\t");

        // Act
        await rig.RunAsync();

        // Assert
        PairRecord after = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal(9200097, after.AudioId);
        Assert.Equal(s_readings, after.Readings);
    }

    /// <summary>A pair whose sentence changed stays in the pool with the new sentence and loses its readings.</summary>
    [Fact]
    public async Task Run_SentenceChanged_DropsTheReadingsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        await AddReadingsAsync(rig);
        await ReplaceAsync(rig, "jpn_sentences.tsv", "9000001\tjpn\tあいう", "9000001\tjpn\tあいえ");

        // Act
        await rig.RunAsync();

        // Assert
        PairRecord after = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal("あいえ", after.Ja);
        Assert.Null(after.Readings);
    }

    private static Task AddReadingsAsync(ImportRig rig) =>
        JsonLines.WriteAllAsync(rig.PoolPath, rig.Pool().Select(r => r.PairId == 9000001 ? r with { Readings = s_readings } : r), TestContext.Current.CancellationToken);

    private static async Task ReplaceAsync(ImportRig rig, string export, string old, string text)
    {
        string path = rig.Under(Exports + export);
        string content = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(path, content.Replace(old, text, StringComparison.Ordinal), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
