// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNetG2P;
using LabRadio.Contracts;
using LabRadio.Pairs.Import.Readings;
using LabRadio.Shared.Processes;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>
/// The readings command on a small pool, with a fake analyser and a fake model: the settings, the pool, the log and the notice that it
/// writes, what a later run does again, and the exit codes.
/// </summary>
public sealed class ReadingsRunTests
{
    private const string StateRootKey = "LabRadio:Import:StateRoot";
    private const string ClipHostKey = "LabRadio:Import:ClipHost";
    private const string DictionaryPathKey = "LabRadio:Readings:DictionaryPath";
    private const string JudgeUrlKey = "LabRadio:Readings:JudgeUrl";
    private const string JudgeModelKey = "LabRadio:Readings:JudgeModel";
    private const string JudgeTimeoutKey = "LabRadio:Readings:JudgeTimeout";

    private const int ModelServerExitCode = 75;
    private const int ConfigExitCode = 78;
    private const int InterruptedExitCode = 130;

    private const string Log = "import/import-log.jsonl";
    private const string Notice = "pairs/readings-notice.txt";

    private const string Dog = "犬がいる。";
    private const string House = "家で休む。";
    private const string Water = "水を飲む。";
    private const string Hour = "3時だ。";
    private const string KanaOnly = "はい。";
    private const string EveryReason = "家で一日𠮟る飲み水。";

    private const string DogRight = """{"words":[{"word":"犬","reading":"いぬ","verdict":"right","expected":""}],"sentence":"right"}""";
    private const string HouseRight = """{"words":[{"word":"家","reading":"いえ","verdict":"right","expected":""},{"word":"休む","reading":"やすむ","verdict":"right","expected":""}],"sentence":"right"}""";
    private const string HouseWrong = """{"words":[{"word":"家","reading":"いえ","verdict":"wrong","expected":"うち"},{"word":"休む","reading":"やすむ","verdict":"right","expected":""}],"sentence":"wrong"}""";
    private const string WaterRight = """{"words":[{"word":"水","reading":"みず","verdict":"right","expected":""},{"word":"飲む","reading":"のむ","verdict":"right","expected":""}],"sentence":"right"}""";
    private const string EveryReasonWrong = """{"words":[{"word":"家","reading":"いえ","verdict":"wrong","expected":"うち"}],"sentence":"wrong"}""";
    private const string NoAnswer = "The readings are right.";

    /// <summary>The versions of the rig: the SHA-256 of its <c>sys.dic</c> and of the embedded prompt.</summary>
    private const string Versions = """{"analyser":"1.10.0.0","dictionary":"c36f20b5fcd1372375e8faae14b00c305ea9198e2a659e4a3e3e8c465069345b","rules":1,"prompt":"2776b4280006caedca863cb2fe4b84f16297b0c680be3ab566c21abb8d387074","model":"fake-model"}""";

    private static readonly ReadingPart[] s_dogParts = [new("犬", "いぬ"), new("がいる。")];
    private static readonly ReadingPart[] s_houseParts = [new("家", "いえ"), new("で"), new("休", "やす"), new("む。")];
    private static readonly ReadingPart[] s_waterParts = [new("水", "みず"), new("を"), new("飲", "の"), new("む。")];

    private static readonly JsonSerializerOptions s_readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// A run gives each sentence its parts, changes no other field and no order of the pool, asks the clip server nothing, and puts the
    /// licence text of the dictionary beside the pool. Neither the console nor the log shows a text of a sentence.
    /// </summary>
    [Fact]
    public async Task Run_NewPool_WritesReadingsAndNoticeAndNothingElseAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(House, Dog, KanaOnly);
        IReadOnlyList<PairRecord> before = rig.Pool();
        rig.Judge.Script(ModelStep.Reply(HouseWrong), ModelStep.Reply(DogRight));

        // Act
        ImportResult result = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        IReadOnlyList<PairRecord> after = rig.Pool();
        Assert.Equal([new("家で"), new("休", "やす"), new("む。")], after[0].Readings);
        Assert.Equal(s_dogParts, after[1].Readings);
        Assert.Equal([new("はい。")], after[2].Readings);
        Assert.Equal(before, after.Select(r => r with { Readings = null }));
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(rig.DictionaryPath, "COPYING"), TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(rig.Under(Notice), TestContext.Current.CancellationToken));
        Assert.Empty(rig.Server.Requests);
        Assert.Single(rig.Judge.ModelListRequests);
        Assert.Equal(2, rig.Judge.Requests.Count);
        Assert.Equal(3, result.Log.Count);
        AssertNoSentenceText(result);
    }

    /// <summary>The log record of a sentence names each word without a reading with its place in UTF-16 and its reason, and the versions of the run.</summary>
    [Fact]
    public async Task Run_WordsWithoutAReading_AreLoggedWithTheirReasonsAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(EveryReason, KanaOnly);
        rig.Judge.Script(ModelStep.Reply(EveryReasonWrong));

        // Act
        ImportResult result = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                $$"""{"event":"readings","at":"2026-12-18T10:00:00+00:00","pair_id":9000001,"versions":{{Versions}},"without":[{"start":0,"word":"家","reason":"judged_wrong"},{"start":2,"word":"一日","reason":"held_back"},{"start":4,"word":"\uD842\uDF9Fる","reason":"no_reading"},{"start":7,"word":"飲み水","reason":"not_aligned"}]}""",
                $$"""{"event":"readings","at":"2026-12-18T10:00:00+00:00","pair_id":9000002,"versions":{{Versions}},"without":[]}""",
            ],
            result.Log.Select(Readable));
        Assert.Equal([new(EveryReason)], rig.Pool()[0].Readings);
        AssertNoSentenceText(result);
    }

    /// <summary>
    /// A sentence without a usable answer has no readings, also none of the table or of an earlier run; its record gives every word with a
    /// kanji that one reason. The run ends as a good one, says the count, goes on with the next sentence, and the next run asks again.
    /// </summary>
    [Fact]
    public async Task Run_NotJudged_LeavesNoReadingsAndIsTriedAgainAsync()
    {
        // Arrange
        const string Mixed = "3時に一日休む。";
        using ImportRig rig = await StartAsync(Mixed, Dog);
        await WritePoolAsync(rig, rig.Pool()[0] with { Readings = [new(Mixed)] }, rig.Pool()[1]);
        rig.Judge.Script(ModelStep.Reply(NoAnswer), ModelStep.Reply(NoAnswer), ModelStep.Reply(DogRight));

        // Act
        ImportResult first = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);
        IReadOnlyList<PairRecord> afterFirst = rig.Pool();
        rig.Judge.Script(ModelStep.Reply("""{"words":[{"word":"休む","reading":"やすむ","verdict":"right","expected":""}],"sentence":"right"}"""));
        ImportResult second = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, first.ExitCode);
        Assert.Null(afterFirst[0].Readings);
        Assert.Equal(s_dogParts, afterFirst[1].Readings);
        Assert.Equal(
            """[{"start":1,"word":"時","reason":"not_judged"},{"start":3,"word":"一日","reason":"not_judged"},{"start":5,"word":"休む","reason":"not_judged"}]""",
            Readable(first.Log[0].GetProperty("without")));
        Assert.Contains("not judged 1", first.Console[^1], StringComparison.Ordinal);
        AssertNoSentenceText(first);
        Assert.Equal(0, second.ExitCode);
        Assert.Equal([new("3"), new("時", "じ"), new("に一日"), new("休", "やす"), new("む。")], rig.Pool()[0].Readings);
        Assert.Equal(9000001, Assert.Single(second.Log).GetProperty("pair_id").GetInt64());
        Assert.Contains("not judged 0", second.Console[^1], StringComparison.Ordinal);
        Assert.Equal(4, rig.Judge.Requests.Count);
    }

    /// <summary>A second run with nothing to do asks the model server nothing, not even for its models, and leaves pool and log as they are.</summary>
    [Fact]
    public async Task Run_NothingChanged_MakesNoRequestAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog, House, Hour, KanaOnly);
        rig.Judge.Script(ModelStep.Reply(DogRight), ModelStep.Reply(HouseWrong));
        await rig.RunReadingsAsync(TestContext.Current.CancellationToken);
        byte[] pool = await File.ReadAllBytesAsync(rig.PoolPath, TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Log);
        Assert.Equal(pool, await File.ReadAllBytesAsync(rig.PoolPath, TestContext.Current.CancellationToken));
        Assert.Equal(2, rig.Judge.Requests.Count);
        Assert.Single(rig.Judge.ModelListRequests);
    }

    /// <summary>The records of an import in the same log, also the one of a clip of the same pair, do not count as readings and are not reported.</summary>
    [Fact]
    public async Task Run_LogHasRecordsOfAnImport_JudgesOnceAndReportsNothingAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog);
        ImportResult import = await rig.RunAsync();
        long pairId = import.Events("clip")[0].GetProperty("pair_id").GetInt64();
        await WritePoolAsync(rig, rig.Pool()[0] with { PairId = pairId, Ja = Dog });
        rig.Judge.Script(ModelStep.Reply(DogRight));

        // Act
        ImportResult first = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);
        ImportResult second = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["clip", "request", "run_ended", "run_started"], import.Log.Select(r => r.GetProperty("event").GetString()).Distinct().Where(e => e != "robots").Order(StringComparer.Ordinal));
        Assert.Equal(0, first.ExitCode);
        Assert.Empty(first.Messages);
        Assert.Equal(pairId, Assert.Single(first.Log).GetProperty("pair_id").GetInt64());
        Assert.Equal(s_dogParts, Assert.Single(rig.Pool()).Readings);
        Assert.Equal(0, second.ExitCode);
        Assert.Empty(second.Messages);
        Assert.Empty(second.Log);
        Assert.Single(rig.Judge.Requests);
        Assert.Single(rig.Judge.ModelListRequests);
    }

    /// <summary>A sentence whose last record names another version of one part is judged again, once.</summary>
    /// <param name="name">The part.</param>
    /// <param name="value">Its other version, as JSON.</param>
    [Theory]
    [InlineData("analyser", "\"1.9.0.0\"")]
    [InlineData("dictionary", "\"0000000000000000000000000000000000000000000000000000000000000000\"")]
    [InlineData("rules", "0")]
    [InlineData("prompt", "\"0000000000000000000000000000000000000000000000000000000000000000\"")]
    [InlineData("model", "\"other-model\"")]
    public async Task Run_OtherVersionRecorded_JudgesAgainOnceAsync(string name, string value)
    {
        // Arrange
        using ImportRig rig = await StartAsync(House);
        rig.Judge.Script(ModelStep.Reply(HouseRight), ModelStep.Reply(HouseWrong));
        await rig.RunReadingsAsync(TestContext.Current.CancellationToken);
        JsonNode record = JsonNode.Parse(await File.ReadAllTextAsync(rig.Under(Log), TestContext.Current.CancellationToken))!;
        record["versions"]![name] = JsonNode.Parse(value);
        await File.WriteAllTextAsync(rig.Under(Log), record.ToJsonString() + "\n", TestContext.Current.CancellationToken);

        // Act
        ImportResult second = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);
        ImportResult third = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Versions, Readable(Assert.Single(second.Log).GetProperty("versions")));
        Assert.Equal([new("家で"), new("休", "やす"), new("む。")], rig.Pool()[0].Readings);
        Assert.Empty(third.Log);
        Assert.Equal(2, rig.Judge.Requests.Count);
    }

    /// <summary>Readings that do not join to the sentence are made again, although their record is up to date.</summary>
    [Fact]
    public async Task Run_ReadingsOfAnotherSentence_AreMadeAgainAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog);
        rig.Judge.Script(ModelStep.Reply(DogRight), ModelStep.Reply(DogRight));
        await rig.RunReadingsAsync(TestContext.Current.CancellationToken);
        await WritePoolAsync(rig, rig.Pool()[0] with { Readings = s_waterParts });

        // Act
        await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_dogParts, rig.Pool()[0].Readings);
        Assert.Equal(2, rig.Judge.Requests.Count);
    }

    /// <summary>Sentences with readings of the table only, or with no kanji, are done and logged although no model server is there.</summary>
    [Fact]
    public async Task Run_NoWordForTheModel_NeedsNoServerAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Hour, KanaOnly);
        rig.Settings[JudgeUrlKey] = FakeSpeechServer.ClosedPortUrl().ToString();

        // Act
        ImportResult result = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([new("3"), new("時", "じ"), new("だ。")], rig.Pool()[0].Readings);
        Assert.Equal([new(KanaOnly)], rig.Pool()[1].Readings);
        Assert.Equal([9000001, 9000002], result.Log.Select(r => r.GetProperty("pair_id").GetInt64()));
    }

    /// <summary>
    /// When the log cannot be written after the pool, the readings are already in the pool, and the next run does that sentence again
    /// because it has no record.
    /// </summary>
    [Fact]
    public async Task Run_LogWriteFails_ThePoolAlreadyHasTheReadingsAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog, House);
        rig.Judge.Script(ModelStep.Reply(DogRight), ModelStep.Reply(DogRight), ModelStep.Reply(HouseRight));
        FileInfo log = new(rig.Under(Log));
        await log.Create().DisposeAsync();
        log.IsReadOnly = true;

        // Act
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => rig.RunReadingsAsync(TestContext.Current.CancellationToken));
        log.IsReadOnly = false;
        IReadOnlyList<PairRecord> afterFailure = rig.Pool();
        ImportResult next = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_dogParts, afterFailure[0].Readings);
        Assert.Null(afterFailure[1].Readings);
        Assert.Equal([9000001, 9000002], next.Log.Select(r => r.GetProperty("pair_id").GetInt64()));
    }

    /// <summary>An interrupt loses the sentence in work only; the next run does this one and the rest.</summary>
    [Fact]
    public async Task Run_Interrupted_KeepsTheFinishedSentencesAndGoesOnAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog, House, Water);
        rig.Judge.Script(ModelStep.Reply(DogRight), ModelStep.Hang, ModelStep.Reply(HouseRight), ModelStep.Reply(WaterRight));
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<ImportResult> running = rig.RunReadingsAsync(interrupt.Token);
        await rig.Judge.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        await interrupt.CancelAsync();
        ImportResult first = await running.ConfigureAwait(true);
        IReadOnlyList<PairRecord> afterInterrupt = rig.Pool();
        ImportResult second = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(InterruptedExitCode, first.ExitCode);
        Assert.Equal([s_dogParts, null, null], afterInterrupt.Select(r => r.Readings));
        Assert.Equal(9000001, Assert.Single(first.Log).GetProperty("pair_id").GetInt64());
        Assert.Equal(0, second.ExitCode);
        Assert.Equal([s_dogParts, s_houseParts, s_waterParts], rig.Pool().Select(r => r.Readings));
        Assert.Equal([9000002, 9000003], second.Log.Select(r => r.GetProperty("pair_id").GetInt64()));
        Assert.Equal(4, rig.Judge.Requests.Count);
    }

    /// <summary>An interrupt also ends a run whose sentences need no request, before the next one; the next run does the rest.</summary>
    [Fact]
    public async Task Run_InterruptedWithoutARequest_StopsBeforeTheNextSentenceAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Hour, KanaOnly);
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        rig.ConfigureServices = services => services.AddSingleton<TimeProvider>(new InterruptingClock(interrupt));

        // Act
        ImportResult first = await rig.RunReadingsAsync(interrupt.Token);
        IReadOnlyList<PairRecord> afterInterrupt = rig.Pool();
        rig.ConfigureServices = null;
        ImportResult second = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(InterruptedExitCode, first.ExitCode);
        Assert.Equal(9000001, Assert.Single(first.Log).GetProperty("pair_id").GetInt64());
        Assert.NotNull(afterInterrupt[0].Readings);
        Assert.Null(afterInterrupt[1].Readings);
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(9000002, Assert.Single(second.Log).GetProperty("pair_id").GetInt64());
        Assert.Empty(rig.Judge.ModelListRequests);
    }

    /// <summary>A model name that the server does not report ends the run before a write, in one line that names the key.</summary>
    [Fact]
    public async Task Run_WrongModelName_Exits78AndWritesNothingAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Hour, Dog);
        rig.Settings[JudgeModelKey] = "other-model";

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ConfigExitCode, result.ExitCode);
        string message = Assert.Single(result.Messages);
        Assert.Contains(JudgeModelKey, message, StringComparison.Ordinal);
        Assert.DoesNotContain("other-model", message, StringComparison.Ordinal);
        Assert.Empty(rig.Judge.Requests);
    }

    /// <summary>A model server that is not there at the start ends the run before a write, also when the first sentence does not need it.</summary>
    [Fact]
    public async Task Run_NoServerAtTheStart_Exits75AndWritesNothingAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Hour, Dog);
        rig.Settings[JudgeUrlKey] = FakeSpeechServer.ClosedPortUrl().ToString();

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ModelServerExitCode, result.ExitCode);
        string message = Assert.Single(result.Messages);
        Assert.Contains(JudgeUrlKey, message, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", message, StringComparison.Ordinal);
    }

    /// <summary>A model server that is gone after the first sentence ends the run; that sentence is done, and the later ones keep what they had.</summary>
    [Fact]
    public async Task Run_ServerGoneAfterTheFirstSentence_Exits75AndLeavesTheRestAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog, House, Hour);
        await WritePoolAsync(rig, rig.Pool()[0], rig.Pool()[1] with { Readings = s_houseParts }, rig.Pool()[2]);
        string[] before = await File.ReadAllLinesAsync(rig.PoolPath, TestContext.Current.CancellationToken);
        ImportResult result;

        // Act: the run is held before each of its requests, and the server stops before the third, the one for the second sentence.
        using (FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken))
        {
            server.Script(ModelStep.Reply(DogRight));
            rig.Settings[JudgeUrlKey] = server.BaseUrl.ToString();
            TimerHold hold = rig.Time.HoldNextTimer(ImportRig.RequestTimeout);
            Task<ImportResult> running = Task.Run(() => rig.RunReadingsAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
            for (int request = 0; request < 2; request++)
            {
                await hold.WaitForTimerAsync();
                TimerHold next = rig.Time.HoldNextTimer(ImportRig.RequestTimeout);
                hold.Dispose();
                hold = next;
            }

            await hold.WaitForTimerAsync();
            server.Dispose();
            hold.Dispose();
            result = await running.ConfigureAwait(true);
        }

        // Assert
        Assert.Equal(ModelServerExitCode, result.ExitCode);
        Assert.Equal(s_dogParts, rig.Pool()[0].Readings);
        Assert.Equal(before[1..], (await File.ReadAllLinesAsync(rig.PoolPath, TestContext.Current.CancellationToken))[1..]);
        Assert.Equal(9000001, Assert.Single(result.Log).GetProperty("pair_id").GetInt64());
        AssertNoSentenceText(result);
    }

    /// <summary>A line that does not parse, also one with readings of another form, ends the run before a request or a write, which would delete the line.</summary>
    /// <param name="fault">What replaces the end of the second line.</param>
    [Theory]
    [InlineData("")]
    [InlineData(",\"readings\":\"いぬ\"}")]
    [InlineData(",\"readings\":[null]}")]
    [InlineData(",\"readings\":[{\"reading\":\"いぬ\"}]}")]
    public async Task Run_PoolLineDoesNotParse_Exits78AndWritesNothingAsync(string fault)
    {
        // Arrange
        using ImportRig rig = await StartAsync(House, Dog);
        string pool = await File.ReadAllTextAsync(rig.PoolPath, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(rig.PoolPath, pool.TrimEnd()[..^1] + fault + "\n", TestContext.Current.CancellationToken);

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Contains(result.Messages, m => m.Contains("pool.jsonl", StringComparison.Ordinal));
        Assert.Empty(rig.Judge.ModelListRequests);
        Assert.Empty(rig.Judge.Requests);
    }

    /// <summary>The command reads no other key of the import than its state root.</summary>
    [Fact]
    public async Task Run_NoOtherImportKey_RunsAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(KanaOnly);
        foreach (string key in rig.Settings.Keys.Where(k => k.StartsWith("LabRadio:Import", StringComparison.Ordinal) && k != StateRootKey).ToArray())
        {
            rig.Settings.Remove(key);
        }

        // Act
        ImportResult result = await rig.RunReadingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([StateRootKey, DictionaryPathKey, JudgeUrlKey, JudgeModelKey, JudgeTimeoutKey], rig.Settings.Keys);
    }

    /// <summary>Each key missing ends the command with exit 78 before a write, in one line that names it.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(StateRootKey)]
    [InlineData(DictionaryPathKey)]
    [InlineData(JudgeUrlKey)]
    [InlineData(JudgeModelKey)]
    [InlineData(JudgeTimeoutKey)]
    public async Task Run_KeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog);
        rig.Settings.Remove(key);

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.StartsWith(key + " ", Assert.Single(result.Messages), StringComparison.Ordinal);
    }

    /// <summary>Each invalid value ends the command with exit 78 before a write, in one line that names the key and not the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(StateRootKey, "relative/root")]
    [InlineData(DictionaryPathKey, "relative/dictionary")]
    [InlineData(JudgeUrlKey, "http://judge.example:1234")]
    [InlineData(JudgeUrlKey, "http://localhost:1234/v1")]
    [InlineData(JudgeModelKey, " \t ")]
    [InlineData(JudgeTimeoutKey, "00:00:00.999")]
    [InlineData(JudgeTimeoutKey, "00:02:00.001")]
    public async Task Run_InvalidValue_Exits78AndNamesKeyWithoutValueAsync(string key, string value)
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog);
        rig.Settings[key] = value;

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ConfigExitCode, result.ExitCode);
        string message = Assert.Single(result.Messages);
        Assert.StartsWith(key + " ", message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, message, StringComparison.Ordinal);
    }

    /// <summary>A dictionary folder without one of its files is an invalid value too.</summary>
    /// <param name="file">The missing file.</param>
    [Theory]
    [InlineData("sys.dic")]
    [InlineData("matrix.bin")]
    [InlineData("char.bin")]
    [InlineData("unk.dic")]
    [InlineData("COPYING")]
    public async Task Run_DictionaryFileMissing_Exits78AndNamesKeyAsync(string file)
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog);
        File.Delete(Path.Combine(rig.DictionaryPath, file));

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.StartsWith(DictionaryPathKey + " ", Assert.Single(result.Messages), StringComparison.Ordinal);
    }

    /// <summary>A dictionary that the real analyser cannot read ends the command in the same way.</summary>
    [Fact]
    public async Task Run_DictionaryDoesNotLoad_Exits78AndNamesKeyAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync(Dog);
        rig.ConfigureServices = services => services.Remove(services.Last(s => s.ServiceType == typeof(ITokenizer)));

        // Act & Assert
        ImportResult result = await AssertWritesNothingAsync(rig);
        Assert.Equal(ConfigExitCode, result.ExitCode);
        string message = Assert.Single(result.Messages);
        Assert.StartsWith(DictionaryPathKey + ":", message, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.DictionaryPath, message, StringComparison.Ordinal);
    }

    /// <summary>Both ends of the time range are valid, and each value is read into its setting.</summary>
    /// <param name="value">The value at an end of the range.</param>
    /// <param name="seconds">The seconds that it means.</param>
    [Theory]
    [InlineData("00:00:01", 1)]
    [InlineData("00:02:00", 120)]
    public async Task Populate_ValidValues_ReadsEachSettingAsync(string value, int seconds)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Settings[JudgeUrlKey] = "http://localhost:1234";
        rig.Settings[JudgeTimeoutKey] = value;
        ReadingSettings settings = new();

        // Act
        List<string> failures = settings.Populate(new ConfigurationBuilder().AddInMemoryCollection(rig.Settings).Build());

        // Assert
        Assert.Empty(failures);
        Assert.Equal(rig.StateRoot, settings.StateRoot);
        Assert.Equal(rig.DictionaryPath, settings.DictionaryPath);
        Assert.Equal(new Uri("http://localhost:1234/"), settings.JudgeUrl);
        Assert.Equal("fake-model", settings.JudgeModel);
        Assert.Equal(TimeSpan.FromSeconds(seconds), settings.JudgeTimeout);
    }

    /// <summary>The program itself, without a setting: the argument chooses the command, whose own keys are named.</summary>
    /// <param name="argument">The argument, or null for none.</param>
    /// <param name="named">A key that the output names.</param>
    /// <param name="notNamed">A key of the other command.</param>
    [Theory]
    [InlineData(null, ClipHostKey, JudgeUrlKey)]
    [InlineData("readings", JudgeUrlKey, ClipHostKey)]
    public async Task Program_Argument_ChoosesTheCommandAsync(string? argument, string named, string notNamed)
    {
        // Arrange
        string[] arguments = argument is null ? [] : [argument];

        // Act
        CapturedRun run = await RunProgramAsync(arguments);

        // Assert
        Assert.Equal(ConfigExitCode, run.ExitCode);
        Assert.Contains(named, run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(notNamed, run.Output, StringComparison.Ordinal);
    }

    /// <summary>Any other argument ends the program with a usage line and starts neither command.</summary>
    /// <param name="arguments">The arguments.</param>
    [Theory]
    [InlineData("Readings")]
    [InlineData("--help")]
    [InlineData("readings", "9000001")]
    public async Task Program_UnknownArgument_Exits78WithUsageAsync(params string[] arguments)
    {
        // Arrange & Act
        CapturedRun run = await RunProgramAsync(arguments);

        // Assert
        Assert.Equal(ConfigExitCode, run.ExitCode);
        Assert.StartsWith("Usage: ", run.StandardError, StringComparison.Ordinal);
        Assert.Empty(run.Output);
    }

    /// <summary>A rig whose pool holds these sentences, with the ids from 9000001 on, and whose analyser knows every sentence of this class.</summary>
    private static async Task<ImportRig> StartAsync(params string[] sentences)
    {
        ImportRig rig = await ImportRig.StartAsync().ConfigureAwait(false);
        await WritePoolAsync(rig, [.. sentences.Select((ja, i) => PairPoolSeed.Record(9000001 + i, ja.Length, new string('a', 64), 1.5) with { Ja = ja })]).ConfigureAwait(false);
        FakeToken dog = Noun("犬", "イヌ");
        FakeToken house = Noun("家", "イエ");
        FakeToken rest = new("休む", "ヤスム", "動詞", "自立", "休む");
        FakeToken at = Particle("で", "デ");
        FakeToken end = new("。", "。", "記号", "句点", "。");
        FakeToken three = Number("3", "サン");
        FakeToken hour = Counter("時", "ジ");
        FakeToken one = Number("一", "イチ");
        FakeToken day = Counter("日", "ニチ");
        rig.Analyser.Sentences[Dog] = [dog, Particle("が", "ガ"), new FakeToken("いる", "イル", "動詞", "自立", "いる"), end];
        rig.Analyser.Sentences[House] = [house, at, rest, end];
        rig.Analyser.Sentences[Water] = [Noun("水", "ミズ"), Particle("を", "ヲ"), new FakeToken("飲む", "ノム", "動詞", "自立", "飲む"), end];
        rig.Analyser.Sentences[Hour] = [three, hour, new FakeToken("だ", "ダ", "助動詞", "*", "だ"), end];
        rig.Analyser.Sentences[KanaOnly] = [new FakeToken("はい", "ハイ", "感動詞", "*", "はい"), end];
        rig.Analyser.Sentences[EveryReason] = [house, at, one, day, new FakeToken("𠮟る", "*", "動詞", "自立", "𠮟る"), Noun("飲み水", "ノミミズ"), end];
        rig.Analyser.Sentences["3時に一日休む。"] = [three, hour, Particle("に", "ニ"), one, day, rest, end];
        return rig;
    }

    private static FakeToken Noun(string surface, string reading) => new(surface, reading, "名詞", "一般", surface);

    private static FakeToken Number(string surface, string reading) => new(surface, reading, "名詞", "数", surface);

    private static FakeToken Counter(string surface, string reading) => new(surface, reading, "名詞", "接尾", surface);

    private static FakeToken Particle(string surface, string reading) => new(surface, reading, "助詞", "格助詞", surface);

    private static Task WritePoolAsync(ImportRig rig, params PairRecord[] records) =>
        JsonLines.WriteAllAsync(rig.PoolPath, records, TestContext.Current.CancellationToken);

    /// <summary>Runs the command and checks that it changed no file of the state root and added none.</summary>
    private static async Task<ImportResult> AssertWritesNothingAsync(ImportRig rig)
    {
        Dictionary<string, string> before = Files(rig);
        ImportResult result = await rig.RunReadingsAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.Equal(before, Files(rig));
        AssertNoSentenceText(result);
        return result;
    }

    private static Dictionary<string, string> Files(ImportRig rig) =>
        Directory.EnumerateFiles(rig.StateRoot, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllText);

    /// <summary>No character of a Japanese text is on the console or in a log message.</summary>
    private static void AssertNoSentenceText(ImportResult result) =>
        Assert.All(result.Console.Concat(result.Messages), line => Assert.DoesNotContain(line, c => c >= '\u3000'));

    /// <summary>The JSON of a record with its Japanese as it is; a character outside the basic plane stays an escape.</summary>
    private static string Readable(JsonElement record) => JsonSerializer.Serialize(record, s_readable);

    /// <summary>Runs the built program in a process of its own, with the environment of this process but none of the radio's settings.</summary>
    private static Task<CapturedRun> RunProgramAsync(string[] arguments)
    {
        Dictionary<string, string> environment = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Where(e => !((string)e.Key).StartsWith("LabRadio", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        string program = typeof(ReadingSettings).Assembly.Location;
        return new ProcessRunner().RunCapturedAsync("dotnet", [program, .. arguments], environment, 10000, TestContext.Current.CancellationToken);
    }

    /// <summary>A clock that interrupts the run when it is read, which the run does first for the time of its first record.</summary>
    /// <param name="interrupt">The interrupt of the run.</param>
    private sealed class InterruptingClock(CancellationTokenSource interrupt) : TimeProvider
    {
        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow()
        {
            interrupt.Cancel();
            return ImportRig.Start;
        }
    }
}
