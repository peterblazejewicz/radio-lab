// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using LabRadio.Contracts;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// What a <c>speak</c> call reports of the two personas that share it: the one for the pronunciation and the voice. A call that fails is the
/// failure of one of them, and the other one gets back the state, the start time and the count that it had before the call.
/// </summary>
public sealed class SpeechReportTests
{
    /// <summary>The time from the first call of a test to the one that it looks at.</summary>
    private static readonly TimeSpan s_later = TimeSpan.FromMinutes(5);

    /// <summary>A call that gives a recording is one more of each; the pronunciation is done before the audio is transferred, the voice after it.</summary>
    [Fact]
    public async Task Render_RecordingIsReceived_BothPassOnOneMoreAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        PhraseEntry? recording = await RenderAsync(rig, "The hall closes.", TestContext.Current.CancellationToken);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        string[] states = ["waiting - 0", "working 06:45 0", "working 06:45 1", "done 06:45 1", "working 06:50 1", "working 06:50 2", "done 06:50 2"];
        Assert.NotNull(recording);
        Assert.Equal(states, changes.Of(PersonaId.Pronunciation));
        Assert.Equal(states, changes.Of(PersonaId.Voice));
        Assert.Contains(("done 06:50 2", "working 06:50 1"), changes.Kept.Select(all => (Text(all[6]), Text(all[8]))));
        changes.AssertOthersWaited(PersonaId.Pronunciation, PersonaId.Voice);
    }

    /// <summary>
    /// A call without a recording fails one persona and changes nothing of the other. Only the reply that a word has no phonemes is the
    /// failure of the pronunciation; every other reply, and none after the one retry, is that of the voice.
    /// </summary>
    /// <param name="fault">What the speech host does.</param>
    /// <param name="pronunciation">The pronunciation after its first recording, while the call runs and after it.</param>
    /// <param name="voice">The voice after its first recording, while the call runs and after it.</param>
    [Theory]
    [InlineData("no phonemes", new[] { "done 06:45 1", "working 06:50 1", "failed 06:50 1" }, new[] { "done 06:45 1", "working 06:50 1", "done 06:45 1" })]
    [InlineData("no answer", new[] { "done 06:45 1", "working 06:50 1", "done 06:45 1" }, new[] { "done 06:45 1", "working 06:50 1", "failed 06:50 1" })]
    [InlineData("other error", new[] { "done 06:45 1", "working 06:50 1", "done 06:45 1" }, new[] { "done 06:45 1", "working 06:50 1", "failed 06:50 1" })]
    [InlineData("unreadable reply", new[] { "done 06:45 1", "working 06:50 1", "done 06:45 1" }, new[] { "done 06:45 1", "working 06:50 1", "failed 06:50 1" })]
    public async Task Render_NoRecording_FailsOneAndGivesTheOtherItsStateBackAsync(string fault, string[] pronunciation, string[] voice)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Speech.Script(fault switch
        {
            "no phonemes" => [SpeechStep.TypedError(SpeechErrorCode.NoPhonemes)],
            "no answer" => [SpeechStep.Abort, SpeechStep.Abort],
            "other error" => [SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed)],
            _ => [SpeechStep.NotJson],
        });

        // Act
        PhraseEntry? recording = await RenderAsync(rig, "The hall closes.", TestContext.Current.CancellationToken);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Null(recording);
        Assert.Equal(pronunciation, changes.Of(PersonaId.Pronunciation).Skip(3));
        Assert.Equal(voice, changes.Of(PersonaId.Voice).Skip(3));
        changes.AssertOthersWaited(PersonaId.Pronunciation, PersonaId.Voice);
    }

    /// <summary>A call whose retry gives the recording is no failure.</summary>
    [Fact]
    public async Task Render_RetryGivesTheRecording_NoPersonaFailsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Speech.Script(SpeechStep.Abort);

        // Act
        await RenderAsync(rig, "The hall closes.", TestContext.Current.CancellationToken);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Empty(changes.Failed);
        Assert.Equal("done 06:50 2", changes.Of(PersonaId.Pronunciation)[^1]);
        Assert.Equal("done 06:50 2", changes.Of(PersonaId.Voice)[^1]);
        changes.AssertNoFetchedText();
    }

    /// <summary>A call that a time limit of its caller cuts is the failure of the voice alone.</summary>
    [Fact]
    public async Task Render_TimeLimitCutsTheCall_OnlyVoiceFailsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Speech.Script(SpeechStep.Hang);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(3), rig.Time);

        // Act
        Task<PhraseEntry?> call = RenderAsync(rig, "The hall closes.", limit.Token);
        await rig.Speech.WaitForCallsAsync(2, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(["done 06:45 1", "working 06:50 1", "done 06:45 1"], changes.Of(PersonaId.Pronunciation).Skip(3));
        Assert.Equal(["done 06:45 1", "working 06:50 1", "failed 06:50 1"], changes.Of(PersonaId.Voice).Skip(3));
        changes.AssertOthersWaited(PersonaId.Pronunciation, PersonaId.Voice);
    }

    /// <summary>Audio that cannot be fetched is the failure of the voice; the call gave a recording, so the pronunciation keeps its count.</summary>
    [Fact]
    public async Task Render_AudioCannotBeFetched_VoiceFailsAndPronunciationKeepsItsCountAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Speech.Audio = AudioBehaviour.ServerError;

        // Act
        PhraseEntry? recording = await RenderAsync(rig, "The hall closes.", TestContext.Current.CancellationToken);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Null(recording);
        Assert.Equal(["done 06:45 1", "working 06:50 1", "working 06:50 2", "done 06:50 2"], changes.Of(PersonaId.Pronunciation).Skip(3));
        Assert.Equal(["done 06:45 1", "working 06:50 1", "failed 06:50 1"], changes.Of(PersonaId.Voice).Skip(3));
        changes.AssertOthersWaited(PersonaId.Pronunciation, PersonaId.Voice);
    }

    /// <summary>
    /// In a whole preparation the third of 16 calls gives no recording: only the persona of the fault is failed, and it stays failed after
    /// the calls that succeed.
    /// </summary>
    /// <param name="noPhonemes">Whether a word has no phonemes; else the speech host does not answer.</param>
    /// <param name="failed">The persona of the fault.</param>
    /// <param name="pronunciation">The pronunciation after the preparation.</param>
    /// <param name="voice">The voice after the preparation.</param>
    [Theory]
    [InlineData(true, PersonaId.Pronunciation, "failed 06:45 15", "done 06:45 15")]
    [InlineData(false, PersonaId.Voice, "done 06:45 15", "failed 06:45 15")]
    public async Task Preparation_OneCallGivesNoRecording_OnlyThePersonaOfTheFaultFailsAsync(bool noPhonemes, PersonaId failed, string pronunciation, string voice)
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        rig.Programme.Speech.Script([SpeechStep.Success, SpeechStep.Success, .. noPhonemes ? [SpeechStep.TypedError(SpeechErrorCode.NoPhonemes)] : new[] { SpeechStep.Abort, SpeechStep.Abort }]);

        // Act
        await rig.PrepareAsync();

        // Assert
        Assert.Equal([failed], rig.Changes.Failed);
        Assert.Equal(pronunciation, rig.Changes.Of(PersonaId.Pronunciation)[^1]);
        Assert.Equal(voice, rig.Changes.Of(PersonaId.Voice)[^1]);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>A speech host that is not ready when the preparation starts gets no call: only the voice is failed, from the start of the preparation.</summary>
    [Fact]
    public async Task Preparation_SpeechHostIsNotReady_OnlyVoiceFailsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        rig.Programme.Speech.CardFails = true;

        // Act
        await rig.PrepareAsync();

        // Assert
        Assert.Empty(rig.Programme.Speech.Calls);
        Assert.Equal([PersonaId.Voice], rig.Changes.Failed);
        Assert.Equal(["waiting - 0", "failed 06:45 0"], rig.Changes.Of(PersonaId.Voice));
        Assert.Equal(["", "2026-12-15T0700"], rig.Changes.BlocksOf(PersonaId.Voice));
        Assert.Equal(["waiting - 0"], rig.Changes.Of(PersonaId.Pronunciation));
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A preparation that its time limit cuts during a <c>speak</c> call: every persona that works then is failed, but not the one for the
    /// pronunciation, which gets back what it had.
    /// </summary>
    [Fact]
    public async Task Preparation_TimeLimitCutsASpeakCall_WorkingPersonasFailButNotPronunciationAsync()
    {
        // Arrange
        // The selection step has no time limit of its own, so the clock can move at its one line without ending a call or a step.
        ProgrammeRig? programme = null;
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Services.AddSingleton<ILogger<SelectExecutor>>(
            new LineLogger<SelectExecutor>(string.Empty, () => programme!.Time.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(58)))));
        programme = rig.Programme;
        programme.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Hang);

        // Act
        Task preparation = rig.PrepareAsync();
        await programme.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken);
        ImmutableArray<PersonaState> during = rig.Changes.Kept[^1];

        // The preparation ends at the start of its block: in a pause no fill airs in it.
        await programme.Services.GetRequiredService<BroadcastControl>().PauseAsync(TestContext.Current.CancellationToken);
        programme.Time.Advance(TimeSpan.FromSeconds(2));
        await preparation.ConfigureAwait(true);

        // Assert
        PersonaId[] working = [.. during.Where(s => s.State == WorkState.Working).Select(s => s.Id)];
        AsRunEntry record = Assert.Single(programme.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15T0700"));
        Assert.Equal(AsRunReason.PreparationTimeout, record.Reason);
        Assert.Contains(PersonaId.Pronunciation, working);
        Assert.Contains(PersonaId.Voice, working);
        Assert.Equal(working.Except([PersonaId.Pronunciation]), rig.Changes.Failed);
        Assert.Equal(["done 06:59 2", "working 06:59 2", "done 06:59 2"], rig.Changes.Of(PersonaId.Pronunciation).TakeLast(3));
        Assert.Equal("failed 06:59 2", rig.Changes.Of(PersonaId.Voice)[^1]);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>The fixed phrases that the director makes in the background belong to no block.</summary>
    [Fact]
    public async Task FixedPhrases_AreMade_BelongToNoBlockAsync()
    {
        // Arrange & Act
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddHostedService(services => services.GetRequiredService<StationPhrases>()));
        await Eventually.HoldsAsync(() => rig.Host.Newsroom.Of(PersonaId.Voice)[^1].StartsWith("done", StringComparison.Ordinal));

        // Assert
        rig.Host.Newsroom.AssertBlock("");
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Pronunciation, PersonaId.Voice);
    }

    /// <summary>Starts a director that has one recording from 06:45, with the clock at 06:50.</summary>
    private static async Task<ProgrammeRig> StartAsync()
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync().ConfigureAwait(false);
        Assert.NotNull(await RenderAsync(rig, "The hall opens.", TestContext.Current.CancellationToken).ConfigureAwait(false));
        rig.Time.Advance(s_later);
        return rig;
    }

    private static Task<PhraseEntry?> RenderAsync(ProgrammeRig rig, string text, CancellationToken cancellationToken) => SpeechRendering.RenderAsync(
        rig.Services.GetRequiredService<SpeechClient>(),
        rig.Services.GetRequiredService<AudioDownloader>(),
        rig.Services.GetRequiredService<NewsroomStatus>().NoBlock,
        text,
        cancellationToken);
}
