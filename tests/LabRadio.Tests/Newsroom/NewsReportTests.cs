// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// What the news step reports of the personas that write, translate, check the translations and build the bulletin, and what the loader of
/// the last good bulletin reports of the one that chooses the stories. A test that names the way of a persona gives every state that it
/// went through. The clock stands at 06:45 unless a test moves it.
/// </summary>
public sealed class NewsReportTests
{
    private const string Waits = "waiting - 0";
    private const string DoneWithNothing = "waiting - 0, working 06:45 0, done 06:45 0";
    private const string DoneWithOne = "waiting - 0, working 06:45 0, working 06:45 1, done 06:45 1";
    private const string DoneWithTwoPieces = DoneWithOne + ", working 06:45 1, working 06:45 2, done 06:45 2";
    private const string FailedAtOnce = "waiting - 0, failed 06:45 0";
    private const string FailedWithNothing = "waiting - 0, working 06:45 0, failed 06:45 0";
    private const string FailedAfterOne = DoneWithOne + ", working 06:45 1, failed 06:45 1";

    /// <summary>A time limit of the loader that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_loaderLimit = TimeSpan.FromSeconds(17);

    /// <summary>
    /// A bulletin of two stories and two headlines, of which the checks drop one each: every call is a piece of its own, also the two
    /// translations of one headline; a dropped text counts for the one that wrote it and not in the bulletin; no persona fails. The
    /// bulletin is in work from before the first call to after the last check.
    /// </summary>
    [Fact]
    public async Task News_StoriesAndHeadlinesWithDroppedOnes_EachPersonaCountsItsOwnAndNoneFailsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(Reply("The hall opens."), Reply("Kawa opened 9 docks."), Reply("A library reopens."), Reply("A park closes for 8 days."));
        rig.Translator.Script(Reply("The library reopens."), Reply("The park closes for 9 days."));

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens", "Docks open"], "図書館が再開", "公園が休業"));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(2, NewsItems(result));
        Assert.Equal(DoneWithTwoPieces, changes.Way(PersonaId.NewsWriting));
        Assert.Equal(DoneWithTwoPieces + ", working 06:45 2, working 06:45 3, done 06:45 3, working 06:45 3, working 06:45 4, done 06:45 4", changes.Way(PersonaId.Translation));
        Assert.Equal(DoneWithOne + ", working 06:45 1, done 06:45 1", changes.Way(PersonaId.TranslationCheck));
        Assert.Equal("waiting - 0, working 06:45 0, working 06:45 2, done 06:45 2", changes.Way(PersonaId.Bulletin));
        Assert.Empty(changes.Failed);
        PersonaId[] texts = [PersonaId.NewsWriting, PersonaId.Translation, PersonaId.TranslationCheck];
        Assert.All(
            changes.Kept.Where(all => all.Any(s => texts.Contains(s.Id) && Text(s).StartsWith("working ", StringComparison.Ordinal))),
            all => Assert.StartsWith("working ", Text(all[3]), StringComparison.Ordinal));
        changes.AssertNoFetchedText();
    }

    /// <summary>A bulletin that ends without an item is done with the count 0, and so is a writer whose text is blank; what the voice cannot read is its failure alone.</summary>
    /// <param name="reply">The text of the one story.</param>
    /// <param name="recordings">The number of <c>speak</c> calls that give a recording before one that fails; a dropped text makes no call.</param>
    /// <param name="reason">The reason of the omitted result.</param>
    /// <param name="writing">The way of the persona that writes.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData("Kawa opened 9 halls.", 0, SegmentReason.AllItemsDropped, DoneWithOne)]
    [InlineData(" ", 0, SegmentReason.AllItemsDropped, DoneWithNothing)]
    [InlineData("The hall opens.", 0, SegmentReason.ContinuityFailed, DoneWithOne, PersonaId.Voice)]
    [InlineData("The hall opens.", 1, SegmentReason.ContinuityFailed, DoneWithOne, PersonaId.Voice)]
    [InlineData("The hall opens.", 2, SegmentReason.AllItemsDropped, DoneWithOne, PersonaId.Voice)]
    public async Task News_NoItemIsLeft_BulletinIsDoneWithNothingAsync(string reply, int recordings, SegmentReason reason, string writing, params PersonaId[] failed)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(WriterStep.Reply(reply));
        rig.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, recordings), SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed)]);

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens"]));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(reason, result.Reason);
        Assert.Equal(writing, changes.Way(PersonaId.NewsWriting));
        Assert.Equal(DoneWithNothing, changes.Way(PersonaId.Bulletin));
        Assert.Equal(failed, changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>An item that has a recording but no room in the bulletin is not counted there: the count is that of the segment that goes on.</summary>
    [Fact]
    public async Task News_ThirdItemDoesNotFit_BulletinCountsTheTwoOfTheSegmentAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Seconds = 12;
        rig.Model.Script(Reply("The hall opens."), Reply("The dock opens."), Reply("The park opens."));

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens", "Dock opens", "Park opens"]));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(2, NewsItems(result));
        Assert.Equal("waiting - 0, working 06:45 0, working 06:45 2, done 06:45 2", changes.Way(PersonaId.Bulletin));
        Assert.Equal("done 06:45 3", changes.Of(PersonaId.NewsWriting)[^1]);
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A call whose first try fails and whose retry gives the text is one piece without a failure, in either host.</summary>
    [Fact]
    public async Task News_RetryGivesTheText_NoPersonaFailsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(WithoutRetryDelay, translator: true);
        rig.Model.Script(WriterStep.Abort, Reply("The hall opens."), WriterStep.Abort, Reply("A library reopens."));
        rig.Translator.Script(WriterStep.Abort, Reply("The library reopens."));

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens"], "図書館が再開"));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(2, NewsItems(result));
        Assert.Equal((4, 2), (rig.Model.Requests.Count, rig.Translator.Requests.Count));
        Assert.Equal(DoneWithOne, changes.Way(PersonaId.NewsWriting));
        Assert.Equal(DoneWithTwoPieces, changes.Way(PersonaId.Translation));
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A <c>write</c> call without a text fails the persona that writes, also when the next call gives one; the bulletin goes on with that
    /// one and is done.
    /// </summary>
    /// <param name="fault">What the writer host does with the first story.</param>
    [Theory]
    [InlineData("no answer")]
    [InlineData("model does not answer")]
    [InlineData("error")]
    [InlineData("unreadable reply")]
    public async Task News_WriteCallGivesNoText_OnlyNewsWritingFailsAsync(string fault)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(WithoutRetryDelay);
        rig.Model.Script(
            [
                .. fault switch
                {
                    "no answer" => [WriterStep.Abort, WriterStep.Abort],
                    "model does not answer" => [WriterStep.TypedError(WriteErrorCode.ModelTimeout), WriterStep.TypedError(WriteErrorCode.ModelTimeout)],
                    "error" => [WriterStep.TypedError(WriteErrorCode.ModelError)],
                    _ => new[] { WriterStep.OtherKey },
                },
                Reply("The dock opens."),
            ]);

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens", "Dock opens"]));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(1, NewsItems(result));
        Assert.Equal(FailedWithNothing + ", working 06:45 0, working 06:45 1, failed 06:45 1", changes.Way(PersonaId.NewsWriting));
        Assert.Equal(DoneWithOne, changes.Way(PersonaId.Bulletin));
        Assert.Equal([PersonaId.NewsWriting], changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A headline without two usable translations: the call that gives no text fails the persona that translates, whichever host it goes to;
    /// a blank text and two texts of one model file are no failure of it. Only two texts are a piece of the persona that checks.
    /// </summary>
    /// <param name="fault">What is wrong.</param>
    /// <param name="translation">The way of the persona that translates.</param>
    /// <param name="check">The way of the persona that checks.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData("translator does not answer", FailedWithNothing, Waits, PersonaId.Translation)]
    [InlineData("writer host does not answer", FailedAfterOne, Waits, PersonaId.Translation)]
    [InlineData("first text is blank", DoneWithNothing, DoneWithNothing)]
    [InlineData("second text is blank", DoneWithOne + ", working 06:45 1, done 06:45 1", DoneWithNothing)]
    [InlineData("one model file", DoneWithTwoPieces, Waits)]
    public async Task News_HeadlineHasNoTwoTranslations_OnlyACallWithoutATextFailsAsync(string fault, string translation, string check, params PersonaId[] failed)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(WithoutRetryDelay, translator: true);
        rig.Translator.Script(fault switch
        {
            "translator does not answer" => [WriterStep.Abort, WriterStep.Abort],
            "first text is blank" => [WriterStep.Reply(" ")],
            _ => new[] { Reply("The library reopens.") },
        });
        rig.Model.Script(
            [
                Reply("The hall opens."),
                .. fault switch
                {
                    "writer host does not answer" => [WriterStep.Abort, WriterStep.Abort],
                    "second text is blank" => [WriterStep.Reply(" ")],
                    _ => new[] { Reply("A library reopens.") },
                },
            ]);
        if (fault == "one model file")
        {
            rig.Translator.ReplyModelFile = FakeWriterServer.ModelFile;
        }

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens"], "図書館が再開"));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(1, NewsItems(result));
        Assert.Equal(translation, changes.Way(PersonaId.Translation));
        Assert.Equal(check, changes.Way(PersonaId.TranslationCheck));
        Assert.Equal(DoneWithOne, changes.Way(PersonaId.NewsWriting));
        Assert.Equal(DoneWithOne, changes.Way(PersonaId.Bulletin));
        Assert.Equal(failed, changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The step ends before the first story: no bulletin is in work then. A writer host that is not ready is the failure of the persona that
    /// writes only when there is a story to write.
    /// </summary>
    /// <param name="speechReady">Whether the speech host was ready.</param>
    /// <param name="writerReady">Whether the writer host is ready.</param>
    /// <param name="hasStory">Whether there is a story.</param>
    /// <param name="reason">The reason of the omitted result.</param>
    /// <param name="writing">The way of the persona that writes.</param>
    [Theory]
    [InlineData(false, true, true, SegmentReason.SpeechUnavailable, Waits)]
    [InlineData(true, true, false, SegmentReason.NoItems, Waits)]
    [InlineData(true, false, false, SegmentReason.WriterUnavailable, Waits)]
    [InlineData(true, false, true, SegmentReason.WriterUnavailable, FailedAtOnce)]
    public async Task News_StepEndsBeforeTheFirstStory_BulletinWaitsAsync(bool speechReady, bool writerReady, bool hasStory, SegmentReason reason, string writing)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[WriterClientSettings.HealthWaitKey] = "00:00:00");
        rig.Model.ScriptHealth(writerReady ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(hasStory ? ["Hall opens"] : []), speechReady);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(reason, result.Reason);
        Assert.Equal(writing, changes.Way(PersonaId.NewsWriting));
        Assert.Equal(Waits, changes.Way(PersonaId.Bulletin));
        Assert.Equal(writing == Waits ? [] : [PersonaId.NewsWriting], changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The time limit of the news, or a cancel of the run, comes while the step still waits for the writer host: the persona that writes is
    /// failed when there is a story to write, as after a wait that ended by itself.
    /// </summary>
    /// <param name="isCancelled">Whether the run is cancelled; else the time limit of the news ends.</param>
    /// <param name="hasStory">Whether there is a story.</param>
    /// <param name="writing">The way of the persona that writes.</param>
    [Theory]
    [InlineData(false, true, FailedAtOnce)]
    [InlineData(false, false, Waits)]
    [InlineData(true, true, FailedAtOnce)]
    public async Task News_WaitForTheWriterHostIsCut_OnlyNewsWritingFailsAsync(bool isCancelled, bool hasStory, string writing)
    {
        // Arrange: the last health check starts after 26 s and may take 6 s, but the limit of the news ends after 30 s.
        TimeSpan callTimeout = TimeSpan.FromSeconds(6);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values[ProgrammeSettings.NewsBudgetKey] = "00:00:30";
            values[WriterClientSettings.CallTimeoutKey] = "00:00:06";
            values[WriterClientSettings.HealthWaitKey] = "00:00:29";
            values[WriterClientSettings.HealthPollIntervalKey] = "00:00:26";
        });
        rig.Model.ScriptHealth(StatusCodes.Status503ServiceUnavailable);
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<SegmentResult> run = NewsAsync(rig, Selected(hasStory ? ["Hall opens"] : []), cancellationToken: cancel.Token);
        await rig.Time.WaitForTimerAsync(callTimeout, TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(26), TestContext.Current.CancellationToken);
        rig.Model.HealthHangs = true;
        rig.Time.Advance(TimeSpan.FromSeconds(26));
        await rig.Time.WaitForTimerAsync(callTimeout, TestContext.Current.CancellationToken);
        if (isCancelled)
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        }
        else
        {
            rig.Time.Advance(TimeSpan.FromSeconds(4));
            Assert.Equal(SegmentReason.BudgetExhausted, (await run.ConfigureAwait(true)).Reason);
            Assert.Single(rig.Host.Logs.Messages, "LabRadio:Programme:NewsBudget ended with 0 item(s) done.");
        }

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(writing, changes.Way(PersonaId.NewsWriting));
        changes.AssertBlock("2026-12-15");
        changes.AssertOthersWaited(PersonaId.NewsWriting);
    }

    /// <summary>
    /// The time limit of the news cuts one call: the persona of the call fails, and the bulletin only when it has no item yet. With an item
    /// done it airs and is done.
    /// </summary>
    /// <param name="call">The call that is cut.</param>
    /// <param name="oneDone">Whether the bulletin has an item by then.</param>
    /// <param name="bulletin">The way of the bulletin.</param>
    /// <param name="failed">The personas that fail.</param>
    [Theory]
    [InlineData("write", false, FailedWithNothing, PersonaId.NewsWriting, PersonaId.Bulletin)]
    [InlineData("speak", false, FailedWithNothing, PersonaId.Bulletin, PersonaId.Voice)]
    [InlineData("write", true, DoneWithOne, PersonaId.NewsWriting)]
    [InlineData("speak", true, DoneWithOne, PersonaId.Voice)]
    [InlineData("translate", true, DoneWithOne, PersonaId.Translation)]
    public async Task News_TimeLimitCutsACall_BulletinFailsOnlyWithoutAnItemAsync(string call, bool oneDone, string bulletin, params PersonaId[] failed)
    {
        // Arrange: the wait for the writer host takes 26 of the 30 s, so the limit of the news is the only one that ends in the last 4 s.
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            values =>
            {
                values[ProgrammeSettings.NewsBudgetKey] = "00:00:30";
                values[WriterClientSettings.HealthWaitKey] = "00:00:29";
                values[WriterClientSettings.HealthPollIntervalKey] = "00:00:26";
            },
            translator: true);
        rig.Model.ScriptHealth(StatusCodes.Status503ServiceUnavailable);
        rig.Model.Script(
            [
                .. oneDone ? [Reply("The hall opens.")] : Array.Empty<WriterStep>(),
                call == "write" ? WriterStep.Hang : Reply("The dock opens."),
            ]);
        rig.Translator.Script(WriterStep.Hang);
        if (call == "speak")
        {
            rig.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, oneDone ? 3 : 2), SpeechStep.Hang]);
        }

        // Act
        string[] stories = [.. oneDone ? ["Hall opens"] : Array.Empty<string>(), .. call == "translate" ? [] : new[] { "Dock opens" }];
        Task<SegmentResult> run = NewsAsync(rig, Selected(stories, "図書館が再開"));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(26));
        await (call switch
        {
            "write" => rig.Model.WaitForRequestsAsync(oneDone ? 2 : 1, TestContext.Current.CancellationToken),
            "speak" => rig.Speech.WaitForCallsAsync(oneDone ? 4 : 3, TestContext.Current.CancellationToken),
            _ => rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken),
        }).ConfigureAwait(true);
        rig.Time.Advance(TimeSpan.FromSeconds(4));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(oneDone ? null : SegmentReason.BudgetExhausted, result.Reason);
        Assert.Equal(bulletin, changes.Way(PersonaId.Bulletin));
        Assert.Equal(failed, changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A preparation that is cancelled has no bulletin to pass on: the bulletin fails with the cut call, also with an item done.</summary>
    [Fact]
    public async Task News_RunIsCancelledWithOneItemDone_BulletinFailsWithoutACountAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(Reply("The hall opens."), WriterStep.Hang);
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<SegmentResult> run = NewsAsync(rig, Selected(["Hall opens", "Dock opens"]), cancellationToken: cancel.Token);
        await rig.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(FailedAfterOne, changes.Way(PersonaId.NewsWriting));
        Assert.Equal(FailedWithNothing, changes.Way(PersonaId.Bulletin));
        Assert.Equal([PersonaId.NewsWriting, PersonaId.Bulletin], changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The result of a check cannot be written. For the second story it ends the step: the bulletin fails, and its first item, which does not
    /// air, is not counted. For a headline it ends only the part from Japanese: that is the failure of the persona that checks, and the
    /// bulletin airs.
    /// </summary>
    /// <param name="headline">Whether the check is that of a headline.</param>
    /// <param name="items">The number of items in the segment.</param>
    /// <param name="bulletin">The way of the bulletin.</param>
    /// <param name="check">The way of the persona that checks the translations.</param>
    /// <param name="failed">The persona that fails.</param>
    [Theory]
    [InlineData(false, 0, FailedWithNothing, Waits, PersonaId.Bulletin)]
    [InlineData(true, 1, DoneWithOne, FailedWithNothing, PersonaId.TranslationCheck)]
    public async Task News_CheckCannotBeRecorded_PersonaThatChecksFailsAsync(bool headline, int items, string bulletin, string check, PersonaId failed)
    {
        // Arrange: the second call to the writer host is answered only at its second try, so the log can be broken before that.
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(Reply("The hall opens."), WriterStep.Hang, Reply(headline ? "A library reopens." : "The dock opens."));
        rig.Translator.Script(Reply("The library reopens."));

        // Act
        Task<SegmentResult> run = NewsAsync(rig, headline ? Selected(["Hall opens"], "図書館が再開") : Selected(["Hall opens", "Dock opens"]));
        await rig.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        string gateResults = new StateRootPaths(rig.Host.StateRoot).GateResults;
        File.Delete(gateResults);
        Directory.CreateDirectory(gateResults);
        rig.Time.Advance(TimeSpan.FromSeconds(8));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(items, NewsItems(result));
        Assert.Equal(bulletin, changes.Way(PersonaId.Bulletin));
        Assert.Equal(check, changes.Way(PersonaId.TranslationCheck));
        Assert.Equal([failed], changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The index of the station phrases cannot be written at the attribution of the Japanese source: the spoken line and its headline air, and
    /// the log names the failure. When the time limit of the news ends there, the bulletin airs with its story alone. No persona fails.
    /// </summary>
    /// <param name="isCut">Whether the time limit ends, at the line on a damaged index; else the place of the index is taken.</param>
    /// <param name="items">The number of news items that air.</param>
    /// <param name="bulletin">The way of the bulletin.</param>
    [Theory]
    [InlineData(false, 2, "waiting - 0, working 06:45 0, working 06:45 2, done 06:45 2")]
    [InlineData(true, 1, DoneWithOne)]
    public async Task News_JapaneseAttributionIsNotIndexed_OnlyTheTimeLimitCostsTheHeadlineAsync(bool isCut, int items, string bulletin)
    {
        // Arrange: the second call to the writer host is answered only at its second try, so the index can be broken before that.
        ProgrammeRig? started = null;
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            configure: builder => builder.Services.AddSingleton<ILogger<PhraseIndex>>(
                new LineLogger<PhraseIndex>("Phrase index not readable", () => started!.Time.Advance(TimeSpan.FromMinutes(10)))),
            translator: true);
        started = rig;
        rig.Model.Script(Reply("The hall opens."), WriterStep.Hang, Reply("A library reopens."));
        rig.Translator.Script(Reply("The library reopens."));

        // Act
        Task<SegmentResult> run = NewsAsync(rig, Selected(["Hall opens"], "図書館が再開"));
        await rig.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        string index = new StateRootPaths(rig.Host.StateRoot).PhraseIndex;
        if (isCut)
        {
            await File.WriteAllTextAsync(index, "{", TestContext.Current.CancellationToken);
        }
        else
        {
            File.Delete(index);
            Directory.CreateDirectory(index);
        }

        rig.Time.Advance(TimeSpan.FromSeconds(8));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(items, NewsItems(result));
        Assert.Equal(isCut, rig.Host.Logs.Messages.Contains(ProgrammeSettings.NewsBudgetKey + " ended with 1 item(s) done."));
        Assert.Equal(isCut ? 0 : 1, rig.Host.Logs.Messages.Count(m => m.StartsWith("Phrase index not updated (", StringComparison.Ordinal)));
        Assert.Equal(bulletin, changes.Way(PersonaId.Bulletin));
        Assert.Equal(DoneWithOne, changes.Way(PersonaId.TranslationCheck));
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A ready bulletin that cannot be kept as the last good one airs all the same, and no persona fails.</summary>
    [Fact]
    public async Task News_LastGoodBulletinCannotBeStored_NoPersonaFailsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(Reply("The hall opens."));
        Directory.CreateDirectory(new StateRootPaths(rig.Host.StateRoot).LastGoodBulletin);

        // Act
        SegmentResult result = await NewsAsync(rig, Selected(["Hall opens"]));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(1, NewsItems(result));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("Last good bulletin not stored (", StringComparison.Ordinal));
        Assert.Equal(DoneWithOne, changes.Way(PersonaId.Bulletin));
        Assert.Equal(Waits, changes.Way(PersonaId.StoryChoice));
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The read of the last good bulletin is work of the persona that chooses the stories, and its count is that of the news items, not of
    /// all entries. No bulletin, and one that may not air, is no failure; one that cannot be read is.
    /// </summary>
    /// <param name="stored">What the state root has.</param>
    /// <param name="items">The number of news items that air.</param>
    /// <param name="choice">The way of the persona that chooses the stories.</param>
    [Theory]
    [InlineData("a bulletin of two items", 2, "waiting - 0, working 06:45 0, working 06:45 2, done 06:45 2")]
    [InlineData("nothing", 0, DoneWithNothing)]
    [InlineData("one that is too old", 0, DoneWithNothing)]
    [InlineData("one without a recording", 0, DoneWithNothing)]
    [InlineData("one that has aired", 0, DoneWithNothing)]
    [InlineData("one that is unreadable", 0, FailedWithNothing)]
    public async Task LastGood_NoFreshNews_OnlyAnUnreadableBulletinFailsStoryChoiceAsync(string stored, int items, string choice)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        StateRootPaths paths = new(rig.Host.StateRoot);
        if (stored != "nothing")
        {
            LastGoodBulletin bulletin = await StoreTwoItemsAsync(rig, stored == "one that is too old" ? 49 : 1);
            if (stored == "one without a recording")
            {
                File.Delete(paths.AudioFile(bulletin.Entries[^1].AudioKey));
            }
            else if (stored == "one that has aired")
            {
                await StateSeed.PlayedItemAsync(rig.Host.StateRoot, "2026-12-14", "https://feed.example/old", ProgrammeRig.Now.AddHours(-20));
            }
            else if (stored == "one that is unreadable")
            {
                await File.WriteAllTextAsync(paths.LastGoodBulletin, "not json " + Marker, TestContext.Current.CancellationToken);
            }
        }

        // Act
        SegmentResult result = await LastGoodAsync(rig, SegmentReason.NoItems, TestContext.Current.CancellationToken);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(items, NewsItems(result));
        Assert.Equal(choice, changes.Way(PersonaId.StoryChoice));
        Assert.Equal(choice == FailedWithNothing ? [PersonaId.StoryChoice] : [], changes.Failed);
        changes.AssertBlock("2026-12-15");
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The read of the last good bulletin ends at its time limit, with the run or with a fault: the persona that chooses the stories fails
    /// and counts nothing. Without a file nothing notices the end of the limit before the read has ended.
    /// </summary>
    /// <param name="end">What ends the read.</param>
    /// <param name="stored">Whether there is a bulletin.</param>
    [Theory]
    [InlineData("time limit", true)]
    [InlineData("time limit", false)]
    [InlineData("cancel", true)]
    [InlineData("cancel", false)]
    [InlineData("fault", true)]
    public async Task LastGood_ReadIsCut_StoryChoiceFailsAsync(string end, bool stored)
    {
        // Arrange: a result without a reason, which no step sends, is the fault.
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[ProgrammeSettings.LastGoodBudgetKey] = s_loaderLimit.ToString());
        if (stored)
        {
            await StoreTwoItemsAsync(rig, hours: 1);
        }

        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        TimerHold hold = rig.Time.HoldNextTimer(s_loaderLimit);

        // Act
        Task<SegmentResult> run = Task.Run(() => LastGoodAsync(rig, end == "fault" ? null : SegmentReason.NoItems, cancel.Token), TestContext.Current.CancellationToken);
        using (hold)
        {
            await hold.WaitForTimerAsync();
            if (end == "cancel")
            {
                await cancel.CancelAsync();
            }
            else if (end == "time limit")
            {
                rig.Time.Advance(s_loaderLimit);
            }
        }

        await Task.WhenAny(run);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(end == "cancel", run.IsCanceled);
        Assert.Equal(FailedWithNothing, changes.Way(PersonaId.StoryChoice));
        Assert.Equal([PersonaId.StoryChoice], changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>A run that is started by hand stores no last good bulletin, but it reads one as the scheduled run does.</summary>
    /// <param name="programmeId">The programme id.</param>
    [Theory]
    [InlineData("2026-12-15")]
    [InlineData("2026-12-15.1")]
    public async Task Preparation_NoStory_StoryChoiceCountsTheLastGoodBulletinAsync(string programmeId)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StoreTwoItemsAsync(rig, hours: 1);

        // Act
        await rig.RunAsync(programmeId);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal("done 06:45 2", changes.Of(PersonaId.StoryChoice)[^1]);
        Assert.Equal(Waits, changes.Way(PersonaId.Bulletin));
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A writer host that does not answer in a whole preparation, neither to the health checks nor to a call: only the persona that writes is
    /// failed. No headline is translated without a story, and the last good bulletin takes the place of the news.
    /// </summary>
    /// <param name="ready">Whether the writer host still answers the health check.</param>
    /// <param name="writing">The way of the persona that writes.</param>
    /// <param name="bulletin">The way of the bulletin.</param>
    /// <param name="lastWork">The end of the last work of the persona that chooses the stories: the wait for the writer host takes 1 min.</param>
    [Theory]
    [InlineData(false, "waiting - 0, failed 06:46 0", Waits, "done 06:46 ")]
    [InlineData(true, FailedWithNothing + ", working 06:45 0, failed 06:45 0, working 06:45 0, failed 06:45 0", DoneWithNothing, "done 06:45 ")]
    public async Task Preparation_WriterHostDoesNotAnswer_OnlyNewsWritingFailsAsync(bool ready, string writing, string bulletin, string lastWork)
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Configuration[WriterClientSettings.RetryDelayKey] = "00:00:00");
        await StoreTwoItemsAsync(rig.Programme, hours: 1);
        if (ready)
        {
            rig.Programme.Model.Script([.. Enumerable.Repeat(WriterStep.Abort, 6)]);
        }
        else
        {
            rig.Programme.Model.ScriptHealth([.. Enumerable.Repeat(StatusCodes.Status503ServiceUnavailable, 31)]);
        }

        // Act
        Task preparation = rig.PrepareAsync();
        for (int poll = 1; !ready && poll <= 30; poll++)
        {
            await rig.Programme.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(2));
        }

        await preparation.ConfigureAwait(true);

        // Assert
        Assert.Equal([PersonaId.NewsWriting], rig.Changes.Failed);
        Assert.Equal(writing, rig.Changes.Way(PersonaId.NewsWriting));
        Assert.Equal(bulletin, rig.Changes.Way(PersonaId.Bulletin));
        Assert.Equal(Waits, rig.Changes.Way(PersonaId.Translation));
        Assert.Equal(Waits, rig.Changes.Way(PersonaId.TranslationCheck));
        Assert.StartsWith(lastWork, rig.Changes.Of(PersonaId.StoryChoice)[^1], StringComparison.Ordinal);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>A translator that does not answer in a whole preparation: only the persona that translates is failed, and the English stories air.</summary>
    [Fact]
    public async Task Preparation_TranslatorDoesNotAnswer_OnlyTranslationFailsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Configuration[WriterClientSettings.RetryDelayKey] = "00:00:00");
        rig.Programme.Translator.Script([.. Enumerable.Repeat(WriterStep.Abort, 4)]);

        // Act
        await rig.PrepareAsync();

        // Assert
        Assert.Equal([PersonaId.Translation], rig.Changes.Failed);
        Assert.Equal(FailedWithNothing + ", working 06:45 0, failed 06:45 0", rig.Changes.Way(PersonaId.Translation));
        Assert.Equal(Waits, rig.Changes.Way(PersonaId.TranslationCheck));
        Assert.Equal("waiting - 0, working 06:45 0, working 06:45 3, done 06:45 3", rig.Changes.Way(PersonaId.Bulletin));
        Assert.Equal("done 06:45 3", rig.Changes.Of(PersonaId.NewsWriting)[^1]);
        rig.Changes.AssertNoFetchedText();
    }

    private static void WithoutRetryDelay(IDictionary<string, string?> values) => values[WriterClientSettings.RetryDelayKey] = "00:00:00";

    private static int NewsItems(SegmentResult result) => result.Entries.Count(e => e.Kind == EntryKind.NewsItem);

    /// <summary>A reply whose text holds the marker.</summary>
    private static WriterStep Reply(string text) => WriterStep.Reply(text + " " + Marker);

    /// <summary>A selection of stories and headlines that hold the marker.</summary>
    private static SelectedItems Selected(string[] stories, params string[] headlines) =>
        new([.. stories.Select((title, i) => NewsroomRig.Story("feed.example", $"en{i}", title))], stories.Length > 0 ? DirectorTestHost.MainichiFeedId : null)
        {
            FromJapanese = [.. headlines.Select((title, i) => NewsroomRig.Story("feed.example", $"ja{i}", title) with { FeedId = DirectorTestHost.JapaneseFeedId })],
        };

    /// <summary>Runs the news step alone.</summary>
    private static Task<SegmentResult> NewsAsync(ProgrammeRig rig, SelectedItems items, bool speechReady = true, CancellationToken? cancellationToken = null) =>
        rig.Create<NewsExecutor>(ProgrammeWorkflow.NewsId)
            .HandleAsync(items, new FakeWorkflowContext(ProgrammeRig.Window(speechReady)), cancellationToken ?? TestContext.Current.CancellationToken)
            .AsTask();

    /// <summary>Runs the loader of the last good bulletin alone, after a news step without a bulletin.</summary>
    private static Task<SegmentResult> LastGoodAsync(ProgrammeRig rig, SegmentReason? reason, CancellationToken cancellationToken) =>
        rig.Create<LastGoodBulletinExecutor>(ProgrammeWorkflow.LastGoodBulletinId)
            .HandleAsync(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, reason, []), new FakeWorkflowContext(ProgrammeRig.Window()), cancellationToken)
            .AsTask();

    /// <summary>Stores a last good bulletin of four entries, of which two are news items with the marker.</summary>
    private static async Task<LastGoodBulletin> StoreTwoItemsAsync(ProgrammeRig rig, int hours)
    {
        LastGoodBulletin stored = await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(hours)).ConfigureAwait(false);
        SegmentEntry item = stored.Entries[^1] with { DisplayText = "The ferry adds a late run. " + Marker };
        LastGoodBulletin bulletin = stored with { Entries = [.. stored.Entries.SkipLast(1), item, item] };
        await rig.Services.GetRequiredService<LastGoodBulletinStore>().WriteAsync(bulletin, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return bulletin;
    }
}
