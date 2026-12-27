// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using LabRadio.Shared.Processes;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// Plays a WAV on the named sink with <c>pw-play --volume</c>: the silent lead-in passed with the
/// play first, then the audio. A player that does not exit by lead-in + audio length + the
/// configured margin is killed, and the play fails. It mutes and unmutes the default audio sink with <c>wpctl</c>, only while
/// that sink is the named one.
/// </summary>
internal sealed partial class PwPlayPlayer : IAudioPlayer
{
    /// <summary>The program that reads the default audio sink and sets its mute.</summary>
    internal const string SinkControlProgram = "wpctl";

    /// <summary>The command of the sink-control program that prints the id and the properties of a sink.</summary>
    private const string InspectCommand = "inspect";

    /// <summary>The start of the printed line with the node name of a sink; the name follows in double quotes.</summary>
    private const string NodeNamePrefix = "node.name = ";

    /// <summary>The command of the sink-control program that sets the mute of a sink.</summary>
    private const string SetMuteCommand = "set-mute";

    /// <summary>The name that the sink-control program resolves to the default audio sink at run time.</summary>
    private const string DefaultSink = "@DEFAULT_AUDIO_SINK@";

    /// <summary>The value that mutes the sink.</summary>
    private const string MuteValue = "1";

    /// <summary>The value that unmutes the sink.</summary>
    private const string UnmuteValue = "0";

    private const string Program = "pw-play";
    private const string RuntimeDirKey = "XDG_RUNTIME_DIR";
    private const string PipeWireRuntimeDirKey = "PIPEWIRE_RUNTIME_DIR";
    private readonly IProcessRunner _runner;
    private readonly string _leadInDirectory;
    private readonly string _sink;
    private readonly TimeSpan _margin;
    private readonly TimeSpan _sinkControlTimeout;
    private readonly TimeProvider _time;
    private readonly ILogger<PwPlayPlayer> _logger;

    /// <summary>Initializes a new instance of the <see cref="PwPlayPlayer"/> class.</summary>
    /// <param name="runner">The process runner.</param>
    /// <param name="leadInDirectory">The folder where the lead-in file is written.</param>
    /// <param name="sink">The PipeWire node name of the output sink.</param>
    /// <param name="margin">The time a play may take beyond the lead-in and the audio (player start-up and sink latency).</param>
    /// <param name="sinkControlTimeout">The time one change of the sink's mute may take, the check of the default sink included.</param>
    /// <param name="time">The clock of the playback limit and of the sink-command timeout.</param>
    /// <param name="logger">The logger.</param>
    public PwPlayPlayer(IProcessRunner runner, string leadInDirectory, string sink, TimeSpan margin, TimeSpan sinkControlTimeout, TimeProvider time, ILogger<PwPlayPlayer> logger)
    {
        this._sinkControlTimeout = sinkControlTimeout;
        this._runner = runner;
        this._leadInDirectory = leadInDirectory;
        this._sink = sink;
        this._margin = margin;
        this._time = time;
        this._logger = logger;
    }

    /// <summary>Plays the lead-in and then the file, within <paramref name="leadIn"/> + <paramref name="seconds"/> + the margin.</summary>
    /// <param name="audioPath">The audio file.</param>
    /// <param name="seconds">The length of the audio, from the speech reply.</param>
    /// <param name="volume">The linear volume passed to <c>pw-play --volume</c>.</param>
    /// <param name="leadIn">The length of the silent lead-in; zero plays the audio only.</param>
    /// <param name="cancellationToken">The caller's token; cancelling it kills the running child.</param>
    /// <returns>
    /// True when every start exited with 0; false when the player cannot start, exits non-zero or outlives the limit
    /// (the sink is unavailable).
    /// </returns>
    public async Task<bool> PlayAsync(string audioPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(leadIn + TimeSpan.FromSeconds(seconds) + this._margin, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        IReadOnlyDictionary<string, string> environment = ChildEnvironment();
        try
        {
            string volumeText = volume.ToString("R", CultureInfo.InvariantCulture);
            if (leadIn > TimeSpan.Zero
                && !await this.RunAsync(SilenceWav.Ensure(this._leadInDirectory, leadIn), volumeText, environment, bounded.Token).ConfigureAwait(false))
            {
                return false;
            }

            return await this.RunAsync(audioPath, volumeText, environment, bounded.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("{Program} did not exit within the playback limit and was killed.", Program);
            return false;
        }
    }

    /// <summary>
    /// Reads the default audio sink with <c>wpctl inspect @DEFAULT_AUDIO_SINK@</c> and, only when it is the named sink, runs
    /// <c>wpctl set-mute &lt;id&gt; 1|0</c> with the id that was read, so a default that moves in between is not changed. Both run with the
    /// child environment of <c>pw-play</c> and within one sink-control timeout; a command still running then is killed and waited for.
    /// When the default sink is another one or cannot be read, the player writes one warning line, which names no sink; for a failed
    /// <c>set-mute</c> it writes none. The caller logs each failure.
    /// </summary>
    /// <param name="muted">True to mute, false to unmute.</param>
    /// <param name="cancellationToken">The caller's token; cancelling it kills the command.</param>
    /// <returns>True only when the default sink is the named one and <c>set-mute</c> exited with 0.</returns>
    public async Task<bool> SetSinkMuteAsync(bool muted, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._sinkControlTimeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        IReadOnlyDictionary<string, string> environment = ChildEnvironment();
        bool read = false;
        try
        {
            (int exitCode, string output) = await this._runner.RunForOutputAsync(SinkControlProgram, [InspectCommand, DefaultSink], environment, bounded.Token).ConfigureAwait(false);
            Match id = SinkId().Match(output);
            string? nodeName = output.Split('\n').Select(line => line.Trim(' ', '*')).FirstOrDefault(line => line.StartsWith(NodeNamePrefix, StringComparison.Ordinal));
            read = exitCode == 0 && id.Success && nodeName is not null;
            if (read && nodeName == $"{NodeNamePrefix}\"{this._sink}\"")
            {
                string[] arguments = [SetMuteCommand, id.Groups[1].Value, muted ? MuteValue : UnmuteValue];
                return await this._runner.RunAsync(SinkControlProgram, arguments, environment, bounded.Token).ConfigureAwait(false) == 0;
            }

            if (read)
            {
                this._logger.LogWarning("The default audio sink is not the sink of playout; its mute was not changed.");
            }
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // A command that outlives the timeout has failed.
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            // A command that cannot start has failed.
        }

        if (!read)
        {
            this._logger.LogWarning("The default audio sink could not be read; its mute was not changed.");
        }

        return false;
    }

    /// <summary>The first line of what the sink-control program prints for a sink: its id, then its type.</summary>
    [GeneratedRegex(@"\Aid ([0-9]+), ", RegexOptions.CultureInvariant)]
    private static partial Regex SinkId();

    private static Dictionary<string, string> ChildEnvironment()
    {
        Dictionary<string, string> environment = [];
        foreach (string key in new[] { RuntimeDirKey, PipeWireRuntimeDirKey })
        {
            if (Environment.GetEnvironmentVariable(key) is { Length: > 0 } value)
            {
                environment[key] = value;
            }
        }

        return environment;
    }

    private async Task<bool> RunAsync(string path, string volume, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        try
        {
            // An absent target must fail, not fall back to the default sink: node.dont-reconnect makes pw-play exit 1.
            string[] arguments = ["--target", this._sink, "-P", "{ node.dont-reconnect = true }", "--volume", volume, path];
            int exitCode = await this._runner.RunAsync(Program, arguments, environment, cancellationToken).ConfigureAwait(false);
            if (exitCode != 0)
            {
                this._logger.LogWarning("{Program} exited with code {ExitCode}.", Program, exitCode);
            }

            return exitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            this._logger.LogWarning("{Program} could not start ({Failure}).", Program, ex.GetType().Name);
            return false;
        }
    }
}
