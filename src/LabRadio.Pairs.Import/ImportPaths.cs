// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Shared.Storage;

namespace LabRadio.Pairs.Import;

/// <summary>The layout of the import state root; the audio folder and the pool path are those of every state root.</summary>
/// <param name="root">The import state root.</param>
internal sealed class ImportPaths(string root)
{
    /// <summary>The extension of a partial download left by an older import; such files are deleted at the start of a run.</summary>
    public const string PartExtension = ".part";

    private const string ImportFolder = "import";

    /// <summary>Gets the import state root.</summary>
    public string Root { get; } = root;

    /// <summary>Gets the folder of the unpacked exports.</summary>
    public string Exports { get; } = Path.Combine(root, ImportFolder, "exports");

    /// <summary>Gets the folder of the clip fetch state files.</summary>
    public string Fetch { get; } = Path.Combine(root, ImportFolder, "fetch");

    /// <summary>Gets the import log.</summary>
    public string Log { get; } = Path.Combine(root, ImportFolder, "import-log.jsonl");

    /// <summary>Gets the folder of the stored clip sources.</summary>
    public string Sources { get; } = Path.Combine(root, ImportFolder, "sources");

    /// <summary>Gets the folder of the clip in flight.</summary>
    public string Work { get; } = Path.Combine(root, ImportFolder, "work");

    /// <summary>Gets the folder of the normalised WAV files.</summary>
    public string Audio { get; } = Path.Combine(root, StateRootLayout.AudioFolder);

    /// <summary>Gets the pair pool.</summary>
    public string Pool { get; } = Path.Combine(root, StateRootLayout.PairsFolder, StateRootLayout.PoolFile);

    /// <summary>The stored source of a clip.</summary>
    /// <param name="audioId">The audio id.</param>
    /// <returns>The path.</returns>
    public string Source(long audioId) => Path.Combine(this.Sources, audioId.ToString(CultureInfo.InvariantCulture));

    /// <summary>The normalised WAV of an audio key.</summary>
    /// <param name="audioKey">The audio key.</param>
    /// <returns>The path.</returns>
    public string Wav(string audioKey) => Path.Combine(this.Audio, audioKey + StateRootLayout.WavExtension);
}
