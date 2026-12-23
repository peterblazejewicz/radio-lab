// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Playout;
using LabRadio.Shared.Processes;

namespace LabRadio.Tests.Fakes;

/// <summary>One start of the fake player.</summary>
/// <param name="FileName">The program name.</param>
/// <param name="Arguments">The arguments.</param>
/// <param name="Environment">The child environment.</param>
/// <param name="FileLength">The length of the file named by the last argument at start time, or -1 if it did not exist.</param>
/// <param name="Token">The token the player got; cancelling it kills the child.</param>
internal sealed record PlayerStart(string FileName, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment, long FileLength, CancellationToken Token);

/// <summary>
/// A fake process runner: records each start and returns scripted exit codes and output, throws, or runs until killed. The starts of
/// the sink-control program are recorded and scripted apart from every other start, so they do not change the starts of a player.
/// </summary>
internal sealed class FakeAudioPlayer : IProcessRunner
{
    private readonly ConcurrentQueue<PlayerStart> _starts = new();
    private readonly ConcurrentQueue<Func<CancellationToken, Task<(int ExitCode, string Output)>>> _script = new();
    private readonly TaskCompletionSource _hung = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<PlayerStart> _sinkStarts = new();
    private readonly ConcurrentQueue<Func<CancellationToken, Task<(int ExitCode, string Output)>>> _sinkScript = new();

    /// <summary>Gets the starts so far, in order, without the starts of the sink-control program.</summary>
    public IReadOnlyList<PlayerStart> Starts => [.. this._starts];

    /// <summary>Gets the starts of the sink-control program so far, in order.</summary>
    public IReadOnlyList<PlayerStart> SinkStarts => [.. this._sinkStarts];

    /// <summary>Queues an exit code for the next start.</summary>
    /// <param name="exitCode">The exit code.</param>
    public void ExitWith(int exitCode) => this.Print(string.Empty, exitCode);

    /// <summary>Queues standard output and an exit code for the next start.</summary>
    /// <param name="output">The standard output, as the bounded-output method returns it.</param>
    /// <param name="exitCode">The exit code.</param>
    public void Print(string output, int exitCode) => this._script.Enqueue(_ => Task.FromResult((exitCode, output)));

    /// <summary>Queues a failure to start for the next start.</summary>
    public void FailToStart() => this._script.Enqueue(_ => throw new System.ComponentModel.Win32Exception("The program cannot start."));

    /// <summary>Queues a player that never exits for the next start: it ends only when its token is cancelled (the kill).</summary>
    public void Hang() => this._script.Enqueue(async token =>
    {
        this._hung.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
        return (0, string.Empty);
    });

    /// <summary>Queues a player for the next start that runs until <paramref name="release"/> completes, then exits with 0.</summary>
    /// <param name="release">The end of the run.</param>
    public void HangUntil(Task release) => this._script.Enqueue(async token =>
    {
        this._hung.TrySetResult();
        await release.WaitAsync(token).ConfigureAwait(false);
        return (0, string.Empty);
    });

    /// <summary>Queues an exit code for the next start of the sink-control program.</summary>
    /// <param name="exitCode">The exit code.</param>
    public void SinkExitWith(int exitCode) => this._sinkScript.Enqueue(_ => Task.FromResult((exitCode, string.Empty)));

    /// <summary>Queues a failure to start for the next start of the sink-control program.</summary>
    public void SinkFailToStart() => this._sinkScript.Enqueue(_ => throw new System.ComponentModel.Win32Exception("The program cannot start."));

    /// <summary>Queues a sink-control program that never exits for its next start: it ends only when its token is cancelled.</summary>
    public void SinkHang() => this._sinkScript.Enqueue(async token =>
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
        return (0, string.Empty);
    });

    /// <summary>Waits until a hanging start has begun.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when a hanging start has begun.</returns>
    public Task WaitForHangAsync(CancellationToken cancellationToken) => this._hung.Task.WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public async Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken) =>
        (await this.RunForOutputAsync(fileName, arguments, environment, cancellationToken).ConfigureAwait(false)).ExitCode;

    /// <inheritdoc/>
    public async Task<CapturedRun> RunCapturedAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, int outputLimit, CancellationToken cancellationToken)
    {
        (int exitCode, string output) = await this.RunForOutputAsync(fileName, arguments, environment, cancellationToken).ConfigureAwait(false);
        return new CapturedRun(exitCode, output, OutputTruncated: false, StandardError: string.Empty);
    }

    /// <inheritdoc/>
    public Task<(int ExitCode, string Output)> RunForOutputAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        string? file = arguments.Count > 0 ? arguments[^1] : null;
        long length = file is not null && File.Exists(file) ? new FileInfo(file).Length : -1;
        bool sink = fileName == PwPlayPlayer.SinkControlProgram;
        (sink ? this._sinkStarts : this._starts).Enqueue(new PlayerStart(fileName, [.. arguments], new Dictionary<string, string>(environment), length, cancellationToken));
        return (sink ? this._sinkScript : this._script).TryDequeue(out Func<CancellationToken, Task<(int ExitCode, string Output)>>? next)
            ? next(cancellationToken)
            : Task.FromResult((0, string.Empty));
    }
}
