// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>A silent WAV in the format of the speech audio: 24 kHz, mono, 16-bit PCM.</summary>
internal static class SilenceWav
{
    /// <summary>Writes the silent file for a duration, unless a file of the right length is already there.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="duration">The length of the silence.</param>
    /// <returns>The path of the file.</returns>
    public static string Ensure(string directory, TimeSpan duration)
    {
        int samples = (int)Math.Round(duration.TotalSeconds * StoredWav.SampleRate);
        byte[] wav = Create(samples);
        string path = Path.Combine(directory, $"lead-in-{samples}{StateRootLayout.WavExtension}");
        Directory.CreateDirectory(directory);
        if (!File.Exists(path) || new FileInfo(path).Length != wav.Length)
        {
            File.WriteAllBytes(path, wav);
        }

        return path;
    }

    private static byte[] Create(int samples)
    {
        int dataLength = samples * StoredWav.BytesPerSample;
        byte[] wav = new byte[StoredWav.HeaderLength + dataLength];
        StoredWav.WriteHeader(wav, dataLength);
        return wav;
    }
}
