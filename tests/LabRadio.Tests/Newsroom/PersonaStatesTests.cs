// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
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
    private const string FirstBlock = "2026-12-15T0700";
    private const string SecondBlock = "2026-12-15T0800";

    /// <summary>
    /// Each persona waits, works from the time of its first piece and is done in the end, with the start of its last work and what it has
    /// passed on since the preparation began.
    /// </summary>
    /// <param name="persona">The persona.</param>
    /// <param name="startedAt">The minute of the start: that of the preparation, or that of the programme.</param>
    /// <param name="count">What it has passed on.</param>
    /// <param name="lastStart">The minute of the start of its last work, when that is another one: that of the sign-off, or of the broadcast day.</param>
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
    [InlineData(PersonaId.Timetable, "06:45", 1, "07:00")]
    public void Programme_PersonaHasWork_GoesFromWaitingOverWorkingToDone(PersonaId persona, string startedAt, int count, string? lastStart = null)
    {
        // Arrange & Act
        IReadOnlyList<string> states = recorded.Rig.Changes.Of(persona);

        // Assert
        Assert.Equal(["waiting - 0", $"working {startedAt} 0"], states.Take(2));
        Assert.Equal($"done {lastStart ?? startedAt} {count}", states[^1]);
    }

    /// <summary>
    /// A persona names the block of the day from its first piece on, and none while it waits. The reads of the feeds and the layout of the day
    /// belong to no block.
    /// </summary>
    [Fact]
    public void Programme_PersonaWorks_NamesTheBlock()
    {
        // Arrange & Act
        IReadOnlyList<ImmutableArray<PersonaState>> kept = recorded.Rig.Changes.Kept;

        // Assert
        Assert.Equal(["", .. Enumerable.Repeat(FirstBlock, 14), ""], kept[^1].Select(s => s.Block));
        Assert.All(
            kept.SelectMany(states => states),
            s => Assert.Equal(s.State == WorkState.Waiting || s.Id is PersonaId.FeedIntake or PersonaId.Timetable ? "" : FirstBlock, s.Block));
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
    /// A preparation, a scheduled one or one started by hand, makes the personas of a preparation wait again before it does anything else. The
    /// one that reads the feeds, the two of the air and the one that lays out the day keep their state, their start time and their count.
    /// </summary>
    /// <param name="scheduled">Whether the preparation is the scheduled one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preparation_EveryPersonaHasWorked_ResetsThoseOfAPreparationAsync(bool scheduled)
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
    public async Task Preparation_ResumedAndEveryPersonaHasWorked_ResetsThoseOfAPreparationAsync()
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

    /// <summary>
    /// A preparation that starts beside another one resets the personas that do not work at that moment, also those whose last work was for
    /// the other one. A persona that works for the other one keeps its state, its count and its block.
    /// </summary>
    [Fact]
    public async Task Preparation_AnotherOneRuns_ResetsOnlyWhoDoesNotWorkAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        Task first = PrepareAsync(rig, FirstBlock);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        WorkOnce(rig, FirstBlock);
        using PersonaWork voice = rig.Services.GetRequiredService<NewsroomStatus>().For(FirstBlock).Begin(PersonaId.Voice);
        voice.Add(2);

        // Act
        Task second = PrepareAsync(rig, SecondBlock);
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        ImmutableArray<PersonaState> states = rig.Host.Newsroom.Kept[^1];
        runs.End(FirstBlock);
        runs.End(SecondBlock);
        await Task.WhenAll(first, second);

        // Assert
        Assert.Equal(("working 06:45 3", FirstBlock), Assert.Single(states.Where(s => s.Id == PersonaId.Voice).Select(s => (Text(s), s.Block))));
        AssertReset(states, FirstBlock, except: PersonaId.Voice);
    }

    /// <summary>Of two preparations that start at the same moment each makes the reset, so that neither leaves it to the other one.</summary>
    [Fact]
    public async Task Preparation_TwoStartAtOnce_ResetTheStatesAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        WorkOnce(rig, "2026-12-15T0600");

        // Act
        Task both = Task.WhenAll(PrepareAsync(rig, FirstBlock), PrepareAsync(rig, SecondBlock));
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        ImmutableArray<PersonaState> states = rig.Host.Newsroom.Kept[^1];
        runs.End(FirstBlock);
        runs.End(SecondBlock);
        await both.ConfigureAwait(true);

        // Assert
        AssertReset(states, "2026-12-15T0600");
    }

    /// <summary>
    /// A block is prepared while the one before it is on air. At any moment of the preparation each persona names the block that its own work
    /// is for: the two of the air that on air, one of the preparation that in preparation once it has begun, and none before that. The start
    /// of the preparation changes nothing for the two of the air, and none of the states has a fetched text.
    /// </summary>
    /// <param name="seconds">
    /// The seconds of a time limit in the preparation; the look comes where the first step with this limit begins. In this order: the news, the
    /// first text, its recording, the pairs or the episode, and the running order.
    /// </param>
    /// <param name="begun">Personas that have begun by then, among them those of the step before.</param>
    [Theory]
    [InlineData(600, PersonaId.ItemFilter, PersonaId.StoryChoice, PersonaId.JapaneseHeadlines)]
    [InlineData(20, PersonaId.ItemFilter, PersonaId.StoryChoice, PersonaId.JapaneseHeadlines, PersonaId.NewsWriting, PersonaId.Bulletin)]
    [InlineData(30, PersonaId.NewsWriting, PersonaId.Bulletin, PersonaId.Pronunciation, PersonaId.Voice)]
    [InlineData(60, PersonaId.Pronunciation, PersonaId.Voice, PersonaId.Translation, PersonaId.TranslationCheck)]
    [InlineData(180, PersonaId.Translation, PersonaId.TranslationCheck, PersonaId.Recordings, PersonaId.PodcastChoice)]
    public async Task Preparation_AnotherBlockIsOnAir_EachPersonaNamesItsOwnBlockAsync(int seconds, params PersonaId[] begun)
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(TwoMoreBlocks);
        TrackingTimeProvider time = rig.Programme.Time;
        RunningOrder onAir = await rig.StartProgrammeAsync();
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(onAir.Entries[0].GapAfter), TestContext.Current.CancellationToken);
        await rig.ScriptMoreNewsAsync();
        PersonaState[] air = [.. rig.Changes.Kept[^1].Where(IsOfTheAir)];
        Block next = rig.Programme.Services.GetRequiredService<Timetable>().BlocksOf(new DateOnly(2026, 12, 15)).Single(b => b.Id == SecondBlock);
        using TimerHold moment = time.HoldNextTimer(TimeSpan.FromSeconds(seconds));

        // Act
        Task preparation = Task.Run(() => rig.Programme.Services.GetRequiredService<PreparationRunner>().PrepareAsync(next, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        await moment.WaitForTimerAsync();
        ImmutableArray<PersonaState> states = rig.Changes.Kept[^1];
        moment.Dispose();
        await preparation.ConfigureAwait(true);

        // Assert
        Assert.Equal(["working 07:00 1", "done 07:00 2"], air.Select(Text));
        Assert.Equal(air, states.Where(IsOfTheAir));
        Assert.All(air, s => Assert.Equal(FirstBlock, s.Block));
        Assert.All(states.Where(s => s.Id is PersonaId.FeedIntake or PersonaId.Timetable), s => Assert.Equal("", s.Block));
        PersonaState[] ofPreparation = [.. states.Where(s => !IsOfTheAir(s) && s.Id is not (PersonaId.FeedIntake or PersonaId.Timetable))];
        Assert.All(ofPreparation, s => Assert.Equal(s.State == WorkState.Waiting ? "" : SecondBlock, s.Block));
        Assert.Subset(ofPreparation.Where(s => s.Block == SecondBlock).Select(s => s.Id).ToHashSet(), begun.ToHashSet());
        rig.Changes.AssertNoFetchedText();

        static bool IsOfTheAir(PersonaState persona) => persona.Id is PersonaId.Playout or PersonaId.AsRunRecord;
    }

    /// <summary>
    /// The day is laid out at the start of the director, also when its broadcast day has begun, and again at the start of each broadcast day,
    /// with a new count: that of the blocks of the day.
    /// </summary>
    /// <param name="startAt">The time of the start.</param>
    /// <param name="hours">The hours to the next start of a broadcast day.</param>
    /// <param name="expected">The way of the persona up to that of the day after it.</param>
    [Theory]
    [InlineData("2026-12-15T05:00:00Z", 2, "waiting - 0, working 05:00 0, working 05:00 2, done 05:00 2, waiting - 0, working 07:00 0, working 07:00 2, done 07:00 2, waiting - 0, working 07:00 0, working 07:00 2, done 07:00 2")]
    [InlineData("2026-12-15T07:00:00Z", 24, "waiting - 0, working 07:00 0, working 07:00 2, done 07:00 2, waiting - 0, working 07:00 0, working 07:00 2, done 07:00 2, waiting - 0, working 07:00 0, working 07:00 2, done 07:00 2")]
    public async Task Timetable_DayAfterDay_IsLaidOutAtTheStartOfEachAsync(string startAt, int hours, string expected)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(DateTimeOffset.Parse(startAt, CultureInfo.InvariantCulture), values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "09:00"));
        NewsroomStatus status = TestSettings.CreateNewsroomStatus(rig.Time);
        NewsroomChanges changes = new(status);
        using DayLayout layout = new(rig.Timetable, rig.Clock, status, rig.Time);

        // Act
        await layout.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromHours(hours));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromHours(24));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(24), TestContext.Current.CancellationToken);
        await layout.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, changes.Way(PersonaId.Timetable));
        Assert.Equal([""], changes.BlocksOf(PersonaId.Timetable));
        changes.AssertOthersWaited(PersonaId.Timetable);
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

    /// <summary>
    /// After a restart every persona waits but the one that lays out the day, also when the director finds a programme that has aired and feeds
    /// that are not due.
    /// </summary>
    [Fact]
    public async Task Restart_ProgrammeHasAired_OnlyTheDayIsLaidOutAsync()
    {
        // Arrange & Act
        using ProgrammeRig restarted = await recorded.Rig.Programme.RestartOnCopyAsync();
        await restarted.Time.WaitForTimerAsync(ProgrammeRig.Now + NewsroomRig.FirstFeedInterval - restarted.Time.GetUtcNow(), TestContext.Current.CancellationToken);

        // Assert
        NewsroomChanges changes = restarted.Host.Newsroom;
        await Eventually.HoldsAsync(() => changes.Way(PersonaId.Timetable) == "waiting - 0, working 07:59 0, working 07:59 1, done 07:59 1");
        changes.AssertOthersWaited(PersonaId.Timetable);
    }

    /// <summary>Two blocks after that of the recorded run, at 08:00 and at 09:00; the last one repeats the show of the first one.</summary>
    private static void TwoMoreBlocks(WebApplicationBuilder builder)
    {
        Dictionary<string, string?> values = new() { [ProgrammeSettings.OnAirEndKey] = "11:00" };
        DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(8, 0), News: true, Pairs: true, [DirectorTestHost.PodcastShow.Id], Repeats: null));
        DirectorTestHost.AddBlock(values, 2, new TimetableEntry(new TimeOnly(9, 0), News: true, Pairs: true, [], Repeats: new TimeOnly(7, 0)));
        builder.Configuration.AddInMemoryCollection(values);
    }

    /// <summary>Starts the preparation of the scheduled programme under the id of another block.</summary>
    private static Task PrepareAsync(ProgrammeRig rig, string blockId) =>
        rig.Services.GetRequiredService<PreparationRunner>().PrepareAsync(rig.Scheduled with { Id = blockId }, TestContext.Current.CancellationToken);

    /// <summary>Gives every persona one piece of work for a block that ends well, so that each has something to lose.</summary>
    /// <returns>The number of kept changes after it.</returns>
    private static int WorkOnce(ProgrammeRig rig, string blockId = FirstBlock)
    {
        NewsroomReports reports = rig.Services.GetRequiredService<NewsroomStatus>().For(blockId);
        foreach (PersonaId persona in Enum.GetValues<PersonaId>())
        {
            using PersonaWork work = reports.Begin(persona);
            work.Add(1);
            work.Done();
        }

        IReadOnlyList<ImmutableArray<PersonaState>> kept = rig.Host.Newsroom.Kept;
        Assert.Equal(Enumerable.Repeat("done 06:45 1", 16), kept[^1].Select(Text));
        return kept.Count;
    }

    /// <summary>
    /// Checks that the first 12 changes after a number of them make the 12 personas of a preparation wait, one by one, and leave the others,
    /// and that no state holds a text.
    /// </summary>
    private static void AssertReset(ProgrammeRig rig, int before)
    {
        AssertReset(rig.Host.Newsroom.Kept[before + 11], FirstBlock);
        rig.Host.Newsroom.AssertNoFetchedText();
    }

    /// <summary>
    /// Checks that the 12 personas of a preparation wait for no block, one of them left out, and that the others are done with their one piece
    /// for a block.
    /// </summary>
    private static void AssertReset(ImmutableArray<PersonaState> states, string workedFor, PersonaId? except = null)
    {
        PersonaId[] kept = [PersonaId.FeedIntake, PersonaId.Playout, PersonaId.AsRunRecord, PersonaId.Timetable];
        Assert.Equal(16, states.Length);
        Assert.All(
            states.Where(s => s.Id != except),
            s => Assert.Equal(kept.Contains(s.Id) ? ("done 06:45 1", workedFor) : ("waiting - 0", ""), (Text(s), s.Block)));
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
