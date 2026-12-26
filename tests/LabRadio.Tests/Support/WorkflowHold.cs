// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>Holds one executor of a test workflow until the test releases it or its session is cancelled.</summary>
internal sealed class WorkflowHold
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets a task that completes when the executor waits.</summary>
    public Task Reached => this._reached.Task;

    /// <summary>Lets the executor go on.</summary>
    public void Release() => this._released.TrySetResult();

    /// <summary>The wait of the executor.</summary>
    /// <param name="cancellationToken">The token of the session.</param>
    /// <returns>A task that completes at the release.</returns>
    public Task WaitAsync(CancellationToken cancellationToken)
    {
        this._reached.TrySetResult();
        return this._released.Task.WaitAsync(cancellationToken);
    }
}
