// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>Takes the reports of the work for one block, from <see cref="NewsroomStatus.For"/>, or of work that belongs to none.</summary>
/// <param name="status">The status that gets the reports.</param>
/// <param name="blockId">The id of the block; empty for none.</param>
internal sealed class NewsroomReports(NewsroomStatus status, string blockId)
{
    /// <summary>
    /// Begins a piece of work. Declare it with <c>using</c>: unless the caller says <see cref="PersonaWork.Done"/> or
    /// <see cref="PersonaWork.Undo"/>, it has failed when the caller leaves it.
    /// </summary>
    /// <param name="persona">The persona that works.</param>
    /// <returns>The open piece.</returns>
    public PersonaWork Begin(PersonaId persona) => status.Begin(persona, blockId, tentative: false);

    /// <summary>
    /// Begins a piece of work that is undone, not failed, when the caller leaves it without a word. It is for a call that two personas share,
    /// where a cut call is the failure of the other one. Such a piece fails with <see cref="PersonaWork.Fault"/> and then
    /// <see cref="PersonaWork.Done"/>.
    /// </summary>
    /// <param name="persona">The persona that works.</param>
    /// <returns>The open piece.</returns>
    public PersonaWork BeginTentative(PersonaId persona) => status.Begin(persona, blockId, tentative: true);

    /// <summary>Reports a piece of work that could not start: it begins and fails at once, in one change.</summary>
    /// <param name="persona">The persona that should have worked.</param>
    public void Fail(PersonaId persona) => status.Fail(persona, blockId);
}
