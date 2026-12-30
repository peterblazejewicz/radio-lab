// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>A clock that stands still, and that throws a <see cref="TimeoutException"/> on every read while a test says so.</summary>
internal sealed class FailingClock : TimeProvider
{
    private const string FailureText = "The clock of the test fails here.";

    private static readonly DateTimeOffset s_now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private volatile bool _fails;

    /// <summary>Gets or sets a value indicating whether a read throws.</summary>
    public bool Fails
    {
        get => this._fails;
        set => this._fails = value;
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => this.Fails ? throw new TimeoutException(FailureText) : s_now;

    /// <inheritdoc/>
    public override long GetTimestamp() => this.Fails ? throw new TimeoutException(FailureText) : 0;
}
