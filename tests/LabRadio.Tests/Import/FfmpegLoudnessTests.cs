// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the loudness normalisation through the fake loudness tool: the recipe, the parse, the gain and the drop rules.</summary>
public sealed class FfmpegLoudnessTests
{
    private const string Trim = "silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05,areverse,silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05,areverse";
    private const string Measure = "ebur128=peak=true:metadata=1:dualmono=false,ametadata=print:file=-";
    private const int Precision = 9;
    private static readonly string[] s_quiet = ["-nostdin", "-hide_banner", "-nostats", "-loglevel", "error"];

    /// <summary>A clip whose after-loudness is under the floor is left out, dropped as <c>below_floor</c>, with both measures logged.</summary>
    [Fact]
    public async Task Run_AfterLoudnessUnderTheFloor_DropsTheClipAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(After: ClipScript.Measure(-23.0, 0.5)));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        JsonElement clip = result.Clip(9200001);
        Assert.Equal("dropped", clip.GetProperty("result").GetString());
        Assert.Equal("below_floor", clip.GetProperty("reason").GetString());
        Assert.Equal(-18.5, clip.GetProperty("before").GetProperty("i_lufs").GetDouble());
        Assert.Equal(-23.0, clip.GetProperty("after").GetProperty("i_lufs").GetDouble());
        Assert.DoesNotContain(rig.Pool(), r => r.PairId == 9000001);
    }

    /// <summary>A 2-channel source is downmixed with equal weights, stored as a 1-channel WAV, and its channel count is logged.</summary>
    [Fact]
    public async Task Run_StereoSource_IsStoredMonoAndItsChannelsLoggedAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(Channels: 2, SampleRate: 44100));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        ProcessCall trim = rig.Runner.Calls[2];
        Assert.Equal("pan=mono|c0=0.5*c0+0.5*c1," + Trim, trim.Arguments[8]);
        JsonElement clip = result.Clip(9200001);
        Assert.Equal(2, clip.GetProperty("source_channels").GetInt32());
        Assert.Equal(44100, clip.GetProperty("source_rate").GetInt32());
        PairRecord record = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        byte[] wav = await File.ReadAllBytesAsync(rig.Under("audio/" + record.AudioKey + ".wav"), TestContext.Current.CancellationToken);
        Assert.Equal(1, BitConverter.ToInt16(wav, 22));
        Assert.Equal(44100, BitConverter.ToInt32(wav, 24));
    }

    /// <summary>
    /// The recipe: decode to <c>pcm_s16le</c>, trim, measure, gain and measure again, each a separate call with the quiet flags,
    /// writing only under <c>import/work/</c>, with a cleared environment; the gain is the loudness step when the peak allows it.
    /// </summary>
    [Fact]
    public async Task Run_MonoClip_RunsTheRecipeStepsInOrderAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string source = rig.Under("import/sources/9200001");
        string decoded = rig.Under("import/work/decoded.wav");
        string trimmed = rig.Under("import/work/trimmed.wav");
        string normalised = rig.Under("import/work/normalised.wav");

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        IReadOnlyList<ProcessCall> calls = rig.Runner.Calls;
        Assert.Equal(["-version"], calls[0].Arguments);
        Assert.Equal([.. s_quiet, "-f", "mp3", "-protocol_whitelist", "file", "-i", source, "-t", "60", "-c:a", "pcm_s16le", "-y", decoded], calls[1].Arguments);
        Assert.Equal([.. s_quiet, "-i", decoded, "-af", Trim, "-c:a", "pcm_s16le", "-y", trimmed], calls[2].Arguments);
        Assert.Equal([.. s_quiet, "-i", trimmed, "-af", Measure, "-f", "null", "-"], calls[3].Arguments);
        Assert.Equal([.. s_quiet, "-i", trimmed, "-af", "volume=2.5dB:precision=double", "-c:a", "pcm_s16le", "-y", normalised], calls[4].Arguments);
        Assert.Equal([.. s_quiet, "-i", normalised, "-af", Measure, "-f", "null", "-"], calls[5].Arguments);
        Assert.All(calls, c => Assert.Equal(rig.FfmpegPath, c.FileName));
        Assert.All(calls, c => Assert.Empty(c.Environment));
        JsonElement clip = result.Clip(9200001);
        Assert.Equal(2.5, clip.GetProperty("gain_db").GetDouble());
        Assert.Equal(20 * Math.Log10(0.5), clip.GetProperty("before").GetProperty("tp_dbtp").GetDouble(), Precision);
        Assert.Equal(-16.0, clip.GetProperty("after").GetProperty("i_lufs").GetDouble());
        Assert.Equal(20 * Math.Log10(0.63), clip.GetProperty("after").GetProperty("tp_dbtp").GetDouble(), Precision);
        PairRecord record = Assert.Single(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal(-16.0, record.LoudnessLufs);
        Assert.Equal((16000 + (9200001 % 997) + 1) / 32000.0, record.Seconds, Precision);
    }

    /// <summary>Only the decode step, which reads the downloaded source, forces the MP3 input format and the file-only protocol list; the later steps read the WAVs the import wrote.</summary>
    [Fact]
    public async Task Run_MonoClip_ForcesTheInputFormatOnTheDecodeStepOnlyAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();

        // Act
        await rig.RunAsync();

        // Assert
        List<ProcessCall> steps = [.. rig.Runner.Calls.Skip(1)];
        List<ProcessCall> later = [.. steps.Where(c => c.Arguments[c.Arguments.ToList().IndexOf("-i") + 1].EndsWith(".wav", StringComparison.Ordinal))];
        Assert.NotEmpty(later);
        Assert.All(steps.Except(later), c => Assert.Contains("-protocol_whitelist", c.Arguments));
        Assert.All(later, c => Assert.DoesNotContain("-f", c.Arguments.Take(c.Arguments.ToList().IndexOf("-i"))));
        Assert.All(later, c => Assert.DoesNotContain("-protocol_whitelist", c.Arguments));
        Assert.All(later, c => Assert.DoesNotContain("-t", c.Arguments));
    }

    /// <summary>
    /// A measure output of a 60 s clip, the longest the decode step keeps, with one frame of metadata per 100 ms as FFmpeg prints it,
    /// is read whole: the clip is stored, not dropped as <c>measure_failed</c>.
    /// </summary>
    [Fact]
    public async Task Run_MeasureOutputOfSixtySeconds_IsStoredAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(Before: Frames(600), After: Frames(600)));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal("stored", result.Clip(9200001).GetProperty("result").GetString());
        Assert.Single(rig.Pool(), r => r.PairId == 9000001);
    }

    /// <summary>The meter output of a mono clip as FFmpeg prints it: a block of metadata lines per frame, 100 ms apart, ending at -18.5 LUFS and a linear peak of 0.5.</summary>
    private static string Frames(int count) => string.Concat(Enumerable.Range(0, count).Select(i => string.Create(
        CultureInfo.InvariantCulture,
        $"frame:{i}    pts:{i * 3200}       pts_time:{i / 10.0}\nlavfi.r128.M=-18.500\nlavfi.r128.S=-18.500\nlavfi.r128.I=-18.500\nlavfi.r128.LRA=0.000\nlavfi.r128.LRA.low=0.000\nlavfi.r128.LRA.high=0.000\nlavfi.r128.true_peaks_ch0=0.500\nlavfi.r128.true_peak=0.500\n")));

    /// <summary>The gain is capped by the true peak: -1.6 dBTP less the measured peak when that is smaller than the loudness step.</summary>
    [Fact]
    public async Task Run_PeakLimitsTheGain_UsesTheCappedGainAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(Before: ClipScript.Measure(-20.0, 0.8)));
        string expected = string.Create(CultureInfo.InvariantCulture, $"volume={-1.6 - (20 * Math.Log10(0.8))}dB:precision=double");

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(expected, rig.Runner.Calls[4].Arguments[8]);
        Assert.Equal(-1.6 - (20 * Math.Log10(0.8)), result.Clip(9200001).GetProperty("gain_db").GetDouble(), Precision);
    }

    /// <summary>The drop rules: an after peak over -1.5 dBTP, no loudness or true-peak line, a non-finite value or a loudness at the gate, a failed step or a truncated output.</summary>
    /// <param name="before">The before output, or null for the default.</param>
    /// <param name="after">The after output, or null for the default.</param>
    /// <param name="failingStep">The name of the failing step, or null.</param>
    /// <param name="truncated">Whether the failing step's output is truncated.</param>
    /// <param name="expectedReason">The drop reason.</param>
    [Theory]
    [InlineData(null, "lavfi.r128.I=-16.000\nlavfi.r128.true_peak=0.900000\n", null, false, "true_peak_over")]
    [InlineData("lavfi.r128.true_peak=0.500000\n", null, null, false, "below_floor")]
    [InlineData("lavfi.r128.I=-inf\nlavfi.r128.true_peak=0.500000\n", null, null, false, "below_floor")]
    [InlineData("lavfi.r128.I=-70.000\nlavfi.r128.true_peak=0.500000\n", null, null, false, "below_floor")]
    [InlineData(null, "lavfi.r128.I=-16.000\n", null, false, "below_floor")]
    [InlineData(null, "lavfi.r128.I=-16.000\nlavfi.r128.true_peak=inf\n", null, false, "below_floor")]
    [InlineData(null, null, "Decode", false, "measure_failed")]
    [InlineData(null, null, "Trim", false, "measure_failed")]
    [InlineData(null, null, "MeasureAfter", false, "measure_failed")]
    [InlineData(null, null, "Gain", false, "measure_failed")]
    [InlineData(null, null, "MeasureBefore", true, "measure_failed")]
    public async Task Run_DropRule_DropsTheClipWithItsReasonAsync(string? before, string? after, string? failingStep, bool truncated, string expectedReason)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(Before: before, After: after, FailingStep: failingStep is null ? null : Enum.Parse<FfmpegStep>(failingStep), ExitCode: truncated ? 0 : 1, Truncated: truncated));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        JsonElement clip = result.Clip(9200001);
        Assert.Equal("dropped", clip.GetProperty("result").GetString());
        Assert.Equal(expectedReason, clip.GetProperty("reason").GetString());
        Assert.DoesNotContain(rig.Pool(), r => r.PairId == 9000001);
        Assert.Equal(expectedReason == "measure_failed", clip.TryGetProperty("stderr_tail", out _));
    }

    /// <summary>
    /// An after true peak at or below -1.5 dBTP is kept and one above it is dropped: the linear peaks are the two adjacent doubles
    /// around the limit, since no double gives exactly -1.5 dBTP.
    /// </summary>
    /// <param name="linearPeak">The linear true peak of the after measure.</param>
    /// <param name="expectedResult">The clip result.</param>
    [Theory]
    [InlineData("0.841395141645195", "stored")]
    [InlineData("0.8413951416451951", "dropped")]
    public async Task Run_AfterPeakNextToTheLimit_KeepsAtOrBelowItAsync(string linearPeak, string expectedResult)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(After: "lavfi.r128.I=-16.000\nlavfi.r128.true_peak=" + linearPeak + "\n"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(expectedResult, result.Clip(9200001).GetProperty("result").GetString());
    }

    /// <summary>An output WAV whose header cannot be read, after the decode or after the gain, drops the clip as <c>measure_failed</c>.</summary>
    /// <param name="step">The step whose output WAV has an unreadable header.</param>
    [Theory]
    [InlineData("Decode")]
    [InlineData("Gain")]
    public async Task Run_UnreadableWavHeader_DropsTheClipAsMeasureFailedAsync(string step)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200001, new ClipScript(UnreadableHeader: Enum.Parse<FfmpegStep>(step)));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        JsonElement clip = result.Clip(9200001);
        Assert.Equal("dropped", clip.GetProperty("result").GetString());
        Assert.Equal("measure_failed", clip.GetProperty("reason").GetString());
        Assert.DoesNotContain(rig.Pool(), r => r.PairId == 9000001);
    }

    /// <summary>
    /// The standard-error tail of a failed step is redacted whole, the step's input as <c>&lt;source&gt;</c>, its output as
    /// <c>&lt;output&gt;</c> and any other absolute path as <c>&lt;path&gt;</c>, then cut to its last 512 characters; a path that
    /// crosses the cut leaves no fragment.
    /// </summary>
    [Fact]
    public async Task Run_FailedStep_LogsTheRedactedStandardErrorTailAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string trimmed = rig.Under("import/work/trimmed.wav");
        string normalised = rig.Under("import/work/normalised.wav");
        string other = Path.Combine(Path.GetPathRoot(rig.Parent)!, "invented", "fragment-folder", "clip.wav");
        const int CutInsidePath = 10;
        string end = "\n" + trimmed + " to " + normalised + ": failed\n";
        string padding = new('y', 512 - CutInsidePath - 1 - end.Length);
        string standardError = new string('x', 600) + " " + other + " " + padding + end;
        rig.Runner.Script(9200001, new ClipScript(FailingStep: FfmpegStep.Gain, StandardError: standardError));
        string expectedTail = (new string('x', 600) + " <path> " + padding + "\n<source> to <output>: failed\n")[^512..];

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        string? tail = result.Clip(9200001).GetProperty("stderr_tail").GetString();
        Assert.Equal(expectedTail, tail);
        Assert.DoesNotContain("clip.wav", tail, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.StateRoot, tail, StringComparison.Ordinal);
    }
}
