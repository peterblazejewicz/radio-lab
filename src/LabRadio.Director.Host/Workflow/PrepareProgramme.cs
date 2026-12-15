// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The start message of a preparation run (data-model.md "Workflow messages"). <c>Select</c> writes it unchanged into workflow
/// state as the <see cref="ProgrammeWindow"/> (research.md R3).
/// </summary>
/// <param name="ProgrammeId"><c>yyyy-MM-dd</c>, or <c>yyyy-MM-dd.&lt;n&gt;</c> for a development run.</param>
/// <param name="StartAt">The programme start.</param>
/// <param name="HardOutAt">The hard out.</param>
/// <param name="SpeechReady">Whether the speech agent was ready at the start of preparation.</param>
internal sealed record PrepareProgramme(string ProgrammeId, DateTimeOffset StartAt, DateTimeOffset HardOutAt, bool SpeechReady);

/// <summary>Where the programme window is kept in workflow state: the shared scope that later executors read (research.md R3).</summary>
internal static class ProgrammeWindow
{
    /// <summary>The shared state scope.</summary>
    public const string ScopeName = "programme";

    /// <summary>The state key of the window.</summary>
    public const string StateKey = "window";
}
