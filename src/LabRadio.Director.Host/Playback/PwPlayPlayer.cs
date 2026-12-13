// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;

namespace LabRadio.Director.Host.Playback;

/// <summary>
/// Plays a WAV on the named sink with <c>pw-play</c>: a silent lead-in first, then the audio (FR-016). A player that
/// does not exit by lead-in + audio length + <see cref="PlaybackMargin"/> is killed, and the play fails.
/// </summary>
internal sealed class PwPlayPlayer : IAudioPlayer
{
    /// <summary>The time a play may take beyond the lead-in and the audio (player start-up and sink latency).</summary>
    public static readonly TimeSpan PlaybackMargin = TimeSpan.FromSeconds(5);

    private const string Program = "pw-play";
    private const string RuntimeDirKey = "XDG_RUNTIME_DIR";
    private const string PipeWireRuntimeDirKey = "PIPEWIRE_RUNTIME_DIR";
    private readonly IProcessRunner _runner;
    private readonly string _leadInDirectory;
    private readonly string _sink;
    private readonly TimeSpan _leadIn;
    private readonly TimeProvider _time;
    private readonly ILogger<PwPlayPlayer> _logger;

    /// <summary>Initializes a new instance of the <see cref="PwPlayPlayer"/> class.</summary>
    /// <param name="runner">The process runner.</param>
    /// <param name="leadInDirectory">The folder where the lead-in file is written.</param>
    /// <param name="sink">The PipeWire node name of the output sink.</param>
    /// <param name="leadIn">The length of the silent lead-in; zero plays the audio only.</param>
    /// <param name="time">The clock of the playback limit.</param>
    /// <param name="logger">The logger.</param>
    public PwPlayPlayer(IProcessRunner runner, string leadInDirectory, string sink, TimeSpan leadIn, TimeProvider time, ILogger<PwPlayPlayer> logger)
    {
        this._runner = runner;
        this._leadInDirectory = leadInDirectory;
        this._sink = sink;
        this._leadIn = leadIn;
        this._time = time;
        this._logger = logger;
    }

    /// <summary>Plays the lead-in and then the file, within lead-in + <paramref name="seconds"/> + <see cref="PlaybackMargin"/>.</summary>
    /// <param name="wavPath">The audio file.</param>
    /// <param name="seconds">The length of the audio, from the speech reply.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>
    /// True when every start exited with 0; false when the player cannot start, exits non-zero or outlives the limit
    /// (the sink is unavailable).
    /// </returns>
    public async Task<bool> PlayAsync(string wavPath, double seconds, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._leadIn + TimeSpan.FromSeconds(seconds) + PlaybackMargin, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        IReadOnlyDictionary<string, string> environment = ChildEnvironment();
        try
        {
            if (this._leadIn > TimeSpan.Zero
                && !await this.RunAsync(SilenceWav.Ensure(this._leadInDirectory, this._leadIn), environment, bounded.Token).ConfigureAwait(false))
            {
                return false;
            }

            return await this.RunAsync(wavPath, environment, bounded.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("{Program} did not exit within the playback limit and was killed.", Program);
            return false;
        }
    }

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

    private async Task<bool> RunAsync(string path, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        try
        {
            // An absent target must fail, not fall back to the default sink: node.dont-reconnect makes pw-play exit 1.
            string[] arguments = ["--target", this._sink, "-P", "{ node.dont-reconnect = true }", path];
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
