// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Display;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Display;

/// <summary>
/// The state route of the display over a director host that airs a hand-written running order: the content of the entry on air, its
/// readings from the pool, the callers that the route refuses, and the reads of the pool. The sentences are invented.
/// </summary>
public sealed class DisplayStateTests
{
    private const string PairId = "900001";
    private const string Sentence = "青い犬が砂を読む。";
    private const string OtherSentence = "青い犬が砂を読んだ。";
    private const string KanaSentence = "とけいがねむる。";
    private const string English = "The blue dog reads sand.";
    private const string Readings = """[{"text":"青","reading":"あお"},{"text":"い"},{"text":"犬","reading":"いぬ"},{"text":"が"},{"text":"砂","reading":"すな"},{"text":"を"},{"text":"読","reading":"よ"},{"text":"む。"}]""";
    private const string SomeReadings = """[{"text":"青い"},{"text":"犬","reading":"いぬ"},{"text":"が砂を読む。"}]""";
    private const string PartsThatDoNotJoin = """[{"text":"青","reading":"あお"},{"text":"い"},{"text":"犬","reading":"いぬ"},{"text":"が砂を読む"}]""";
    private const string OtherReadings = """[{"text":"青","reading":"あお"},{"text":"い犬が砂を読んだ。"}]""";
    private const string PlainEntry = """{"kind":"pair_japanese","text":null,"japanese":[{"text":"青い犬が砂を読む。"}],"english":null,"credit":"Invented credit line"}""";

    /// <summary>The entries of <see cref="Mixed"/>.</summary>
    private const int NewsItem = 1;
    private const int Link = 2;
    private const int Japanese = 3;
    private const int SpokenEnglish = 4;
    private const int Episode = 6;

    /// <summary>The pause between the two sentences of a pair; no other timer of the host has this due time.</summary>
    private static readonly TimeSpan s_pairPause = TimeSpan.FromSeconds(3);
    private static readonly JsonSerializerOptions s_readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The Japanese entry of a pair: the parts with their readings and the credit with the named change when a reading is given; the
    /// sentence of the running order as one part and the plain credit when the pool has another sentence, no parts, or parts that are not
    /// the sentence.
    /// </summary>
    /// <param name="aired">The sentence of the running order.</param>
    /// <param name="pooled">The sentence of the pool.</param>
    /// <param name="readings">The parts of the pool, or null.</param>
    /// <param name="entry">The expected entry.</param>
    [Theory]
    [InlineData(Sentence, Sentence, Readings, """{"kind":"pair_japanese","text":null,"japanese":[{"text":"青","reading":"あお"},{"text":"い"},{"text":"犬","reading":"いぬ"},{"text":"が"},{"text":"砂","reading":"すな"},{"text":"を"},{"text":"読","reading":"よ"},{"text":"む。"}],"english":null,"credit":"Invented credit line; readings added"}""")]
    [InlineData(KanaSentence, KanaSentence, """[{"text":"とけいがねむる。"}]""", """{"kind":"pair_japanese","text":null,"japanese":[{"text":"とけいがねむる。"}],"english":null,"credit":"Invented credit line"}""")]
    [InlineData(Sentence, Sentence, SomeReadings, """{"kind":"pair_japanese","text":null,"japanese":[{"text":"青い"},{"text":"犬","reading":"いぬ"},{"text":"が砂を読む。"}],"english":null,"credit":"Invented credit line; readings added"}""")]
    [InlineData(Sentence, OtherSentence, OtherReadings, PlainEntry)]
    [InlineData(Sentence, Sentence, null, PlainEntry)]
    [InlineData(Sentence, Sentence, PartsThatDoNotJoin, PlainEntry)]
    public async Task GetDisplay_JapaneseEntry_GivesTheReadingsOfThatSentenceAsync(string aired, string pooled, string? readings, string entry)
    {
        // Arrange
        using Air air = await Air.StartAsync(Mixed(aired), Japanese, root => PoolAsync(root, PairId, pooled, readings));

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(Japanese, entry), body);
    }

    /// <summary>A pair that is not in the pool, and a pool that is missing or cannot be opened: the sentence without readings.</summary>
    /// <param name="pool">The pool: <c>other_pair</c>, <c>missing</c> or <c>locked</c>.</param>
    [Theory]
    [InlineData("other_pair")]
    [InlineData("missing")]
    [InlineData("locked")]
    public async Task GetDisplay_PairNotReadable_GivesTheSentenceWithoutReadingsAsync(string pool)
    {
        // Arrange
        FileStream? held = null;
        using Air air = await Air.StartAsync(Mixed(), Japanese, async root =>
        {
            if (pool != "missing")
            {
                await PoolAsync(root, pool == "locked" ? PairId : "900003", Sentence, Readings).ConfigureAwait(false);
            }

            held = pool == "locked" ? new FileStream(new StateRootPaths(root).PairPool, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        });

        // Act
        string body = await ReadAsync(air.Host);
        held?.Dispose();

        // Assert
        Assert.Equal(OnAir(Japanese, PlainEntry), body);
    }

    /// <summary>
    /// The English entry of a pair keeps the Japanese with its readings and adds the English of the running order; its credit names the
    /// change too.
    /// </summary>
    [Fact]
    public async Task GetDisplay_EnglishEntry_GivesBothSentencesAndTheNamedChangeAsync()
    {
        // Arrange
        using Air air = await Air.StartAsync(Mixed(), SpokenEnglish, root => PoolAsync(root, PairId, Sentence, SomeReadings));

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(
            OnAir(SpokenEnglish, """{"kind":"pair_english","text":null,"japanese":[{"text":"青い"},{"text":"犬","reading":"いぬ"},{"text":"が砂を読む。"}],"english":"The blue dog reads sand.","credit":"Invented credit line; readings added"}"""),
            body);
    }

    /// <summary>An entry that is not a sentence of a pair gives the text and the credit of the running order; a phrase has no credit.</summary>
    /// <param name="index">The entry on air.</param>
    /// <param name="entry">The expected entry.</param>
    [Theory]
    [InlineData(NewsItem, """{"kind":"news_item","text":"The ferry adds a late run.","japanese":null,"english":null,"credit":"Invented Source"}""")]
    [InlineData(Episode, """{"kind":"episode","text":"An invented episode title","japanese":null,"english":null,"credit":"Invented episode credit"}""")]
    [InlineData(Link, """{"kind":"link","text":"Entry 2.","japanese":null,"english":null,"credit":null}""")]
    public async Task GetDisplay_OtherEntry_GivesTheTextAndCreditOfTheRunningOrderAsync(int index, string entry)
    {
        // Arrange
        using Air air = await Air.StartAsync(Mixed(), index, root => PoolAsync(root, PairId, Sentence, Readings));

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(index, entry), body);
    }

    /// <summary>The text of an episode that aired before starts with the word that marks a repeat; its credit stays as it is.</summary>
    [Fact]
    public async Task GetDisplay_Replay_IsMarkedAsARepeatAsync()
    {
        // Arrange
        RunningOrder order = Mixed();
        order = order with { Entries = [.. order.Entries.Select(e => e.Index == Episode ? e with { Replay = true } : e)] };
        using Air air = await Air.StartAsync(order, Episode);

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(Episode, """{"kind":"episode","text":"Repeat: An invented episode title","japanese":null,"english":null,"credit":"Invented episode credit"}"""), body);
    }

    /// <summary>A story gives its Japanese title as the text of the entry, with its credit and no mark of a repeat.</summary>
    [Fact]
    public async Task GetDisplay_Story_GivesItsTitleAndCreditAsync()
    {
        // Arrange
        RunningOrder order = Mixed();
        order = order with
        {
            Entries = [.. order.Entries.Select(e => e.Index == Episode
                ? e with { Kind = EntryKind.Story, DisplayText = "ちいさなはなし", Credit = "Invented story credit", RefIds = ["story-1"] }
                : e)],
        };
        using Air air = await Air.StartAsync(order, Episode);

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(Episode, """{"kind":"story","text":"ちいさなはなし","japanese":null,"english":null,"credit":"Invented story credit"}"""), body);
    }

    /// <summary>An entry of the fill order is on air as any other one, with its own index and the mark of a repeat.</summary>
    [Fact]
    public async Task GetDisplay_FillEntry_IsOnAirWithTheMarkOfARepeatAsync()
    {
        // Arrange
        RunningOrder order = Mixed();
        RunningOrderEntry link = order.Entries[5] with { Fill = true };
        RunningOrderEntry episode = order.Entries[Episode] with { Fill = true, Replay = true };
        using Air air = await Air.StartAsync(order, Episode + 1, async root =>
        {
            Block block = new(PlayoutRig.ProgrammeId, new DateOnly(2026, 12, 15), PlayoutRig.StartAt, PlayoutRig.StartAt.AddHours(15), News: true, Pairs: true, [], Repeats: null, Last: true);
            RunningOrder fill = await new RunningOrderStore(new StateRootPaths(root)).AddFillAsync(block, [[link, episode]], TestContext.Current.CancellationToken).ConfigureAwait(false);
            await StationRig.RecordsAsync(root, StationRig.Played(fill, 0, PlayoutRig.StartAt) with { Fill = true }).ConfigureAwait(false);
        });

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(100001, """{"kind":"episode","text":"Repeat: An invented episode title","japanese":null,"english":null,"credit":"Invented episode credit"}"""), body);
    }

    /// <summary>A pause leaves the entry on air: while it plays the state gives it and no word of the pause, after its gap the pause and no entry.</summary>
    [Fact]
    public async Task GetDisplay_PauseDuringAnEntry_SaysSoWhenNothingPlaysAsync()
    {
        // Arrange
        using Air air = await Air.StartAsync(Mixed(), Link);
        await air.Host.Services.GetRequiredService<BroadcastControl>().PauseAsync(TestContext.Current.CancellationToken);

        // Act
        string playing = await ReadAsync(air.Host);
        await air.EndEntryAsync();
        await air.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        await Eventually.HoldsAsync(() => air.Playout.Cue is null);
        string paused = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(Link, """{"kind":"link","text":"Entry 2.","japanese":null,"english":null,"credit":null}"""), playing);
        Assert.Equal("""{"phase":"idle","cue":null,"entry":null,"next_start_local":null,"paused":true}""", paused);
    }

    /// <summary>
    /// While a Japanese sentence plays its English is not in the reply. After its end the English of the pool is, only when the running
    /// order has no English entry for the pair and the pool has the same Japanese.
    /// </summary>
    /// <param name="japaneseOnly">Whether the segment airs in Japanese only.</param>
    /// <param name="pooled">The sentence of the pool.</param>
    /// <param name="pooledEnglish">The English of the pool; a record without one is not used.</param>
    /// <param name="english">The expected English after the end, as JSON.</param>
    [Theory]
    [InlineData(true, Sentence, English, "\"The blue dog reads sand.\"")]
    [InlineData(true, Sentence, "", "null")]
    [InlineData(true, OtherSentence, English, "null")]
    [InlineData(false, Sentence, English, "null")]
    public async Task GetDisplay_JapaneseEntryEnds_AddsTheEnglishOnlyInAJapaneseOnlySegmentAsync(bool japaneseOnly, string pooled, string pooledEnglish, string english)
    {
        // Arrange
        RunningOrder order = japaneseOnly ? WithoutEnglish() : Mixed();
        using Air air = await Air.StartAsync(order, Japanese, root => PoolAsync(root, PairId, pooled, readings: null, pooledEnglish));

        // Act
        string playing = await ReadAsync(air.Host);
        await air.EndEntryAsync();
        string ended = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(Japanese, PlainEntry), playing);
        Assert.Equal(OnAir(Japanese, PlainEntry.Replace("\"english\":null", "\"english\":" + english, StringComparison.Ordinal)), ended);
    }

    /// <summary>The first request comes in the middle of an entry: it gives that entry with the time at which it started.</summary>
    [Fact]
    public async Task GetDisplay_FirstRequestInTheMiddleOfAnEntry_GivesThatEntryAsync()
    {
        // Arrange
        using Air air = await Air.StartAsync(Mixed(), NewsItem);
        air.Time.Advance(TimeSpan.FromSeconds(4));

        // Act
        string body = await ReadAsync(air.Host);

        // Assert
        Assert.Equal(OnAir(NewsItem, """{"kind":"news_item","text":"The ferry adds a late run.","japanese":null,"english":null,"credit":"Invented Source"}"""), body);
    }

    /// <summary>A missing or wrong control token gives 401 with no body, and the pool is not read.</summary>
    /// <param name="credential">The bearer credential, or null for no header.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token-wrong-token-wrong-token-0")]
    public async Task GetDisplay_MissingOrWrongToken_Gives401AndReadsNothingAsync(string? credential)
    {
        // Arrange
        PoolReads reads = new();
        using Air air = await Air.StartAsync(Mixed(), Japanese, reads: reads);

        // Act
        using HttpResponseMessage response = await GetAsync(air.Host, credential);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, reads.CountOf(PairId));
    }

    /// <summary>
    /// With the control token, a remote address that is not loopback, and then a missing one, gives 403 with no body and one line each, and the
    /// pool is not read. The token comes first: without it the same address gets 401.
    /// </summary>
    [Fact]
    public async Task GetDisplay_RemoteAddressNotLoopback_Gives403AndReadsNothingAsync()
    {
        // Arrange
        PoolReads reads = new();
        using Air air = await Air.StartAsync(Mixed(), Japanese, reads: reads);

        // Act
        air.Host.RemoteAddress = IPAddress.Parse("192.0.2.10");
        using HttpResponseMessage other = await GetAsync(air.Host);
        using HttpResponseMessage noToken = await GetAsync(air.Host, credential: null);
        air.Host.RemoteAddress = null;
        using HttpResponseMessage missing = await GetAsync(air.Host);

        // Assert
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden), (other.StatusCode, noToken.StatusCode, missing.StatusCode));
        Assert.Empty(await other.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, reads.CountOf(PairId));
        Assert.Equal(2, air.Host.Logs.Messages.Count(m => m == "Route /control/display: not from this machine; request refused."));
    }

    /// <summary>
    /// The as-run log cannot be opened while the state is idle: 500 with no body and one error line with the type of the exception; the
    /// next request, with the log readable again, gives the state.
    /// </summary>
    [Fact]
    public async Task GetDisplay_ReadFails_Gives500AndOneErrorLineAsync()
    {
        // Arrange
        using ListLoggerProvider errors = new(LogLevel.Error);
        using DirectorTestHost host = await StationRig.StartAsync(
            new TrackingTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            configure: b => b.Logging.AddProvider(errors));

        // Playout reads the log too, so its look must be over.
        await StationRig.PlayoutIdleAsync(host);
        FileStream held = new(new StateRootPaths(host.StateRoot).AsRun, FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        using HttpResponseMessage failed = await GetAsync(host);
        await held.DisposeAsync();
        string next = await ReadAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Empty(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Display state failed (IOException)", Assert.Single(errors.Messages));
        Assert.Equal("""{"phase":"idle","cue":null,"entry":null,"next_start_local":"2026-12-15T07:00:00"}""", next);
    }

    /// <summary>A display that goes away while the day is read ends its request there and without an error line.</summary>
    [Fact]
    public async Task GetDisplay_CallerGoesAway_IsNoErrorAsync()
    {
        // Arrange
        using CancellationTokenSource caller = new();
        bool isAsked = false;
        int blocksRead = 0;
        using DirectorTestHost host = await StationRig.StartAsync(
            new TrackingTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00"),
            configure: b => b.Services.AddSingleton<Func<string, bool>>(_ =>
            {
                if (isAsked)
                {
                    blocksRead++;
                    caller.Cancel();
                }

                return false;
            }));
        using HttpRequestMessage request = new(HttpMethod.Get, DisplayState.Route);
        request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, HostTestConfig.ControlToken);
        isAsked = true;

        // Act: the test server ends the call only when its request pipeline has ended, also after the caller has gone.
        Task call = host.Client.SendAsync(request, caller.Token);
        await call.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        // Assert
        Assert.Equal(1, blocksRead);
        Assert.DoesNotContain(host.Logs.Messages, m => m.StartsWith("Display state", StringComparison.Ordinal));
    }

    /// <summary>
    /// The pool is read once for a cue, also when it gives no pair and when the entry has ended, and once more for the next cue.
    /// </summary>
    /// <param name="missing">Whether the state root has no pool.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetDisplay_ManyRequestsInOneCue_ReadsThePoolOncePerCueAsync(bool missing)
    {
        // Arrange
        PoolReads reads = new();
        using Air air = await Air.StartAsync(Mixed(), Japanese, root => missing ? Task.CompletedTask : PoolAsync(root, PairId, Sentence, Readings), reads);

        // Act
        await ReadAsync(air.Host);
        await ReadAsync(air.Host);
        await air.EndEntryAsync();
        await ReadAsync(air.Host);
        int first = reads.CountOf(PairId);
        await air.Time.AdvanceTimerAsync(s_pairPause);
        await Eventually.HoldsAsync(() => air.Playout.Cue?.Entry.Index == SpokenEnglish);
        await ReadAsync(air.Host);
        await ReadAsync(air.Host);

        // Assert
        Assert.Equal((1, 2), (first, reads.CountOf(PairId)));
    }

    /// <summary>A second programme airs another pair at the same index as the first one: it gets the readings of its own pair.</summary>
    [Fact]
    public async Task GetDisplay_NextProgrammeHasAPairAtTheSameIndex_GivesItsOwnReadingsAsync()
    {
        // Arrange
        const string SecondReadings = """[{"text":"青い"},{"text":"犬","reading":"いぬ"},{"text":"が砂を読んだ。"}]""";
        RunningOrder first = Order(PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), Pair(1, EntryKind.PairJapanese, Sentence, 0));
        RunningOrder second = Order(PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), Pair(1, EntryKind.PairJapanese, OtherSentence, 0) with { RefIds = ["900002"] }) with { ProgrammeId = "2026-12-15T0800" };
        TaskCompletionSource end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeAudioPlayer runner = new();
        foreach (Task? firstEnds in new[] { end.Task, null })
        {
            runner.ExitWith(0);
            runner.ExitWith(0);
            if (firstEnds is not null)
            {
                runner.HangUntil(firstEnds);
            }
            else
            {
                runner.Hang();
            }
        }

        using TrackingTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await StationRig.StartAsync(
            time,
            async root =>
            {
                await StateSeed.RunningOrderAsync(root, first).ConfigureAwait(false);
                await StationRig.RecordsAsync(root, StationRig.Played(first, 0, PlayoutRig.StartAt)).ConfigureAwait(false);
                await PairPoolSeed.WritePoolAsync(root, new[] { (PairId, Sentence, Readings), ("900002", OtherSentence, SecondReadings) }.Select(r => JsonSerializer.Serialize(
                    PairPoolSeed.Record(long.Parse(r.Item1, System.Globalization.CultureInfo.InvariantCulture), r.Item2.Length, new string('a', 64), 2) with
                    {
                        Ja = r.Item2,
                        Readings = JsonSerializer.Deserialize<ReadingPart[]>(r.Item3, RecordJson.Options),
                    },
                    RecordJson.Options))).ConfigureAwait(false);
            },
            runner,
            adjust: values => PlayoutRig.SetBlocks(values, onAirEnd: "10:00", "07:00", "08:00"));
        BlockPlayer playout = host.Services.GetRequiredService<BlockPlayer>();
        await Eventually.HoldsAsync(() => playout.Cue?.Order.ProgrammeId == first.ProgrammeId);

        // Act
        string firstState = await ReadAsync(host);
        await StateSeed.RunningOrderAsync(host.StateRoot, second);
        end.SetResult();
        await time.AdvanceToTheLastMinuteAsync(PlayoutRig.StartAt.AddHours(1));
        await time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        await Eventually.HoldsAsync(() => playout.Cue is { Entry.Index: 1 } cue && cue.Order.ProgrammeId == second.ProgrammeId);
        string secondState = await ReadAsync(host);

        // Assert
        Assert.Contains($"\"japanese\":{Readings}", firstState, StringComparison.Ordinal);
        Assert.Contains($"\"japanese\":{SecondReadings}", secondState, StringComparison.Ordinal);
    }

    /// <summary>
    /// Four builds of the state at once in a new cue, as four requests make them, the first one held in its read of the pool until the
    /// others wait too: one read, and four states with its readings.
    /// </summary>
    [Fact]
    public async Task Build_RequestsAtOnce_ReadThePoolOnceAsync()
    {
        // Arrange
        PoolReads reads = new() { HeldId = PairId };
        using Air air = await Air.StartAsync(Mixed(), Japanese, root => PoolAsync(root, PairId, Sentence, SomeReadings), reads);
        DisplayStateBuilder builder = air.Host.Services.GetRequiredService<DisplayStateBuilder>();
        Thread?[] threads = new Thread?[4];
        Task<DisplayState> Request(int index) => Task.Factory.StartNew(
            () =>
            {
                Volatile.Write(ref threads[index], Thread.CurrentThread);
                return builder.BuildAsync(TestContext.Current.CancellationToken);
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        // Act
        Task<DisplayState> first = Request(0);
        await reads.WaitForHeldAsync();
        Task<DisplayState>[] requests = [first, Request(1), Request(2), Request(3)];
        await Eventually.HoldsAsync(() => requests.Any(r => r.IsCompleted) || threads.All(t => t?.ThreadState.HasFlag(ThreadState.WaitSleepJoin) == true));
        reads.Release();
        DisplayState[] states = await Task.WhenAll(requests);

        // Assert
        Assert.Equal(1, reads.CountOf(PairId));
        Assert.All(states, s => Assert.Equal("いぬ", s.Entry?.Japanese?[1].Reading));
    }

    /// <summary>
    /// The start of the host reads the pool once in the background. While that read is held the host has started and serves the state.
    /// </summary>
    [Fact]
    public async Task StartAsync_PoolReadTakesLong_DoesNotHoldTheStartAsync()
    {
        // Arrange
        PoolReads reads = new() { HoldAll = true };

        // Act
        using DirectorTestHost host = await StartIdleAsync(reads);
        await reads.WaitForHeldAsync();
        string body = await ReadAsync(host);
        reads.Release();
        await WarmUpOf(host);

        // Assert
        Assert.Contains("\"phase\":\"idle\"", body, StringComparison.Ordinal);
        Assert.Equal(1, reads.Count);
    }

    /// <summary>
    /// The read at the start finds no pool, or fails in a way that the pool does not expect: the host goes on and has no log line of it.
    /// </summary>
    /// <param name="fails">Whether the read throws.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartAsync_NoPool_GoesOnWithoutALogLineAsync(bool fails)
    {
        // Arrange
        PoolReads reads = new() { Fails = fails };

        // Act
        using DirectorTestHost host = await StartIdleAsync(reads);
        await WarmUpOf(host);
        string body = await ReadAsync(host);

        // Assert
        Assert.Contains("\"phase\":\"idle\"", body, StringComparison.Ordinal);
        Assert.Equal(1, reads.Count);
        string file = Path.GetFileName(new StateRootPaths(host.StateRoot).PairPool);
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains(file, StringComparison.Ordinal) || m.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        Assert.False(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
    }

    /// <summary>Asks for the state, with the control token unless another credential or none is given.</summary>
    /// <param name="host">The director host.</param>
    /// <param name="credential">The bearer credential, or null for no <c>Authorization</c> header.</param>
    /// <returns>The response.</returns>
    internal static async Task<HttpResponseMessage> GetAsync(DirectorTestHost host, string? credential = HostTestConfig.ControlToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/control/display");
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, credential);
        }

        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks for the state and gives the body of the 200, with each escaped character written as itself.</summary>
    /// <param name="host">The director host.</param>
    /// <returns>The body.</returns>
    internal static async Task<string> ReadAsync(DirectorTestHost host)
    {
        using HttpResponseMessage response = await GetAsync(host).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
        return JsonSerializer.Serialize(body.RootElement, s_readable);
    }

    /// <summary>The body on air for an entry that started at the start of the programme.</summary>
    private static string OnAir(int index, string entry) =>
        $$$"""{"phase":"on_air","cue":{"programme_id":"2026-12-15T0700","entry_index":{{{index}}},"started_at":"2026-12-15T07:00:00+00:00"},"entry":{{{entry}}},"next_start_local":null}""";

    /// <summary>The ident, a news item, a link and one pair, a link and an episode, the sign-off.</summary>
    private static RunningOrder Mixed(string japanese = Sentence) => Order(
        PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
        PlayoutRig.Entry(NewsItem, 1, EntryKind.NewsItem, 10, 0.5) with { DisplayText = "The ferry adds a late run.", Credit = "Invented Source" },
        PlayoutRig.Entry(Link, 2, EntryKind.Link, 4, 0.5),
        Pair(Japanese, EntryKind.PairJapanese, japanese, s_pairPause.TotalSeconds),
        Pair(SpokenEnglish, EntryKind.PairEnglish, English, 0.5),
        PlayoutRig.Entry(5, 3, EntryKind.Link, 4, 0.5),
        PlayoutRig.Entry(Episode, 3, EntryKind.Episode, 30, 0.5) with { DisplayText = "An invented episode title", Credit = "Invented episode credit", RefIds = ["episode-1"] },
        PlayoutRig.Entry(7, 4, EntryKind.SignOff, 3, 0));

    /// <summary>A pairs unit in Japanese only, with the sentence at the same index as in <see cref="Mixed"/>.</summary>
    private static RunningOrder WithoutEnglish() => Order(
        PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
        PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
        PlayoutRig.Entry(2, 2, EntryKind.Link, 4, 0.5),
        Pair(Japanese, EntryKind.PairJapanese, Sentence, 0.5),
        PlayoutRig.Entry(4, 3, EntryKind.SignOff, 3, 0));

    internal static RunningOrder Order(params RunningOrderEntry[] entries) =>
        new(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, StationRig.HardOutAt, entries);

    private static RunningOrderEntry Pair(int index, EntryKind kind, string text, double gapAfter) =>
        PlayoutRig.Entry(index, 2, kind, 2, gapAfter) with { DisplayText = text, Credit = "Invented credit line", RefIds = [PairId] };

    /// <summary>Writes a pool of two pairs, the given one last.</summary>
    private static Task PoolAsync(string stateRoot, string pairId, string japanese, string? readings, string english = English)
    {
        PairRecord other = PairPoolSeed.Record(900002, 5, new string('b', 64), 2);
        PairRecord record = PairPoolSeed.Record(long.Parse(pairId, System.Globalization.CultureInfo.InvariantCulture), japanese.Length, new string('a', 64), 2) with
        {
            Ja = japanese,
            En = english,
            Readings = readings is null ? null : JsonSerializer.Deserialize<ReadingPart[]>(readings, RecordJson.Options),
        };
        return PairPoolSeed.WritePoolAsync(stateRoot, new[] { other, record }.Select(r => JsonSerializer.Serialize(r, RecordJson.Options)));
    }

    /// <summary>Starts a host with no pool and no programme.</summary>
    private static Task<DirectorTestHost> StartIdleAsync(PoolReads reads) =>
        StationRig.StartAsync(new TrackingTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)), configure: reads.Register);

    /// <summary>The background read of the pool at the start of the host.</summary>
    private static Task WarmUpOf(DirectorTestHost host) =>
        Assert.Single(host.Services.GetServices<IHostedService>().OfType<PairPoolWarmUp>()).ExecuteTask!;

    /// <summary>A host that airs one entry of a running order from the start of the programme, until the test ends the entry.</summary>
    internal sealed class Air : IDisposable
    {
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DirectorTestHost Host { get; private set; } = null!;

        public TrackingTimeProvider Time { get; } = new(PlayoutRig.StartAt);

        public BlockPlayer Playout => this.Host.Services.GetRequiredService<BlockPlayer>();

        /// <summary>Starts the host with every entry before <paramref name="index"/> recorded played, and waits until that entry is on air.</summary>
        public static async Task<Air> StartAsync(RunningOrder order, int index, Func<string, Task>? seed = null, PoolReads? reads = null)
        {
            Air air = new();

            // The probe, the lead-in, the entry; then whatever starts next.
            FakeAudioPlayer runner = new();
            runner.ExitWith(0);
            runner.ExitWith(0);
            runner.HangUntil(air._end.Task);
            runner.Hang();
            air.Host = await StationRig.StartAsync(
                air.Time,
                async root =>
                {
                    await StateSeed.RunningOrderAsync(root, order).ConfigureAwait(false);
                    await StationRig.RecordsAsync(root, [.. order.Entries.Take(index).Select(e => StationRig.Played(order, e.Index, PlayoutRig.StartAt))]).ConfigureAwait(false);
                    await (seed?.Invoke(root) ?? Task.CompletedTask).ConfigureAwait(false);
                },
                runner,
                configure: b => reads?.Register(b)).ConfigureAwait(false);
            await runner.WaitForHangAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            return air;
        }

        /// <summary>Ends the entry on air and waits for its <c>ended</c> record; the gap after it does not pass.</summary>
        public Task EndEntryAsync()
        {
            this._end.TrySetResult();
            return Eventually.HoldsAsync(() => this.Playout.Cue is { Ended: true });
        }

        public void Dispose()
        {
            this.Host.Dispose();
            this.Time.Dispose();
        }
    }

    /// <summary>The reads of the pool by the host, counted; a read can be held until the test releases it, or fail.</summary>
    internal sealed class PoolReads
    {
        /// <summary>The text of the exception of a read that fails.</summary>
        public const string FailureText = "marked-failure-text-4b29";

        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _ids = new();
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new();

        public string? HeldId { get; set; }

        public bool HoldAll { get; init; }

        public bool Fails { get; set; }

        public int Count => this._ids.Count;

        public int CountOf(string pairId) => this._ids.Count(id => id == pairId);

        public Task WaitForHeldAsync() => this._held.Task.WaitAsync(TestContext.Current.CancellationToken);

        public void Release() => this._release.TrySetResult();

        public void Register(WebApplicationBuilder builder)
        {
            CancellationToken ending = TestContext.Current.CancellationToken;
            builder.Services.AddSingleton<Func<string, PairRecord?>>(sp => pairId =>
            {
                this._ids.Enqueue(pairId);
                if (this.Fails)
                {
                    throw new InvalidOperationException(FailureText);
                }

                if (this.HoldAll || pairId == this.HeldId)
                {
                    this._held.TrySetResult();
                    this._release.Task.Wait(ending);
                }

                return sp.GetRequiredService<PairPool>().Find(pairId);
            });
        }
    }
}
