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

    /// <summary>Gets a value indicating whether the end of the session, and not a release, ended the wait.</summary>
    public bool Cancelled { get; private set; }

    /// <summary>Lets the executor go on.</summary>
    public void Release() => this._released.TrySetResult();

    /// <summary>The wait of the executor.</summary>
    /// <param name="cancellationToken">The token of the session.</param>
    /// <returns>A task that completes at the release.</returns>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        this._reached.TrySetResult();
        try
        {
            await this._released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            this.Cancelled = true;
            throw;
        }
    }
}
