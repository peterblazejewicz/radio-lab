// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using LabRadio.Contracts;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// The states of the personas in the recorded run of <see cref="NewsroomRig"/>, from the read of the feeds to the end of the programme, and
/// what the next preparation and a restart do to them. A persona whose work is not reported yet fails its own row of the first test.
/// </summary>
/// <param name="recorded">The director after the recorded run.</param>
public sealed class PersonaStatesTests(PersonaStatesTests.RecordedRun recorded) : IClassFixture<PersonaStatesTests.RecordedRun>
{
    /// <summary>
    /// Each persona waits, works from the time of its first piece and is done in the end, with the start of its last work and what it has
    /// passed on since the preparation began.
    /// </summary>
    /// <param name="persona">The persona.</param>
    /// <param name="startedAt">The minute of the start: that of the preparation, or that of the programme.</param>
    /// <param name="count">What it has passed on.</param>
    /// <param name="lastStart">The minute of the start of its last work, when that is another one: that of the sign-off.</param>
    [Theory]
    [InlineData(PersonaId.FeedIntake, "06:45", 10)]
    [InlineData(PersonaId.ItemFilter, "06:45", 6)]
    [InlineData(PersonaId.NewsWriting, "06:45", 3)]
    [InlineData(PersonaId.Bulletin, "06:45", 4)]
    [InlineData(PersonaId.StoryChoice, "06:45", 5)]
    [InlineData(PersonaId.Continuity, "06:45", 4)]
    [InlineData(PersonaId.Pronunciation, "06:45", 16)]
    [InlineData(PersonaId.Recordings, "06:45", 6)]
    [InlineData(PersonaId.Voice, "06:45", 16)]
    [InlineData(PersonaId.Playout, "07:00", 22)]
    [InlineData(PersonaId.AsRunRecord, "07:00", 45, "07:59")]
    [InlineData(PersonaId.JapaneseHeadlines, "06:45", 4)]
    [InlineData(PersonaId.Translation, "06:45", 4)]
    [InlineData(PersonaId.TranslationCheck, "06:45", 1)]
    [InlineData(PersonaId.PodcastChoice, "06:45", 1)]
    public void Programme_PersonaHasWork_GoesFromWaitingOverWorkingToDone(PersonaId persona, string startedAt, int count, string? lastStart = null)
    {
        // Arrange & Act
        IReadOnlyList<string> states = recorded.Rig.Changes.Of(persona);

        // Assert
        Assert.Equal(["waiting - 0", $"working {startedAt} 0"], states.Take(2));
        Assert.Equal($"done {lastStart ?? startedAt} {count}", states[^1]);
    }

    /// <summary>No state of the run has a text of a feed, a pair or an episode, although each text that airs has the marker, except four lines of the station.</summary>
    [Fact]
    public void Programme_TextsHoldAMarker_NoStateHasOne()
    {
        // Arrange & Act
        IEnumerable<EntryKind> unmarked = recorded.Order.Entries.Where(e => !e.DisplayText.Contains(Marker, StringComparison.Ordinal)).Select(e => e.Kind);

        // Assert
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Link, EntryKind.SignOff], unmarked);
        recorded.Rig.Changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A preparation, a scheduled one or one started by hand, makes every persona wait again before it does anything else; only the one that
    /// reads the feeds keeps its state, its start time and its count.
    /// </summary>
    /// <param name="scheduled">Whether the preparation is the scheduled one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preparation_EveryPersonaHasWorked_ResetsAllButFeedIntakeAsync(bool scheduled)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        int before = WorkOnce(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        await (scheduled ? rig.PrepareScheduledAsync() : rig.RunAsync("2026-12-15.1")).ConfigureAwait(true);

        // Assert
        AssertReset(rig, before);
    }

    /// <summary>A preparation that goes on from a checkpoint after a restart resets the states as the others do.</summary>
    [Fact]
    public async Task Preparation_ResumedAndEveryPersonaHasWorked_ResetsAllButFeedIntakeAsync()
    {
        // Arrange
        using ProgrammeRig first = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        await first.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        first.Model.Script(WriterStep.Reply("The hall opens."));
        using TimerHold kill = await first.KillAtAsync(TimeSpan.FromMinutes(3));
        using ProgrammeRig rig = await first.RestartOnCopyAsync();
        int before = WorkOnce(rig);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        rig.AssertResumed(step: 2);
        AssertReset(rig, before);
    }

    /// <summary>The first read of a feed after the start of a preparation begins a new count, with its own start time.</summary>
    [Fact]
    public async Task FeedRead_AfterAPreparation_BeginsANewCountAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        await rig.PrepareAsync();
        IReadOnlyList<string> before = rig.Changes.Of(PersonaId.FeedIntake);
        rig.Feeds.Script(NewsroomRig.FirstFeed, FeedAnswer.Text(FeedBodies.News(NewsroomRig.Story("feed.example", "5", "Tram returns"))));

        // Act
        rig.Programme.Time.Advance(NewsroomRig.FirstFeedInterval);
        await rig.Programme.Time.WaitForTimerAsync(NewsroomRig.FirstFeedInterval, TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<string> states = rig.Changes.Of(PersonaId.FeedIntake);
        Assert.Equal("done 06:45 10", before[^1]);
        Assert.Equal("working 09:45 0", states.ElementAtOrDefault(before.Count));
        Assert.Equal("done 09:45 1", states[^1]);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>After a restart every persona waits, also when the director finds a programme that has aired and feeds that are not due.</summary>
    [Fact]
    public async Task Restart_ProgrammeHasAired_EveryPersonaWaitsAsync()
    {
        // Arrange & Act
        using ProgrammeRig restarted = await recorded.Rig.Programme.RestartOnCopyAsync();
        await restarted.Time.WaitForTimerAsync(ProgrammeRig.Now + NewsroomRig.FirstFeedInterval - restarted.Time.GetUtcNow(), TestContext.Current.CancellationToken);

        // Assert
        ImmutableArray<PersonaState> states = Assert.Single(restarted.Host.Newsroom.Kept);
        Assert.Equal(Enumerable.Repeat("waiting - 0", 16), states.Select(Text));
        restarted.Host.Newsroom.AssertNoFetchedText();
    }

    /// <summary>Gives every persona one piece of work that ends well, so that each has something to lose.</summary>
    /// <returns>The number of kept changes after it.</returns>
    private static int WorkOnce(ProgrammeRig rig)
    {
        NewsroomStatus status = rig.Services.GetRequiredService<NewsroomStatus>();
        foreach (PersonaId persona in Enum.GetValues<PersonaId>())
        {
            using PersonaWork work = status.Begin(persona);
            work.Add(1);
            work.Done();
        }

        IReadOnlyList<ImmutableArray<PersonaState>> kept = rig.Host.Newsroom.Kept;
        Assert.Equal(Enumerable.Repeat("done 06:45 1", 16), kept[^1].Select(Text));
        return kept.Count;
    }

    /// <summary>
    /// Checks that the first 15 changes after a number of them make 15 personas wait, one by one, and leave the one that reads the feeds, and
    /// that no state holds a text.
    /// </summary>
    private static void AssertReset(ProgrammeRig rig, int before)
    {
        Assert.Equal(["done 06:45 1", .. Enumerable.Repeat("waiting - 0", 15)], rig.Host.Newsroom.Kept[before + 14].Select(Text));
        rig.Host.Newsroom.AssertNoFetchedText();
    }

    /// <summary>The director after the recorded run, which the tests only read.</summary>
    public sealed class RecordedRun : IAsyncLifetime
    {
        internal NewsroomRig Rig { get; private set; } = null!;

        internal RunningOrder Order { get; private set; } = null!;

        /// <inheritdoc/>
        public async ValueTask InitializeAsync()
        {
            this.Rig = await NewsroomRig.StartAsync().ConfigureAwait(false);
            this.Order = await this.Rig.RunProgrammeAsync().ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            this.Rig.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
