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
    public void Check_ToneOfExpectedLength_Passes()
    {
        // Arrange
        float[] tone = FakeSynthesiser.Tone(Samples(Expected));

        // Act
        string? result = OutputCheck.Check(tone, Characters, Sentences);

        // Assert
        Assert.Null(result);
    }

    /// <summary>The duration limits 0.5 and 2 times the expected length pass.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public void Check_DurationLimits_Pass(double factor)
    {
        // Arrange
        float[] tone = FakeSynthesiser.Tone(Samples(Expected * factor));

        // Act
        string? result = OutputCheck.Check(tone, Characters, Sentences);

        // Assert
        Assert.Null(result);
    }

    /// <summary>Too short or too long gives <c>duration</c>.</summary>
    [Theory]
    [InlineData(0.45)]
    [InlineData(2.1)]
    public void Check_DurationOutOfRange_GivesDuration(double factor)
    {
        // Arrange
        float[] tone = FakeSynthesiser.Tone(Samples(Expected * factor));

        // Act
        string? result = OutputCheck.Check(tone, Characters, Sentences);

        // Assert
        Assert.Equal("duration", result);
    }

    /// <summary>All zeros gives <c>silent</c>.</summary>
    [Fact]
    public void Check_Zeros_GivesSilent()
    {
        // Arrange
        float[] zeros = new float[Samples(Expected)];

        // Act
        string? result = OutputCheck.Check(zeros, Characters, Sentences);

        // Assert
        Assert.Equal("silent", result);
    }

    /// <summary>A peak below 0.05 gives <c>silent</c>.</summary>
    [Fact]
    public void Check_PeakBelowLimit_GivesSilent()
    {
        // Arrange
        float[] quiet = FakeSynthesiser.Tone(Samples(Expected), amplitude: 0.04f);

        // Act
        string? result = OutputCheck.Check(quiet, Characters, Sentences);

        // Assert
        Assert.Equal("silent", result);
    }

    /// <summary>A loud click in a silent buffer has the peak but too few loud frames: <c>silent</c>.</summary>
    [Fact]
    public void Check_TooFewFramesAboveMinus40DbFs_GivesSilent()
    {
        // Arrange
        float[] samples = new float[Samples(Expected)];
        float[] click = FakeSynthesiser.Tone(Samples(0.2), amplitude: 0.9f);
        click.CopyTo(samples, 0);

        // Act
        string? result = OutputCheck.Check(samples, Characters, Sentences);

        // Assert
        Assert.Equal("silent", result);
    }

    /// <summary>Silence is reported before duration.</summary>
    [Fact]
    public void Check_SilenceAndShortDuration_ReportsSilenceFirst()
    {
        // Arrange
        float[] shortSilence = new float[Samples(0.1)];

        // Act
        string? result = OutputCheck.Check(shortSilence, Characters, Sentences);

        // Assert
        Assert.Equal("silent", result);
    }

    private static int Samples(double seconds) => (int)Math.Round(seconds * AudioStore.SampleRate);
}
