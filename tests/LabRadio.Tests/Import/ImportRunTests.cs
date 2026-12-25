// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the import run: stored clips, failed clips, clip names, the write scope, the write rules and the exit codes.</summary>
public sealed class ImportRunTests
{
    private const string Robots = "/robots.txt";
    private const string Clip1 = "/audio/download/9200001";
    private const string Exports = "import/exports/";
    private const string FetchState = "import/fetch/127.0.0.1.json";
    private const int StoppedExitCode = 69;
    private const int ConfigExitCode = 78;
    private const int InterruptedExitCode = 130;

    /// <summary>A second run requests no clip whose source is stored, and requests only the new pair.</summary>
    [Fact]
    public async Task Run_SecondRun_RequestsOnlyNewPairsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        int before = rig.Server.Requests.Count;
        await AddPairAsync(rig);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Robots, "/audio/download/9200014"], rig.Server.Requests.Skip(before).Select(r => r.Path));
        Assert.Equal(8, rig.Pool().Count);
    }

    /// <summary>A clip that fails with 404 is left out of the pool, logged, and requested by the next run.</summary>
    [Fact]
    public async Task Run_FailedClip_IsLeftOutAndRequestedByTheNextRunAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(404));
        ImportResult first = await rig.RunAsync();
        int before = rig.Server.Requests.Count;

        // Act
        await rig.RunAsync();

        // Assert
        JsonElement clip = first.Clip(9200001);
        Assert.Equal("failed", clip.GetProperty("result").GetString());
        Assert.Equal("http_status", clip.GetProperty("reason").GetString());
        Assert.Equal(404, clip.GetProperty("http_status").GetInt32());
        Assert.Equal(0, first.ExitCode);
        Assert.Equal([Robots, Clip1], rig.Server.Requests.Skip(before).Select(r => r.Path));
        Assert.Contains(rig.Pool(), r => r.PairId == 9000001);
    }

    /// <summary>Each stored clip's name equals the SHA-256 of its WAV bytes and the record's audio key.</summary>
    [Fact]
    public async Task Run_StoredClips_AreNamedByTheSha256OfTheirWavAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<PairRecord> pool = rig.Pool();
        Assert.Equal(7, pool.Count);
        Assert.Equal(7, pool.Select(r => r.AudioKey).Distinct().Count());
        foreach (PairRecord record in pool)
        {
            byte[] wav = await File.ReadAllBytesAsync(rig.Under("audio/" + record.AudioKey + ".wav"), TestContext.Current.CancellationToken);
            Assert.Equal(record.AudioKey, Convert.ToHexStringLower(SHA256.HashData(wav)));
        }
    }

    /// <summary>A full run writes no file outside the import state root: its parent folder holds only the state root.</summary>
    [Fact]
    public async Task Run_FullRun_WritesNothingOutsideTheStateRootAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([rig.StateRoot], Directory.GetFileSystemEntries(rig.Parent));
        Assert.True(File.Exists(rig.Under("pairs/pool.jsonl")));
    }

    /// <summary>The pool is rewritten whole after each stored clip: before each clip's decode it holds every clip stored before, and no temporary file is left.</summary>
    [Fact]
    public async Task Run_EachStoredClip_RewritesThePoolWholeAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        List<int> seen = [];
        rig.Runner.BeforeRun = arguments =>
        {
            if (!arguments.Contains("-af") && arguments is not ["-version"])
            {
                seen.Add(File.Exists(rig.PoolPath) ? File.ReadAllLines(rig.PoolPath).Length : -1);
            }
        };

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], seen);
        Assert.Equal(7, rig.Pool().Count);
        Assert.False(File.Exists(rig.PoolPath + ".tmp"));
    }

    /// <summary>A checked clip body is stored whole as the source, through a temporary file that is renamed, before FFmpeg reads it.</summary>
    [Fact]
    public async Task Run_CheckedBody_IsStoredAsTheSourceBeforeNormalisationAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        byte[]? stored = null;
        bool? tempLeft = null;
        rig.Runner.BeforeRun = arguments =>
        {
            if (stored is null && !arguments.Contains("-af") && arguments is not ["-version"])
            {
                stored = File.ReadAllBytes(rig.Under("import/sources/9200001"));
                tempLeft = File.Exists(rig.Under("import/work/9200001.part")) || File.Exists(rig.Under("import/sources/9200001.tmp"));
            }
        };

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal(ClipAnswer.Clip().Body, stored);
        Assert.False(tempLeft);
        Assert.Equal(rig.Under("import/sources/9200001"), rig.Runner.Calls[1].Arguments[10]);
    }

    /// <summary>A WAV enters <c>audio/</c> only after its after-measure passes: a dropped clip leaves no WAV, and its source is kept.</summary>
    [Fact]
    public async Task Run_DroppedClip_LeavesNoWavAndKeepsTheSourceAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200002, new ClipScript(After: ClipScript.Measure(-23.0, 0.5)));

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<PairRecord> pool = rig.Pool();
        Assert.Equal(6, pool.Count);
        Assert.Equal(pool.Select(r => r.AudioKey + ".wav").Order(StringComparer.Ordinal), Directory.EnumerateFiles(rig.Under("audio")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(rig.Under("import/sources/9200002")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(rig.Under("import/work")));
    }

    /// <summary>A stored source without its WAV is normalised again with 0 requests for it and no crawl-delay wait on the fake clock.</summary>
    [Fact]
    public async Task Run_StoredSourceWithoutWav_IsNormalisedAgainWithoutARequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();
        PairRecord first = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        File.Delete(rig.Under("audio/" + first.AudioKey + ".wav"));
        int before = rig.Server.Requests.Count;
        DateTimeOffset runStart = rig.Time.GetUtcNow();
        DateTimeOffset? decodedAt = null;
        rig.Runner.BeforeRun = arguments =>
        {
            if (arguments.Contains(rig.Under("import/sources/9200001")))
            {
                decodedAt = rig.Time.GetUtcNow();
            }
        };

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal([Robots], rig.Server.Requests.Skip(before).Select(r => r.Path));
        Assert.Equal(runStart, decodedAt);
        Assert.Equal(first.AudioKey, Assert.Single(rig.Pool(), r => r.PairId == 9000001).AudioKey);
        Assert.Equal("stored", result.Clip(9200001).GetProperty("result").GetString());
    }

    /// <summary>At the start of a run, before the fetch state is read, <c>*.tmp</c> and <c>*.part</c> files are deleted and <c>import/work/</c> is emptied.</summary>
    [Fact]
    public async Task Run_Start_DeletesTemporaryFilesAndEmptiesWorkAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string[] planted = [rig.Under("pairs/pool.jsonl.tmp"), rig.Under("import/work/9200001.part"), rig.Under("import/work/decoded.wav"), rig.Under("audio/9200002.part")];
        foreach (string file in planted)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, "leftover", TestContext.Current.CancellationToken);
        }

        await WriteStopAsync(rig);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(StoppedExitCode, result.ExitCode);
        Assert.All(planted, file => Assert.False(File.Exists(file), file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(rig.Under("import/work")));
    }

    /// <summary>A run with failed clips ends with exit 0 and logs them.</summary>
    [Fact]
    public async Task Run_FailedClips_ExitsZeroAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(500));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1, Assert.Single(result.Events("run_ended")).GetProperty("failed").GetInt32());
    }

    /// <summary>A stop stored in the fetch state ends the run with exit 69 before any request.</summary>
    [Fact]
    public async Task Run_StoredStop_Exits69BeforeAnyRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStopAsync(rig);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(StoppedExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>A fetch state file cut off in the middle ends the run with exit 78 before any request.</summary>
    [Fact]
    public async Task Run_UnreadableFetchState_Exits78BeforeAnyRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Under(FetchState))!);
        await File.WriteAllTextAsync(rig.Under(FetchState), """{"host":"127.0.0.1","stop_reason":null,"next_req""", TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>A failing <c>ffmpeg -version</c> ends the run with exit 78 before any request.</summary>
    [Fact]
    public async Task Run_FfmpegDoesNotRun_Exits78BeforeAnyRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.VersionExitCode = 1;

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>Cancellation (Ctrl+C) during a clip ends the run after the pool write of the last finished clip, with exit 130 and the stop reason <c>interrupted</c>.</summary>
    [Fact]
    public async Task Run_Cancelled_EndsAfterTheLastPoolWriteWithExit130Async()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        rig.Runner.BeforeRun = arguments =>
        {
            if (arguments.Contains(rig.Under("import/sources/9200002")))
            {
                interrupt.Cancel();
            }
        };

        // Act
        ImportResult result = await rig.RunWithInterruptAsync(interrupt.Token);

        // Assert
        Assert.Equal(InterruptedExitCode, result.ExitCode);
        Assert.Equal("interrupted", Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
        Assert.Equal(9000001, Assert.Single(rig.Pool()).PairId);
    }

    /// <summary>Cancellation (Ctrl+C) during <c>ffmpeg -version</c> ends the run with exit 130, before any request and any import log record.</summary>
    [Fact]
    public async Task Run_CancelledDuringTheVersionProbe_Exits130Async()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        rig.Runner.BeforeRun = arguments =>
        {
            if (arguments is ["-version"])
            {
                interrupt.Cancel();
            }
        };

        // Act
        ImportResult result = await rig.RunWithInterruptAsync(interrupt.Token);

        // Assert
        Assert.Equal(InterruptedExitCode, result.ExitCode);
        Assert.Empty(result.Log);
        Assert.Empty(rig.Server.Requests);
    }

    private static async Task WriteStopAsync(ImportRig rig)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Under(FetchState))!);
        await File.WriteAllTextAsync(
            rig.Under(FetchState),
            """{"host":"127.0.0.1","stop_reason":"http_403","next_request_at":"2026-12-18T10:00:00+00:00","backoff_until":null,"backoff":0}""",
            TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private static async Task AddPairAsync(ImportRig rig)
    {
        CancellationToken cancel = TestContext.Current.CancellationToken;
        await File.AppendAllTextAsync(rig.Under(Exports + "jpn_sentences.tsv"), "9000014\tjpn\tえお\r\n", cancel).ConfigureAwait(true);
        await File.AppendAllTextAsync(rig.Under(Exports + "eng_sentences.tsv"), "9100014\teng\tPlaceholder sentence 14.\n", cancel).ConfigureAwait(true);
        await File.AppendAllTextAsync(rig.Under(Exports + "jpn-eng_links.tsv"), "9000014\t9100014\n", cancel).ConfigureAwait(true);
        await File.AppendAllTextAsync(rig.Under(Exports + "sentences_with_audio.csv"), "9000014\t9200014\t<contributor>\tCC BY 4.0\t\n", cancel).ConfigureAwait(true);
    }
}
