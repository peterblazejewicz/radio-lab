// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Startup;

namespace LabRadio.Tests.Fakes;

/// <summary>A time-sync probe with scripted answers; it reports synchronised once the script is used up.</summary>
internal sealed class FakeTimeSyncProbe : ITimeSyncProbe
{
    private readonly TimeProvider _time;
    private readonly ConcurrentQueue<TimeSyncStatus> _script = new();
    private readonly ConcurrentQueue<DateTimeOffset> _calls = new();

    /// <summary>Initializes a new instance of the <see cref="FakeTimeSyncProbe"/> class.</summary>
    /// <param name="time">The clock that stamps each call.</param>
    public FakeTimeSyncProbe(TimeProvider time) => this._time = time;

    /// <summary>Gets the time of each call, in order.</summary>
    public IReadOnlyList<DateTimeOffset> Calls => [.. this._calls];

    /// <summary>Queues answers for the next calls.</summary>
    /// <param name="answers">The answers, in order.</param>
    public void Script(params TimeSyncStatus[] answers)
    {
        foreach (TimeSyncStatus answer in answers)
        {
            this._script.Enqueue(answer);
        }
    }

    /// <inheritdoc/>
    public Task<TimeSyncStatus> ProbeAsync(CancellationToken cancellationToken)
    {
        this._calls.Enqueue(this._time.GetUtcNow());
        return Task.FromResult(this._script.TryDequeue(out TimeSyncStatus next) ? next : TimeSyncStatus.Synchronised);
    }
}
