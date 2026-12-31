// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using LabRadio.Shared.Processes;

namespace LabRadio.Pairs.Import.Audio;

/// <summary>The outcome of a normalisation; the fields that a failed step did not reach are null.</summary>
/// <param name="Reason">The drop reason, or null when the WAV passed.</param>
/// <param name="SourceChannels">The channels of the decoded source.</param>
/// <param name="SourceRate">The sample rate of the decoded source.</param>
/// <param name="Before">The measure before the gain.</param>
/// <param name="After">The measure after the gain.</param>
/// <param name="GainDb">The gain in dB.</param>
/// <param name="Seconds">The length of the normalised WAV.</param>
/// <param name="Wav">The normalised WAV in the work folder, when it passed.</param>
/// <param name="StderrTail">The redacted standard-error tail of a failed step.</param>
internal sealed record Normalisation(
    string? Reason,
    int? SourceChannels = null,
    int? SourceRate = null,
    Measure? Before = null,
    Measure? After = null,
    double? GainDb = null,
    double? Seconds = null,
    string? Wav = null,
    string? StderrTail = null);

/// <summary>
/// Normalises a clip or a story with FFmpeg, one process per step and files only in the work folder: decode to 16-bit PCM, downmix
/// with equal weights and trim the silence at both ends, measure, apply one gain to the loudness target capped by the true peak, measure again.
/// The measure is the EBU R128 meter's per-frame metadata: the last integrated loudness and the largest true peak.
/// </summary>
/// <param name="runner">The process runner; FFmpeg runs with its cleared environment and no timeout.</param>
/// <param name="ffmpegPath">The FFmpeg program path.</param>
/// <param name="work">The work folder.</param>
/// <param name="loudnessFloor">The lowest loudness of a kept WAV.</param>
/// <param name="maxSeconds">The most seconds of a source.</param>
/// <param name="isWhole">Whether a source is kept whole or not at all: a longer one fails before the trim, which holds all of it in memory, and so does one with a decode error, which would else be written short. False cuts a longer source at the limit.</param>
internal sealed partial class FfmpegLoudness(IProcessRunner runner, string ffmpegPath, string work, double loudnessFloor, int maxSeconds, bool isWhole)
{
    /// <summary>The drop reason of a WAV under the loudness floor, or of a clip with no measurable loudness.</summary>
    public const string BelowFloor = "below_floor";

    /// <summary>The drop reason of a WAV whose true peak is over the limit.</summary>
    public const string TruePeakOver = "true_peak_over";

    /// <summary>The drop reason of a failed FFmpeg step, a truncated output, an output WAV whose header cannot be read or a whole source over the longest length.</summary>
    public const string MeasureFailed = "measure_failed";

    private const double TargetLoudness = -16;
    private const double TruePeakLimit = -1.5;
    private const double GainCap = -1.6;
    private const double AbsoluteGate = -70;

    /// <summary>
    /// The most characters of a step's output. The meter prints about 240 for each 100 ms, so this holds more than an hour and a half, the
    /// longest story.
    /// </summary>
    private const int OutputLimit = 16777216;

    private const int StderrTailLength = 512;
    private const string TrimFilter = "silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05";
    private const string MeasureFilter = "ebur128=peak=true:metadata=1:dualmono=false,ametadata=print:file=-";
    private const string LoudnessKey = "lavfi.r128.I=";
    private const string TruePeakKey = "lavfi.r128.true_peak=";

    /// <summary>The input format of the decode step: FFmpeg reads the source as MP3 and does not probe it, so a playlist or concat file is not followed.</summary>
    private const string SourceFormat = "mp3";

    /// <summary>The protocols the decode step may open: local files only, so the source cannot make FFmpeg fetch a URL.</summary>
    private const string SourceProtocols = "file";

    private const string SourceMark = "<source>";
    private const string OutputMark = "<output>";
    private const string PathMark = "<path>";
    private static readonly string[] s_quiet = ["-nostdin", "-hide_banner", "-nostats", "-loglevel", "error"];
    private static readonly string[] s_pcm = ["-c:a", "pcm_s16le"];
    private static readonly Dictionary<string, string> s_noEnvironment = [];

    /// <summary>Runs <c>ffmpeg -version</c>.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The first output line, or null when FFmpeg does not start or exits with an error.</returns>
    public async Task<string?> VersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            CapturedRun run = await runner.RunCapturedAsync(ffmpegPath, ["-version"], s_noEnvironment, OutputLimit, cancellationToken).ConfigureAwait(false);
            return run.ExitCode == 0 ? run.Output.Split('\n')[0] : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Normalises a stored source to a mono 16-bit WAV at the source rate in the work folder.</summary>
    /// <param name="source">The stored source.</param>
    /// <param name="cancellationToken">A cancellation token; cancelling it kills FFmpeg.</param>
    /// <returns>The outcome.</returns>
    public async Task<Normalisation> NormaliseAsync(string source, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(work);
        string decoded = Path.Combine(work, "decoded.wav");
        string trimmed = Path.Combine(work, "trimmed.wav");
        string normalised = Path.Combine(work, "normalised.wav");

        // One second more than a whole source may have, so a longer one is seen.
        int decodeSeconds = isWhole ? maxSeconds + 1 : maxSeconds;
        string[] strict = isWhole ? ["-xerror"] : [];
        Step decode = await this.RunAsync(source, decoded, ["-t", decodeSeconds.ToString(CultureInfo.InvariantCulture), .. s_pcm, "-y", decoded], cancellationToken, [.. strict, "-f", SourceFormat, "-protocol_whitelist", SourceProtocols]).ConfigureAwait(false);
        if (decode.Failure is { } decodeFailure)
        {
            return new Normalisation(MeasureFailed, StderrTail: decodeFailure);
        }

        WavHeader header;
        try
        {
            header = WavHeader.Read(decoded);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return new Normalisation(MeasureFailed, StderrTail: string.Empty);
        }

        if (isWhole && header.Seconds > maxSeconds)
        {
            return new Normalisation(MeasureFailed, header.Channels, header.SampleRate, StderrTail: string.Empty);
        }

        string filter = header.Channels > 1 ? Downmix(header.Channels) + "," + Trim() : Trim();
        Step trim = await this.RunAsync(decoded, trimmed, ["-af", filter, .. s_pcm, "-y", trimmed], cancellationToken).ConfigureAwait(false);
        if (trim.Failure is { } trimFailure)
        {
            return new Normalisation(MeasureFailed, header.Channels, header.SampleRate, StderrTail: trimFailure);
        }

        Step measureBefore = await this.MeasureAsync(trimmed, cancellationToken).ConfigureAwait(false);
        if (measureBefore.Failure is { } beforeFailure)
        {
            return new Normalisation(MeasureFailed, header.Channels, header.SampleRate, StderrTail: beforeFailure);
        }

        if (Parse(measureBefore.Output) is not { } before)
        {
            return new Normalisation(BelowFloor, header.Channels, header.SampleRate);
        }

        double gain = Math.Min(TargetLoudness - before.ILufs, GainCap - before.TpDbtp);
        string volume = string.Create(CultureInfo.InvariantCulture, $"volume={gain}dB:precision=double");
        Step apply = await this.RunAsync(trimmed, normalised, ["-af", volume, .. s_pcm, "-y", normalised], cancellationToken).ConfigureAwait(false);
        if (apply.Failure is { } gainFailure)
        {
            return new Normalisation(MeasureFailed, header.Channels, header.SampleRate, before, GainDb: gain, StderrTail: gainFailure);
        }

        Step measureAfter = await this.MeasureAsync(normalised, cancellationToken).ConfigureAwait(false);
        if (measureAfter.Failure is { } afterFailure)
        {
            return new Normalisation(MeasureFailed, header.Channels, header.SampleRate, before, GainDb: gain, StderrTail: afterFailure);
        }

        Measure? after = Parse(measureAfter.Output);
        string? reason = after is null || after.ILufs < loudnessFloor ? BelowFloor : after.TpDbtp > TruePeakLimit ? TruePeakOver : null;
        if (reason is not null)
        {
            return new Normalisation(reason, header.Channels, header.SampleRate, before, after, gain);
        }

        double seconds;
        try
        {
            seconds = WavHeader.Read(normalised).Seconds;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return new Normalisation(MeasureFailed, header.Channels, header.SampleRate, before, after, gain, StderrTail: string.Empty);
        }

        return new Normalisation(null, header.Channels, header.SampleRate, before, after, gain, seconds, normalised);
    }

    /// <summary>The measure of a meter output: the last integrated loudness and the largest true peak; null when not measurable.</summary>
    private static Measure? Parse(string output)
    {
        double? loudness = null;
        double? peak = null;
        foreach (string line in output.Split('\n'))
        {
            if (line.StartsWith(LoudnessKey, StringComparison.Ordinal))
            {
                loudness = Number(line[LoudnessKey.Length..]);
            }
            else if (line.StartsWith(TruePeakKey, StringComparison.Ordinal) && Number(line[TruePeakKey.Length..]) is { } value && !(value <= peak))
            {
                peak = value;
            }
        }

        double truePeak = peak is { } linear ? 20 * Math.Log10(linear) : double.NaN;
        return loudness is { } i && double.IsFinite(i) && i > AbsoluteGate && double.IsFinite(truePeak) ? new Measure(i, truePeak) : null;
    }

    private static double? Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;

    /// <summary>The downmix to mono with equal weights.</summary>
    private static string Downmix(int channels)
    {
        string weight = (1.0 / channels).ToString(CultureInfo.InvariantCulture);
        return "pan=mono|c0=" + string.Join('+', Enumerable.Range(0, channels).Select(c => string.Create(CultureInfo.InvariantCulture, $"{weight}*c{c}")));
    }

    /// <summary>The trim of the silence at the start and, through a reverse, at the end.</summary>
    private static string Trim() => $"{TrimFilter},areverse,{TrimFilter},areverse";

    /// <summary>The standard error redacted whole (the step's files and any other absolute path), then cut to its last characters.</summary>
    private static string Tail(string standardError, string input, string? output)
    {
        string named = standardError.Replace(input, SourceMark, StringComparison.Ordinal);
        if (output is not null)
        {
            named = named.Replace(output, OutputMark, StringComparison.Ordinal);
        }

        string redacted = AbsolutePath().Replace(named, PathMark);
        return redacted.Length > StderrTailLength ? redacted[^StderrTailLength..] : redacted;
    }

    [GeneratedRegex(@"[A-Za-z]:[\\/][^\s""'<>|]*|(?<![\w.~:/])/[^\s""'<>|]+", RegexOptions.CultureInvariant)]
    private static partial Regex AbsolutePath();

    private Task<Step> MeasureAsync(string input, CancellationToken cancellationToken) =>
        this.RunAsync(input, output: null, ["-af", MeasureFilter, "-f", "null", "-"], cancellationToken);

    /// <summary>Runs one step on an input to an output file, or to the meter output when null; a non-zero exit or a truncated output is a failure with the redacted tail.</summary>
    private async Task<Step> RunAsync(string input, string? output, string[] rest, CancellationToken cancellationToken, string[]? inputOptions = null)
    {
        string[] arguments = [.. s_quiet, .. inputOptions ?? [], "-i", input, .. rest];
        CapturedRun run = await runner.RunCapturedAsync(ffmpegPath, arguments, s_noEnvironment, OutputLimit, cancellationToken).ConfigureAwait(false);
        return run.ExitCode != 0 || run.OutputTruncated ? new Step(run.Output, Tail(run.StandardError, input, output)) : new Step(run.Output, null);
    }

    private sealed record Step(string Output, string? Failure);
}
