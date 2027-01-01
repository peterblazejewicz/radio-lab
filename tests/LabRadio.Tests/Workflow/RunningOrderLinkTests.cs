// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for the pairs link and the podcast link of <c>RunningOrderExecutor</c>.</summary>
public sealed class RunningOrderLinkTests
{
    private const string IdentText = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string SignOffText = "This is Lab Radio. That is the end of today's programme.";
    private const string PairsLinkTwo = "Now, two sentences in Japanese.";
    private const string PodcastLinkText = "And now, Example Show, from Example Publisher.";
    private static readonly string s_keyA = new('a', 64);
    private static readonly string s_keyB = new('b', 64);
    private static readonly string s_keyC = new('c', 64);
    private static readonly string s_keyD = new('d', 64);

    private static SegmentResult NewsOmitted { get; } = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    private static SegmentResult PodcastOmitted { get; } = new(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []);

    /// <summary>The pairs link names the number of pairs in the unit as an English word, with the singular form for one pair.</summary>
    /// <param name="count">The number of pairs.</param>
    /// <param name="expected">The expected link text.</param>
    [Theory]
    [InlineData(1, "Now, one sentence in Japanese.")]
    [InlineData(2, "Now, two sentences in Japanese.")]
    [InlineData(3, "Now, three sentences in Japanese.")]
    [InlineData(4, "Now, four sentences in Japanese.")]
    [InlineData(5, "Now, five sentences in Japanese.")]
    public async Task HandleAsync_PairsUnit_LinkNamesTheCountAsync(int count, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        await rig.RunningOrderAsync(NewsOmitted, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, count), PodcastOmitted);

        // Assert
        RunningOrder order = await ReadAsync(rig);
        Assert.Equal((EntryKind.Link, 1, expected), (order.Entries[1].Kind, order.Entries[1].Unit, order.Entries[1].DisplayText));
        Assert.Equal([IdentText, expected, SignOffText], rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>A pairs unit of the most pairs that the selection gives has a pairs link: the number words reach that count.</summary>
    [Fact]
    public async Task HandleAsync_PairsUnitOfMaxPairs_RendersTheLinkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, PairSelection.MaxPairs), PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = await ReadAsync(rig);
        Assert.Equal((EntryKind.Link, 1), (order.Entries[1].Kind, order.Entries[1].Unit));
    }

    /// <summary>
    /// The podcast link is made from the podcast feed's show title and publisher; the <c>speak</c> calls go one after another in the
    /// order ident, pairs link, podcast link, sign-off; each link is stored as <c>audio/&lt;key&gt;.wav</c> and in the phrase index.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PairsAndPodcast_RendersBothLinksInOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);

        // Act
        await rig.RunningOrderAsync(NewsOmitted, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, 2), RunningOrderExecutorTests.Podcast());

        // Assert
        RunningOrder order = await ReadAsync(rig);
        RunningOrderEntry[] links = [.. order.Entries.Where(e => e.Kind == EntryKind.Link)];
        Assert.Equal([PairsLinkTwo, PodcastLinkText], links.Select(e => e.DisplayText));
        Assert.Equal([IdentText, PairsLinkTwo, PodcastLinkText, SignOffText], rig.Speech.Calls.Select(c => c.Text));
        PhraseIndex phrases = rig.Services.GetRequiredService<PhraseIndex>();
        foreach (RunningOrderEntry link in links)
        {
            Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "audio", link.AudioKey + ".wav")));
            Assert.Equal(new PhraseEntry(link.AudioKey, 0.5), await phrases.LookupAsync(link.DisplayText, TestContext.Current.CancellationToken));
        }
    }

    /// <summary>With the speech host down, both links come from the phrase index and no <c>speak</c> call is made.</summary>
    [Fact]
    public async Task HandleAsync_SpeechDown_TakesTheLinksFromThePhraseIndexAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, PairsLinkTwo, s_keyB, 2);
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, PodcastLinkText, s_keyC, 4);
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, SignOffText, s_keyD, 5);

        // Act
        await rig.RunningOrderAsync(
            NewsOmitted,
            RunningOrderExecutorTests.Pairs(SegmentStatus.Fallback, 2),
            RunningOrderExecutorTests.Podcast(),
            new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        RunningOrder order = await ReadAsync(rig);
        Assert.Equal([(s_keyB, 2.0), (s_keyC, 4.0)], order.Entries.Where(e => e.Kind == EntryKind.Link).Select(e => (e.AudioKey, e.Seconds)));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>A pairs link whose <c>speak</c> fails and that is not in the phrase index is left out: the pairs unit starts with its first pair.</summary>
    [Fact]
    public async Task HandleAsync_PairsLinkMissing_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        await rig.RunningOrderAsync(NewsOmitted, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, 2), RunningOrderExecutorTests.Podcast());

        // Assert
        RunningOrder order = await ReadAsync(rig);
        Assert.Equal(
            [EntryKind.Ident, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff],
            order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 1, 1, 1, 2, 2, 3], order.Entries.Select(e => e.Unit));
        Assert.Equal(PodcastLinkText, order.Entries[5].DisplayText);
    }

    /// <summary>A podcast link whose <c>speak</c> fails and that is not in the phrase index is left out: the podcast unit starts with the episode.</summary>
    [Fact]
    public async Task HandleAsync_PodcastLinkMissing_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        await rig.RunningOrderAsync(NewsOmitted, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, 2), RunningOrderExecutorTests.Podcast());

        // Assert
        RunningOrder order = await ReadAsync(rig);
        Assert.Equal(
            [EntryKind.Ident, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Episode, EntryKind.SignOff],
            order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 1, 1, 1, 1, 2, 3], order.Entries.Select(e => e.Unit));
        Assert.Equal([IdentText, PairsLinkTwo, PodcastLinkText, SignOffText], rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// Pairs in Japanese only with the speech host down and no pairs link in the phrase index give the pairs unit without its link.
    /// </summary>
    [Fact]
    public async Task HandleAsync_JapaneseOnlyPairsSpeechDownNoLinkInIndex_WritesTheUnitWithoutTheLinkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, SignOffText, s_keyD, 5);

        // Act
        await rig.RunningOrderAsync(
            NewsOmitted,
            RunningOrderExecutorTests.Pairs(SegmentStatus.Fallback, 2),
            PodcastOmitted,
            new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        RunningOrder order = await ReadAsync(rig);
        Assert.Equal([EntryKind.Ident, EntryKind.PairJapanese, EntryKind.PairJapanese, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 1, 2], order.Entries.Select(e => e.Unit));
    }

    private static async Task<RunningOrder> ReadAsync(ProgrammeRig rig) =>
        (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken).ConfigureAwait(false))!;
}
