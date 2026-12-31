// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>Builds <c>Select</c> over a state root with the embedded wire list and the valid test feed settings.</summary>
internal static class TestSelect
{
    /// <summary>Creates the executor.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="time">The clock.</param>
    /// <param name="change">Changes to the configuration values.</param>
    /// <param name="logger">The logger of the executor; none when it is not given.</param>
    /// <param name="reservations">What the programmes hold; null for what the state root tells.</param>
    /// <returns>The executor.</returns>
    public static SelectExecutor Create(
        string stateRoot,
        TimeProvider time,
        Action<Dictionary<string, string?>>? change = null,
        ILogger<SelectExecutor>? logger = null,
        Reservations? reservations = null)
    {
        ItemStore store = TestSettings.CreateItemStore(stateRoot, time, NullLogger<ItemStore>.Instance);
        AsRunIndex asRun = new(new StateRootPaths(stateRoot), TimeProvider.System, NullLogger<AsRunIndex>.Instance);
        IOptions<FeedListSettings> feeds = TestSettings.FeedList(TestSettings.Configuration(stateRoot, change: change), time);
        return new SelectExecutor(
            ProgrammeWorkflow.SelectId,
            new ItemFilter(store, asRun, GateData.LoadWireCredits()),
            new JapaneseHeadlines(store, TestGate.Data),
            CreateChoice(stateRoot, time, feeds),
            feeds,
            reservations ?? TestSettings.CreateReservations(stateRoot, time),
            TestSettings.CreateNewsroomStatus(TimeProvider.System),
            time,
            logger ?? NullLogger<SelectExecutor>.Instance);
    }

    /// <summary>Creates the choice of the stories.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="time">The clock of the item store and of the indexes.</param>
    /// <param name="feeds">The feed list.</param>
    /// <returns>The choice.</returns>
    public static StoryChoice CreateChoice(string stateRoot, TimeProvider time, IOptions<FeedListSettings> feeds)
    {
        StateRootPaths paths = new(stateRoot);
        return new StoryChoice(
            TestSettings.CreateItemStore(stateRoot, time, NullLogger<ItemStore>.Instance),
            new AsRunIndex(paths, time, NullLogger<AsRunIndex>.Instance),
            new GateResultIndex(paths, time, NullLogger<GateResultIndex>.Instance),
            new FetchStateStore(paths),
            TestGate.Data,
            feeds);
    }

    /// <summary>Appends the result of the check of an item's text to the log of the check results.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="programmeId">The programme of the check.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="verdict">The verdict.</param>
    /// <returns>A task that completes when the row is written.</returns>
    public static Task CheckedAsync(string stateRoot, string programmeId, string itemId, GateVerdict verdict) =>
        JsonLines.AppendAsync(
            new StateRootPaths(stateRoot).GateResults,
            new GateResult(itemId, verdict, verdict == GateVerdict.Drop ? GateRule.Number : null, Token: null, OverlapScore: 0, programmeId, DirectorTestHost.MainichiFeedId, new DateTimeOffset(2026, 12, 14, 6, 50, 0, TimeSpan.Zero)),
            TestContext.Current.CancellationToken);
}
