// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The start message of a preparation run. <c>Select</c> writes it unchanged into workflow
/// state as the <see cref="ProgrammeWindow"/>.
/// </summary>
/// <param name="Block">The block that is prepared: its window and which parts it has.</param>
/// <param name="SpeechReady">Whether the speech agent was ready at the start of preparation.</param>
/// <param name="FeedId">The feed id of the one show that a development run may play; null when the turn of the shows decides.</param>
internal sealed record PrepareProgramme(Block Block, bool SpeechReady, string? FeedId = null)
{
    /// <summary>Gets the programme id: the id of the block.</summary>
    [JsonIgnore]
    public string ProgrammeId => this.Block.Id;

    /// <summary>Gets the programme start.</summary>
    [JsonIgnore]
    public DateTimeOffset StartAt => this.Block.PlannedStart;

    /// <summary>Gets the hard out.</summary>
    [JsonIgnore]
    public DateTimeOffset HardOutAt => this.Block.End;
}

/// <summary>Where the programme window is kept in workflow state: the shared scope that later executors read.</summary>
internal static class ProgrammeWindow
{
    /// <summary>The shared state scope.</summary>
    public const string ScopeName = "programme";

    /// <summary>The state key of the window.</summary>
    public const string StateKey = "window";
}
