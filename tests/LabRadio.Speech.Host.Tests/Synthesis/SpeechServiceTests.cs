// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Contracts;
using LabRadio.Speech.Host.Storage;
using LabRadio.Speech.Host.Synthesis;
using LabRadio.Speech.Host.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Speech.Host.Tests.Synthesis;

/// <summary>Tests for the speech service without A2A (fake synthesiser, fake clock).</summary>
public sealed class SpeechServiceTests : IDisposable
{
    private const int MaxCharacters = 50;
    private const string Key = "call-1";
    private const string AmountText = "Tickets cost $5.50.";
    private static readonly TimeSpan s_hardLimit = TimeSpan.FromSeconds(30);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-service-").FullName;
    private readonly FakeSynthesiser _synthesiser = new();
    private readonly FakeTimeProvider _time = new();
    private readonly SpeechService _service;
    private int _exits;

    /// <summary>Initializes a new instance of the <see cref="SpeechServiceTests"/> class.</summary>
    public SpeechServiceTests()
    {
        this._service = new SpeechService(
            TestAssets.CreateWordCheck(),
            this._synthesiser,
            new AudioStore(this._stateRoot),
            TestAssets.Profile.Hash,
            MaxCharacters,
            s_hardLimit,
            this._time,
            NullLogger<SpeechService>.Instance,
            () => Interlocked.Increment(ref this._exits));
    }

    private string[] StoredFiles => Directory.GetFiles(Path.Combine(this._stateRoot, "speech", "audio"));

    /// <inheritdoc/>
    public void Dispose()
    {
        this._synthesiser.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>A phrase gives its content-hash id and the seconds of the stored audio; the key is echoed.</summary>
    [Fact]
    public async Task Speak_Phrase_GivesIdAndSecondsAsync()
    {
        // Arrange & Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Null(reply.Error);
        Assert.Equal(Key, reply.IdempotencyKey);
        Assert.Equal(AudioStore.KeyFor(TestAssets.Profile.Hash, "Hello world."), reply.Result!.Id);
        Assert.Equal(1.2, reply.Result.Seconds);
        Assert.Single(this.StoredFiles);
    }

    /// <summary>10 repeated requests give the same id with 0 new syntheses (SC-003).</summary>
    [Fact]
    public async Task Speak_TenRepeatedRequests_GiveSameIdWithNoNewSynthesisAsync()
    {
        // Arrange
        SpeechEnvelope first = await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);
        int callsAfterFirst = this._synthesiser.Calls;

        // Act
        List<SpeechEnvelope> repeats = [];
        for (int i = 0; i < 10; i++)
        {
            repeats.Add(await this._service.SpeakAsync($"call-{i + 2}", "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true));
        }

        // Assert
        Assert.Equal(1, callsAfterFirst);
        Assert.Equal(1, this._synthesiser.Calls);
        Assert.All(repeats, r => Assert.Equal(first.Result, r.Result));
    }

    /// <summary>A truncated stored file is synthesised again under the lock and replaced, not a permanent failure.</summary>
    [Fact]
    public async Task Speak_TruncatedStoredFile_IsSynthesisedAgainAsync()
    {
        // Arrange
        SpeechEnvelope first = await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);
        string path = Assert.Single(this.StoredFiles);
        File.WriteAllBytes(path, File.ReadAllBytes(path)[..20]);

        // Act
        SpeechEnvelope second = await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(first.Result, second.Result);
        Assert.Equal(2, this._synthesiser.Calls);
        Assert.Equal(44 + (2 * 28_800), new FileInfo(path).Length);
    }

    /// <summary>Two concurrent calls for the same text synthesise once (FR-007).</summary>
    [Fact]
    public async Task Speak_TwoConcurrentCalls_SynthesiseOnceAsync()
    {
        // Arrange
        using ManualResetEventSlim gate = new();
        this._synthesiser.Gate = gate;

        // Act
        Task<SpeechEnvelope> a = this._service.SpeakAsync("call-a", "Hello world.", TestContext.Current.CancellationToken);
        Assert.True(this._synthesiser.Entered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Task<SpeechEnvelope> b = this._service.SpeakAsync("call-b", "Hello world.", TestContext.Current.CancellationToken);
        gate.Set();
        SpeechEnvelope[] replies = await Task.WhenAll(a, b).ConfigureAwait(true);

        // Assert
        Assert.Equal(1, this._synthesiser.Calls);
        Assert.Equal(replies[0].Result, replies[1].Result);
    }

    /// <summary>Empty and over-cap text give <c>invalid_text</c> with the length (FR-009).</summary>
    [Theory]
    [InlineData("", 0)]
    [InlineData("   ", 3)]
    [InlineData("This sentence is longer than the fifty character cap.", 53)]
    public async Task Speak_EmptyOrOverCapText_GivesInvalidTextAsync(string text, int length)
    {
        // Arrange & Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, text, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SpeechErrorCode.InvalidText, reply.Error!.Code);
        Assert.Equal($"length={length}", reply.Error.Detail);
        Assert.Equal(Key, reply.IdempotencyKey);
        Assert.Equal(0, this._synthesiser.Calls);
        Assert.Empty(this.StoredFiles);
    }

    /// <summary>Text at the cap is accepted.</summary>
    [Fact]
    public async Task Speak_TextAtCap_IsAcceptedAsync()
    {
        // Arrange
        const string Text = "Hello world. Hello world. Hello world. Good night.";
        Assert.Equal(MaxCharacters, Text.Length);
        this._synthesiser.Seconds = 4.0;

        // Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, Text, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Null(reply.Error);
    }

    /// <summary>A word without phonemes gives <c>no_phonemes</c> with the word and no synthesis.</summary>
    [Fact]
    public async Task Speak_WordWithoutPhonemes_GivesNoPhonemesAsync()
    {
        // Arrange & Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, "Hello 東京.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SpeechErrorCode.NoPhonemes, reply.Error!.Code);
        Assert.Equal("東京.", reply.Error.Detail);
        Assert.Equal(0, this._synthesiser.Calls);
        Assert.Empty(this.StoredFiles);
    }

    /// <summary>A written amount is keyed on the spoken text, not on the request text.</summary>
    [Fact]
    public async Task Speak_WrittenAmount_IsKeyedOnSpokenTextAsync()
    {
        // Arrange
        this._synthesiser.Seconds = 2.0;

        // Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, AmountText, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Null(reply.Error);
        Assert.Equal(AudioStore.KeyFor(TestAssets.Profile.Hash, "Tickets cost 5 dollars 50 cents."), reply.Result!.Id);
    }

    /// <summary>The output check sizes the duration by the spoken text: 4 s passes for 32 spoken characters, not for 19 written ones.</summary>
    [Fact]
    public async Task Speak_WrittenAmount_OutputCheckUsesSpokenLengthAsync()
    {
        // Arrange
        this._synthesiser.Seconds = 4.0;

        // Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, AmountText, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Null(reply.Error);
    }

    /// <summary>The word check runs on the spoken text, so <c>no_phonemes</c> names the spoken word.</summary>
    [Fact]
    public async Task Speak_ExpandedWordWithoutPhonemes_GivesSpokenWordAsync()
    {
        // Arrange & Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, "Hello $5東京.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SpeechErrorCode.NoPhonemes, reply.Error!.Code);
        Assert.Equal("dollars東京.", reply.Error.Detail);
        Assert.Equal(0, this._synthesiser.Calls);
    }

    /// <summary>0 samples give <c>synthesis_failed</c> and nothing is stored.</summary>
    [Fact]
    public async Task Speak_NoSamples_GivesSynthesisFailedAsync()
    {
        // Arrange
        this._synthesiser.Output = FakeOutput.Empty;

        // Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SpeechErrorCode.SynthesisFailed, reply.Error!.Code);
        Assert.Null(reply.Error.Detail);
        Assert.Empty(this.StoredFiles);
    }

    /// <summary>Silent or mis-sized output gives <c>verify_failed</c> and nothing is stored.</summary>
    [Theory]
    [InlineData(FakeOutput.Silence, 1.2, "silent")]
    [InlineData(FakeOutput.Speech, 5.0, "duration")]
    public async Task Speak_FailedOutputCheck_GivesVerifyFailedAsync(FakeOutput output, double seconds, string detail)
    {
        // Arrange
        this._synthesiser.Output = output;
        this._synthesiser.Seconds = seconds;

        // Act
        SpeechEnvelope reply = await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SpeechErrorCode.VerifyFailed, reply.Error!.Code);
        Assert.Equal(detail, reply.Error.Detail);
        Assert.Empty(this.StoredFiles);
    }

    /// <summary>The synthesiser gets the phonemes of the text, one array per sentence.</summary>
    [Fact]
    public async Task Speak_TwoSentences_SynthesiserGetsPhonemesPerSentenceAsync()
    {
        // Arrange & Act
        await this._service.SpeakAsync(Key, "Hello. Good night.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(2, this._synthesiser.LastPhonemes!.Length);
    }

    /// <summary>A synthesis past the hard limit triggers the exit callback once (FR-010); before it, nothing happens.</summary>
    [Fact]
    public async Task Speak_SynthesisPastHardLimit_TriggersExitCallbackAsync()
    {
        // Arrange
        using ManualResetEventSlim gate = new();
        this._synthesiser.Gate = gate;

        // Act
        Task<SpeechEnvelope> call = this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken);
        Assert.True(this._synthesiser.Entered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        this._time.Advance(s_hardLimit - TimeSpan.FromSeconds(1));
        int exitsBefore = Volatile.Read(ref this._exits);
        this._time.Advance(TimeSpan.FromSeconds(2));
        int exitsAfter = Volatile.Read(ref this._exits);
        gate.Set();
        await call.ConfigureAwait(true);

        // Assert
        Assert.Equal(0, exitsBefore);
        Assert.Equal(1, exitsAfter);
    }

    /// <summary>A synthesis within the hard limit leaves no pending watchdog.</summary>
    [Fact]
    public async Task Speak_SynthesisWithinHardLimit_LeavesNoWatchdogAsync()
    {
        // Arrange
        await this._service.SpeakAsync(Key, "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Act
        this._time.Advance(s_hardLimit * 2);

        // Assert
        Assert.Equal(0, Volatile.Read(ref this._exits));
    }
}
