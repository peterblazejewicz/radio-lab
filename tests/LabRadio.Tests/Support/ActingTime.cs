// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>A fake clock that acts once, on the thread that reads it, before it gives the time: a test comes in between two steps there.</summary>
/// <param name="start">The start time.</param>
internal sealed class ActingTime(DateTimeOffset start) : FakeTimeProvider(start)
{
    private Action? _atNextRead;

    /// <summary>Sets what runs at the next read of the wall clock.</summary>
    public Action AtNextRead
    {
        set => Volatile.Write(ref this._atNextRead, value);
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow()
    {
        Interlocked.Exchange(ref this._atNextRead, null)?.Invoke();
        return base.GetUtcNow();
    }
}
