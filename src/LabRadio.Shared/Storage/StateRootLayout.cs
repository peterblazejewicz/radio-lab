// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Storage;

/// <summary>The names inside a state root that more than one host or tool uses: the clip folder, the pair pool, the stories and the file names.</summary>
public static class StateRootLayout
{
    /// <summary>The folder of the WAV files, speech audio and pair clips alike, each named <c>&lt;audio_key&gt;.wav</c>.</summary>
    public const string AudioFolder = "audio";

    /// <summary>The extension of a stored WAV file.</summary>
    public const string WavExtension = ".wav";

    /// <summary>The extension of a file that is still being written or downloaded.</summary>
    public const string PartExtension = ".part";

    /// <summary>The folder of the pair pool.</summary>
    public const string PairsFolder = "pairs";

    /// <summary>The file name of the pair pool: one pair record per line.</summary>
    public const string PoolFile = "pool.jsonl";

    /// <summary>The folder of the recorded stories; their WAV files are in its own <see cref="AudioFolder"/>.</summary>
    public const string StoriesFolder = "stories";

    /// <summary>The file name of the list of stories: one story record per line.</summary>
    public const string StoriesFile = "stories.jsonl";

    /// <summary>Gives the file name of the stored WAV of one audio id.</summary>
    /// <param name="id">The audio id.</param>
    /// <returns>The file name.</returns>
    public static string WavFile(string id) => id + WavExtension;

    /// <summary>Gives the path of the pair pool of a state root.</summary>
    /// <param name="root">The state root.</param>
    /// <returns>The path.</returns>
    public static string PoolPath(string root) => Path.Combine(root, PairsFolder, PoolFile);
}
