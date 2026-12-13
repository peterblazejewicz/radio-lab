// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Storage;

namespace LabRadio.Speech.Host.Synthesis;

/// <summary>
/// The output check before audio is stored (data-model.md "Output check", FR-005). The constants are the research.md R5
/// starting values, calibrated on the first workstation runs and then fixed.
/// </summary>
internal static class OutputCheck
{
    /// <summary>The lowest accepted peak (full scale = 1).</summary>
    public const float MinPeak = 0.05f;

    /// <summary>The lowest accepted share of 20 ms frames whose RMS is above <see cref="FrameFloorDbfs"/>.</summary>
    public const double MinLoudFrameShare = 0.30;

    /// <summary>The level a frame must exceed to count as loud.</summary>
    public const double FrameFloorDbfs = -40;

    /// <summary>The expected reading rate in characters per second.</summary>
    public const double CharactersPerSecond = 14;

    /// <summary>The expected pause per sentence in seconds.</summary>
    public const double SecondsPerSentence = 0.3;

    /// <summary>The accepted duration range as factors of the expected duration.</summary>
    public const double MinFactor = 0.5;

    /// <summary>The accepted duration range as factors of the expected duration.</summary>
    public const double MaxFactor = 2.0;

    private const int FrameSamples = AudioStore.SampleRate / 50;

    /// <summary>Checks the samples; silence is checked before duration.</summary>
    /// <param name="samples">Mono samples at 24 kHz.</param>
    /// <param name="characters">The length of the request text.</param>
    /// <param name="sentences">The number of non-empty phoneme sentences.</param>
    /// <returns>Null when the output passes; otherwise <c>silent</c> or <c>duration</c>.</returns>
    public static string? Check(ReadOnlySpan<float> samples, int characters, int sentences)
    {
        float peak = 0;
        foreach (float s in samples)
        {
            peak = Math.Max(peak, Math.Abs(s));
        }

        int frames = samples.Length / FrameSamples;
        int loud = 0;
        double floor = Math.Pow(10, FrameFloorDbfs / 20);
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            foreach (float s in samples.Slice(f * FrameSamples, FrameSamples))
            {
                sum += s * s;
            }

            if (Math.Sqrt(sum / FrameSamples) > floor)
            {
                loud++;
            }
        }

        if (peak < MinPeak || frames == 0 || loud < MinLoudFrameShare * frames)
        {
            return "silent";
        }

        double expected = (characters / CharactersPerSecond) + (SecondsPerSentence * sentences);
        double seconds = (double)samples.Length / AudioStore.SampleRate;
        return seconds < MinFactor * expected || seconds > MaxFactor * expected ? "duration" : null;
    }
}
