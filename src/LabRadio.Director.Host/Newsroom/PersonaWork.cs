// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>
/// One piece of the work of a persona, open from <see cref="NewsroomReports.Begin"/> until the caller says how it ended. A piece that is
/// disposed before that has failed, because an exception, a time limit or a cancel left it; a tentative one is undone instead. The first
/// word on the end counts, and every call after it does nothing. No call blocks or throws.
/// </summary>
/// <param name="status">The status that the piece belongs to.</param>
/// <param name="persona">The persona that works.</param>
/// <param name="tentative">Whether a disposal without a word undoes the piece.</param>
internal sealed class PersonaWork(NewsroomStatus status, PersonaId persona, bool tentative) : IDisposable
{
    /// <summary>Adds to the count of the persona; the piece goes on.</summary>
    /// <param name="count">What to add.</param>
    public void Add(int count) => status.Report(persona, record => record.Add(this, count));

    /// <summary>Reports a fault that does not end the piece: the persona is failed when it stops working, also when the piece ends well.</summary>
    public void Fault() => status.Report(persona, record => record.Fault(this));

    /// <summary>Ends the piece well, also when it had nothing to pass on.</summary>
    public void Done() => status.Report(persona, record => record.End(this, failed: false));

    /// <summary>
    /// Takes the piece away with its count and its faults, as if it had never begun. The persona gets back its state, its start time and its
    /// count; what other pieces did meanwhile stays.
    /// </summary>
    public void Undo() => status.Report(persona, record => record.Undo(this));

    /// <summary>Ends a piece of which nothing was said: it has failed, or is undone when it is tentative.</summary>
    public void Dispose()
    {
        if (tentative)
        {
            this.Undo();
        }
        else
        {
            status.Report(persona, record => record.End(this, failed: true));
        }
    }
}
