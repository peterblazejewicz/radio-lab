// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Globalization;
using LabRadio.Shared.Processes;

namespace LabRadio.Tests.Fakes;

/// <summary>An FFmpeg step that a script can make fail.</summary>
internal enum FfmpegStep
{
    /// <summary>The decode of the stored source.</summary>
    Decode,

    /// <summary>The downmix and the trim.</summary>
    Trim,

    /// <summary>The measure before the gain.</summary>
    MeasureBefore,

    /// <summary>The gain.</summary>
    Gain,

    /// <summary>The measure of the written file.</summary>
    MeasureAfter,
}

/// <summary>The script of one clip or story, matched by the file name of its stored source.</summary>
/// <param name="Channels">The channel count of the decoded source.</param>
/// <param name="SampleRate">The sample rate of the decoded source.</param>
/// <param name="Before">The measure output before the gain.</param>
/// <param name="After">The measure output of the written file.</param>
/// <param name="FailingStep">The step that fails, or null.</param>
/// <param name="ExitCode">The exit code of the failing step; 0 with <paramref name="Truncated"/> gives a truncated output.</param>
/// <param name="Truncated">Whether the failing step reports truncated output.</param>
/// <param name="StandardError">The standard error of the failing step.</param>
/// <param name="UnreadableHeader">The step whose output WAV is written with a header that cannot be read, or null.</param>
/// <param name="Samples">The samples of the source per channel, or null for a number that depends on its name.</param>
internal sealed record ClipScript(
    int Channels = 1,
    int SampleRate = 32000,
    string? Before = null,
    string? After = null,
    FfmpegStep? FailingStep = null,
    int ExitCode = 1,
    bool Truncated = false,
    string StandardError = "",
    FfmpegStep? UnreadableHeader = null,
    int? Samples = null)
{
    /// <summary>The integrated loudness before the gain of the default script.</summary>
    public const double DefaultBeforeLoudness = -18.5;

    /// <summary>The linear true peak before the gain of the default script.</summary>
    public const double DefaultBeforePeak = 0.5;

    /// <summary>The integrated loudness after the gain of the default script.</summary>
    public const double DefaultAfterLoudness = -16.0;

    /// <summary>The linear true peak after the gain of the default script.</summary>
    public const double DefaultAfterPeak = 0.63;

    /// <summary>
    /// The <c>ametadata=print</c> output of a measure: a first frame under the gate with a lower peak, then the last frame with the
    /// final integrated loudness and the largest peak.
    /// </summary>
    /// <param name="loudness">The final integrated loudness.</param>
    /// <param name="truePeak">The largest linear true peak.</param>
    /// <returns>The output text.</returns>
    public static string Measure(double loudness, double truePeak) => string.Create(
        CultureInfo.InvariantCulture,
        $"frame:0    pts:0       pts_time:0\nlavfi.r128.M=-120.700\nlavfi.r128.I=-70.000\nlavfi.r128.true_peak={truePeak / 2:0.000000}\nframe:1    pts:3200    pts_time:0.1\nlavfi.r128.M={loudness:0.000}\nlavfi.r128.I={loudness:0.000}\nlavfi.r128.true_peak={truePeak:0.000000}\n");

    /// <summary>The meter output of a mono clip as FFmpeg prints it: a block of metadata lines per frame, 100 ms apart, ending at -18.5 LUFS and a linear peak of 0.5.</summary>
    /// <param name="count">The number of frames.</param>
    /// <returns>The output text.</returns>
    public static string Frames(int count) => string.Concat(Enumerable.Range(0, count).Select(i => string.Create(
        CultureInfo.InvariantCulture,
        $"frame:{i}    pts:{i * 3200}       pts_time:{i / 10.0}\nlavfi.r128.M=-18.500\nlavfi.r128.S=-18.500\nlavfi.r128.I=-18.500\nlavfi.r128.LRA=0.000\nlavfi.r128.LRA.low=0.000\nlavfi.r128.LRA.high=0.000\nlavfi.r128.true_peaks_ch0=0.500\nlavfi.r128.true_peak=0.500\n")));
}

/// <summary>One call of the scripted runner.</summary>
/// <param name="FileName">The program.</param>
/// <param name="Arguments">The arguments.</param>
/// <param name="Environment">The child environment.</param>
internal sealed record ProcessCall(string FileName, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// The fake loudness tool: answers the import's FFmpeg calls without starting a process. Each step is matched by its argument list;
/// the clip is the source that the last decode read. A decode, trim or gain step writes a generated WAV to its output path (the decode
/// with the script's channels and rate and no longer than its time limit, the others mono); a measure returns the script's metadata
/// lines; a script can fail one step with an exit code, a truncated output or a standard-error text, or write an empty output WAV.
/// <c>-version</c> answers a scripted first line or exit code. Every call is recorded.
/// </summary>
internal sealed class ScriptedProcessRunner : IProcessRunner
{
    /// <summary>The first line of the default <c>-version</c> answer.</summary>
    public const string DefaultVersion = "ffmpeg version 8.1-invented Copyright (c) the FFmpeg developers";

    private const string VersionArgument = "-version";
    private const string FilterArgument = "-af";
    private const int BaseSamples = 16000;
    private const int SampleSpread = 997;

    private readonly ConcurrentDictionary<string, ClipScript> _scripts = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<ProcessCall> _calls = new();
    private string _clip = string.Empty;
    private int _samples;
    private bool _measured;

    /// <summary>Gets or sets the first line of the <c>-version</c> answer.</summary>
    public string VersionLine { get; set; } = DefaultVersion;

    /// <summary>Gets or sets the exit code of <c>-version</c>.</summary>
    public int VersionExitCode { get; set; }

    /// <summary>Gets or sets an action that runs before each call, with its arguments; a test may cancel the run here.</summary>
    public Action<IReadOnlyList<string>>? BeforeRun { get; set; }

    /// <summary>Gets the calls in order.</summary>
    public IReadOnlyList<ProcessCall> Calls => [.. this._calls];

    /// <summary>Scripts the clip of an audio id; an unscripted clip measures -18.5 LUFS before and -16 LUFS after.</summary>
    /// <param name="audioId">The audio id.</param>
    /// <param name="script">The script.</param>
    public void Script(long audioId, ClipScript script) => this.Script(audioId.ToString(CultureInfo.InvariantCulture), script);

    /// <summary>Scripts a stored source.</summary>
    /// <param name="source">The file name of the source.</param>
    /// <param name="script">The script.</param>
    public void Script(string source, ClipScript script) => this._scripts[source] = script;

    /// <inheritdoc/>
    public async Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken) =>
        (await this.RunCapturedAsync(fileName, arguments, environment, int.MaxValue, cancellationToken).ConfigureAwait(false)).ExitCode;

    /// <inheritdoc/>
    public async Task<(int ExitCode, string Output)> RunForOutputAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        CapturedRun run = await this.RunCapturedAsync(fileName, arguments, environment, int.MaxValue, cancellationToken).ConfigureAwait(false);
        return (run.ExitCode, run.Output);
    }

    /// <inheritdoc/>
    public Task<CapturedRun> RunCapturedAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, int outputLimit, CancellationToken cancellationToken)
    {
        this._calls.Enqueue(new ProcessCall(fileName, [.. arguments], new Dictionary<string, string>(environment, StringComparer.Ordinal)));
        this.BeforeRun?.Invoke(arguments);
        cancellationToken.ThrowIfCancellationRequested();
        if (arguments is [VersionArgument])
        {
            return Task.FromResult(new CapturedRun(this.VersionExitCode, this.VersionLine + "\nconfiguration: invented\n", false, string.Empty));
        }

        int filter = arguments.ToList().IndexOf(FilterArgument);
        string output = arguments[^1];
        FfmpegStep step;
        if (filter < 0)
        {
            step = FfmpegStep.Decode;
            this._clip = Path.GetFileName(arguments[arguments.ToList().IndexOf("-i") + 1]);
            this._measured = false;
        }
        else if (arguments[filter + 1].StartsWith("ebur128", StringComparison.Ordinal))
        {
            step = this._measured ? FfmpegStep.MeasureAfter : FfmpegStep.MeasureBefore;
            this._measured = true;
        }
        else
        {
            step = arguments[filter + 1].StartsWith("volume=", StringComparison.Ordinal) ? FfmpegStep.Gain : FfmpegStep.Trim;
        }

        ClipScript script = this._scripts.GetValueOrDefault(this._clip) ?? new ClipScript();
        if (script.FailingStep == step)
        {
            return Task.FromResult(new CapturedRun(script.ExitCode, string.Empty, script.Truncated, script.StandardError));
        }

        if (script.UnreadableHeader == step)
        {
            File.WriteAllBytes(output, []);
            return Task.FromResult(new CapturedRun(0, string.Empty, false, string.Empty));
        }

        switch (step)
        {
            case FfmpegStep.Decode:
                int limit = arguments.ToList().IndexOf("-t");
                this._samples = Math.Min(
                    script.Samples ?? BaseSamples + (int)(Number(this._clip) % SampleSpread),
                    limit < 0 ? int.MaxValue : int.Parse(arguments[limit + 1], CultureInfo.InvariantCulture) * script.SampleRate);
                File.WriteAllBytes(output, TestClips.Build(script.Channels, script.SampleRate, this._samples));
                break;
            case FfmpegStep.Trim:
                File.WriteAllBytes(output, TestClips.Build(1, script.SampleRate, this._samples));
                break;
            case FfmpegStep.Gain:
                File.WriteAllBytes(output, TestClips.Build(1, script.SampleRate, this._samples + 1));
                break;
            case FfmpegStep.MeasureBefore:
                return Task.FromResult(Measured(script.Before ?? ClipScript.Measure(ClipScript.DefaultBeforeLoudness, ClipScript.DefaultBeforePeak), outputLimit));
            case FfmpegStep.MeasureAfter:
                return Task.FromResult(Measured(script.After ?? ClipScript.Measure(ClipScript.DefaultAfterLoudness, ClipScript.DefaultAfterPeak), outputLimit));
        }

        return Task.FromResult(new CapturedRun(0, string.Empty, false, string.Empty));
    }

    /// <summary>The number of a source: the audio id that names it, else the first digits of a hexadecimal name.</summary>
    private static long Number(string source) =>
        long.TryParse(source, NumberStyles.None, CultureInfo.InvariantCulture, out long audioId) ? audioId : Convert.ToInt64(source[..8], 16);

    /// <summary>A measure reply that is cut to the output limit and marked truncated when it is longer, as the real runner does.</summary>
    private static CapturedRun Measured(string text, int outputLimit) =>
        text.Length > outputLimit ? new CapturedRun(0, text[..outputLimit], true, string.Empty) : new CapturedRun(0, text, false, string.Empty);
}
