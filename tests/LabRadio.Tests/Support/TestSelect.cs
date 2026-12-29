// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Support;

/// <summary>Builds <c>Select</c> over a state root with the embedded wire list and the valid test feed settings.</summary>
internal static class TestSelect
{
    /// <summary>Creates the executor.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="time">The clock.</param>
    /// <param name="change">Changes to the configuration values.</param>
    /// <param name="logger">The logger of the executor; none when it is not given.</param>
    /// <returns>The executor.</returns>
    public static SelectExecutor Create(string stateRoot, TimeProvider time, Action<Dictionary<string, string?>>? change = null, ILogger<SelectExecutor>? logger = null)
    {
        StateRootPaths paths = new(stateRoot);
        return new SelectExecutor(
            ProgrammeWorkflow.SelectId,
            TestSettings.CreateItemStore(stateRoot, time, NullLogger<ItemStore>.Instance),
            GateData.LoadWireCredits(),
            TestGate.Data,
            new AsRunReader(paths, NullLogger<AsRunReader>.Instance),
            new FetchStateStore(paths),
            TestSettings.FeedList(TestSettings.Configuration(stateRoot, change: change), time),
            time,
            logger ?? NullLogger<SelectExecutor>.Instance);
    }
}
