// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Fakes;

/// <summary>
/// The sound system behind the sink-control program: one default sink with a level and a mute, which the commands of that program read and
/// change. It records each command as its arguments with a space between them. No other program can start.
/// </summary>
internal sealed class ScriptedSink : IProcessRunner
{
    private readonly ConcurrentQueue<string> _commands = new();
    private int _running;

    /// <summary>Gets or sets the node name of the default sink; null when there is no sink.</summary>
    public string? DefaultName { get; set; } = AudioOutputTestHost.SinkName;

    /// <summary>Gets or sets a value indicating whether the printed line of the node name starts with the mark of a property.</summary>
    public bool IsNameMarked { get; set; } = true;

    /// <summary>Gets or sets the level of the sink in per cent.</summary>
    public int Level { get; set; } = 40;

    /// <summary>Gets or sets a value indicating whether the sink is muted.</summary>
    public bool Muted { get; set; }

    /// <summary>Gets or sets what the program prints for the volume in place of the level and the mute; null prints them.</summary>
    public string? VolumeText { get; set; }

    /// <summary>Gets or sets the exit code of the look at the default sink, which prints its properties all the same.</summary>
    public int LookExitCode { get; set; }

    /// <summary>Gets or sets the exit code of a command that changes the sink; one other than 0 changes nothing.</summary>
    public int ChangeExitCode { get; set; }

    /// <summary>Gets or sets a value indicating whether the program cannot start.</summary>
    public bool CannotStart { get; set; }

    /// <summary>Gets or sets what a command waits for before it does anything; the cancellation of its token ends the wait, as the kill does.</summary>
    public Func<string, Task> Before { get; set; } = _ => Task.CompletedTask;

    /// <summary>Gets or sets what a killed command waits for before it ends.</summary>
    public Task KillEnds { get; set; } = Task.CompletedTask;

    /// <summary>Gets the commands so far, in order.</summary>
    public IReadOnlyList<string> Commands => [.. this._commands];

    /// <summary>Gets the commands so far that change the sink, in order.</summary>
    public IReadOnlyList<string> Changes => [.. this._commands.Where(command => command.StartsWith("set-", StringComparison.Ordinal))];

    /// <summary>Gets the number of times that the default sink was looked up.</summary>
    public int Looks => this._commands.Count(command => command == "inspect @DEFAULT_AUDIO_SINK@");

    /// <summary>Gets the most commands that ran at once.</summary>
    public int MostAtOnce { get; private set; }

    /// <summary>Gets the environment of the last command.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; private set; }

    /// <inheritdoc/>
    public async Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken) =>
        (await this.RunForOutputAsync(fileName, arguments, environment, cancellationToken).ConfigureAwait(false)).ExitCode;

    /// <inheritdoc/>
    public async Task<(int ExitCode, string Output)> RunForOutputAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        string command = string.Join(' ', arguments);
        this._commands.Enqueue(command);
        this.Environment = environment;
        if (this.CannotStart || fileName != "wpctl")
        {
            throw new Win32Exception("The program cannot start.");
        }

        this.MostAtOnce = Math.Max(this.MostAtOnce, Interlocked.Increment(ref this._running));
        try
        {
            await this.Before(command).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await this.KillEnds.ConfigureAwait(false);
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref this._running);
        }

        return arguments switch
        {
            ["inspect", "@DEFAULT_AUDIO_SINK@"] => this.DefaultName is { } name ? (this.LookExitCode, this.InspectOutput(name)) : (3, string.Empty),
            ["get-volume", "47"] => (0, this.VolumeText ?? string.Create(CultureInfo.InvariantCulture, $"Volume: {this.Level / 100m:0.00}{(this.Muted ? " [MUTED]" : string.Empty)}\n")),
            ["set-mute", "47", "1" or "0"] when this.ChangeExitCode == 0 => this.Change(() => this.Muted = arguments[2] == "1"),
            ["set-volume", "47", [.. string level, '%']] when this.ChangeExitCode == 0 => this.Change(() => this.Level = int.Parse(level, CultureInfo.InvariantCulture)),
            ["set-mute" or "set-volume", ..] when this.ChangeExitCode != 0 => (this.ChangeExitCode, string.Empty),
            _ => throw new NotSupportedException($"The sink-control program has no command '{command}'."),
        };
    }

    /// <inheritdoc/>
    public Task<CapturedRun> RunCapturedAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, int outputLimit, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <summary>What the program prints for a sink with the id 47: the id first, and the node name among other properties.</summary>
    private string InspectOutput(string nodeName) =>
        $"id 47, type PipeWire:Interface:Node\n    client.id = \"31\"\n  * node.description = \"Invented speaker\"\n  {(this.IsNameMarked ? '*' : ' ')} node.name = \"{nodeName}\"\n  * object.serial = \"52\"\n";

    private (int ExitCode, string Output) Change(Action change)
    {
        change();
        return (0, string.Empty);
    }
}
