// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Storage;

/// <summary>The names that the director's state root and the import's state root share: the clip folder and the pair pool.</summary>
public static class StateRootLayout
{
    /// <summary>The folder of the WAV files, speech audio and pair clips alike, each named <c>&lt;audio_key&gt;.wav</c>.</summary>
    public const string AudioFolder = "audio";

    /// <summary>The extension of a stored WAV file.</summary>
    public const string WavExtension = ".wav";

    /// <summary>The folder of the pair pool.</summary>
    public const string PairsFolder = "pairs";

    /// <summary>The file name of the pair pool: one pair record per line.</summary>
    public const string PoolFile = "pool.jsonl";
}
