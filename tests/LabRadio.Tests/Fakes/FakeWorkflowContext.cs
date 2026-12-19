// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Workflow;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Fakes;

/// <summary>
/// A hand-written <see cref="IWorkflowContext"/> of Microsoft.Agents.AI.Workflows 1.29.0 for executor unit tests that call
/// <c>HandleAsync(message, context, cancellationToken)</c>. State is kept per scope and is visible at once;
/// sent messages, outputs and events are recorded.
/// </summary>
internal sealed class FakeWorkflowContext : IWorkflowContext
{
    private const string DefaultScope = "";
    private readonly ConcurrentDictionary<(string Scope, string Key), object?> _state = new();
    private readonly ConcurrentQueue<(object Message, string? TargetId)> _sent = new();
    private readonly ConcurrentQueue<object> _outputs = new();
    private readonly ConcurrentQueue<WorkflowEvent> _events = new();
    private readonly TaskCompletionSource _readStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Initializes a new instance of the <see cref="FakeWorkflowContext"/> class, seeded with a programme window.</summary>
    /// <param name="window">The programme window in scope <c>programme</c>, or null for none.</param>
    public FakeWorkflowContext(PrepareProgramme? window = null)
    {
        if (window is not null)
        {
            this._state[(ProgrammeWindow.ScopeName, ProgrammeWindow.StateKey)] = window;
        }
    }

    /// <summary>Gets or sets an exception that every state read throws, to drive an executor's failure path.</summary>
    public Exception? ReadFailure { get; set; }

    /// <summary>Gets or sets an exception that every state update throws, to drive an executor's failure path.</summary>
    public Exception? WriteFailure { get; set; }

    /// <summary>Gets or sets a value that makes every state read wait until its cancellation token is cancelled, to end a budget before an executor's first result.</summary>
    public bool HoldReads { get; set; }

    /// <summary>Gets a task that completes when a held state read has started.</summary>
    public Task ReadStarted => this._readStarted.Task;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string>? TraceContext => null;

    /// <inheritdoc/>
    public bool ConcurrentRunsEnabled => false;

    /// <summary>Gets the sent messages with their targets.</summary>
    public IReadOnlyList<(object Message, string? TargetId)> Sent => [.. this._sent];

    /// <summary>Gets the yielded outputs.</summary>
    public IReadOnlyList<object> Outputs => [.. this._outputs];

    /// <summary>Gets the added events.</summary>
    public IReadOnlyList<WorkflowEvent> Events => [.. this._events];

    /// <summary>Reads a state value directly.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="key">The key.</param>
    /// <param name="scopeName">The scope.</param>
    /// <returns>The value, or default.</returns>
    public T? State<T>(string key, string? scopeName = null) =>
        this._state.TryGetValue((scopeName ?? DefaultScope, key), out object? value) && value is T typed ? typed : default;

    /// <inheritdoc/>
    public ValueTask AddEventAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken = default)
    {
        this._events.Enqueue(workflowEvent);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask SendMessageAsync(object message, string? targetId, CancellationToken cancellationToken = default)
    {
        this._sent.Enqueue((message, targetId));
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask YieldOutputAsync(object output, CancellationToken cancellationToken = default)
    {
        this._outputs.Enqueue(output);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask RequestHaltAsync() => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public async ValueTask<T?> ReadStateAsync<T>(string key, string? scopeName = null, CancellationToken cancellationToken = default)
    {
        if (this.ReadFailure is { } failure)
        {
            throw failure;
        }

        if (this.HoldReads)
        {
            this._readStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }

        return this.State<T>(key, scopeName);
    }

    /// <inheritdoc/>
    public ValueTask<T> ReadOrInitStateAsync<T>(string key, Func<T> initialStateFactory, string? scopeName = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(initialStateFactory);
        object? value = this._state.GetOrAdd((scopeName ?? DefaultScope, key), _ => initialStateFactory());
        return ValueTask.FromResult((T)value!);
    }

    /// <inheritdoc/>
    public ValueTask<HashSet<string>> ReadStateKeysAsync(string? scopeName = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(this._state.Keys.Where(k => k.Scope == (scopeName ?? DefaultScope)).Select(k => k.Key).ToHashSet(StringComparer.Ordinal));

    /// <inheritdoc/>
    public ValueTask QueueStateUpdateAsync<T>(string key, T? value, string? scopeName = null, CancellationToken cancellationToken = default)
    {
        if (this.WriteFailure is { } failure)
        {
            throw failure;
        }

        this._state[(scopeName ?? DefaultScope, key)] = value;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask QueueClearScopeAsync(string? scopeName = null, CancellationToken cancellationToken = default)
    {
        foreach ((string Scope, string Key) key in this._state.Keys.Where(k => k.Scope == (scopeName ?? DefaultScope)))
        {
            this._state.TryRemove(key, out _);
        }

        return ValueTask.CompletedTask;
    }
}
