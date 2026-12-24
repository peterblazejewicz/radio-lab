// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using LabRadio.Speech.Host.Assets;
using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Storage;

namespace LabRadio.Speech.Host.Tests.Support;

/// <summary>Paths and values of the test asset set: the real front end, a hand-written token map, a fixed profile.</summary>
internal static class TestAssets
{
    /// <summary>The <c>espeak-ng-data</c> folder that the G2P package copies to the build output.</summary>
    public static string EspeakDataDir { get; } = Path.Combine(AppContext.BaseDirectory, "espeak-ng-data");

    /// <summary>The hand-written token map subset.</summary>
    public static string TokensSubset { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures", "tokens-subset.txt");

    /// <summary>The folder of the recorded A2A calls.</summary>
    public static string ReplayDir { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures", "replay");

    /// <summary>A fixed synthesis profile with placeholder hashes, used instead of the asset check.</summary>
    public static SynthesisProfile Profile { get; } = new(
        new string('1', 64),
        new string('2', 64),
        new string('3', 64),
        new string('4', 64),
        "1.6.1",
        Sid: 0,
        Speed: 1.0);

    /// <summary>
    /// Writes small stand-in files for the model, voices and licence next to the token subset in the model folder, and
    /// returns a manifest that pins their hashes and the tree hash of the real <c>espeak-ng-data</c> folder.
    /// </summary>
    public static AssetManifest CreateManifest(string modelDir)
    {
        File.WriteAllText(Path.Combine(modelDir, AssetManifest.ModelFile), "stand-in model");
        File.WriteAllText(Path.Combine(modelDir, AssetManifest.VoicesFile), "stand-in voices");
        File.WriteAllText(Path.Combine(modelDir, "LICENSE"), "stand-in licence");
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        foreach (string name in new[] { AssetManifest.ModelFile, AssetManifest.VoicesFile, AssetManifest.TokensFile, "LICENSE" })
        {
            files[name] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(modelDir, name))));
        }

        return new AssetManifest(files, AssetCheck.TreeHash(EspeakDataDir));
    }

    /// <summary>Initialises the real front end once and returns a word check over the token subset.</summary>
    public static WordCheck CreateWordCheck()
    {
        PiperFrontEnd.Initialize(EspeakDataDir);
        return new WordCheck(PiperFrontEnd.Phonemize, TokenMap.Load(TokensSubset));
    }
}
