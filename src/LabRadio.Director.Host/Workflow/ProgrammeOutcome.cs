// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Workflow;

/// <summary>Whether a running order was written.</summary>
internal enum ProgrammeStatus
{
    /// <summary>The running order is written.</summary>
    Written,

    /// <summary>No running order; the reason is recorded as a programme-level as-run record.</summary>
    Skipped,
}

/// <summary>
/// The only workflow output. Only the factories create one, so a skipped outcome
/// always carries its reason.
/// </summary>
internal sealed record ProgrammeOutcome
{
    private ProgrammeOutcome(string programmeId, ProgrammeStatus status, AsRunReason? reason)
    {
        this.ProgrammeId = programmeId;
        this.Status = status;
        this.Reason = reason;
    }

    /// <summary>Gets the programme id; empty when the executor could not read the programme window.</summary>
    public string ProgrammeId { get; }

    /// <summary>Gets the status: written or skipped.</summary>
    public ProgrammeStatus Status { get; }

    /// <summary>
    /// Gets the reason: null when written; else a programme-level reason such as <see cref="AsRunReason.ContentOmitted"/>,
    /// <see cref="AsRunReason.IdentUnavailable"/> or <see cref="AsRunReason.RunningOrderFailed"/>.
    /// </summary>
    public AsRunReason? Reason { get; }

    /// <summary>The outcome of a written running order.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The outcome.</returns>
    public static ProgrammeOutcome Written(string programmeId) => new(programmeId, ProgrammeStatus.Written, null);

    /// <summary>The outcome of a skipped programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="reason">The programme-level reason.</param>
    /// <returns>The outcome.</returns>
    public static ProgrammeOutcome Skipped(string programmeId, AsRunReason reason) => new(programmeId, ProgrammeStatus.Skipped, reason);
}
