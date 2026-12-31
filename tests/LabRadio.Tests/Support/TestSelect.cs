// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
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
        StateRootPaths paths = new(stateRoot);
        ItemStore store = TestSettings.CreateItemStore(stateRoot, time, NullLogger<ItemStore>.Instance);
        AsRunIndex asRun = new(paths, TimeProvider.System, NullLogger<AsRunIndex>.Instance);
        IOptions<FeedListSettings> feeds = TestSettings.FeedList(TestSettings.Configuration(stateRoot, change: change), time);
        return new SelectExecutor(
            ProgrammeWorkflow.SelectId,
            new ItemFilter(store, asRun, GateData.LoadWireCredits()),
            new JapaneseHeadlines(store, TestGate.Data),
            new StoryChoice(store, asRun, new FetchStateStore(paths), TestGate.Data, feeds),
            feeds,
            reservations ?? TestSettings.CreateReservations(stateRoot, time),
            TestSettings.CreateNewsroomStatus(TimeProvider.System),
            time,
            logger ?? NullLogger<SelectExecutor>.Instance);
    }
}
