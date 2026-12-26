// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>A clock that stands still, and that throws a <see cref="TimeoutException"/> on every read while a test says so.</summary>
internal sealed class FailingClock : TimeProvider
{
    private volatile bool _fails;

    /// <summary>Gets or sets a value indicating whether a read throws.</summary>
    public bool Fails
    {
        get => this._fails;
        set => this._fails = value;
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => this.Fails ? throw new TimeoutException(QuestionTestWorkflows.FailureText) : QuestionRig.StartAt;

    /// <inheritdoc/>
    public override long GetTimestamp() => this.Fails ? throw new TimeoutException(QuestionTestWorkflows.FailureText) : 0;
}
