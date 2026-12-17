// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Source;

namespace LabRadio.Tests.Support;

/// <summary>The restatement gate over the embedded data files, for the Mainichi feed on a placeholder host.</summary>
internal static class TestGate
{
    /// <summary>The placeholder feed host of the gate tests.</summary>
    public const string FeedHost = "mainichi.example";

    private static readonly Lazy<GateData> s_data = new(GateData.LoadEmbedded);

    /// <summary>Gets the embedded gate data.</summary>
    public static GateData Data => s_data.Value;

    /// <summary>Creates the gate.</summary>
    /// <returns>The gate.</returns>
    public static RestatementGate Create() => new(Data, MainichiFeed.SourceName, FeedHost);

    /// <summary>Checks one brief against its title.</summary>
    /// <param name="text">The brief text.</param>
    /// <param name="title">The source title.</param>
    /// <returns>The gate check.</returns>
    public static GateCheck Check(string text, string title) => Create().Check(new Brief("item-1", text), [title]);
}
