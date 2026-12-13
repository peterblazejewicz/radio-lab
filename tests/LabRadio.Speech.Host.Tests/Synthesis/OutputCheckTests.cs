// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Storage;
using LabRadio.Speech.Host.Synthesis;
using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.Synthesis;

/// <summary>Tests for the output check (data-model.md "Output check").</summary>
public sealed class OutputCheckTests
{
    // 28 characters and 2 sentences: expected 28 / 14 + 0.3 * 2 = 2.6 s, accepted from 1.3 s to 5.2 s.
    private const int Characters = 28;
    private const int Sentences = 2;
    private const double Expected = 2.6;

    /// <summary>A tone of the expected length passes.</summary>
    [Fact]
    public void Tone_of_the_expected_length_passes()
    {
        Assert.Null(OutputCheck.Check(FakeSynthesiser.Tone(Samples(Expected)), Characters, Sentences));
    }

    /// <summary>The duration limits 0.5 and 2 times the expected length pass.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public void Duration_limits_pass(double factor)
    {
        Assert.Null(OutputCheck.Check(FakeSynthesiser.Tone(Samples(Expected * factor)), Characters, Sentences));
    }

    /// <summary>Too short or too long gives <c>duration</c>.</summary>
    [Theory]
    [InlineData(0.45)]
    [InlineData(2.1)]
    public void Duration_out_of_range_gives_duration(double factor)
    {
        Assert.Equal("duration", OutputCheck.Check(FakeSynthesiser.Tone(Samples(Expected * factor)), Characters, Sentences));
    }

    /// <summary>All zeros gives <c>silent</c>.</summary>
    [Fact]
    public void Zeros_give_silent()
    {
        Assert.Equal("silent", OutputCheck.Check(new float[Samples(Expected)], Characters, Sentences));
    }

    /// <summary>A peak below 0.05 gives <c>silent</c>.</summary>
    [Fact]
    public void Peak_below_the_limit_gives_silent()
    {
        Assert.Equal("silent", OutputCheck.Check(FakeSynthesiser.Tone(Samples(Expected), amplitude: 0.04f), Characters, Sentences));
    }

    /// <summary>A loud click in a silent buffer has the peak but too few loud frames: <c>silent</c>.</summary>
    [Fact]
    public void Too_few_frames_above_minus_40_dBFS_give_silent()
    {
        float[] samples = new float[Samples(Expected)];
        float[] click = FakeSynthesiser.Tone(Samples(0.2), amplitude: 0.9f);
        click.CopyTo(samples, 0);

        Assert.Equal("silent", OutputCheck.Check(samples, Characters, Sentences));
    }

    /// <summary>Silence is reported before duration.</summary>
    [Fact]
    public void Silence_is_reported_before_duration()
    {
        Assert.Equal("silent", OutputCheck.Check(new float[Samples(0.1)], Characters, Sentences));
    }

    private static int Samples(double seconds) => (int)Math.Round(seconds * AudioStore.SampleRate);
}
