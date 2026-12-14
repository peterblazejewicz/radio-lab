// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using PiperPhonemize;

namespace LabRadio.Speech.Host.FrontEnd;

/// <summary>
/// The piper-phonemize front end (research.md R4). The native library initialises once per process (a second
/// <c>Initialize</c> returns 0). espeak keeps global state, so every native call runs under one managed lock (FR-007).
/// </summary>
internal static class PiperFrontEnd
{
    private static readonly Lock s_lock = new();
    private static string? s_dataDir;

    /// <summary>Gets the front-end version that the synthesis profile records.</summary>
    public static string Version => PiperPhonemizeApi.GetVersionStr();

    /// <summary>Initialises the front end once; a later call does nothing.</summary>
    /// <param name="espeakDataDir">The <c>espeak-ng-data</c> folder.</param>
    /// <exception cref="InvalidOperationException">The native call failed.</exception>
    public static void Initialize(string espeakDataDir)
    {
        string full = Path.GetFullPath(espeakDataDir);
        lock (s_lock)
        {
            if (s_dataDir is not null)
            {
                return;
            }

            if (PiperPhonemizeApi.Initialize(full) <= 0)
            {
                throw new InvalidOperationException("The front end failed to initialise from the espeak-ng-data folder.");
            }

            s_dataDir = full;
        }
    }

    /// <summary>Phonemises English text into one IPA string per sentence.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The phonemes of each sentence; a sentence may be empty.</returns>
    public static IReadOnlyList<string> Phonemize(string text)
    {
        if (s_dataDir is null)
        {
            throw new InvalidOperationException("The front end is not initialised.");
        }

        lock (s_lock)
        {
            using PhonemizeResult? result = PiperPhonemizeApi.Text(text, "en-us");
            if (result is null)
            {
                return [];
            }

            string[] sentences = new string[result.NumSentences];
            for (int i = 0; i < sentences.Length; i++)
            {
                sentences[i] = result.GetPhonemesAsString(i);
            }

            return sentences;
        }
    }
}
