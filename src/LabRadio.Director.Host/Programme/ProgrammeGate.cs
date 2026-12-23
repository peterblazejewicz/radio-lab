// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Programme;

/// <summary>The phase of the programme that holds the gate.</summary>
internal enum ProgrammePhase
{
    /// <summary>The preparation runs.</summary>
    Preparing,

    /// <summary>The running order is written; playout waits for <c>start_at</c>.</summary>
    WaitingToAir,

    /// <summary>Playout airs the programme.</summary>
    Airing,
}

/// <summary>The programme that holds the gate and its phase.</summary>
/// <param name="ProgrammeId">The programme.</param>
/// <param name="Phase">Its phase.</param>
internal sealed record ProgrammeGateHolder(string ProgrammeId, ProgrammePhase Phase);

/// <summary>
/// The programme gate: one programme at a time, from the start of its preparation to its end in playout. The
/// scheduler and the development trigger take it; the preparation runner releases it when a run ends without a running order, and
/// playout releases it when it ends a programme. It starts held: playout releases it first when its start-up scan has aired or ended
/// the running orders of an earlier run.
/// </summary>
internal sealed class ProgrammeGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(0, 1);
    private readonly Lock _release = new();

    /// <summary>Takes the gate when it is free.</summary>
    /// <returns>True when taken; false when another programme holds it.</returns>
    public bool TryTake() => this._gate.Wait(0);

    /// <summary>Waits until the gate is free and takes it.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the gate is taken.</returns>
    public Task TakeAsync(CancellationToken cancellationToken) => this._gate.WaitAsync(cancellationToken);

    /// <summary>Gets the programme that holds the gate and its phase; null when no programme holds it.</summary>
    public ProgrammeGateHolder? Current
    {
        get
        {
            lock (this._release)
            {
                return field;
            }
        }

        private set;
    }

    /// <summary>Records the programme that holds the gate and its phase.</summary>
    /// <param name="programmeId">The programme.</param>
    /// <param name="phase">Its phase.</param>
    public void Hold(string programmeId, ProgrammePhase phase)
    {
        lock (this._release)
        {
            this.Current = new ProgrammeGateHolder(programmeId, phase);
        }
    }

    /// <summary>Releases the gate and clears its holder; a release of a free gate does nothing.</summary>
    public void Release()
    {
        lock (this._release)
        {
            this.Current = null;
            if (this._gate.CurrentCount == 0)
            {
                this._gate.Release();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._gate.Dispose();
}
